using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using PixelFormats = System.Windows.Media.PixelFormats;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Small picture of the scene under the mouse while it moves over the seek bar (no click needed).
    ///
    /// Kept light on purpose:
    /// - only created when the mouse first hovers the seek bar of a video, and closed when the file changes;
    /// - a separate, silent, hidden player decodes tiny frames in software with the cheapest decoder settings,
    ///   and jumps to the nearest key frame (fast seek);
    /// - it only runs while the mouse is over the seek bar, and jumps to each new mouse position at once;
    /// - pictures are kept for every second of the video, so moving back over a spot shows it at once.
    ///
    /// Safety: every opened file gets its own <see cref="Session"/> (player + picture memory + callbacks).
    /// A session's memory is freed only AFTER its player has completely stopped, on a background thread,
    /// so libVLC's decoder can never write into freed memory. The libVLC player is never touched from its
    /// own callbacks.
    /// </summary>
    public sealed class SeekPreview : IDisposable
    {
        const long Bucket = 1000;          // ms per cached picture
        const int CacheLimit = 160;

        readonly LibVLC _lib;
        readonly Action<BitmapSource> _onPicture;
        readonly DispatcherTimer _pump;

        /// <summary>Width the pictures are decoded at (matches the size shown on screen).</summary>
        public int DecodeWidth { get; }
        public string Path => _s?.Path;

        Session _s;
        readonly Dictionary<long, BitmapSource> _cache = new Dictionary<long, BitmapSource>();
        readonly LinkedList<long> _order = new LinkedList<long>();

        public SeekPreview(LibVLC lib, Dispatcher ui, int decodeWidth, Action<BitmapSource> onPicture)
        {
            _lib = lib;
            _onPicture = onPicture;
            DecodeWidth = Math.Clamp(decodeWidth, 64, 480);
            _pump = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(30) };
            _pump.Tick += Pump;
        }

        /// <summary>Prepares previews for a video file (does nothing if it is already the open one).</summary>
        public void Open(string path)
        {
            if (_s != null && string.Equals(path, _s.Path, StringComparison.OrdinalIgnoreCase)) return;
            Close();
            try
            {
                _s = new Session(_lib, path, DecodeWidth);
                _pump.Start();
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                _s = null;
            }
        }

        /// <summary>Asks for the picture at this time (ms). Shown at once if it was made before.</summary>
        public void Request(long ms)
        {
            if (_s == null || _s.Broken) return;
            long key = Math.Max(0, ms / Bucket * Bucket);
            _active = true;
            if (_cache.TryGetValue(key, out var bmp)) { _onPicture(bmp); _target = -1; return; }
            _target = key;
        }

        /// <summary>Mouse left the seek bar: stop decoding until it comes back.</summary>
        public void Idle()
        {
            _active = false;
            _target = -1;
            _awaiting = false;
            _s?.Pause();
        }

        // While the mouse is over the bar the hidden player keeps running (silent, tiny, light decoding),
        // so every jump shows a new picture within a fraction of a second. Each new mouse position jumps
        // straight away (at most ~10 jumps per second); the first picture after the jump is taken.
        long _target = -1, _seekedTo = -1;
        DateTime _seekAt = DateTime.MinValue;
        bool _awaiting, _active;

        void Pump(object sender, EventArgs e)
        {
            var s = _s;
            if (s == null || s.Broken) return;

            if (!s.FirstFrame)
            {
                if (s.TakeFrameFlag()) { s.FirstFrame = true; if (!_active) s.Pause(); }
                return;
            }

            var now = DateTime.Now;

            // 1) a picture arrived for the last jump?
            if (_awaiting)
            {
                double since = (now - _seekAt).TotalMilliseconds;
                if (s.TakeFrameFlag() && since > 40)
                {
                    long t = s.Time;
                    if (t < 0 || Math.Abs(t - _seekedTo) < 6000)      // not an old picture from before the jump
                    {
                        var bmp = s.Snapshot();
                        if (bmp != null)
                        {
                            Store(_seekedTo, bmp);
                            if (_target < 0 || _target == _seekedTo || !_cache.ContainsKey(_target)) _onPicture(bmp);
                        }
                        _awaiting = false;
                    }
                }
                else if (since > 1200) _awaiting = false;           // this spot doesn't decode: move on
            }

            // 2) mouse moved to another spot: jump there now (not more often than every 100 ms)
            if (_target >= 0 && _target != _seekedTo && (now - _seekAt).TotalMilliseconds >= 100)
            {
                if (_cache.TryGetValue(_target, out var cached)) { _onPicture(cached); _seekedTo = _target; return; }
                s.Resume();
                s.TakeFrameFlag();
                if (s.SeekTo(_target))
                {
                    _seekedTo = _target;
                    _seekAt = now;
                    _awaiting = true;
                }
                return;
            }

            // 3) nothing left to do: pause so nothing is decoded in the background
            if (!_awaiting && (_target < 0 || _target == _seekedTo) && (now - _seekAt).TotalMilliseconds > 400)
                s.Pause();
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

        public void Close()
        {
            _pump.Stop();
            _cache.Clear();
            _order.Clear();
            _target = _seekedTo = -1;
            _awaiting = false;
            _seekAt = DateTime.MinValue;
            var s = _s;
            _s = null;
            s?.Shutdown();        // stops in the background, frees its memory afterwards
        }

        public void Dispose() => Close();

        // =================================================================================================
        /// <summary>One opened file: its own player, picture memory and callbacks.</summary>
        sealed class Session
        {
            public readonly string Path;
            readonly MediaPlayer _mp;
            readonly Media _media;
            readonly int _maxWidth;

            // picture memory written by libVLC's decoder thread; only freed after the player has stopped
            readonly object _memLock = new object();
            IntPtr _buf;
            int _w, _h;
            readonly List<IntPtr> _allBufs = new List<IntPtr>();
            int _frame;                     // 1 = a new picture was written
            volatile bool _closing;
            bool _paused;

            public bool FirstFrame;
            public volatile bool Broken;

            // keep the delegates alive while libVLC holds them
            readonly MediaPlayer.LibVLCVideoFormatCb _formatCb;
            readonly MediaPlayer.LibVLCVideoCleanupCb _cleanupCb;
            readonly MediaPlayer.LibVLCVideoLockCb _lockCb;
            readonly MediaPlayer.LibVLCVideoDisplayCb _displayCb;

            public Session(LibVLC lib, string path, int maxWidth)
            {
                Path = path;
                _maxWidth = maxWidth;
                _formatCb = Format;
                _cleanupCb = Cleanup;
                _lockCb = Lock;
                _displayCb = Display;

                _media = new Media(lib, path, FromType.FromPath);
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
                _mp.EncounteredError += (s, e) => Broken = true;
                _mp.Play();
            }

            public bool TakeFrameFlag() => Interlocked.Exchange(ref _frame, 0) == 1;

            public long Time
            {
                get { try { return _closing ? -1 : _mp.Time; } catch { return -1; } }
            }

            public void Pause()
            {
                if (_paused || _closing) return;
                try { _mp.SetPause(true); _paused = true; } catch { }
            }

            public void Resume()
            {
                if (_closing || !_paused) return;
                try { _mp.SetPause(false); _paused = false; } catch { }
            }

            public bool SeekTo(long ms)
            {
                if (_closing) return false;
                try { _mp.Time = ms; return true; }
                catch (Exception ex) { AppPaths.Log(ex); return false; }
            }

            public BitmapSource Snapshot()
            {
                lock (_memLock)
                {
                    if (_closing || _buf == IntPtr.Zero || _w <= 0 || _h <= 0) return null;
                    var bytes = new byte[_w * _h * 4];
                    Marshal.Copy(_buf, bytes, 0, bytes.Length);
                    var bmp = BitmapSource.Create(_w, _h, 96, 96, PixelFormats.Bgr32, null, bytes, _w * 4);
                    bmp.Freeze();
                    return bmp;
                }
            }

            // ---------------------------------------------------------------- libVLC callbacks (decoder thread)
            uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
            {
                Marshal.Copy(new[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4);
                double srcW = Math.Max(1, width), srcH = Math.Max(1, height);
                int w = (int)Math.Min(_maxWidth, srcW);
                w = Math.Max(2, w - w % 2);
                int h = Math.Max(2, (int)Math.Round(srcH * w / srcW));
                h -= h % 2;
                width = (uint)w;
                height = (uint)h;
                pitches = (uint)(w * 4);
                lines = (uint)h;
                lock (_memLock)
                {
                    // the previous buffer stays allocated until the session is shut down
                    _buf = Marshal.AllocHGlobal(w * h * 4);
                    _allBufs.Add(_buf);
                    _w = w;
                    _h = h;
                }
                return 1;
            }

            void Cleanup(ref IntPtr opaque) { }

            IntPtr Lock(IntPtr opaque, IntPtr planes)
            {
                // _buf is only ever freed after the player has stopped, so this pointer is always valid
                Marshal.WriteIntPtr(planes, _buf);
                return IntPtr.Zero;
            }

            void Display(IntPtr opaque, IntPtr picture) => Interlocked.Exchange(ref _frame, 1);

            /// <summary>Stop the player off the UI thread, then — and only then — free the picture memory.</summary>
            public void Shutdown()
            {
                _closing = true;
                Task.Run(() =>
                {
                    try { _mp.Stop(); } catch (Exception ex) { AppPaths.Log(ex); }
                    try { _mp.Dispose(); } catch { }
                    try { _media.Dispose(); } catch { }
                    lock (_memLock)
                    {
                        foreach (var b in _allBufs) Marshal.FreeHGlobal(b);
                        _allBufs.Clear();
                        _buf = IntPtr.Zero;
                    }
                    GC.KeepAlive(_formatCb); GC.KeepAlive(_cleanupCb); GC.KeepAlive(_lockCb); GC.KeepAlive(_displayCb);
                });
            }
        }
    }
}
