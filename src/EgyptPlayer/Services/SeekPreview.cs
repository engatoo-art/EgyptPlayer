using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using PixelFormats = System.Windows.Media.PixelFormats;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Small picture of the scene under the mouse while it moves over the seek bar (no click needed).
    ///
    /// Kept light on purpose:
    /// - only created when the mouse first hovers the seek bar of a video, and closed when the file changes;
    /// - a separate, silent, hidden player decodes tiny frames (about 224 px wide) in software with the
    ///   cheapest decoder settings, and jumps to the nearest key frame (fast seek);
    /// - one picture is requested at a time; while it is being made only the latest mouse position is kept;
    /// - pictures are kept for every 2 seconds of the video, so moving back over a spot shows it at once.
    /// The libVLC player is only ever touched from the UI thread (never from its own callbacks).
    /// </summary>
    public sealed class SeekPreview : IDisposable
    {
        /// <summary>Width the pictures are decoded at (matches the size shown on screen).</summary>
        public int DecodeWidth { get; }
        const long Bucket = 2000;          // ms per cached picture
        const int CacheLimit = 160;        // ~160 × 224×126×4 ≈ 18 MB at most

        readonly LibVLC _lib;
        readonly Dispatcher _ui;
        readonly Action<BitmapSource> _onPicture;
        readonly DispatcherTimer _pump;

        MediaPlayer _mp;
        Media _media;
        public string Path { get; private set; }

        // picture buffer written by libVLC's decoder thread
        IntPtr _buf;
        readonly List<IntPtr> _oldBufs = new List<IntPtr>();
        int _w, _h;
        volatile bool _frame;               // a new picture was written
        volatile bool _firstFrame;          // the player has produced its first picture

        // keep the delegates alive while libVLC holds them
        MediaPlayer.LibVLCVideoFormatCb _formatCb;
        MediaPlayer.LibVLCVideoCleanupCb _cleanupCb;
        MediaPlayer.LibVLCVideoLockCb _lockCb;
        MediaPlayer.LibVLCVideoDisplayCb _displayCb;

        long _wanted = -1, _inFlight = -1;
        DateTime _sentAt;
        bool _nudged, _paused, _broken;
        readonly Dictionary<long, BitmapSource> _cache = new Dictionary<long, BitmapSource>();
        readonly LinkedList<long> _order = new LinkedList<long>();

        public SeekPreview(LibVLC lib, Dispatcher ui, int decodeWidth, Action<BitmapSource> onPicture)
        {
            DecodeWidth = Math.Clamp(decodeWidth, 64, 480);
            _lib = lib;
            _ui = ui;
            _onPicture = onPicture;
            _pump = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(50) };
            _pump.Tick += Pump;
            _formatCb = Format;
            _cleanupCb = Cleanup;
            _lockCb = Lock;
            _displayCb = Display;
        }

        /// <summary>Prepares previews for a video file (does nothing if it is already the open one).</summary>
        public void Open(string path)
        {
            if (string.Equals(path, Path, StringComparison.OrdinalIgnoreCase) && _mp != null) return;
            Close();
            Path = path;
            _broken = false;
            try
            {
                _media = new Media(_lib, path, FromType.FromPath);
                foreach (var o in new[]
                {
                    ":no-audio", ":no-spu", ":no-sub-autodetect-file",
                    ":avcodec-hw=none",            // software decode: reliable with picture callbacks
                    ":avcodec-threads=2",          // stay light, leave the CPU to the main video
                    ":avcodec-skiploopfilter=4",   // cheapest decoding (a thumbnail doesn't need it)
                    ":avcodec-fast",
                    ":input-fast-seek",            // jump to the nearest key frame
                    ":no-metadata-network-access",
                })
                    _media.AddOption(o);
                _mp = new MediaPlayer(_media);
                _mp.SetVideoFormatCallbacks(_formatCb, _cleanupCb);
                _mp.SetVideoCallbacks(_lockCb, null, _displayCb);
                _mp.EncounteredError += (s, e) => _broken = true;
                _firstFrame = false;
                _frame = false;
                _paused = false;
                _mp.Play();
                _pump.Start();
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                _broken = true;
            }
        }

        /// <summary>Asks for the picture at this time (ms). Shown at once if it was made before.</summary>
        public void Request(long ms)
        {
            if (_mp == null || _broken) return;
            long key = Math.Max(0, ms / Bucket * Bucket);
            if (_cache.TryGetValue(key, out var bmp)) { _onPicture(bmp); _wanted = -1; return; }
            _wanted = key;
        }

        void Pump(object sender, EventArgs e)
        {
            if (_mp == null || _broken) return;

            if (!_firstFrame)
            {
                if (_frame) { _firstFrame = true; _frame = false; Pause(); }
                return;
            }

            if (_inFlight >= 0)
            {
                if (_frame)
                {
                    _frame = false;
                    var bmp = Snapshot();
                    if (bmp != null)
                    {
                        Store(_inFlight, bmp);
                        if (_wanted < 0 || _wanted == _inFlight) _onPicture(bmp);
                    }
                    _inFlight = -1;
                    Pause();
                }
                else
                {
                    double waited = (DateTime.Now - _sentAt).TotalMilliseconds;
                    if (waited > 350 && !_nudged)
                    {
                        // some files don't show the new picture while paused: let it run for a moment
                        _nudged = true;
                        try { _mp.SetPause(false); _paused = false; } catch { }
                    }
                    else if (waited > 1500) { _inFlight = -1; Pause(); }   // give up on this spot
                }
                if (_inFlight >= 0) return;
            }

            if (_wanted >= 0)
            {
                _inFlight = _wanted;
                _wanted = -1;
                _frame = false;
                _nudged = false;
                _sentAt = DateTime.Now;
                try { _mp.Time = _inFlight; } catch (Exception ex) { AppPaths.Log(ex); _inFlight = -1; }
            }
        }

        void Pause()
        {
            if (_paused || _mp == null) return;
            try { _mp.SetPause(true); _paused = true; } catch { }
        }

        BitmapSource Snapshot()
        {
            int w = _w, h = _h;
            IntPtr buf = _buf;
            if (buf == IntPtr.Zero || w <= 0 || h <= 0) return null;
            var bytes = new byte[w * h * 4];
            Marshal.Copy(buf, bytes, 0, bytes.Length);
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bytes, w * 4);
            bmp.Freeze();
            return bmp;
        }

        void Store(long key, BitmapSource bmp)
        {
            if (_cache.ContainsKey(key)) return;
            _cache[key] = bmp;
            _order.AddLast(key);
            while (_order.Count > CacheLimit)
            {
                _cache.Remove(_order.First.Value);
                _order.RemoveFirst();
            }
        }

        // ---------------------------------------------------------------- libVLC callbacks (decoder thread)
        uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            Marshal.Copy(new[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4);
            double srcW = Math.Max(1, width), srcH = Math.Max(1, height);
            int w = (int)Math.Min(DecodeWidth, srcW);
            w -= w % 2;
            int h = Math.Max(2, (int)Math.Round(srcH * w / srcW));
            h -= h % 2;
            width = (uint)w;
            height = (uint)h;
            pitches = (uint)(w * 4);
            lines = (uint)h;
            if (_buf != IntPtr.Zero) lock (_oldBufs) _oldBufs.Add(_buf);   // freed when closed
            _buf = Marshal.AllocHGlobal(w * h * 4);
            _w = w;
            _h = h;
            return 1;
        }

        void Cleanup(ref IntPtr opaque) { }

        IntPtr Lock(IntPtr opaque, IntPtr planes)
        {
            Marshal.WriteIntPtr(planes, _buf);
            return IntPtr.Zero;
        }

        void Display(IntPtr opaque, IntPtr picture) => _frame = true;

        // ---------------------------------------------------------------- closing
        public void Close()
        {
            _pump.Stop();
            _cache.Clear();
            _order.Clear();
            _wanted = _inFlight = -1;
            Path = null;
            var mp = _mp;
            var media = _media;
            var buf = _buf;
            List<IntPtr> old;
            lock (_oldBufs) { old = new List<IntPtr>(_oldBufs); _oldBufs.Clear(); }
            _mp = null;
            _media = null;
            _buf = IntPtr.Zero;
            _w = _h = 0;
            if (mp == null && media == null && buf == IntPtr.Zero && old.Count == 0) return;
            // stopping a player can take a moment: do it off the UI thread, then free the picture memory
            Task.Run(() =>
            {
                try { mp?.Stop(); } catch { }
                try { mp?.Dispose(); } catch { }
                try { media?.Dispose(); } catch { }
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                foreach (var b in old) Marshal.FreeHGlobal(b);
            });
        }

        public void Dispose() => Close();
    }
}
