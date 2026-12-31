using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// "Share with TV": a small HTTP server that lets the Egypt.Player TV app (Samsung Tizen) list and stream
    /// the folders the user chose. Only devices on the home network can connect, and every request except
    /// the "hello" ping needs the 6-digit code shown in the settings.
    ///
    /// Endpoints:
    ///   GET /ep/hello                          → who am I (no code needed, used by the TV to find PCs)
    ///   GET /ep/roots?k=CODE                   → shared folders
    ///   GET /ep/list?k=CODE&amp;r=0&amp;p=sub/dir         → folders + media/subtitle files in a folder
    ///   GET /ep/f/CODE/0/sub/dir/movie.mkv     → the file itself (Range requests supported, for seeking)
    /// </summary>
    public sealed class TvShareServer : IDisposable
    {
        public const int DefaultPort = 52790;
        const int MaxConnections = 64;
        const int MaxHeaderBytes = 16 * 1024;
        const int MaxListEntries = 5000;

        TcpListener _listener;
        CancellationTokenSource _cts;
        volatile string[] _roots = Array.Empty<string>();
        volatile string _pin = "";
        int _active;
        readonly ConcurrentDictionary<string, FailInfo> _fails = new ConcurrentDictionary<string, FailInfo>();

        sealed class FailInfo { public int Count; public DateTime Since; public DateTime BlockedUntil; }

        public int Port { get; private set; }
        public bool IsRunning => _listener != null;
        public string Name { get; set; } = Environment.MachineName;
        public string Version { get; set; } = "1";

        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>Folders to share (index = position in the list, so it stays stable) and the access code.</summary>
        public void Configure(IEnumerable<string> roots, string pin)
        {
            _roots = (roots ?? Enumerable.Empty<string>()).Select(r => (r ?? "").Trim()).ToArray();
            _pin = (pin ?? "").Trim();
        }

        /// <summary>Starts listening on every network card. Throws SocketException if the port is taken.</summary>
        public void Start(int port = DefaultPort)
        {
            if (_listener != null) return;
            var l = new TcpListener(IPAddress.Any, port);
            l.Start(64);
            _listener = l;
            Port = port;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => AcceptLoop(l, ct));
        }

        public void Stop()
        {
            var l = _listener;
            _listener = null;
            try { _cts?.Cancel(); } catch { }
            try { l?.Stop(); } catch { }
        }

        public void Dispose() => Stop();

        async Task AcceptLoop(TcpListener l, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await l.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (ct.IsCancellationRequested) break; continue; }

                if (Interlocked.Increment(ref _active) > MaxConnections)
                {
                    Interlocked.Decrement(ref _active);
                    try { c.Dispose(); } catch { }
                    continue;
                }
                _ = Task.Run(async () =>
                {
                    try { await Serve(c, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is OperationCanceledException) { }
                    catch (Exception ex) { AppPaths.Log(ex); }
                    finally
                    {
                        Interlocked.Decrement(ref _active);
                        try { c.Dispose(); } catch { }
                    }
                });
            }
        }

        // ------------------------------------------------------------------ connection

        async Task Serve(TcpClient client, CancellationToken ct)
        {
            if (!(client.Client.RemoteEndPoint is IPEndPoint ep) || !IsLocalNetwork(ep.Address)) return;   // home network only
            string ip = ep.Address.ToString();
            client.NoDelay = true;
            client.ReceiveTimeout = 15000;
            client.SendTimeout = 30000;
            using var ns = client.GetStream();
            var buf = new byte[MaxHeaderBytes];
            int filled = 0;

            for (int requests = 0; requests < 200 && !ct.IsCancellationRequested; requests++)
            {
                // read until the end of the headers
                int end;
                while ((end = FindHeaderEnd(buf, filled)) < 0)
                {
                    if (filled >= buf.Length) { await WriteSimple(ns, 431, "Request Header Fields Too Large", false, ct); return; }
                    int n;
                    using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        idle.CancelAfter(requests == 0 ? 15000 : 5000);
                        try { n = await ns.ReadAsync(buf.AsMemory(filled, buf.Length - filled), idle.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return; }
                    }
                    if (n <= 0) return;
                    filled += n;
                }

                var head = Encoding.ASCII.GetString(buf, 0, end);
                int consumed = end + 4;
                Buffer.BlockCopy(buf, consumed, buf, 0, filled - consumed);   // keep anything already read (pipelining)
                filled -= consumed;

                var req = Request.Parse(head);
                if (req == null) { await WriteSimple(ns, 400, "Bad Request", false, ct); return; }
                bool keepAlive = req.KeepAlive;
                try { keepAlive = await Handle(req, ns, ip, keepAlive, ct).ConfigureAwait(false) && keepAlive; }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is OperationCanceledException) { return; }
                if (!keepAlive) return;
            }
        }

        static int FindHeaderEnd(byte[] b, int len)
        {
            for (int i = 3; i < len; i++)
                if (b[i] == '\n' && b[i - 1] == '\r' && b[i - 2] == '\n' && b[i - 3] == '\r') return i - 3;
            return -1;
        }

        sealed class Request
        {
            public string Method, Path, Query;
            public bool KeepAlive;
            public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public static Request Parse(string head)
            {
                var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                var first = lines[0].Split(' ');
                if (first.Length < 3 || !first[2].StartsWith("HTTP/1.")) return null;
                var r = new Request { Method = first[0].ToUpperInvariant() };
                var target = first[1];
                int q = target.IndexOf('?');
                r.Path = q >= 0 ? target.Substring(0, q) : target;
                r.Query = q >= 0 ? target.Substring(q + 1) : "";
                for (int i = 1; i < lines.Length; i++)
                {
                    int c = lines[i].IndexOf(':');
                    if (c > 0) r.Headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
                }
                r.Headers.TryGetValue("Connection", out var conn);
                bool http11 = first[2] == "HTTP/1.1";
                r.KeepAlive = http11 ? !string.Equals(conn, "close", StringComparison.OrdinalIgnoreCase)
                                     : string.Equals(conn, "keep-alive", StringComparison.OrdinalIgnoreCase);
                return r;
            }

            public string Q(string name)
            {
                foreach (var part in Query.Split('&'))
                {
                    int e = part.IndexOf('=');
                    var k = e >= 0 ? part.Substring(0, e) : part;
                    if (string.Equals(Decode(k), name, StringComparison.Ordinal))
                        return e >= 0 ? Decode(part.Substring(e + 1)) : "";
                }
                return null;
            }

            static string Decode(string s)
            {
                try { return Uri.UnescapeDataString(s.Replace('+', ' ')); } catch { return s; }
            }
        }

        // ------------------------------------------------------------------ routing

        /// <returns>false when the connection must be closed after this answer.</returns>
        async Task<bool> Handle(Request r, NetworkStream ns, string ip, bool keepAlive, CancellationToken ct)
        {
            if (r.Method == "OPTIONS") { await WriteHead(ns, 204, "No Content", null, 0, null, keepAlive, ct); return true; }
            if (r.Method != "GET" && r.Method != "HEAD") { await WriteSimple(ns, 405, "Method Not Allowed", keepAlive, ct); return true; }
            bool head = r.Method == "HEAD";

            if (r.Path == "/ep/hello")
            {
                // the TV asks every address of the network once: don't keep these connections open
                await WriteJson(ns, new { app = "EgyptPlayer", ver = Version, name = Name, port = Port, pin = true }, head, false, ct);
                return false;
            }

            if (r.Path.StartsWith("/ep/f/", StringComparison.Ordinal))
            {
                // /ep/f/CODE/ROOT/rel/path/file.ext
                var segs = r.Path.Substring(6).Split('/');
                if (segs.Length < 3) { await WriteSimple(ns, 404, "Not Found", keepAlive, ct); return true; }
                if (!await CheckPin(Unescape(segs[0]), ip, ns, keepAlive, ct)) return true;
                if (!int.TryParse(segs[1], out int ri)) { await WriteSimple(ns, 404, "Not Found", keepAlive, ct); return true; }
                var rel = string.Join("/", segs.Skip(2).Select(Unescape));
                var file = Resolve(ri, rel, wantDirectory: false);
                if (file == null || !(MediaFormats.IsMedia(file) || MediaFormats.IsSubtitle(file)))
                {
                    await WriteSimple(ns, 404, "Not Found", keepAlive, ct);
                    return true;
                }
                return await SendFile(ns, file, r, head, keepAlive, ct);
            }

            if (r.Path == "/ep/roots")
            {
                if (!await CheckPin(r.Q("k"), ip, ns, keepAlive, ct)) return true;
                var roots = _roots;
                var list = new List<object>();
                for (int i = 0; i < roots.Length; i++)
                {
                    bool ok;
                    try { ok = roots[i].Length > 0 && Directory.Exists(roots[i]); } catch { ok = false; }
                    if (ok) list.Add(new { i, n = DisplayName(roots[i]) });
                }
                await WriteJson(ns, new { name = Name, roots = list }, head, keepAlive, ct);
                return true;
            }

            if (r.Path == "/ep/list")
            {
                if (!await CheckPin(r.Q("k"), ip, ns, keepAlive, ct)) return true;
                if (!int.TryParse(r.Q("r") ?? "", out int ri)) { await WriteSimple(ns, 404, "Not Found", keepAlive, ct); return true; }
                var rel = (r.Q("p") ?? "").Trim('/');
                var dir = Resolve(ri, rel, wantDirectory: true);
                if (dir == null) { await WriteSimple(ns, 404, "Not Found", keepAlive, ct); return true; }
                await WriteJson(ns, ListFolder(ri, rel, dir), head, keepAlive, ct);
                return true;
            }

            await WriteSimple(ns, 404, "Not Found", keepAlive, ct);
            return true;
        }

        static string Unescape(string s)
        {
            try { return Uri.UnescapeDataString(s); } catch { return s; }
        }

        static string DisplayName(string root)
        {
            try
            {
                var full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var name = Path.GetFileName(full);
                if (!string.IsNullOrEmpty(name)) return name;
                // a whole drive: "D:" → its label if it has one
                try
                {
                    var di = new DriveInfo(full);
                    if (!string.IsNullOrWhiteSpace(di.VolumeLabel)) return di.VolumeLabel + " (" + di.Name.TrimEnd('\\') + ")";
                }
                catch { }
                return full;
            }
            catch { return root; }
        }

        // ------------------------------------------------------------------ access code

        async Task<bool> CheckPin(string given, string ip, NetworkStream ns, bool keepAlive, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var info = _fails.GetOrAdd(ip, _ => new FailInfo { Since = now });
            bool blocked;
            lock (info) blocked = info.BlockedUntil > now;
            if (blocked)
            {
                // too many wrong codes from this device: wait 10 minutes (stops guessing the code)
                await WriteJsonStatus(ns, 429, "Too Many Requests", new { error = "blocked" }, keepAlive, ct);
                return false;
            }
            var pin = _pin;
            if (pin.Length > 0 && given != null && FixedEquals(given.Trim(), pin))
            {
                lock (info) { info.Count = 0; info.Since = now; }
                return true;
            }
            lock (info)
            {
                if ((now - info.Since).TotalMinutes > 10) { info.Count = 0; info.Since = now; }
                info.Count++;
                if (info.Count >= 8) { info.BlockedUntil = now.AddMinutes(10); info.Count = 0; info.Since = now; }
            }
            await WriteJsonStatus(ns, 401, "Unauthorized", new { error = "pin" }, keepAlive, ct);
            return false;
        }

        static bool FixedEquals(string a, string b)
        {
            var x = Encoding.UTF8.GetBytes(a);
            var y = Encoding.UTF8.GetBytes(b);
            return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
        }

        public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

        // ------------------------------------------------------------------ files and folders

        /// <summary>Shared root + relative path → full path, only if it really stays inside the shared folder.</summary>
        string Resolve(int rootIndex, string rel, bool wantDirectory)
        {
            var roots = _roots;
            if (rootIndex < 0 || rootIndex >= roots.Length || roots[rootIndex].Length == 0) return null;
            try
            {
                var root = Path.GetFullPath(roots[rootIndex]);
                if (!Directory.Exists(root)) return null;
                var parts = (rel ?? "").Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in parts)
                    if (p == "." || p == ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
                var full = Path.GetFullPath(parts.Length == 0 ? root : Path.Combine(new[] { root }.Concat(parts).ToArray()));
                var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
                var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (!(string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), cmp)
                      || full.StartsWith(rootWithSep, cmp))) return null;
                if (wantDirectory) return Directory.Exists(full) ? full : null;
                if (!File.Exists(full)) return null;
                var attr = File.GetAttributes(full);
                if ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) return null;
                return full;
            }
            catch { return null; }
        }

        static object ListFolder(int ri, string rel, string dir)
        {
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            };
            var folders = new List<string>();
            var files = new List<(string n, long s, string t, long m)>();
            try
            {
                foreach (var d in Directory.EnumerateDirectories(dir, "*", opts))
                {
                    folders.Add(Path.GetFileName(d));
                    if (folders.Count >= MaxListEntries) break;
                }
                foreach (var f in Directory.EnumerateFiles(dir, "*", opts))
                {
                    string t = MediaFormats.IsVideo(f) ? "v" : MediaFormats.IsAudio(f) ? "a" : MediaFormats.IsSubtitle(f) ? "s" : null;
                    if (t == null) continue;
                    long size = 0, mtime = 0;
                    try
                    {
                        var fi = new FileInfo(f);
                        size = fi.Length;
                        mtime = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeSeconds();
                    }
                    catch { }
                    files.Add((Path.GetFileName(f), size, t, mtime));
                    if (files.Count >= MaxListEntries) break;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }

            folders.Sort(NaturalCompare);
            files.Sort((a, b) => NaturalCompare(a.n, b.n));
            return new
            {
                r = ri,
                p = rel,
                folders = folders.Select(n => new { n }),
                files = files.Select(f => new { f.n, f.s, f.t, f.m }),
            };
        }

        /// <summary>"Episode 2" before "Episode 10", like Windows Explorer.</summary>
        public static int NaturalCompare(string a, string b)
        {
            a ??= ""; b ??= "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (si < a.Length && a[si] == '0') si++;
                    while (sj < b.Length && b[sj] == '0') sj++;
                    int ei = si, ej = sj;
                    while (ei < a.Length && char.IsDigit(a[ei])) ei++;
                    while (ej < b.Length && char.IsDigit(b[ej])) ej++;
                    int la = ei - si, lb = ej - sj;
                    if (la != lb) return la < lb ? -1 : 1;
                    int c = string.CompareOrdinal(a, si, b, sj, la);
                    if (c != 0) return c < 0 ? -1 : 1;
                    i = ei; j = ej;
                }
                else
                {
                    int c = string.Compare(a[i].ToString(), b[j].ToString(), StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        static string ContentType(string file)
        {
            switch (Path.GetExtension(file).TrimStart('.').ToLowerInvariant())
            {
                case "mp4": case "m4v": case "mp4v": case "f4v": return "video/mp4";
                case "mkv": case "mk3d": return "video/x-matroska";
                case "webm": return "video/webm";
                case "avi": case "divx": case "xvid": return "video/x-msvideo";
                case "ts": case "m2ts": case "mts": case "m2t": case "trp": case "tts": return "video/mp2t";
                case "mov": case "qt": return "video/quicktime";
                case "wmv": case "asf": return "video/x-ms-wmv";
                case "flv": return "video/x-flv";
                case "3gp": case "3gpp": return "video/3gpp";
                case "3g2": return "video/3gpp2";
                case "mpg": case "mpeg": case "mpe": case "m1v": case "m2v": case "vob": return "video/mpeg";
                case "ogv": case "ogm": return "video/ogg";
                case "mp3": case "mpa": case "mp2": case "mp1": return "audio/mpeg";
                case "m4a": case "m4b": case "m4r": case "alac": return "audio/mp4";
                case "aac": case "adts": return "audio/aac";
                case "flac": return "audio/flac";
                case "wav": case "w64": return "audio/wav";
                case "ogg": case "oga": case "opus": case "spx": return "audio/ogg";
                case "wma": return "audio/x-ms-wma";
                case "ac3": return "audio/ac3";
                case "eac3": return "audio/eac3";
                case "mka": return "audio/x-matroska";
                default: return "application/octet-stream";
            }
        }

        static async Task<bool> SendFile(NetworkStream ns, string file, Request r, bool head, bool keepAlive, CancellationToken ct)
        {
            FileStream fs;
            try
            {
                fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1,
                                    FileOptions.Asynchronous | FileOptions.SequentialScan);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                await WriteSimple(ns, 404, "Not Found", keepAlive, ct);
                return true;
            }
            using (fs)
            {
                long len = fs.Length;
                long start = 0, endIncl = len - 1;
                bool partial = false;
                if (r.Headers.TryGetValue("Range", out var range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)
                    && range.IndexOf(',') < 0)
                {
                    var spec = range.Substring(6).Trim();
                    int dash = spec.IndexOf('-');
                    bool ok = dash >= 0;
                    if (ok)
                    {
                        var a = spec.Substring(0, dash).Trim();
                        var b = spec.Substring(dash + 1).Trim();
                        if (a.Length == 0)
                        {
                            // last N bytes
                            ok = long.TryParse(b, out long n) && n > 0;
                            if (ok) { start = Math.Max(0, len - n); endIncl = len - 1; }
                        }
                        else
                        {
                            ok = long.TryParse(a, out start) && start >= 0;
                            if (ok && b.Length > 0) ok = long.TryParse(b, out endIncl) && endIncl >= start;
                            if (ok) endIncl = Math.Min(endIncl, len - 1);
                        }
                    }
                    if (!ok || start >= len)
                    {
                        var extra = new Dictionary<string, string> { ["Content-Range"] = "bytes */" + len };
                        await WriteHead(ns, 416, "Range Not Satisfiable", null, 0, extra, keepAlive, ct);
                        return true;
                    }
                    partial = true;
                }
                long count = len == 0 ? 0 : endIncl - start + 1;
                var headers = new Dictionary<string, string> { ["Accept-Ranges"] = "bytes" };
                if (partial) headers["Content-Range"] = $"bytes {start}-{endIncl}/{len}";
                await WriteHead(ns, partial ? 206 : 200, partial ? "Partial Content" : "OK", ContentType(file), count, headers, keepAlive, ct);
                if (head || count == 0) return true;

                fs.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[256 * 1024];
                long left = count;
                while (left > 0)
                {
                    int want = (int)Math.Min(buffer.Length, left);
                    int got = await fs.ReadAsync(buffer.AsMemory(0, want), ct).ConfigureAwait(false);
                    if (got <= 0) return false;          // file got shorter: the promised length can't be kept
                    await ns.WriteAsync(buffer.AsMemory(0, got), ct).ConfigureAwait(false);
                    left -= got;
                }
                return true;
            }
        }

        // ------------------------------------------------------------------ writing answers

        static async Task WriteHead(NetworkStream ns, int code, string reason, string type, long length,
                                    Dictionary<string, string> extra, bool keepAlive, CancellationToken ct)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
            sb.Append("Server: EgyptPlayer\r\n");
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Access-Control-Allow-Headers: Range\r\n");
            sb.Append("Access-Control-Expose-Headers: Content-Range, Content-Length, Accept-Ranges\r\n");
            if (type != null) sb.Append("Content-Type: ").Append(type).Append("\r\n");
            sb.Append("Content-Length: ").Append(length).Append("\r\n");
            if (extra != null)
                foreach (var kv in extra) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            sb.Append(keepAlive ? "Connection: keep-alive\r\n" : "Connection: close\r\n");
            sb.Append("\r\n");
            var bytes = Encoding.ASCII.GetBytes(sb.ToString());
            await ns.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
        }

        static Task WriteSimple(NetworkStream ns, int code, string reason, bool keepAlive, CancellationToken ct) =>
            WriteJsonStatus(ns, code, reason, new { error = reason }, keepAlive, ct);

        static Task WriteJson(NetworkStream ns, object body, bool head, bool keepAlive, CancellationToken ct) =>
            WriteBody(ns, 200, "OK", body, head, keepAlive, ct);

        static Task WriteJsonStatus(NetworkStream ns, int code, string reason, object body, bool keepAlive, CancellationToken ct) =>
            WriteBody(ns, code, reason, body, false, keepAlive, ct);

        static async Task WriteBody(NetworkStream ns, int code, string reason, object body, bool head, bool keepAlive, CancellationToken ct)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(body, Json);
            var extra = new Dictionary<string, string> { ["Cache-Control"] = "no-store" };
            await WriteHead(ns, code, reason, "application/json; charset=utf-8", bytes.Length, extra, keepAlive, ct).ConfigureAwait(false);
            if (!head) await ns.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------ network helpers

        /// <summary>Only devices of the home network may talk to the server (never the Internet).</summary>
        public static bool IsLocalNetwork(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            if (a.AddressFamily == AddressFamily.InterNetworkV6)
                return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (a.GetAddressBytes()[0] & 0xFE) == 0xFC;   // fc00::/7
            var b = a.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);   // carrier-grade NAT used by some home routers
        }

        /// <summary>This PC's addresses on the home network (what the TV will connect to).</summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                    if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("hyper-v") || desc.Contains("vethernet")
                        || desc.Contains("virtualbox") || desc.Contains("wsl") || desc.Contains("bluetooth")) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address) || !IsLocalNetwork(ua.Address)) continue;
                        var b = ua.Address.GetAddressBytes();
                        if (b[0] == 169 && b[1] == 254) continue;   // no DHCP address: not useful
                        list.Add(ua.Address.ToString());
                    }
                }
            }
            catch (Exception ex) { AppPaths.Log(ex); }
            return list.Distinct().ToList();
        }
    }

    /// <summary>Starts, stops and reconfigures the "share with TV" server from the settings.</summary>
    public static class TvShare
    {
        static TvShareServer _server;
        static readonly object Lock = new object();

        /// <summary>"" when running fine, otherwise why it isn't running (shown in the settings).</summary>
        public static string Error { get; private set; } = "";
        public static bool IsRunning { get { lock (Lock) return _server?.IsRunning == true; } }

        public static void Apply(AppSettings s)
        {
            lock (Lock)
            {
                if (s == null || !s.TvShare)
                {
                    _server?.Stop();
                    _server = null;
                    Error = "";
                    return;
                }
                if (_server == null)
                {
                    var srv = new TvShareServer { Name = Environment.MachineName, Version = AppInfo.VersionText };
                    srv.Configure(s.TvFolders, s.TvPin);
                    try
                    {
                        srv.Start(TvShareServer.DefaultPort);
                        _server = srv;
                        Error = "";
                    }
                    catch (SocketException ex)
                    {
                        Error = ex.SocketErrorCode == SocketError.AddressAlreadyInUse ? "port" : ex.Message;
                        AppPaths.Log(ex);
                    }
                    return;
                }
                _server.Configure(s.TvFolders, s.TvPin);
            }
        }

        public static void Stop()
        {
            lock (Lock)
            {
                _server?.Stop();
                _server = null;
            }
        }

        /// <summary>
        /// Lets the TV through Windows Firewall: removes any "block" rule Windows made for the player when its
        /// first-time question was dismissed, and allows the share port for the home network only.
        /// Shows one administrator (UAC) prompt.
        /// </summary>
        public static bool AllowThroughFirewall()
        {
            try
            {
                var exe = Environment.ProcessPath ?? "";
                var port = TvShareServer.DefaultPort;
                var cmd =
                    $"netsh advfirewall firewall delete rule name=all program=\"{exe}\" >nul 2>&1 & " +
                    $"netsh advfirewall firewall delete rule name=\"Egypt.Player TV\" >nul 2>&1 & " +
                    $"netsh advfirewall firewall add rule name=\"Egypt.Player TV\" dir=in action=allow program=\"{exe}\" " +
                    $"protocol=TCP localport={port} remoteip=localsubnet profile=any enable=yes";
                var psi = new ProcessStartInfo("cmd.exe", "/S /C \"" + cmd + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                using var p = Process.Start(psi);
                p?.WaitForExit(20000);
                return p != null && p.ExitCode == 0;
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);   // includes "the user said no" to the UAC prompt
                return false;
            }
        }
    }
}
