using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace EgyptPlayer.Services
{
    public static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EgyptPlayer");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        static readonly object LogLock = new object();

        /// <summary>Writes to %AppData%\EgyptPlayer\error.log (kept small: rotated at 1 MB).</summary>
        public static void Log(Exception ex)
        {
            try
            {
                lock (LogLock)
                {
                    var file = Path.Combine(DataDir, "error.log");
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 1_000_000) File.Move(file, file + ".old", true);
                    File.AppendAllText(file, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{AppInfo.VersionText} {ex}\r\n\r\n");
                }
            }
            catch { }
        }
    }

    public class AppSettings
    {
        public string Language { get; set; } = "";
        public string Theme { get; set; } = "Black";
        public string Accent { get; set; } = ThemeManager.DefaultAccent;

        public bool ResumePlayback { get; set; } = true;
        public bool AutoFolderPlaylist { get; set; } = true;
        public bool SingleInstance { get; set; } = true;
        public bool HardwareDecoding { get; set; } = true;
        public bool RememberVolume { get; set; } = true;

        /// <summary>Never / Playing / Always — keep the window above all other windows.</summary>
        public string OnTopMode { get; set; } = "Playing";

        /// <summary>Free key from https://www.opensubtitles.com/consumers</summary>
        public string OpenSubtitlesKey { get; set; } = "";
        /// <summary>Free key from https://subdl.com (profile → API)</summary>
        public string SubDLKey { get; set; } = "";
        /// <summary>Free key from https://subsource.net (account → API tab)</summary>
        public string SubSourceKey { get; set; } = "";
        public string SubtitleLang { get; set; } = "ar";

        public int Volume { get; set; } = 100;
        /// <summary>Old on/off switch (2.4.2), only read to move it to BoostLevel.</summary>
        public bool SoundBoost { get; set; } = true;
        /// <summary>
        /// Volume boost without distortion: 0 = original sound, 1 = normal, 2 = strong (default), 3 = maximum.
        /// Done with a compressor (quiet speech up, loud peaks held down), never by pushing the volume past 100 %.
        /// </summary>
        public int BoostLevel { get; set; } = 2;

        /// <summary>"Share with TV": the Egypt.Player TV app can play the folders below from this PC.</summary>
        public bool TvShare { get; set; }
        public List<string> TvFolders { get; set; } = new List<string>();
        /// <summary>6-digit code the TV must know (so nobody else on the Wi-Fi can open the shared folders).</summary>
        public string TvPin { get; set; } = "";
        public bool Muted { get; set; }
        public int SeekStep { get; set; } = 5;
        public int LongSeekStep { get; set; } = 60;
        /// <summary>Seconds for the «N / N» buttons next to play.</summary>
        public int SkipSeconds { get; set; } = 10;
        /// <summary>Picture of the scene when the mouse moves over the seek bar.</summary>
        public bool SeekPreview { get; set; } = true;
        // Subtitle look
        public string SubFont { get; set; } = "Arial";
        public int SubSize { get; set; } = 100;            // % of the normal size
        public bool SubBold { get; set; } = true;
        public string SubPosition { get; set; } = "Bottom"; // Bottom | Middle | Top
        /// <summary>Size of that picture in % (100 = 224 px wide; default 65).</summary>
        public int SeekPreviewSize { get; set; } = 65;
        public int VolumeStep { get; set; } = 5;

        // ----- Window & controls -----
        /// <summary>Remember / Maximized / Fullscreen / Half / Custom</summary>
        public string StartupSize { get; set; } = "Remember";
        public int CustomWidth { get; set; } = 1280;
        public int CustomHeight { get; set; } = 720;
        /// <summary>Normal / Borderless</summary>
        public string WindowFrame { get; set; } = "Normal";
        public bool DragToMove { get; set; } = true;
        public int AutoHideSeconds { get; set; } = 1;
        /// <summary>Bottom = controls appear only when the mouse is near them; AnyMove = on any mouse movement.</summary>
        public string ShowControlsMode { get; set; } = "Bottom";
        public bool ShowTopTitle { get; set; } = true;
        public bool AutoMiniForAudio { get; set; }
        public bool MiniOnTop { get; set; } = true;
        /// <summary>Opacity of the control bar (0.4 – 1).</summary>
        public double BarOpacity { get; set; } = 0.88;
        /// <summary>None / Spectrum / Spectrum3D / Goom / ProjectM / Scope — picture shown while music plays.</summary>
        public string AudioVisual { get; set; } = "Spectrum";
        public int TitleFontSize { get; set; } = 24;

        // ----- Pictures & captures -----
        public int SlideshowSeconds { get; set; } = 3;
        /// <summary>Where screenshots and recorded clips are saved ("" = Pictures\Egypt.Player).</summary>
        public string CaptureFolder { get; set; } = "";

        /// <summary>Used to migrate settings from older versions.</summary>
        public int SettingsVersion { get; set; }
        public bool ShowOsd { get; set; } = true;
        /// <summary>Control-bar buttons the user switched off.</summary>
        public List<string> HiddenButtons { get; set; } = new List<string>();

        // ----- Updates -----
        public bool AutoCheckUpdates { get; set; } = true;
        public string SkippedVersion { get; set; } = "";
        public DateTime LastUpdateCheck { get; set; }

        /// <summary>Off / All / One</summary>
        public string RepeatMode { get; set; } = "Off";
        public bool Shuffle { get; set; }
        public bool ShowRemaining { get; set; }
        public bool PlaylistPinned { get; set; }

        public double WinLeft { get; set; }
        public double WinTop { get; set; }
        public double WinWidth { get; set; }
        public double WinHeight { get; set; }
        public bool WinMaximized { get; set; }

        /// <summary>Action name → up to two key gestures (e.g. "Ctrl+Right").</summary>
        public Dictionary<string, List<string>> KeyBindings { get; set; } = new Dictionary<string, List<string>>();

        /// <summary>Mouse trigger name → action name.</summary>
        public Dictionary<string, string> MouseBindings { get; set; } = new Dictionary<string, string>();

        static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

        public string CaptureDir
        {
            get
            {
                var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Egypt.Player");
                if (!string.IsNullOrWhiteSpace(CaptureFolder))
                {
                    // the chosen folder may be gone (unplugged USB drive, deleted folder…) → use Pictures instead
                    try { Directory.CreateDirectory(CaptureFolder); return CaptureFolder; }
                    catch (Exception ex) { AppPaths.Log(ex); }
                }
                Directory.CreateDirectory(fallback);
                return fallback;
            }
        }

        public static AppSettings Load()
        {
            AppSettings s = null;
            try
            {
                if (File.Exists(FilePath))
                    s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), AppPaths.Json);
            }
            catch (Exception ex) { AppPaths.Log(ex); }
            s ??= new AppSettings();
            s.KeyBindings ??= new Dictionary<string, List<string>>();
            s.MouseBindings ??= new Dictionary<string, string>();

            // Add defaults for anything missing (keeps user changes, adds new actions)
            foreach (var kv in InputDefaults.KeyStrings())
                if (!s.KeyBindings.ContainsKey(kv.Key)) s.KeyBindings[kv.Key] = kv.Value;
            foreach (var kv in InputDefaults.MouseStrings())
                if (!s.MouseBindings.ContainsKey(kv.Key)) s.MouseBindings[kv.Key] = kv.Value;

            if (s.RepeatMode != "All" && s.RepeatMode != "One") s.RepeatMode = "Off";
            if (s.OnTopMode != "Never" && s.OnTopMode != "Always") s.OnTopMode = "Playing";
            s.OpenSubtitlesKey ??= "";
            s.HiddenButtons ??= new List<string>();
            s.SkippedVersion ??= "";
            if (!new[] { "Remember", "Maximized", "Fullscreen", "Half", "Custom" }.Contains(s.StartupSize)) s.StartupSize = "Remember";
            if (s.WindowFrame != "Borderless") s.WindowFrame = "Normal";
            s.CustomWidth = Math.Clamp(s.CustomWidth, 480, 7680);
            s.CustomHeight = Math.Clamp(s.CustomHeight, 300, 4320);
            if (s.SettingsVersion < 2)
            {
                // 1.0.1: controls hide 1 s after the mouse leaves them
                s.AutoHideSeconds = 1;
                s.ShowControlsMode = "Bottom";
                s.SettingsVersion = 2;
            }
            if (s.SettingsVersion < 3)
            {
                // 2.3.2: scene picture default is now 65 % (was 70 %)
                if (s.SeekPreviewSize == 70) s.SeekPreviewSize = 65;
                s.SettingsVersion = 3;
            }
            if (s.SettingsVersion < 4)
            {
                // 2.4.0: anything above 100 % was digital boost that clipped (distorted) the sound
                s.SettingsVersion = 4;
            }
            if (s.SettingsVersion < 5)
            {
                // 2.5.1: the on/off "sound boost" became levels; "on" was still too quiet, so it moves to "strong"
                s.BoostLevel = s.SoundBoost ? 2 : 0;
                s.SettingsVersion = 5;
            }
            s.BoostLevel = Math.Clamp(s.BoostLevel, 0, 3);
            s.Volume = Math.Clamp(s.Volume, 0, 100);
            s.AutoHideSeconds = Math.Clamp(s.AutoHideSeconds, 1, 30);
            if (s.ShowControlsMode != "AnyMove") s.ShowControlsMode = "Bottom";
            if (!new[] { "None", "Spectrum", "Spectrum3D", "Goom", "ProjectM", "Scope" }.Contains(s.AudioVisual)) s.AudioVisual = "Spectrum";
            s.TitleFontSize = Math.Clamp(s.TitleFontSize, 12, 60);
            if (s.BarOpacity < 0.4 || s.BarOpacity > 1) s.BarOpacity = 0.88;
            s.SlideshowSeconds = Math.Clamp(s.SlideshowSeconds, 1, 300);
            s.CaptureFolder ??= "";
            s.SubDLKey ??= "";
            s.SubSourceKey ??= "";
            if (string.IsNullOrEmpty(s.SubtitleLang)) s.SubtitleLang = "ar";
            s.Volume = Math.Clamp(s.Volume, 0, 150);
            if (s.SeekStep <= 0) s.SeekStep = 5;
            if (s.LongSeekStep <= 0) s.LongSeekStep = 60;
            if (s.SkipSeconds <= 0 || s.SkipSeconds > 600) s.SkipSeconds = 10;
            if (s.SeekPreviewSize < 30 || s.SeekPreviewSize > 200) s.SeekPreviewSize = 65;
            if (s.SubSize < 30 || s.SubSize > 400) s.SubSize = 100;
            if (s.SubPosition != "Middle" && s.SubPosition != "Top") s.SubPosition = "Bottom";
            if (string.IsNullOrWhiteSpace(s.SubFont)) s.SubFont = "Arial";
            if (s.VolumeStep <= 0) s.VolumeStep = 5;
            s.TvFolders = (s.TvFolders ?? new List<string>()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (s.TvPin == null || s.TvPin.Length != 6 || !s.TvPin.All(char.IsDigit)) s.TvPin = TvShareServer.NewPin();
            return s;
        }

        public void Save()
        {
            try
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, AppPaths.Json));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) { AppPaths.Log(ex); }
        }
    }
}
