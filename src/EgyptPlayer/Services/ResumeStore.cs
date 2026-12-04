using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EgyptPlayer.Services
{
    public class ResumeEntry
    {
        public long PositionMs { get; set; }
        public long LengthMs { get; set; }
        public DateTime Updated { get; set; }
    }

    /// <summary>Remembers the last position of every file (resume playback).</summary>
    public static class ResumeStore
    {
        const int MaxEntries = 2000;
        static Dictionary<string, ResumeEntry> _map = new Dictionary<string, ResumeEntry>();
        static bool _dirty;

        static string FilePath => Path.Combine(AppPaths.DataDir, "resume.json");
        static string Key(string path) => (path ?? "").Trim().ToLowerInvariant();

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    _map = JsonSerializer.Deserialize<Dictionary<string, ResumeEntry>>(File.ReadAllText(FilePath), AppPaths.Json)
                           ?? new Dictionary<string, ResumeEntry>();
            }
            catch (Exception ex) { AppPaths.Log(ex); _map = new Dictionary<string, ResumeEntry>(); }
        }

        public static void Save()
        {
            if (!_dirty) return;
            try
            {
                if (_map.Count > MaxEntries)
                    _map = _map.OrderByDescending(k => k.Value.Updated).Take(MaxEntries).ToDictionary(k => k.Key, k => k.Value);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_map, AppPaths.Json));
                File.Move(tmp, FilePath, true);
                _dirty = false;
            }
            catch (Exception ex) { AppPaths.Log(ex); }
        }

        public static bool TryGet(string path, out ResumeEntry e) => _map.TryGetValue(Key(path), out e);

        public static void Set(string path, long posMs, long lenMs)
        {
            _map[Key(path)] = new ResumeEntry { PositionMs = posMs, LengthMs = lenMs, Updated = DateTime.Now };
            _dirty = true;
        }

        public static void Remove(string path)
        {
            if (_map.Remove(Key(path))) _dirty = true;
        }

        public static void Clear()
        {
            _map.Clear();
            _dirty = true;
            Save();
        }
    }
}
