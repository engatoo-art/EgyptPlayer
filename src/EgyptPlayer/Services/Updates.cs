using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EgyptPlayer.Services
{
    public static class AppInfo
    {
        public static Version Version { get; } = Norm(Assembly.GetExecutingAssembly().GetName().Version);
        public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";

        /// <summary>Folder on the website that holds update.json and the installers (baked in, see EgyptPlayer.csproj).</summary>
        public static string UpdateUrl { get; } = NormalizeBase(
            Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "UpdateUrl")?.Value);

        /// <summary>GitHub "owner/repo" whose latest release carries update.json + the installer (checked first).</summary>
        public static string UpdateRepo { get; } = NormalizeRepo(
            Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "UpdateRepo")?.Value);

        public static bool CanUpdate => (UpdateRepo.Length > 0 || UpdateUrl.Length > 0) && UpdateKey.PublicKeys.Length > 0;

        static string NormalizeRepo(string r)
        {
            r = (r ?? "").Trim().Trim('/');
            return System.Text.RegularExpressions.Regex.IsMatch(r, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$") ? r : "";
        }

        public static Version Norm(Version v) =>
            v == null ? new Version(1, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        static string NormalizeBase(string u)
        {
            u = (u ?? "").Trim();
            if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return "";
            return u.EndsWith("/", StringComparison.Ordinal) ? u : u + "/";
        }
    }

    public sealed class UpdateInfo
    {
        public Version Version { get; init; }
        public string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";
        public string Notes { get; init; }
        public string PageUrl { get; init; }
        public string SetupUrl { get; init; }
        /// <summary>Where the installer can be downloaded, best first (GitHub, then the website).</summary>
        public IReadOnlyList<string> SetupUrls { get; init; } = Array.Empty<string>();
        public string SetupName { get; init; }
        public long SetupSize { get; init; }
        public string SetupSha256 { get; init; }
    }

    /// <summary>
    /// Checks the website for a newer version and downloads its installer.
    ///
    /// Security: update.json is signed (ECDSA P-256) with a private key that exists only on the
    /// publisher's computer. The player carries the matching public key and refuses any update whose
    /// signature, size or SHA-256 doesn't match — so even someone who takes over the website or the
    /// hosting account cannot push a fake update to users.
    /// </summary>
    public static class UpdateService
    {
        static readonly HttpClient Http = Create();

        static HttpClient Create()
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
                ConnectTimeout = TimeSpan.FromSeconds(20),
            };
            var h = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 1024 * 1024 };
            h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "EgyptPlayer/" + AppInfo.VersionText);
            return h;
        }

        /// <summary>
        /// Returns the newer version, or null when up to date / nothing published / not genuine.
        /// GitHub is asked first; if it can't be reached or has nothing newer, the website is asked.
        /// Both must carry the same kind of signed update.json — an unsigned or changed file is refused.
        /// </summary>
        public static async Task<UpdateInfo> CheckAsync(CancellationToken ct = default)
        {
            if (!AppInfo.CanUpdate) return null;
            Exception firstError = null;
            UpdateInfo found = null;
            bool answered = false;
            foreach (var src in Sources())
            {
                try
                {
                    var json = await FetchJson(src.Json, ct);
                    if (json == null) { answered = true; continue; }    // nothing published there
                    var info = Parse(json, src.SetupBase, src.Page);
                    answered = true;
                    if (info != null && (found == null || info.Version > found.Version)) found = info;
                    if (found != null) break;                           // first source with an update wins
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { firstError ??= ex; }
            }
            if (found != null)
            {
                // the installer can come from any source that has it (GitHub first, website as backup)
                var urls = Sources().Select(x => x.SetupBase + Uri.EscapeDataString(found.SetupName)).Distinct().ToList();
                urls.Remove(found.SetupUrl);
                urls.Insert(0, found.SetupUrl);
                return new UpdateInfo
                {
                    Version = found.Version, Notes = found.Notes, PageUrl = found.PageUrl, SetupName = found.SetupName,
                    SetupUrl = found.SetupUrl, SetupUrls = urls, SetupSize = found.SetupSize, SetupSha256 = found.SetupSha256,
                };
            }
            if (firstError is InvalidDataException) throw firstError;    // a fake/changed file was seen: say so
            if (firstError != null && !answered) throw firstError;      // no source could be reached (offline)
            return null;                                                // up to date
        }

        sealed record Source(string Json, string SetupBase, string Page);

        static IEnumerable<Source> Sources()
        {
            if (AppInfo.UpdateRepo.Length > 0)
            {
                var gh = $"https://github.com/{AppInfo.UpdateRepo}/releases/latest/download/";
                yield return new Source(gh + "update.json", gh, $"https://github.com/{AppInfo.UpdateRepo}/releases/latest");
            }
            if (AppInfo.UpdateUrl.Length > 0)
                yield return new Source(AppInfo.UpdateUrl + "update.json?t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture),
                                        AppInfo.UpdateUrl, AppInfo.UpdateUrl);
        }

        static async Task<string> FetchJson(string url, CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
            using var resp = await Http.SendAsync(req, cts.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(cts.Token);
        }

        /// <summary>Checks the signature of update.json and reads it. Public so it can be tested.</summary>
        public static UpdateInfo Parse(string json) => Parse(json, AppInfo.UpdateUrl, AppInfo.UpdateUrl);

        public static UpdateInfo Parse(string json, string setupBase, string pageUrl)
        {
            using var outer = JsonDocument.Parse(json);
            var payloadB64 = Get(outer.RootElement, "payload");
            var sigB64 = Get(outer.RootElement, "signature");
            if (payloadB64.Length == 0 || sigB64.Length == 0) throw new InvalidDataException(Loc.L("UpdBadSignature"));
            var payload = Convert.FromBase64String(payloadB64);
            var sig = Convert.FromBase64String(sigB64);
            if (!UpdateKey.Verify(payload, sig)) throw new InvalidDataException(Loc.L("UpdBadSignature"));

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (Get(root, "app") != "EgyptPlayer") throw new InvalidDataException(Loc.L("UpdBadSignature"));
            if (!Version.TryParse(Get(root, "version"), out var v)) return null;
            v = AppInfo.Norm(v);
            if (v <= AppInfo.Version) return null;                         // never go back to an older version

            var setupName = Path.GetFileName(Get(root, "setup"));
            var sha = Get(root, "sha256").Trim().ToLowerInvariant();
            long size = root.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0;
            if (string.IsNullOrEmpty(setupName) || !setupName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || sha.Length != 64 || size <= 0)
                throw new InvalidDataException(Loc.L("UpdBadSignature"));

            return new UpdateInfo
            {
                Version = v,
                Notes = Get(root, "notes"),
                PageUrl = pageUrl,
                SetupName = setupName,
                SetupUrl = setupBase + Uri.EscapeDataString(setupName),   // always next to the signed update.json
                SetupSize = size,
                SetupSha256 = sha,
            };
        }

        /// <summary>
        /// Downloads the installer to %TEMP%, reports progress (0..1) and checks that the file is complete and
        /// genuine (signed size and SHA-256, Windows program header) before it may be run.
        /// </summary>
        public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct)
        {
            var urls = info.SetupUrls.Count > 0 ? info.SetupUrls : new[] { info.SetupUrl };
            Exception last = null;
            foreach (var url in urls)
            {
                try { return await DownloadFromAsync(info, url, progress, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { last = ex; progress?.Report(0); }   // try the next place
            }
            throw last ?? new IOException(Loc.L("UpdCorrupt"));
        }

        static async Task<string> DownloadFromAsync(UpdateInfo info, string setupUrl, IProgress<double> progress, CancellationToken ct)
        {
            var safeName = Path.GetFileName(info.SetupName ?? "");
            if (string.IsNullOrWhiteSpace(safeName)) safeName = $"EgyptPlayer-Setup-{info.VersionText}.exe";
            var dir = Path.Combine(Path.GetTempPath(), "EgyptPlayer-Update");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, safeName);
            var partial = path + ".part";

            try
            {
                using (var stall = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(60));
                    using var resp = await Http.GetAsync(setupUrl, HttpCompletionOption.ResponseHeadersRead, stall.Token);
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? info.SetupSize;
                    using var sha = SHA256.Create();
                    await using (var src = await resp.Content.ReadAsStreamAsync(stall.Token))
                    await using (var dst = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buf = new byte[81920];
                        long done = 0;
                        int n;
                        while (true)
                        {
                            stall.CancelAfter(TimeSpan.FromSeconds(60));       // no data for a minute → give up
                            n = await src.ReadAsync(buf, stall.Token);
                            if (n <= 0) break;
                            await dst.WriteAsync(buf.AsMemory(0, n), stall.Token);
                            sha.TransformBlock(buf, 0, n, null, 0);
                            done += n;
                            if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                        }
                        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);

                        if (total > 0 && done != total) throw new IOException(Loc.L("UpdCorrupt"));
                        if (info.SetupSize > 0 && done != info.SetupSize) throw new IOException(Loc.L("UpdCorrupt"));
                        var hex = Convert.ToHexString(sha.Hash).ToLowerInvariant();
                        if (string.IsNullOrEmpty(info.SetupSha256) || hex != info.SetupSha256)
                            throw new IOException(Loc.L("UpdCorrupt"));   // not the file that was signed
                    }
                }

                // Must be a Windows program ("MZ" header)
                using (var fs = File.OpenRead(partial))
                {
                    if (fs.Length < 2 || fs.ReadByte() != 'M' || fs.ReadByte() != 'Z')
                        throw new IOException(Loc.L("UpdCorrupt"));
                }
                File.Move(partial, path, true);
                return path;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                TryDelete(partial);
                throw new TimeoutException(Loc.L("UpdStalled"));     // no data for a minute
            }
            catch
            {
                TryDelete(partial);
                throw;
            }
        }

        static void TryDelete(string file) { try { File.Delete(file); } catch { } }

        static string Get(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }
}
