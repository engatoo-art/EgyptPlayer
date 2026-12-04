using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EgyptPlayer.Services
{
    public static class AppInfo
    {
        public static Version Version { get; } = Norm(Assembly.GetExecutingAssembly().GetName().Version);
        public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";

        /// <summary>"owner/repo" baked in at build time (see EgyptPlayer.csproj).</summary>
        public static string UpdateRepo { get; } =
            Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "UpdateRepo")?.Value?.Trim() ?? "";

        public static bool CanUpdate => UpdateRepo.Count(c => c == '/') == 1 && !UpdateRepo.StartsWith("/") && !UpdateRepo.EndsWith("/");

        public static Version Norm(Version v) =>
            v == null ? new Version(1, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public sealed class UpdateInfo
    {
        public Version Version { get; init; }
        public string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";
        public string Notes { get; init; }
        public string PageUrl { get; init; }
        public string SetupUrl { get; init; }
        public string SetupName { get; init; }
    }

    /// <summary>Checks GitHub Releases for a newer version and downloads its installer.</summary>
    public static class UpdateService
    {
        static readonly HttpClient Http = Create();

        static HttpClient Create()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "EgyptPlayer/" + AppInfo.VersionText);
            return h;
        }

        /// <summary>Returns the newer release, or null when up to date / no releases yet.</summary>
        public static async Task<UpdateInfo> CheckAsync(CancellationToken ct = default)
        {
            if (!AppInfo.CanUpdate) return null;
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{AppInfo.UpdateRepo}/releases/latest");
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var resp = await Http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;   // no release published yet
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            var tag = Get(root, "tag_name").Trim().TrimStart('v', 'V');
            int dash = tag.IndexOfAny(new[] { '-', '+' });
            if (dash > 0) tag = tag.Substring(0, dash);
            if (!Version.TryParse(tag.Contains('.') ? tag : tag + ".0", out var v)) return null;
            v = AppInfo.Norm(v);
            if (v <= AppInfo.Version) return null;

            string setupUrl = null, setupName = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = Get(a, "name");
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        setupName = name;
                        setupUrl = Get(a, "browser_download_url");
                        break;
                    }
                }

            return new UpdateInfo
            {
                Version = v,
                Notes = Get(root, "body"),
                PageUrl = Get(root, "html_url"),
                SetupUrl = setupUrl,
                SetupName = setupName,
            };
        }

        /// <summary>Downloads the installer to %TEMP% and reports progress (0..1).</summary>
        public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct)
        {
            var path = Path.Combine(Path.GetTempPath(), info.SetupName ?? $"EgyptPlayer-Setup-{info.VersionText}.exe");
            using var resp = await Http.GetAsync(info.SetupUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? -1;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            return path;
        }

        static string Get(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }
}
