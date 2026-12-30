using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EgyptPlayer.Services
{
    public static class MediaFormats
    {
        public static readonly string[] Video =
        {
            "3g2", "3gp", "3gpp", "amv", "asf", "av1", "avi", "bik", "divx", "dv", "evo", "f4v", "flv", "h264", "h265", "hevc",
            "ivf", "m1v", "m2t", "m2ts", "m2v", "m4v", "mkv", "mk3d", "mov", "mp2v", "mp4", "mp4v", "mpe", "mpeg", "mpg", "mpv",
            "mts", "mxf", "nsv", "nuv", "ogm", "ogv", "qt", "rec", "rm", "rmvb", "tod", "trp", "ts", "tts", "vob", "vro",
            "webm", "wmv", "wtv", "xvid", "y4m"
        };

        public static readonly string[] Audio =
        {
            "aac", "ac3", "adts", "aif", "aifc", "aiff", "alac", "amr", "ape", "au", "caf", "dsf", "dff", "dts", "eac3", "flac",
            "m4a", "m4b", "m4r", "mka", "mlp", "mp1", "mp2", "mp3", "mpa", "mpc", "oga", "ogg", "opus", "ra", "shn", "spx",
            "tak", "thd", "tta", "voc", "w64", "wav", "wma", "wv"
        };

        public static readonly string[] Images =
        {
            "jpg", "jpeg", "jfif", "png", "bmp", "gif", "webp", "tif", "tiff", "ico", "heic", "heif", "avif", "jxr", "wdp"
        };

        public static readonly string[] Playlists = { "m3u", "m3u8", "pls" };
        public static readonly string[] Subtitles = { "srt", "ass", "ssa", "sub", "vtt", "smi", "idx", "txt" };

        static readonly HashSet<string> _video = new HashSet<string>(Video, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> _audio = new HashSet<string>(Audio, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> _img = new HashSet<string>(Images, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> _pls = new HashSet<string>(Playlists, StringComparer.OrdinalIgnoreCase);

        public static IEnumerable<string> AllExtensions => Video.Concat(Audio).Concat(Images).Concat(Playlists);

        static string Ext(string path)
        {
            try { return Path.GetExtension(path).TrimStart('.'); } catch { return ""; }
        }

        public static bool IsVideo(string p) => _video.Contains(Ext(p));
        public static bool IsAudio(string p) => _audio.Contains(Ext(p));
        public static bool IsPlaylist(string p) => _pls.Contains(Ext(p));
        public static bool IsMedia(string p) => IsVideo(p) || IsAudio(p);
        public static bool IsImage(string p) => _img.Contains(Ext(p));
        public static bool IsSubtitle(string p) => Subtitles.Contains(Ext(p), StringComparer.OrdinalIgnoreCase);
        /// <summary>Anything the player can open: video, audio or picture.</summary>
        public static bool IsPlayable(string p) => IsMedia(p) || IsImage(p);

        public static bool IsUrl(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length < 8) return false;
            if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || u.IsFile) return false;
            switch (u.Scheme.ToLowerInvariant())
            {
                case "http": case "https": case "rtsp": case "rtmp": case "rtp": case "udp": case "mms": case "ftp": case "srt":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Upper limit so dropping a whole drive (e.g. C:\) can't freeze the player.</summary>
        public const int MaxFolderFiles = 20000;

        public static List<string> EnumerateFolder(string dir, bool recursive, Func<string, bool> filter = null)
        {
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System | FileAttributes.Hidden,
                MaxRecursionDepth = 16,
            };
            List<string> list;
            try { list = Directory.EnumerateFiles(dir, "*", opts).Where(filter ?? (Func<string, bool>)IsPlayable).Take(MaxFolderFiles).ToList(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { AppPaths.Log(ex); return new List<string>(); }
            list.Sort((a, b) => NativeMethods.StrCmpLogicalW(a, b));
            return list;
        }

        public static string DialogFilter()
        {
            string Pat(IEnumerable<string> e) => string.Join(";", e.Select(x => "*." + x));
            var sb = new StringBuilder();
            sb.Append(Loc.L("MediaFiles")).Append('|').Append(Pat(Video.Concat(Audio).Concat(Images).Concat(Playlists)));
            sb.Append('|').Append(Loc.L("VideoFiles")).Append('|').Append(Pat(Video));
            sb.Append('|').Append(Loc.L("AudioFiles")).Append('|').Append(Pat(Audio));
            sb.Append('|').Append(Loc.L("ImageFiles")).Append('|').Append(Pat(Images));
            sb.Append('|').Append(Loc.L("PlaylistFiles")).Append('|').Append(Pat(Playlists));
            sb.Append('|').Append(Loc.L("AllFiles")).Append("|*.*");
            return sb.ToString();
        }

        static MediaFormats() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        /// <summary>
        /// Old Arabic MP3 tags are stored as Windows-1256 but read as Latin, giving text like "ÍÓä ãáãí".
        /// This turns them back into Arabic.
        /// </summary>
        public static string FixArabic(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            bool suspicious = false;
            var bytes = new List<byte>(s.Length);
            Encoding cp1252;
            try { cp1252 = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback); }
            catch { return s; }
            foreach (char c in s)
            {
                if (c >= 0x0600 && c <= 0x06FF) return s;            // already Arabic
                if (c <= 0xFF) { bytes.Add((byte)c); if (c >= 0x80) suspicious = true; continue; }
                try { bytes.AddRange(cp1252.GetBytes(new[] { c })); suspicious = true; }
                catch { return s; }                                  // real Unicode text – leave it
            }
            if (!suspicious) return s;
            try
            {
                var ar = Encoding.GetEncoding(1256).GetString(bytes.ToArray());
                int arabic = ar.Count(ch => ch >= 0x0600 && ch <= 0x06FF);
                int letters = ar.Count(char.IsLetter);
                return arabic >= 2 && arabic * 2 >= letters ? ar : s;
            }
            catch { return s; }
        }

        /// <summary>
        /// file:/// URI that is safe for libVLC even when the name contains #, %, spaces or Arabic letters
        /// (new Uri(path) treats "#" as the start of a fragment and cuts the name).
        /// </summary>
        public static string ToFileUri(string path)
        {
            path = Path.GetFullPath(path);
            if (path.StartsWith(@"\\", StringComparison.Ordinal))                       // \\server\share\...
            {
                var parts = path.TrimStart('\\').Split('\\');
                return "file://" + parts[0] + "/" + string.Join("/", parts.Skip(1).Select(Uri.EscapeDataString));
            }
            var segs = path.Split('\\');
            return "file:///" + segs[0] + "/" + string.Join("/", segs.Skip(1).Select(Uri.EscapeDataString));
        }

        public static string SubtitleFilter() =>
            Loc.L("SubtitleFiles") + "|" + string.Join(";", Subtitles.Select(x => "*." + x)) + "|" + Loc.L("AllFiles") + "|*.*";
    }

    public static class PlaylistIO
    {
        public static List<string> Load(string file)
        {
            var res = new List<string>();
            var dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
            bool pls = file.EndsWith(".pls", StringComparison.OrdinalIgnoreCase);
            foreach (var raw in File.ReadAllLines(file))
            {
                var l = raw.Trim();
                if (l.Length == 0) continue;
                if (pls)
                {
                    if (!l.StartsWith("File", StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = l.IndexOf('=');
                    if (eq < 0) continue;
                    l = l.Substring(eq + 1).Trim();
                }
                else if (l.StartsWith("#")) continue;
                res.Add(Resolve(l, dir));
            }
            return res;
        }

        static string Resolve(string entry, string dir)
        {
            if (MediaFormats.IsUrl(entry)) return entry;
            if (entry.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                try { return new Uri(entry).LocalPath; } catch { }
            }
            try { return Path.IsPathRooted(entry) ? entry : Path.GetFullPath(Path.Combine(dir, entry)); }
            catch { return entry; }
        }

        public static void Save(string file, IEnumerable<string> paths)
        {
            var sb = new StringBuilder("#EXTM3U\r\n");
            foreach (var p in paths)
            {
                sb.Append("#EXTINF:-1,").Append(MediaFormats.IsUrl(p) ? p : Path.GetFileNameWithoutExtension(p)).Append("\r\n");
                sb.Append(p).Append("\r\n");
            }
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
