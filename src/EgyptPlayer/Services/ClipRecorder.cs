using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LibVLCSharp.Shared;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Saves a part of a video (from A to B) without re-encoding: a hidden libVLC player
    /// copies the original streams into a new file. Fast and keeps the original quality.
    /// </summary>
    public static class ClipRecorder
    {
        public static async Task<string> SaveAsync(LibVLC lib, string source, long startMs, long endMs, string outDir, CancellationToken ct = default)
        {
            if (endMs <= startMs) throw new ArgumentException("Empty clip");

            // MP4 for MP4-family sources, MPEG-TS for everything else (accepts almost every codec)
            var srcExt = MediaFormats.IsUrl(source) ? "" : Path.GetExtension(source).TrimStart('.').ToLowerInvariant();
            bool mp4 = srcExt == "mp4" || srcExt == "m4v" || srcExt == "mov";
            string mux = mp4 ? "mp4" : "ts";
            string ext = mp4 ? ".mp4" : ".ts";

            string baseName = MediaFormats.IsUrl(source) ? "clip" : Path.GetFileNameWithoutExtension(source);
            foreach (var c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');
            string stamp = $"{Fmt(startMs)}-{Fmt(endMs)}".Replace(":", ".");
            Directory.CreateDirectory(outDir);
            string outPath = Path.Combine(outDir, $"{baseName} [{stamp}]{ext}");
            for (int i = 2; File.Exists(outPath); i++) outPath = Path.Combine(outDir, $"{baseName} [{stamp}] ({i}){ext}");

            var inv = CultureInfo.InvariantCulture;
            var media = MediaFormats.IsUrl(source) ? new Media(lib, new Uri(source)) : new Media(lib, source, FromType.FromPath);
            media.AddOption(":start-time=" + (startMs / 1000.0).ToString("0.###", inv));
            media.AddOption(":stop-time=" + (endMs / 1000.0).ToString("0.###", inv));
            media.AddOption(":sout=#std{access=file,mux=" + mux + ",dst=\"" + outPath.Replace('\\', '/') + "\"}");
            media.AddOption(":no-sout-spu");      // subtitles can't always go into the new file
            media.AddOption(":sout-keep");

            var mp = new MediaPlayer(media);
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            mp.EndReached += (s, e) => tcs.TrySetResult(true);
            mp.EncounteredError += (s, e) => tcs.TrySetResult(false);

            bool ok = false;
            try
            {
                if (!mp.Play()) throw new IOException("Cannot start recording.");
                var timeout = TimeSpan.FromMilliseconds(Math.Max(30000, (endMs - startMs) * 3));
                var finished = await Task.WhenAny(tcs.Task, Task.Delay(timeout, ct));
                ct.ThrowIfCancellationRequested();
                if (finished != tcs.Task) throw new TimeoutException("Recording took too long.");
                if (!tcs.Task.Result) throw new IOException("The video could not be copied.");
                ok = true;
            }
            finally
            {
                // Never stop/dispose a libVLC player from its own event thread. Cleanup always runs (no token).
                await Task.Run(() =>
                {
                    try { mp.Stop(); } catch { }
                    try { mp.Dispose(); media.Dispose(); } catch { }
                }, CancellationToken.None);
                if (!ok) { try { File.Delete(outPath); } catch { } }     // no half-written files left behind
            }

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024)
            {
                try { fi.Delete(); } catch { }
                throw new IOException("The video could not be copied.");
            }
            return outPath;
        }

        static string Fmt(long ms)
        {
            var t = TimeSpan.FromMilliseconds(ms);
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        }
    }
}
