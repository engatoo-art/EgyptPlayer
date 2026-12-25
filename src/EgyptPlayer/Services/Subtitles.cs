using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EgyptPlayer.Services
{
    // =====================================================================
    //  Models
    // =====================================================================

    public sealed class SubResult
    {
        public string Source { get; init; }          // provider name
        public string Id { get; init; }              // provider-specific id / url
        public string Language { get; init; }
        public string Release { get; init; }
        public string FileName { get; init; }
        public string Title { get; init; }
        public int Downloads { get; init; }
        public bool HashMatch { get; init; }
        public bool HearingImpaired { get; init; }
        public int Score { get; set; }               // similarity to the video file name

        public string DisplayName => string.IsNullOrWhiteSpace(Release) ? (string.IsNullOrWhiteSpace(FileName) ? Title : FileName) : Release;
        public string LangUpper => (Language ?? "").ToUpperInvariant();
        public string Details
        {
            get
            {
                var parts = new List<string> { Source };
                if (!string.IsNullOrEmpty(Title)) parts.Add(Title);
                if (Downloads > 0) parts.Add(Loc.F("SubDownloads", Downloads.ToString("N0")));
                if (HearingImpaired) parts.Add("HI");
                return string.Join("   •   ", parts);
            }
        }
    }

    public sealed class SubQuery
    {
        public string Title { get; init; }
        public int? Season { get; init; }
        public int? Episode { get; init; }
        public string Hash { get; init; }
        public string Lang { get; init; }            // our code: ar, en, fr ...
        public string VideoPath { get; init; }
    }

    public sealed class SubtitleApiException : Exception
    {
        public HttpStatusCode Status { get; }
        public SubtitleApiException(HttpStatusCode status, string message) : base(message) { Status = status; }
    }

    public sealed class SubLang
    {
        public string Code { get; init; }       // OpenSubtitles / our code
        public string Name { get; init; }
        public string SubDL { get; init; }      // SubDL code
        public string SubSource { get; init; }  // SubSource language name
    }

    public interface ISubtitleProvider
    {
        string Name { get; }
        string KeyPage { get; }
        bool HasKey { get; }
        Task<List<SubResult>> SearchAsync(SubQuery q, CancellationToken ct);
        Task<(byte[] Data, string FileName)> DownloadAsync(SubResult r, CancellationToken ct);
    }

    // =====================================================================
    //  Search across every provider that has a key
    // =====================================================================

    public static class SubtitleSearch
    {
        public static readonly SubLang[] Languages =
        {
            new SubLang { Code = "ar", Name = "العربية", SubDL = "AR", SubSource = "arabic" },
            new SubLang { Code = "en", Name = "English", SubDL = "EN", SubSource = "english" },
            new SubLang { Code = "fr", Name = "Français", SubDL = "FR", SubSource = "french" },
            new SubLang { Code = "es", Name = "Español", SubDL = "ES", SubSource = "spanish" },
            new SubLang { Code = "de", Name = "Deutsch", SubDL = "DE", SubSource = "german" },
            new SubLang { Code = "it", Name = "Italiano", SubDL = "IT", SubSource = "italian" },
            new SubLang { Code = "tr", Name = "Türkçe", SubDL = "TR", SubSource = "turkish" },
            new SubLang { Code = "pt-br", Name = "Português (BR)", SubDL = "BR_PT", SubSource = "brazillian_portuguese" },
            new SubLang { Code = "ru", Name = "Русский", SubDL = "RU", SubSource = "russian" },
            new SubLang { Code = "fa", Name = "فارسی", SubDL = "FA", SubSource = "farsi_persian" },
        };

        public static SubLang Lang(string code) => Languages.FirstOrDefault(l => l.Code == code) ?? Languages[1];

        public static readonly ISubtitleProvider[] Providers =
        {
            new SubDLProvider(), new SubSourceProvider(), new OpenSubtitlesProvider(),
        };

        public static bool AnyKey => Providers.Any(p => p.HasKey);

        public static ISubtitleProvider Get(string name) => Providers.First(p => p.Name == name);

        /// <summary>Queries all configured providers in parallel. One failing provider doesn't stop the others.</summary>
        public static async Task<(List<SubResult> Results, List<(string Provider, Exception Error)> Errors)> SearchAllAsync(SubQuery q, CancellationToken ct)
        {
            var active = Providers.Where(p => p.HasKey).ToList();
            var tasks = active.Select(async p =>
            {
                try { return (p.Name, await p.SearchAsync(q, ct), (Exception)null); }
                catch (Exception ex) { return (p.Name, new List<SubResult>(), ex); }
            }).ToList();
            var done = await Task.WhenAll(tasks);

            var videoTokens = Tokens(Path.GetFileNameWithoutExtension(q.VideoPath ?? ""));
            var all = new List<SubResult>();
            var errors = new List<(string, Exception)>();
            foreach (var (name, list, err) in done)
            {
                if (err != null) errors.Add((name, err));
                foreach (var r in list)
                {
                    r.Score = videoTokens.Count == 0 ? 0 : Tokens(r.DisplayName).Count(videoTokens.Contains);
                    all.Add(r);
                }
            }
            var sorted = all.OrderByDescending(r => r.HashMatch).ThenByDescending(r => r.Score).ThenByDescending(r => r.Downloads).ToList();
            return (sorted, errors);
        }

        public static HashSet<string> Tokens(string s) =>
            Regex.Split((s ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length >= 2).ToHashSet();

        /// <summary>"The.Office.S02E05.720p" → "The Office S02E05" (title + episode kept).</summary>
        public static string CleanQuery(string fileName)
        {
            var n = Path.GetFileNameWithoutExtension(fileName ?? "");
            n = Regex.Replace(n, @"[._]+", " ");
            var ep = Regex.Match(n, @"\bS[0-9]{1,2}\s?E[0-9]{1,3}\b", RegexOptions.IgnoreCase);
            if (ep.Success) n = n.Substring(0, ep.Index + ep.Length);
            else
            {
                var cut = Regex.Match(n, @"\b(19|20)[0-9]{2}\b|\b[0-9]{3,4}p\b|\[|\(|\b(web|webrip|web-dl|bluray|brrip|hdrip|dvdrip|x264|x265|hevc)\b", RegexOptions.IgnoreCase);
                if (cut.Success && cut.Index > 2) n = n.Substring(0, cut.Index);
            }
            return Regex.Replace(n, @"\s+", " ").Trim(' ', '-');
        }

        /// <summary>Splits "The Office S02E05" into title + season + episode.</summary>
        public static (string Title, int? Season, int? Episode) ParseQuery(string text)
        {
            text = (text ?? "").Trim();
            var m = Regex.Match(text, @"\bS([0-9]{1,2})\s?E([0-9]{1,3})\b", RegexOptions.IgnoreCase);
            if (m.Success)
                return (text.Substring(0, m.Index).Trim(' ', '-'), int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
            m = Regex.Match(text, @"\b(?:season|S)\s?([0-9]{1,2})\b", RegexOptions.IgnoreCase);
            if (m.Success && m.Index > 0)
                return (text.Substring(0, m.Index).Trim(' ', '-'), int.Parse(m.Groups[1].Value), null);
            return (text, null, null);
        }
    }

    // =====================================================================
    //  Shared HTTP + JSON helpers
    // =====================================================================

    internal static class SubHttp
    {
        public static readonly HttpClient Client = Create();

        static HttpClient Create()
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
                ConnectTimeout = TimeSpan.FromSeconds(15),
            };
            var h = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30),
                MaxResponseContentBufferSize = 32 * 1024 * 1024,   // a subtitle (even zipped) is never this big
            };
            h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "EgyptPlayer v1.0");
            return h;
        }

        public static async Task<string> GetJson(HttpRequestMessage req, CancellationToken ct)
        {
            using var _ = req;
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var resp = await Client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            Ensure(resp, body);
            return body;
        }

        public static async Task<byte[]> GetBytes(HttpRequestMessage req, CancellationToken ct)
        {
            using var _ = req;
            using var resp = await Client.SendAsync(req, ct);
            var data = await resp.Content.ReadAsByteArrayAsync(ct);
            if (!resp.IsSuccessStatusCode) Ensure(resp, SafeText(data));
            return data;
        }

        static string SafeText(byte[] d) { try { return Encoding.UTF8.GetString(d, 0, Math.Min(d.Length, 4000)); } catch { return ""; } }

        public static void Ensure(HttpResponseMessage resp, string body)
        {
            if (resp.IsSuccessStatusCode) return;
            string msg = resp.ReasonPhrase;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var m = Str(doc.RootElement, "message", "error", "errors");
                if (!string.IsNullOrEmpty(m)) msg = m;
            }
            catch { }
            throw new SubtitleApiException(resp.StatusCode, msg);
        }

        /// <summary>First property found among the names, as text (strings, numbers, first item of an array).</summary>
        public static string Str(JsonElement e, params string[] names)
        {
            if (e.ValueKind != JsonValueKind.Object) return "";
            foreach (var n in names)
            {
                if (!e.TryGetProperty(n, out var v)) continue;
                switch (v.ValueKind)
                {
                    case JsonValueKind.String: return v.GetString() ?? "";
                    case JsonValueKind.Number: return v.GetRawText();
                    case JsonValueKind.Array:
                        foreach (var x in v.EnumerateArray())
                            if (x.ValueKind == JsonValueKind.String) return x.GetString() ?? "";
                        break;
                }
            }
            return "";
        }

        public static int Int(JsonElement e, params string[] names)
        {
            if (e.ValueKind != JsonValueKind.Object) return 0;
            foreach (var n in names)
                if (e.TryGetProperty(n, out var v))
                {
                    if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
                    if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out i)) return i;
                }
            return 0;
        }

        public static bool Bool(JsonElement e, params string[] names)
        {
            if (e.ValueKind != JsonValueKind.Object) return false;
            foreach (var n in names)
                if (e.TryGetProperty(n, out var v))
                {
                    if (v.ValueKind == JsonValueKind.True) return true;
                    if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i != 0;
                }
            return false;
        }

        public static JsonElement Arr(JsonElement e, params string[] names)
        {
            if (e.ValueKind == JsonValueKind.Array) return e;
            if (e.ValueKind == JsonValueKind.Object)
                foreach (var n in names)
                    if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array) return v;
            return default;
        }

        public static IEnumerable<JsonElement> Items(JsonElement arr) =>
            arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray() : Enumerable.Empty<JsonElement>();

        public static string Esc(string s) => Uri.EscapeDataString(s ?? "");
    }

    // =====================================================================
    //  OpenSubtitles.com — exact match by file hash
    // =====================================================================

    public sealed class OpenSubtitlesProvider : ISubtitleProvider
    {
        const string Base = "https://api.opensubtitles.com/api/v1/";
        public string Name => "OpenSubtitles";
        public string KeyPage => "https://www.opensubtitles.com/consumers";
        public bool HasKey => !string.IsNullOrWhiteSpace(App.Settings.OpenSubtitlesKey);
        static string Key => App.Settings.OpenSubtitlesKey.Trim();

        /// <summary>size + 64-bit sums of the first and last 64 KB.</summary>
        public static string ComputeHash(string path)
        {
            try
            {
                if (MediaFormats.IsUrl(path) || !File.Exists(path)) return null;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long size = fs.Length;
                const int chunk = 65536;
                if (size < chunk * 2) return null;
                var buf = new byte[chunk];
                unchecked
                {
                    ulong hash = (ulong)size;
                    fs.ReadExactly(buf);
                    for (int i = 0; i < chunk; i += 8) hash += BitConverter.ToUInt64(buf, i);
                    fs.Seek(-chunk, SeekOrigin.End);
                    fs.ReadExactly(buf);
                    for (int i = 0; i < chunk; i += 8) hash += BitConverter.ToUInt64(buf, i);
                    return hash.ToString("x16");
                }
            }
            catch { return null; }
        }

        public async Task<List<SubResult>> SearchAsync(SubQuery q, CancellationToken ct)
        {
            var results = new List<SubResult>();
            var seen = new HashSet<string>();
            var lang = q.Lang.ToLowerInvariant();
            // Parameters in alphabetical order and lower case, as the API asks
            if (!string.IsNullOrEmpty(q.Hash))
                await SearchOne($"languages={lang}&moviehash={q.Hash}", results, seen, ct);
            if (!string.IsNullOrWhiteSpace(q.Title))
            {
                var qs = new List<string>();
                if (q.Episode.HasValue) qs.Add("episode_number=" + q.Episode.Value);
                qs.Add("languages=" + lang);
                qs.Add("query=" + SubHttp.Esc(q.Title.ToLowerInvariant()));
                if (q.Season.HasValue) qs.Add("season_number=" + q.Season.Value);
                await SearchOne(string.Join("&", qs), results, seen, ct);
            }
            return results;
        }

        async Task SearchOne(string qs, List<SubResult> results, HashSet<string> seen, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, Base + "subtitles?" + qs);
            req.Headers.TryAddWithoutValidation("Api-Key", Key);
            using var doc = JsonDocument.Parse(await SubHttp.GetJson(req, ct));
            foreach (var item in SubHttp.Items(SubHttp.Arr(doc.RootElement, "data")))
            {
                if (!item.TryGetProperty("attributes", out var a)) continue;
                var files = SubHttp.Arr(a, "files");
                if (files.ValueKind != JsonValueKind.Array || files.GetArrayLength() == 0) continue;
                var f = files[0];
                var fid = SubHttp.Str(f, "file_id");
                if (string.IsNullOrEmpty(fid) || !seen.Add(fid)) continue;

                string title = "";
                if (a.TryGetProperty("feature_details", out var fd) && fd.ValueKind == JsonValueKind.Object)
                {
                    title = SubHttp.Str(fd, "title");
                    var y = SubHttp.Str(fd, "year");
                    if (!string.IsNullOrEmpty(y)) title += $" ({y})";
                }
                results.Add(new SubResult
                {
                    Source = Name,
                    Id = fid,
                    FileName = SubHttp.Str(f, "file_name"),
                    Language = SubHttp.Str(a, "language"),
                    Release = SubHttp.Str(a, "release"),
                    Title = title,
                    Downloads = SubHttp.Int(a, "download_count"),
                    HashMatch = SubHttp.Bool(a, "moviehash_match"),
                    HearingImpaired = SubHttp.Bool(a, "hearing_impaired"),
                });
            }
        }

        public async Task<(byte[] Data, string FileName)> DownloadAsync(SubResult r, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, Base + "download");
            req.Headers.TryAddWithoutValidation("Api-Key", Key);
            req.Content = new StringContent("{\"file_id\":" + r.Id + "}", Encoding.UTF8, "application/json");
            using var doc = JsonDocument.Parse(await SubHttp.GetJson(req, ct));
            var link = SubHttp.Str(doc.RootElement, "link");
            if (string.IsNullOrEmpty(link)) throw new SubtitleApiException(HttpStatusCode.BadRequest, SubHttp.Str(doc.RootElement, "message"));
            var data = await SubHttp.GetBytes(new HttpRequestMessage(HttpMethod.Get, link), ct);
            var name = SubHttp.Str(doc.RootElement, "file_name");
            return (data, string.IsNullOrEmpty(name) ? r.FileName : name);
        }
    }

    // =====================================================================
    //  SubDL.com — large Arabic archive (successor of Subscene)
    // =====================================================================

    public sealed class SubDLProvider : ISubtitleProvider
    {
        public string Name => "SubDL";
        public string KeyPage => "https://subdl.com/panel/api";
        public bool HasKey => !string.IsNullOrWhiteSpace(App.Settings.SubDLKey);
        static string Key => App.Settings.SubDLKey.Trim();

        public async Task<List<SubResult>> SearchAsync(SubQuery q, CancellationToken ct)
        {
            var results = new List<SubResult>();
            if (string.IsNullOrWhiteSpace(q.Title)) return results;
            var p = new List<string>
            {
                "api_key=" + SubHttp.Esc(Key),
                "film_name=" + SubHttp.Esc(q.Title),
                "languages=" + SubtitleSearch.Lang(q.Lang).SubDL,
                "subs_per_page=30",
            };
            if (q.Season.HasValue)
            {
                p.Add("type=tv");
                p.Add("season_number=" + q.Season.Value);
                if (q.Episode.HasValue) p.Add("episode_number=" + q.Episode.Value);
            }
            var req = new HttpRequestMessage(HttpMethod.Get, "https://api.subdl.com/api/v1/subtitles?" + string.Join("&", p));
            using var doc = JsonDocument.Parse(await SubHttp.GetJson(req, ct));
            var root = doc.RootElement;

            if (root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.False)
            {
                var err = SubHttp.Str(root, "error", "message");
                if (err.IndexOf("key", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new SubtitleApiException(HttpStatusCode.Unauthorized, err);
                return results;   // "not found" and similar
            }

            string title = "";
            foreach (var m in SubHttp.Items(SubHttp.Arr(root, "results")))
            {
                title = SubHttp.Str(m, "name");
                var y = SubHttp.Str(m, "year");
                if (!string.IsNullOrEmpty(y)) title += $" ({y})";
                break;
            }

            foreach (var s in SubHttp.Items(SubHttp.Arr(root, "subtitles")))
            {
                var url = SubHttp.Str(s, "url");
                if (string.IsNullOrEmpty(url)) continue;
                results.Add(new SubResult
                {
                    Source = Name,
                    Id = url,
                    Release = SubHttp.Str(s, "release_name"),
                    FileName = SubHttp.Str(s, "name"),
                    Language = q.Lang,
                    Title = title,
                    HearingImpaired = SubHttp.Bool(s, "hi"),
                });
            }
            return results;
        }

        public async Task<(byte[] Data, string FileName)> DownloadAsync(SubResult r, CancellationToken ct)
        {
            var url = r.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? r.Id : "https://dl.subdl.com" + (r.Id.StartsWith("/") ? "" : "/") + r.Id;
            var data = await SubHttp.GetBytes(new HttpRequestMessage(HttpMethod.Get, url), ct);
            return (data, string.IsNullOrEmpty(r.FileName) ? "subtitle.zip" : r.FileName);
        }
    }

    // =====================================================================
    //  SubSource.net — Subscene archive + new uploads
    // =====================================================================

    public sealed class SubSourceProvider : ISubtitleProvider
    {
        const string Base = "https://api.subsource.net/api/v1/";
        public string Name => "SubSource";
        public string KeyPage => "https://subsource.net/api-docs";
        public bool HasKey => !string.IsNullOrWhiteSpace(App.Settings.SubSourceKey);
        static string Key => App.Settings.SubSourceKey.Trim();

        HttpRequestMessage Req(string path)
        {
            var r = new HttpRequestMessage(HttpMethod.Get, Base + path);
            r.Headers.TryAddWithoutValidation("X-API-Key", Key);
            return r;
        }

        public async Task<List<SubResult>> SearchAsync(SubQuery q, CancellationToken ct)
        {
            var results = new List<SubResult>();
            if (string.IsNullOrWhiteSpace(q.Title)) return results;

            var path = "movies/search?searchType=text&q=" + SubHttp.Esc(q.Title);
            if (q.Season.HasValue) path += "&season=" + q.Season.Value;
            List<(string Id, string Title, int Season)> movies;
            using (var doc = JsonDocument.Parse(await SubHttp.GetJson(Req(path), ct)))
            {
                movies = SubHttp.Items(SubHttp.Arr(doc.RootElement, "data", "results", "movies"))
                    .Select(m => (SubHttp.Str(m, "movieId", "id"),
                                  SubHttp.Str(m, "title", "name") + (SubHttp.Str(m, "releaseYear", "year") is var y && y != "" ? $" ({y})" : ""),
                                  SubHttp.Int(m, "season")))
                    .Where(m => m.Item1 != "")
                    .ToList();
            }
            if (q.Season.HasValue && movies.Any(m => m.Season == q.Season.Value))
                movies = movies.Where(m => m.Season == q.Season.Value).ToList();

            var lang = SubtitleSearch.Lang(q.Lang).SubSource;
            foreach (var movie in movies.Take(2))
            {
                using var doc = JsonDocument.Parse(await SubHttp.GetJson(
                    Req($"subtitles?movieId={SubHttp.Esc(movie.Id)}&language={lang}&sort=rating&limit=100"), ct));
                foreach (var s in SubHttp.Items(SubHttp.Arr(doc.RootElement, "data", "subtitles")))
                {
                    var id = SubHttp.Str(s, "subtitleId", "id");
                    if (string.IsNullOrEmpty(id)) continue;
                    var release = SubHttp.Str(s, "releaseInfo", "release_info", "releaseName");
                    // keep the right episode when a season has many
                    if (q.Episode.HasValue && !EpisodeMatches(release, q.Season, q.Episode.Value)) continue;
                    results.Add(new SubResult
                    {
                        Source = Name,
                        Id = id,
                        Release = release,
                        Language = q.Lang,
                        Title = movie.Title,
                        Downloads = SubHttp.Int(s, "downloads", "downloadCount"),
                        HearingImpaired = SubHttp.Bool(s, "hearingImpaired", "hearing_impaired", "hi"),
                    });
                }
            }
            return results;
        }

        static bool EpisodeMatches(string release, int? season, int episode)
        {
            var m = Regex.Match(release ?? "", @"S([0-9]{1,2})\s?E([0-9]{1,3})", RegexOptions.IgnoreCase);
            if (!m.Success) return true;   // season pack or unknown → keep
            return int.Parse(m.Groups[2].Value) == episode && (!season.HasValue || int.Parse(m.Groups[1].Value) == season.Value);
        }

        public async Task<(byte[] Data, string FileName)> DownloadAsync(SubResult r, CancellationToken ct)
        {
            var data = await SubHttp.GetBytes(Req($"subtitles/{SubHttp.Esc(r.Id)}/download"), ct);
            return (data, "subtitle.zip");
        }
    }

    // =====================================================================
    //  Unzip, fix Arabic encoding, save next to the video
    // =====================================================================

    public static class SubtitleFiles
    {
        static readonly string[] Exts = { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".smi" };

        static SubtitleFiles()
        {
            // Windows-1256 (old Arabic subtitles), 1251, 1254 ...
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        /// <summary>If the download is a ZIP, picks the best subtitle file inside it.</summary>
        public static (byte[] Data, string Name) Unpack(byte[] data, string name, SubQuery q)
        {
            if (data == null || data.Length < 4 || data[0] != (byte)'P' || data[1] != (byte)'K') return (data, name);

            using var ms = new MemoryStream(data);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => e.Length > 0 && e.Length < 20 * 1024 * 1024
                                                 && Exts.Contains(Path.GetExtension(e.Name).ToLowerInvariant())).ToList();
            if (entries.Count == 0) throw new IOException(Loc.L("SubNoArchive"));

            var videoTokens = SubtitleSearch.Tokens(Path.GetFileNameWithoutExtension(q.VideoPath ?? ""));
            ZipArchiveEntry best = entries
                .OrderByDescending(e => q.Episode.HasValue && EpisodeIn(e.Name, q.Season, q.Episode.Value) ? 1 : 0)
                .ThenByDescending(e => SubtitleSearch.Tokens(e.Name).Count(videoTokens.Contains))
                .ThenByDescending(e => e.Name.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(e => e.Length)
                .First();

            using var es = best.Open();
            using var outMs = new MemoryStream();
            es.CopyTo(outMs);
            return (outMs.ToArray(), best.Name);
        }

        static bool EpisodeIn(string name, int? season, int episode)
        {
            var m = Regex.Match(name, @"S([0-9]{1,2})\s?E([0-9]{1,3})|([0-9]{1,2})x([0-9]{2,3})", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            int s = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value);
            int e = int.Parse(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value);
            return e == episode && (!season.HasValue || s == season.Value);
        }

        /// <summary>Converts the subtitle to UTF-8 (with BOM) so Arabic shows correctly instead of strange symbols.</summary>
        public static byte[] ToUtf8(byte[] data, string lang)
        {
            if (data == null || data.Length == 0) return data;
            bool utf16Bom = data.Length >= 2 && ((data[0] == 0xFF && data[1] == 0xFE) || (data[0] == 0xFE && data[1] == 0xFF));
            if (!utf16Bom && Array.IndexOf(data, (byte)0, 0, Math.Min(data.Length, 8192)) >= 0)
                return data;                                   // binary subtitle — keep it exactly as it is
            string text;
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                text = Encoding.UTF8.GetString(data, 3, data.Length - 3);
            else if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
                text = Encoding.Unicode.GetString(data, 2, data.Length - 2);
            else if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
                text = Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
            else
            {
                try { text = new UTF8Encoding(false, true).GetString(data); }
                catch (DecoderFallbackException)
                {
                    int cp = lang switch
                    {
                        "ar" or "fa" => 1256,
                        "ru" => 1251,
                        "tr" => 1254,
                        _ => 1252,
                    };
                    text = Encoding.GetEncoding(cp).GetString(data);
                }
            }
            var bom = Encoding.UTF8.GetPreamble();
            var body = Encoding.UTF8.GetBytes(text);
            var res = new byte[bom.Length + body.Length];
            bom.CopyTo(res, 0);
            body.CopyTo(res, bom.Length);
            return res;
        }

        /// <summary>Saves next to the video as "Name.ar.srt" (loads automatically next time), or in AppData if that folder is read-only.</summary>
        public static string Save(byte[] data, string subName, string videoPath, string lang)
        {
            lang = string.IsNullOrWhiteSpace(lang) ? "sub" : lang.Trim().ToLowerInvariant();
            foreach (var c in Path.GetInvalidFileNameChars()) lang = lang.Replace(c, '_');
            if (lang.Length > 12) lang = lang.Substring(0, 12);
            var ext = Path.GetExtension(subName ?? "").ToLowerInvariant();
            if (!Exts.Contains(ext)) ext = ".srt";
            string baseName = MediaFormats.IsUrl(videoPath) ? "subtitle" : Path.GetFileNameWithoutExtension(videoPath);
            var dirs = new List<string>();
            if (!MediaFormats.IsUrl(videoPath)) dirs.Add(Path.GetDirectoryName(videoPath));
            dirs.Add(Path.Combine(AppPaths.DataDir, "Subtitles"));

            foreach (var dir in dirs.Where(d => !string.IsNullOrEmpty(d)))
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    var target = Path.Combine(dir, $"{baseName}.{lang}{ext}");
                    for (int i = 2; File.Exists(target) && i < 50; i++)
                        target = Path.Combine(dir, $"{baseName}.{lang}.{i}{ext}");
                    File.WriteAllBytes(target, data);
                    return target;
                }
                catch { /* try the next folder */ }
            }
            throw new IOException("Cannot save the subtitle file.");
        }
    }
}
