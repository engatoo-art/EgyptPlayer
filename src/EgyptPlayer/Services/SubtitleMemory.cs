using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Remembers which subtitle file the user picked (or downloaded) for each video,
    /// so it is loaded again by itself the next time that video is opened.
    /// </summary>
    public static class SubtitleMemory
    {
        const int MaxEntries = 3000;
        static Dictionary<string, string> _map;
        static readonly object _lock = new object();

        static string FilePath => Path.Combine(AppPaths.DataDir, "subtitles.json");
        static string Key(string video) => (video ?? "").Trim().ToLowerInvariant();

        static void EnsureLoaded()
        {
            if (_map != null) return;
            try
            {
                _map = File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new Dictionary<string, string>()
                    : new Dictionary<string, string>();
            }
            catch (Exception ex) { AppPaths.Log(ex); _map = new Dictionary<string, string>(); }
        }

        /// <summary>The remembered subtitle of this video, or null (also null if the file was deleted or moved).</summary>
        public static string Get(string video)
        {
            if (string.IsNullOrEmpty(video) || MediaFormats.IsUrl(video)) return null;
            lock (_lock)
            {
                EnsureLoaded();
                if (!_map.TryGetValue(Key(video), out var sub)) return null;
                try { return File.Exists(sub) ? sub : null; } catch { return null; }
            }
        }

        public static void Set(string video, string subtitle)
        {
            if (string.IsNullOrEmpty(video) || MediaFormats.IsUrl(video) || string.IsNullOrEmpty(subtitle)) return;
            lock (_lock)
            {
                EnsureLoaded();
                _map[Key(video)] = Path.GetFullPath(subtitle);
                if (_map.Count > MaxEntries)
                {
                    // forget entries whose subtitle no longer exists, then the oldest ones
                    foreach (var k in _map.Where(x => !File.Exists(x.Value)).Select(x => x.Key).ToList()) _map.Remove(k);
                    while (_map.Count > MaxEntries) _map.Remove(_map.Keys.First());
                }
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    var tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(_map));
                    File.Move(tmp, FilePath, true);
                }
                catch (Exception ex) { AppPaths.Log(ex); }
            }
        }
    }
}
