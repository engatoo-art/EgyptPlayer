using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EgyptPlayer.Services;
using LibVLCSharp.Shared;
using VlcPlayer = LibVLCSharp.Shared.MediaPlayer;
using VlcMedia = LibVLCSharp.Shared.Media;

namespace EgyptPlayer
{
    public partial class MainWindow : Window
    {
        // Segoe Fluent / MDL2 glyphs
        const string GPlay = "", GPause = "", GFull = "", GUnfull = "",
                     GMute = "", GVol0 = "", GVol1 = "", GVol2 = "", GVol3 = "",
                     GRepeatAll = "", GRepeatOne = "";

        static readonly double[] Rates = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 };
        static AppSettings S => App.Settings;

        LibVLC _libVLC;                // created in the background right after the window appears
        VlcPlayer _mp;                 // the player in use right now (main or visualization)
        VlcPlayer _mpMain;
        bool Ready => _mp != null;
        (IList<string> Paths, bool Append)? _pendingOpen;
        LibVLC _libVis;                // separate engine for music visualizations (Spectrum, Goom…)
        VlcPlayer _mpVis;
        string _visKind;
        readonly List<string> _baseOpts;
        long _pendingResumeMs;
        long _restartAtMs;                 // reopen the current file at this point (after subtitle look changes)
        string _subFile;                   // subtitle file the user added to the current video
        bool _rebuildingEngine;            // a new engine is being started for a new subtitle look
        string _subStyleKey;
        // Starting/stopping a file can block inside libVLC (damaged or slow files). Those calls run one after
        // another on a background worker, so the window never freezes.
        readonly SemaphoreSlim _engineGate = new SemaphoreSlim(1, 1);
        PlaylistItem _endHandledFor;
        volatile bool _playIssued;          // the engine has really started the current file
        long _playIssuedTicks;
        SeekPreview _preview;
        // watchdog for damaged files (frozen picture / stuck opening)
        long _stallT = -1;
        DateTime _stallSince = DateTime.Now;
        // Seeking: libVLC needs a moment to jump, and during that moment it still reports the OLD time.
        // We remember where we asked it to go, so repeated presses add up and the bar doesn't jump back.
        long _seekTarget = -1;
        DateTime _seekAt;
        int _audioInfoTries;
        VlcMedia _media;

        public ObservableCollection<PlaylistItem> Playlist { get; } = new ObservableCollection<PlaylistItem>();
        PlaylistItem _current;
        int _currentIndex = -1;

        readonly DispatcherTimer _uiTimer, _clickTimer, _osdTimer, _externalTimer;
        readonly List<string> _externalQueue = new List<string>();
        readonly Random _rng = new Random();
        readonly Stack<int> _history = new Stack<int>();
        readonly HashSet<int> _shufflePlayed = new HashSet<int>();
        readonly string[] _startupArgs;

        bool _userSeeking, _isFullscreen, _hasVideo = true, _videoChecked, _controlsVisible = true;
        bool _playlistVisible, _playlistByHover, _menuOpen, _dialogOpen, _showRemaining, _opening, _updatingVolume;
        WindowState _prevState = WindowState.Normal, _lastNonMinState = WindowState.Normal;
        WindowStyle _prevStyle = WindowStyle.SingleBorderWindow;
        ResizeMode _prevResize = ResizeMode.CanResize;
        DateTime _lastMouseMove = DateTime.Now, _playStarted = DateTime.MinValue, _lastScrub = DateTime.MinValue;
        Point _lastMousePos;
        VLCState _lastState = VLCState.NothingSpecial;
        int _tick, _consecutiveErrors, _volume = 80;
        bool _startFullscreen, _maybeDrag;
        DateTime _lastActivity = DateTime.Now, _lastOverPlaylist = DateTime.Now;
        Rect _prevBounds;                           // window size before full screen
        bool _mini;                                 // small "mini player" window
        Rect _preMiniBounds;
        WindowState _preMiniState;
        WindowStyle _preMiniStyle;
        double _preMinW, _preMinH;
        bool _visualizing;                          // music file shown with a visualization
        readonly DispatcherTimer _updateTimer;
        DateTime _lastFullscreenToggle = DateTime.MinValue;
        int _lastKeyTimestamp = -1, _lastMouseTimestamp = -1;
        MouseButton _lastMouseButton = MouseButton.XButton2;
        Key _lastKey = Key.None;
        // pictures / slideshow
        bool _imageMode, _slidePaused;
        readonly DispatcherTimer _slideTimer;
        // clip recording
        bool _recording;
        long _recStart, _recLast;
        string _recPath;
        Point _dragStart;
        UpdateInfo _pendingUpdate;
        bool _muted;

        public MainWindow(string[] args)
        {
            InitializeComponent();
            _startupArgs = args ?? Array.Empty<string>();
            PlaylistList.ItemsSource = Playlist;
            _showRemaining = S.ShowRemaining;
            _volume = S.RememberVolume ? Math.Clamp(S.Volume, 0, 100) : 100;
            _muted = S.RememberVolume && S.Muted;

            _baseOpts = new List<string>
            {
                "--no-video-title-show",   // no file name drawn over the video
                "--no-snapshot-preview",
                S.HardwareDecoding ? "--avcodec-hw=any" : "--avcodec-hw=none",
                // Damaged / half-downloaded files: keep playing instead of stopping or freezing
                "--avi-index=3",                    // rebuild a broken AVI index silently (seeking works)
                "--avcodec-error-resilience=1",     // conceal broken frames
                "--avcodec-workaround-bugs=1",      // work around badly encoded files
                "--avcodec-threads=0",              // use all CPU cores when decoding in software
                "--no-metadata-network-access",     // never wait for the internet to read song tags / art
                // Clean sound: the Windows engine has no soxr, so pick the Speex resampler at its best quality
                // (used when the file's sample rate differs from the sound card's, and for A/V sync drift)
                "--audio-resampler=speex_resampler",
                "--speex-resampler-quality=10",
                "--audio-replay-gain-mode=none",    // no automatic gain changes
            };


            _uiTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            _uiTimer.Tick += UiTick;

            _clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(200, NativeMethods.GetDoubleClickTime())) };
            _clickTimer.Tick += (s, e) => { _clickTimer.Stop(); Execute(InputMap.Mouse(MouseTrigger.LeftClick)); };

            _osdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
            _osdTimer.Tick += (s, e) => { _osdTimer.Stop(); Fade(Osd, 0, 350); };

            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(2) };
            _updateTimer.Tick += async (s, e) => await CheckUpdatesInBackground(0);

            _slideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _slideTimer.Tick += (s, e) =>
            {
                _slideTimer.Stop();
                if (!_imageMode) return;
                if (S.RepeatMode == "One") { RestartSlideshow(); return; }
                int next = GetNextIndex(true);
                if (next >= 0) PlayIndex(next);
                else RefreshVisualState();
            };

            _externalTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _externalTimer.Tick += (s, e) =>
            {
                _externalTimer.Stop();
                var files = _externalQueue.ToArray();
                _externalQueue.Clear();
                if (files.Length > 0) OpenPaths(files, false);
            };

            RestorePlacement();
            Loaded += OnLoaded;
            Closing += OnClosing;
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            StateChanged += (s, e) =>
            {
                if (WindowState != WindowState.Minimized && !_isFullscreen) _lastNonMinState = WindowState;
                UpdateWindowButtons();
            };
            ControlBar.SizeChanged += (s, e) =>
            {
                PlaylistPanel.Margin = new Thickness(0, 0, 0, ControlBar.ActualHeight);
                CapturesPanel.Margin = new Thickness(16, 0, 16, ControlBar.ActualHeight + 16);
            };
            // The Slider marks click-to-point mouse events as handled, so listen to handled events too
            SeekBar.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(Seek_PreviewDown), true);
            SeekBar.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(Seek_PreviewUp), true);
            Loc.Instance.Changed += RefreshTexts;
            SizeChanged += (s, e) => ApplyButtonVisibility();
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            UpdateVolumeUi();
            UpdateRepeatShuffleUi();
            UpdatePinUi();
            RefreshTexts();
            if (S.PlaylistPinned) ShowPlaylist(false);
            ApplyButtonVisibility();
            UpdateWindowButtons();
            if (_startFullscreen) EnterFullscreen();
            _ = InitEngineAsync();
            _ = CheckUpdatesInBackground(10000);   // after the first file has started
            _updateTimer.Start();
        }

        /// <summary>
        /// Loading libVLC (hundreds of codec plugins) takes a moment, so it happens in the background:
        /// the window appears instantly and the file starts as soon as the engine is ready.
        /// </summary>
        async Task InitEngineAsync()
        {
            // libVLC keeps a list of its ~300 codec plugins in "plugins.dat". Without a valid list every start
            // (and every new engine) scans all plugins again — that's slow. The installer builds the list right
            // after installing. If it is missing or older than this version (portable copy, folder copied by hand),
            // we ask libVLC to rebuild it — once per version — so later starts are quick.
            var marker = System.IO.Path.Combine(AppPaths.DataDir, $"plugins-cache-{AppInfo.VersionText}.ok");
            var pluginsDat = System.IO.Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64", "plugins", "plugins.dat");
            bool cacheOk = false;
            try
            {
                var appFile = typeof(App).Assembly.Location;
                cacheOk = File.Exists(pluginsDat) && !string.IsNullOrEmpty(appFile)
                          && File.GetLastWriteTimeUtc(pluginsDat) >= File.GetLastWriteTimeUtc(appFile);
            }
            catch { }
            bool rebuildCache = !cacheOk && !File.Exists(marker);
            try
            {
                var opts = MainEngineOptions();
                if (rebuildCache) opts.Add("--reset-plugins-cache");
                var arr = opts.ToArray();
                var plain = MainEngineOptions().ToArray();
                _libVLC = await Task.Run(() =>
                {
                    LibVLCSharp.Shared.Core.Initialize();
                    try { return new LibVLC(arr); }
                    catch when (rebuildCache) { return new LibVLC(plain); }   // option not accepted → normal start
                });
                if (rebuildCache) { try { File.WriteAllText(marker, DateTime.Now.ToString("o")); } catch { } }
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                MessageBox.Show(this, ex.Message, "Egypt.Player", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _mpMain = CreatePlayer(_libVLC);
            _mp = _mpMain;
            VideoView.MediaPlayer = _mp;
            PushVolume();
            TvShare.Apply(S);                 // "share with TV" server, if the user turned it on
            _uiTimer.Start();
            RefreshVisualState();

            // Prepare the music-visualization engine in the background so songs start instantly.
            // If the first file is a song, wait for it here (off the UI thread) instead of building it
            // on the UI thread a moment later — the window never freezes.
            var firstFile = _pendingOpen.HasValue ? _pendingOpen.Value.Paths.FirstOrDefault() : _startupArgs.FirstOrDefault();
            if (firstFile != null && MediaFormats.IsAudio(firstFile)) await PrewarmVisualAsync();
            else _ = PrewarmVisualAsync();

            if (_pendingOpen.HasValue) { var po = _pendingOpen.Value; _pendingOpen = null; OpenPaths(po.Paths, po.Append); }
            else if (_startupArgs.Length > 0) OpenPaths(_startupArgs, false);
        }

        LibVLC _prewarmedVis;
        string _prewarmedKind;

        async Task PrewarmVisualAsync()
        {
            var kind = S.AudioVisual;
            if (kind == "None") return;
            if (_libVis != null && _visKind == kind) return;                 // already in use
            if (_prewarmedVis != null && _prewarmedKind == kind) return;     // already prepared
            if (_prewarmedVis != null) { _prewarmedVis.Dispose(); _prewarmedVis = null; }
            var opts = VisualOptions(kind);
            try
            {
                var lib = await Task.Run(() => new LibVLC(opts));
                bool stillNeeded = S.AudioVisual == kind && _prewarmedVis == null && !(_libVis != null && _visKind == kind);
                if (stillNeeded) { _prewarmedVis = lib; _prewarmedKind = kind; }
                else lib.Dispose();
            }
            catch (Exception ex) { AppPaths.Log(ex); }
        }

        string[] VisualOptions(string kind)
        {
            var opts = new List<string>(_baseOpts);
            opts.AddRange(SoundOptions());
            switch (kind)
            {
                case "Spectrum": opts.Add("--audio-visual=visual"); opts.Add("--effect-list=spectrum"); break;
                case "Scope": opts.Add("--audio-visual=visual"); opts.Add("--effect-list=scope"); break;
                case "Spectrum3D": opts.Add("--audio-visual=glspectrum"); break;
                case "Goom": opts.Add("--audio-visual=goom"); break;
                case "ProjectM": opts.Add("--audio-visual=projectm"); break;
            }
            return opts.ToArray();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            TvShare.Stop();
            _uiTimer.Stop();
            _updateTimer.Stop();
            _slideTimer.Stop();
            SaveCurrentResume();
            ResumeStore.Save();
            SavePlacement();
            S.ShowRemaining = _showRemaining;
            S.Save();
            NativeMethods.KeepAwake(false);
            try { Hide(); } catch { }          // the window disappears at once; the engines stop behind it
            _preview?.Dispose();
            var players = new[] { _mpMain, _mpVis };
            try { Task.Run(() => { foreach (var p in players) try { p?.Stop(); } catch { } }).Wait(2000); } catch { }
        }

        // =====================================================================
        //  Opening files
        // =====================================================================

        /// <summary>Called by a second instance (Open with / double-click in Explorer).</summary>
        public void ReceiveExternal(string[] files)
        {
            BringToFront();
            if (files == null || files.Length == 0) return;
            _externalQueue.AddRange(files);
            _externalTimer.Stop();
            _externalTimer.Start();
        }

        void BringToFront()
        {
            if (WindowState == WindowState.Minimized)
                WindowState = _isFullscreen ? WindowState.Normal : _lastNonMinState;
            Activate();
            Topmost = true;
            Topmost = false;
            ApplyTopmost();
            Focus();
        }

        public void OpenPaths(IList<string> paths, bool append)
        {
            if (!Ready)
            {
                // engine still loading — open right after (files added meanwhile are kept too)
                if (append && _pendingOpen.HasValue)
                    _pendingOpen = (_pendingOpen.Value.Paths.Concat(paths).ToList(), _pendingOpen.Value.Append);
                else
                    _pendingOpen = (paths.ToList(), append);
                ShowOsd(Loc.L("EngineLoading"), true);
                return;
            }
            if (_current != null && !_imageMode && _hasVideo && !MediaFormats.IsUrl(_current.FullPath))
            {
                var subFile = paths.Select(x => (x ?? "").Trim().Trim('"'))
                                   .FirstOrDefault(x => File.Exists(x) && MediaFormats.IsSubtitle(x));
                if (subFile != null) LoadSubtitleFile(Path.GetFullPath(subFile), true);
                paths = paths.Where(x => !MediaFormats.IsSubtitle((x ?? "").Trim().Trim('"'))).ToList();
                if (paths.Count == 0) return;
            }
            var items = new List<string>();
            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var p = raw.Trim().Trim('"');
                if (MediaFormats.IsUrl(p)) { items.Add(p); continue; }
                try
                {
                    if (Directory.Exists(p)) items.AddRange(MediaFormats.EnumerateFolder(p, true));
                    else if (File.Exists(p))
                    {
                        if (MediaFormats.IsPlaylist(p)) items.AddRange(PlaylistIO.Load(p));
                        else items.Add(Path.GetFullPath(p));
                    }
                }
                catch (Exception ex) { AppPaths.Log(ex); }
            }
            if (items.Count == 0) return;

            if (append)
            {
                int first = Playlist.Count;
                foreach (var it in items) Playlist.Add(MakeItem(it));
                Renumber();
                if (!IsActiveState(_mp.State) && !_opening) PlayIndex(first);
                return;
            }

            string start = items[0];
            List<string> list = items;
            bool singleFile = items.Count == 1 && paths.Count == 1 && File.Exists(start) && !MediaFormats.IsPlaylist(paths[0]);
            if (singleFile && S.AutoFolderPlaylist)
            {
                try
                {
                    // a picture opens the album of pictures; a video/song opens the other videos/songs
                    Func<string, bool> sameKind = MediaFormats.IsImage(start) ? (Func<string, bool>)MediaFormats.IsImage : MediaFormats.IsMedia;
                    var siblings = MediaFormats.EnumerateFolder(Path.GetDirectoryName(start), false, sameKind);
                    if (siblings.Any(x => string.Equals(x, start, StringComparison.OrdinalIgnoreCase))) list = siblings;
                }
                catch (Exception ex) { AppPaths.Log(ex); }
            }

            SaveCurrentResume();
            Playlist.Clear();
            _history.Clear();
            _shufflePlayed.Clear();
            _current = null;
            _currentIndex = -1;
            foreach (var it in list) Playlist.Add(MakeItem(it));
            Renumber();
            int idx = list.FindIndex(x => string.Equals(x, start, StringComparison.OrdinalIgnoreCase));
            PlayIndex(Math.Max(0, idx));
        }

        PlaylistItem MakeItem(string path)
        {
            var it = new PlaylistItem(path);
            if (ResumeStore.TryGet(path, out var e)) it.ResumeText = "⟲ " + Fmt(e.PositionMs, e.LengthMs >= 3600000);
            return it;
        }

        void Renumber()
        {
            for (int i = 0; i < Playlist.Count; i++) Playlist[i].Number = i + 1;
            PlaylistCount.Text = Loc.F("Items", Playlist.Count);
        }

        void RefreshResumeBadges()
        {
            foreach (var it in Playlist)
                it.ResumeText = ResumeStore.TryGet(it.FullPath, out var e) ? "⟲ " + Fmt(e.PositionMs, e.LengthMs >= 3600000) : "";
        }

        // =====================================================================
        //  Playback
        // =====================================================================

        static bool IsActiveState(VLCState st) =>
            st == VLCState.Playing || st == VLCState.Paused || st == VLCState.Opening || st == VLCState.Buffering;

        void PlayIndex(int index, bool recordHistory = true)
        {
            if (!Ready) return;
            if (index < 0 || index >= Playlist.Count) return;
            if (_recording) FinishRecording();
            SaveCurrentResume();

            if (_current != null)
            {
                _current.IsCurrent = false;
                if (recordHistory && _currentIndex >= 0 && _currentIndex != index) _history.Push(_currentIndex);
            }
            if (index != _currentIndex) _subFile = null;   // an added subtitle belongs to its own video
            _currentIndex = index;
            _current = Playlist[index];
            _current.IsCurrent = true;
            _shufflePlayed.Add(index);
            PlaylistList.ScrollIntoView(_current);

            var path = _current.FullPath;
            if (MediaFormats.IsImage(path)) { ShowImage(path); return; }
            ExitImageMode();

            // Music with a visualization plays on its own engine; everything else on the main one
            bool wantVisual = MediaFormats.IsAudio(path) && S.AudioVisual != "None";
            VlcPlayer player = _mpMain;
            LibVLC engine = _libVLC;
            if (wantVisual)
            {
                try { player = GetVisualPlayer(); engine = _libVis; }
                catch (Exception ex) { AppPaths.Log(ex); wantVisual = false; }
            }
            SwitchPlayer(player);

            var old = _media;
            try
            {
                _media = MediaFormats.IsUrl(path)
                    ? new VlcMedia(engine, new Uri(path))
                    : new VlcMedia(engine, path, FromType.FromPath);
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                ShowOsd(Loc.F("PlayError", _current.Name));
                return;
            }

            if (!MediaFormats.IsAudio(path))
            {
                // the subtitle the user chose for this video last time comes back by itself
                var remembered = SubtitleMemory.Get(path);
                if (remembered != null)
                {
                    try { _media.AddSlave(MediaSlaveType.Subtitle, 4, MediaFormats.ToFileUri(remembered)); _subFile = remembered; }
                    catch (Exception ex) { AppPaths.Log(ex); }
                }
            }

            long resume = 0, resumeLen = 0;
            if (S.ResumePlayback && ResumeStore.TryGet(path, out var entry) && entry.PositionMs > 5000)
            {
                resume = entry.PositionMs;
                resumeLen = entry.LengthMs;
            }
            // Jump there once playback has started (":start-time" used to block seeking back before that point)
            _pendingResumeMs = _restartAtMs > 0 ? _restartAtMs : resume;
            if (_restartAtMs > 0) resume = 0;
            _restartAtMs = 0;
            _seekTarget = -1;
            HideSeekPreview();
            _preview?.Close();
            _audioInfoTries = 0;

            _hasVideo = !MediaFormats.IsAudio(path);
            _videoChecked = false;
            _visualizing = wantVisual;
            if (S.AutoMiniForAudio && MediaFormats.IsAudio(path) && !_isFullscreen && !_mini) Dispatcher.BeginInvoke(new Action(EnterMini));
            _opening = true;
            _playStarted = DateTime.Now;
            AudioArt.Source = null;
            AudioIcon.Visibility = Visibility.Visible;
            AudioTitle.Text = _current.Name;
            AudioArtist.Text = "";

            var playOn = _mp;
            var media = _media;
            _endHandledFor = null;
            _playIssued = false;
            _ = OnEngine(() =>
            {
                playOn.Play(media);          // stops the previous file inside libVLC — may take a moment
                Interlocked.Exchange(ref _playIssuedTicks, DateTime.Now.Ticks);
                _playIssued = true;
                old?.Dispose();
            });

            TitleText.Text = _current.Name;
            Title = _current.Name + "  —  Egypt.Player";
            SeekBar.Value = 0;
            if (resume > 0) ShowOsd(Loc.F("ResumedFrom", Fmt(resume, resumeLen >= 3600000)));
            _lastActivity = DateTime.Now.AddSeconds(2);   // show the name for a moment
            RefreshVisualState();
        }

        /// <summary>
        /// Subtitle font, size, bold and position from the settings. libVLC's text renderer only reads these
        /// from the engine itself (not from each file), so they are engine options and a new look needs a new engine.
        /// </summary>
        List<string> SubStyleOptions()
        {
            var o = new List<string>();
            try
            {
                var font = (S.SubFont ?? "Arial").Replace("\"", "").Trim();
                o.Add("--freetype-font=" + (font.Length > 0 ? font : "Arial"));
                o.Add(S.SubBold ? "--freetype-bold" : "--no-freetype-bold");
                o.Add("--sub-text-scale=" + Math.Clamp(S.SubSize, 30, 400).ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (S.SubPosition != "Bottom")
                {
                    // distance from the bottom, in screen pixels (the screen height: right for full screen,
                    // and a window shows the video smaller, so the text stays inside it)
                    double h = SystemParameters.PrimaryScreenHeight * VisualTreeHelper.GetDpi(this).DpiScaleY;
                    double vh = VideoView.ActualHeight * VisualTreeHelper.GetDpi(this).DpiScaleY;
                    if (vh >= 100) h = vh;
                    int margin = (int)(S.SubPosition == "Top" ? h * 0.80 : h * 0.42);
                    o.Add("--sub-margin=" + margin.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex) { AppPaths.Log(ex); }
            return o;
        }

        List<string> MainEngineOptions()
        {
            var o = new List<string>(_baseOpts);
            o.AddRange(SoundOptions());
            o.AddRange(SubStyleOptions());
            return o;
        }

        /// <summary>
        /// Volume boost: a compressor. Quiet speech comes up, loud peaks are held down, so the sound gets louder
        /// while the loudest moments stay below the limit (no clipping, no distortion). For each level the peak
        /// math is: 0 dB in → threshold + (−threshold / ratio) + makeup ≈ −3…−4.5 dB out.
        ///   1 normal : −16 dB, 3:1, +8 dB   → about +5 dB louder
        ///   2 strong : −22 dB, 4:1, +13 dB  → about +9 dB louder (default)
        ///   3 maximum: −28 dB, 8:1, +20 dB  → about +14 dB louder (speech as loud as the action)
        /// </summary>
        List<string> SoundOptions()
        {
            var o = new List<string>();
            string[] p;   // rms/peak, attack ms, release ms, threshold dB, ratio, knee dB, makeup dB
            switch (Math.Clamp(S.BoostLevel, 0, 3))
            {
                case 1: p = new[] { "0.2", "20", "200", "-16", "3", "6", "8" }; break;
                case 2: p = new[] { "0.4", "10", "160", "-22", "4", "6", "13" }; break;
                case 3: p = new[] { "0.6", "5", "120", "-28", "8", "4", "20" }; break;
                default: return o;
            }
            o.Add("--audio-filter=compressor");
            o.Add("--compressor-rms-peak=" + p[0]);
            o.Add("--compressor-attack=" + p[1]);
            o.Add("--compressor-release=" + p[2]);
            o.Add("--compressor-threshold=" + p[3]);
            o.Add("--compressor-ratio=" + p[4]);
            o.Add("--compressor-knee=" + p[5]);
            o.Add("--compressor-makeup-gain=" + p[6]);
            return o;
        }

        string EngineKey() => SubtitleStyleKey() + "|" + S.BoostLevel;

        /// <summary>New boost level from the right-click menu: applied at once, the video goes on from the same second.</summary>
        void SetBoost(int level)
        {
            level = Math.Clamp(level, 0, 3);
            if (level == S.BoostLevel) return;
            S.BoostLevel = level;
            S.Save();
            _subStyleKey = EngineKey();
            DropVisualEngines();
            ReapplySubtitleStyle();
            ShowOsd(Loc.L("BoostLabel") + ": " + Loc.L("Boost" + level));
        }

        string SubtitleStyleKey() => $"{S.SubFont}|{S.SubSize}|{S.SubBold}|{S.SubPosition}";

        Task OnEngine(Action work) => Task.Run(async () =>
        {
            await _engineGate.WaitAsync().ConfigureAwait(false);
            try { work(); }
            catch (Exception ex) { AppPaths.Log(ex); }
            finally { _engineGate.Release(); }
        });

        void StopAsync(VlcPlayer p)
        {
            if (p == null) return;
            _ = OnEngine(() => { if (p.State != VLCState.Stopped && p.State != VLCState.NothingSpecial) p.Stop(); });
        }

        VlcPlayer CreatePlayer(LibVLC engine)
        {
            var p = new VlcPlayer(engine) { EnableKeyInput = false, EnableMouseInput = false };
            // events of a player that is no longer in use are ignored
            p.EndReached += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (s == _mp) OnEndReached(); }));
            p.EncounteredError += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (s == _mp) OnPlayError(); }));
            return p;
        }

        /// <summary>
        /// Visualizations are an audio-output setting of the engine, so they need their own libVLC instance
        /// (passing them per file does nothing). Rebuilt when the user picks another visualization.
        /// </summary>
        VlcPlayer GetVisualPlayer()
        {
            if (_mpVis != null && _visKind == S.AudioVisual) return _mpVis;
            if (_mpVis != null)
            {
                var oldP = _mpVis; var oldL = _libVis;
                if (_mp == oldP) SwitchPlayer(_mpMain);
                _mpVis = null; _libVis = null;
                Task.Run(() => { try { oldP.Stop(); oldP.Dispose(); oldL.Dispose(); } catch { } });
            }
            if (_prewarmedVis != null && _prewarmedKind == S.AudioVisual)
            {
                _libVis = _prewarmedVis;          // already loaded in the background
                _prewarmedVis = null;
            }
            else
            {
                _prewarmedVis?.Dispose();
                _prewarmedVis = null;
                _libVis = new LibVLC(VisualOptions(S.AudioVisual));
            }
            _mpVis = CreatePlayer(_libVis);
            _visKind = S.AudioVisual;
            return _mpVis;
        }

        /// <summary>Forget the music-visualization engines so the next song starts one with the current sound settings.</summary>
        void DropVisualEngines()
        {
            var pre = _prewarmedVis;
            _prewarmedVis = null;
            if (pre != null) Task.Run(() => { try { pre.Dispose(); } catch { } });
            if (_mpVis != null && _mp != _mpVis)
            {
                var oldP = _mpVis; var oldL = _libVis;
                _mpVis = null; _libVis = null; _visKind = null;
                Task.Run(() => { try { oldP.Stop(); oldP.Dispose(); oldL.Dispose(); } catch { } });
            }
        }

        void SwitchPlayer(VlcPlayer player)
        {
            if (player == _mp) return;
            var old = _mp;
            StopAsync(old);
            _mp = player;
            VideoView.MediaPlayer = player;
            PushVolume();
        }

        void OnEndReached()
        {
            if (_current != null && _endHandledFor == _current) return;   // already moved on for this file
            _endHandledFor = _current;
            if (_recording) FinishRecording();
            if (_current != null)
            {
                ResumeStore.Remove(_current.FullPath);
                _current.ResumeText = "";
            }
            _opening = false;
            _consecutiveErrors = 0;
            if (S.RepeatMode == "One") { PlayIndex(_currentIndex, false); return; }
            int next = GetNextIndex(true);
            if (next >= 0) PlayIndex(next);
            else RefreshVisualState();
        }

        void OnPlayError()
        {
            _opening = false;
            ShowOsd(Loc.F("PlayError", _current?.Name ?? ""), true);
            _consecutiveErrors++;
            if (_consecutiveErrors < Math.Min(Playlist.Count, 20))
            {
                int next = GetNextIndex(true);
                if (next >= 0 && next != _currentIndex) { PlayIndex(next); return; }
            }
            RefreshVisualState();
        }

        int GetNextIndex(bool auto)
        {
            int n = Playlist.Count;
            if (n == 0) return -1;
            if (S.Shuffle)
            {
                if (n == 1) return auto && S.RepeatMode != "All" ? -1 : 0;
                var remaining = Enumerable.Range(0, n).Where(i => !_shufflePlayed.Contains(i)).ToList();
                if (remaining.Count == 0)
                {
                    if (auto && S.RepeatMode != "All") return -1;
                    _shufflePlayed.Clear();
                    remaining = Enumerable.Range(0, n).Where(i => i != _currentIndex).ToList();
                }
                return remaining[_rng.Next(remaining.Count)];
            }
            int next = _currentIndex + 1;
            if (next < n) return next;
            return S.RepeatMode == "All" ? 0 : -1;
        }

        void PlayPause()
        {
            if (!Ready) return;
            if (_imageMode)
            {
                _slidePaused = !_slidePaused;
                RestartSlideshow();
                ShowOsd(_slidePaused ? "❚❚  " + Loc.L("SlidePaused") : "▶  " + Loc.L("SlidePlaying"));
                RefreshVisualState();
                return;
            }
            var st = _mp.State;
            if (st == VLCState.Playing) { _mp.SetPause(true); ShowOsd("❚❚  " + Loc.L("Pause")); }
            else if (st == VLCState.Paused) { _mp.SetPause(false); ShowOsd("▶  " + Loc.L("Play")); }
            else if (st == VLCState.Opening || st == VLCState.Buffering || _opening) { }
            else if (_current != null && _currentIndex >= 0) PlayIndex(_currentIndex, false);
            else if (Playlist.Count > 0) PlayIndex(0);
            else ShowOpenFileDialog(false);
        }

        void StopPlayback()
        {
            if (!Ready) return;
            if (_recording) FinishRecording();
            if (_imageMode) { ExitImageMode(); RefreshVisualState(); return; }
            SaveCurrentResume();
            ResumeStore.Save();
            _opening = false;
            StopAsync(_mp);
            RefreshVisualState();
        }

        void NextFile()
        {
            if (!Ready) return;
            int i = GetNextIndex(false);
            if (i >= 0) PlayIndex(i);
        }

        void PreviousFile()
        {
            if (!Ready) return;
            if (Playlist.Count == 0) return;
            if (S.Shuffle && _history.Count > 0)
            {
                int h = _history.Pop();
                if (h < Playlist.Count) { PlayIndex(h, false); return; }
            }
            int p = _currentIndex - 1;
            if (p < 0) p = S.RepeatMode == "All" ? Playlist.Count - 1 : -1;
            if (p >= 0) PlayIndex(p);
            else if (_mp.IsSeekable) SeekTo(0);
        }

        void Seek(int seconds)
        {
            if (!Ready) return;
            if (!_mp.IsSeekable) return;
            long len = _mp.Length;
            long t = CurrentTime() + seconds * 1000L;     // from where the last jump was going, not a stale time
            if (len > 0) t = Math.Min(t, len - 1000);
            t = Math.Max(0, t);
            SeekTo(t);
            bool h = len >= 3600000;
            ShowOsd((seconds > 0 ? "» " : "« ") + Fmt(t, h) + " / " + Fmt(len, h));
        }

        /// <summary>
        /// Damaged or half-downloaded files must never leave the player frozen:
        /// - stuck while opening for 20 s → treated as unplayable, the next file starts;
        /// - picture/time frozen for 6 s while "playing" → jump 2 s ahead past the broken part;
        /// - frozen right at the end (broken tail) → treated as finished.
        /// </summary>
        void WatchDamagedFile(VLCState st, long len, long t)
        {
            if (_current == null || _imageMode) { _stallT = -1; return; }

            // The file ended but the "end" message never came (happens with some broken files) → next file
            if (st == VLCState.Ended && _playIssued && _endHandledFor != _current
                && (DateTime.Now - new DateTime(Interlocked.Read(ref _playIssuedTicks))).TotalSeconds > 2)
            {
                OnEndReached();
                return;
            }
            if (MediaFormats.IsUrl(_current.FullPath)) { _stallT = -1; return; }

            if (st == VLCState.Opening && _playStarted != DateTime.MinValue && (DateTime.Now - _playStarted).TotalSeconds > 20)
            {
                _playStarted = DateTime.MinValue;
                StopAsync(_mp);
                OnPlayError();
                return;
            }

            if (st != VLCState.Playing || len <= 0 || !_mp.IsSeekable || _userSeeking || _seekTarget >= 0)
            {
                _stallT = -1;
                _stallSince = DateTime.Now;
                return;
            }
            if (t != _stallT) { _stallT = t; _stallSince = DateTime.Now; return; }
            if ((DateTime.Now - _stallSince).TotalSeconds < 6) return;

            _stallSince = DateTime.Now;
            if (t < len - 3000)
            {
                SeekTo(t + 2000);
                ShowOsd(Loc.L("SkippedDamaged"));
            }
            else OnEndReached();
        }

        /// <summary>The current position — or, right after a jump, the position we are jumping to.</summary>
        long CurrentTime()
        {
            if (_seekTarget >= 0 && (DateTime.Now - _seekAt).TotalMilliseconds < 2000) return _seekTarget;
            long t = _mp.Time;
            return t >= 0 ? t : (long)SeekBar.Value;
        }

        void SeekTo(long t)
        {
            if (!Ready || !_mp.IsSeekable) return;
            long len = _mp.Length;
            if (len > 0) t = Math.Clamp(t, 0, Math.Max(0, len - 500));
            _pendingResumeMs = 0;                 // a manual jump wins over the automatic resume
            _seekTarget = t;
            _seekAt = DateTime.Now;
            _mp.Time = t;
            if (len > 0) { if (Math.Abs(SeekBar.Maximum - len) > 0.5) SeekBar.Maximum = len; SeekBar.Value = t; }
            UpdateTimeText(t, len);
        }

        void ChangeSpeed(int dir)
        {
            if (!Ready) return;
            double cur = _mp.Rate;
            double target = dir == 0 ? 1
                : dir > 0 ? Rates.FirstOrDefault(r => r > cur + 0.01, Rates[Rates.Length - 1])
                          : Rates.LastOrDefault(r => r < cur - 0.01, Rates[0]);
            SetSpeed(target);
        }

        void SetSpeed(double r)
        {
            if (!Ready) return;
            _mp.SetRate((float)r);
            ShowOsd(Loc.F("SpeedOsd", r.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        void SaveCurrentResume()
        {
            if (_current == null || !S.ResumePlayback || MediaFormats.IsUrl(_current.FullPath)) return;
            if ((DateTime.Now - _playStarted).TotalSeconds < 3) return;
            var st = _mp.State;
            if (st != VLCState.Playing && st != VLCState.Paused) return;
            long t = _mp.Time, len = _mp.Length;
            if (len <= 0 || t < 0) return;
            if (t < 5000 || len - t < 15000 || t > len * 0.97)
            {
                ResumeStore.Remove(_current.FullPath);
                _current.ResumeText = "";
            }
            else
            {
                ResumeStore.Set(_current.FullPath, t, len);
                _current.ResumeText = "⟲ " + Fmt(t, len >= 3600000);
            }
        }

        // ---------- Volume ----------

        void SetVolume(int v, bool osd = true)
        {
            _volume = Math.Clamp(v, 0, 100);   // over 100 % libVLC adds digital gain (x3.4 at 150 %) = clipping
            S.Volume = _volume;
            if (_muted) { _muted = false; S.Muted = false; }
            PushVolume();
            UpdateVolumeUi();
            if (osd) ShowOsd(Loc.F("VolumeOsd", _volume));
        }

        void ToggleMute()
        {
            _muted = !_muted;
            S.Muted = _muted;
            PushVolume();
            UpdateVolumeUi();
            ShowOsd(Loc.L(_muted ? "MutedOsd" : "UnmutedOsd"));
        }

        void PushVolume()
        {
            try { _mp.Volume = EngineVolume(_volume); _mp.Mute = _muted; } catch { }
        }

        /// <summary>
        /// libVLC's Windows sound output cubes its volume (50 % there = 12.5 % of the sound), so the same slider
        /// position sounded much quieter than in other players. This makes the slider linear: 50 % = half the sound,
        /// 100 % = the full, untouched sound.
        /// </summary>
        static int EngineVolume(int v) => v <= 0 ? 0 : v >= 100 ? 100 : (int)Math.Round(100 * Math.Cbrt(v / 100.0));

        void UpdateVolumeUi()
        {
            _updatingVolume = true;
            VolumeSlider.Value = _volume;
            _updatingVolume = false;
            VolumeText.Text = _volume + "%";
            MuteButton.Content = _muted ? GMute : _volume == 0 ? GVol0 : _volume < 34 ? GVol1 : _volume < 67 ? GVol2 : GVol3;
            VolumeSlider.Opacity = _muted ? 0.4 : 1;
        }

        // ---------- Full screen ----------

        void ToggleFullscreen()
        {
            // Ignore a second request in the same moment (e.g. Enter + double-click, or a doubled key event)
            if ((DateTime.Now - _lastFullscreenToggle).TotalMilliseconds < 600) return;
            _lastFullscreenToggle = DateTime.Now;
            if (_isFullscreen) ExitFullscreen(); else EnterFullscreen();
        }

        static bool IsToggleAction(PlayerAction a) =>
            a == PlayerAction.ToggleFullscreen || a == PlayerAction.PlayPause || a == PlayerAction.Mute ||
            a == PlayerAction.TogglePlaylist || a == PlayerAction.RecordClip || a == PlayerAction.Screenshot ||
            a == PlayerAction.ToggleOnTop || a == PlayerAction.ToggleMini || a == PlayerAction.Stop || a == PlayerAction.ExitFullscreen ||
            a == PlayerAction.OpenFile || a == PlayerAction.OpenFolder || a == PlayerAction.Settings ||
            a == PlayerAction.SearchSubtitles || a == PlayerAction.ContextMenu || a == PlayerAction.Exit;

        void EnterFullscreen()
        {
            if (_isFullscreen) return;
            if (_mini) ExitMini();
            var mon = NativeMethods.MonitorBounds(this);      // the monitor the window is on now
            if (mon == null) return;
            _prevState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            _prevBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _prevStyle = WindowStyle;
            _prevResize = ResizeMode;
            _isFullscreen = true;
            _maybeDrag = false;

            // Cover the whole monitor in one step (no maximize/restore flips)
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            var r = mon.Value;
            Left = r.Left; Top = r.Top; Width = r.Width; Height = r.Height;
            Topmost = true;      // above the taskbar
            Activate();

            FullscreenButton.Content = GUnfull;
            UpdateWindowButtons();
        }

        void ExitFullscreen()
        {
            if (!_isFullscreen) return;
            _isFullscreen = false;
            _maybeDrag = false;
            WindowStyle = _prevStyle;
            ResizeMode = _prevResize;
            if (!_prevBounds.IsEmpty && _prevBounds.Width > 0 && !double.IsInfinity(_prevBounds.Width))
            {
                Left = _prevBounds.Left; Top = _prevBounds.Top; Width = _prevBounds.Width; Height = _prevBounds.Height;
            }
            if (_prevState == WindowState.Maximized) WindowState = WindowState.Maximized;
            FullscreenButton.Content = GFull;
            UpdateWindowButtons();
            OverlayRoot.Cursor = null;
            ThemeManager.ApplyTitleBar(this);
        }

        // =====================================================================
        //  Actions (keyboard / mouse)
        // =====================================================================

        public void Execute(PlayerAction a)
        {
            if (!Ready && a != PlayerAction.OpenFile && a != PlayerAction.OpenFolder && a != PlayerAction.ToggleFullscreen
                && a != PlayerAction.ExitFullscreen && a != PlayerAction.Exit && a != PlayerAction.ToggleMini) return;
            try
            {
                if (_imageMode)
                {
                    if (a == PlayerAction.SeekForward || a == PlayerAction.SeekForwardLong) { NextFile(); return; }
                    if (a == PlayerAction.SeekBackward || a == PlayerAction.SeekBackwardLong) { PreviousFile(); return; }
                }
                switch (a)
                {
                    case PlayerAction.None: return;
                    case PlayerAction.RecordClip: ToggleRecord(); break;
                    case PlayerAction.PlayPause: PlayPause(); break;
                    case PlayerAction.Stop: StopPlayback(); break;
                    case PlayerAction.Next: NextFile(); break;
                    case PlayerAction.Previous: PreviousFile(); break;
                    case PlayerAction.SeekForward: Seek(S.SeekStep); break;
                    case PlayerAction.SeekBackward: Seek(-S.SeekStep); break;
                    case PlayerAction.SeekForwardLong: Seek(S.LongSeekStep); break;
                    case PlayerAction.SeekBackwardLong: Seek(-S.LongSeekStep); break;
                    case PlayerAction.VolumeUp: SetVolume(_volume + S.VolumeStep); break;
                    case PlayerAction.VolumeDown: SetVolume(_volume - S.VolumeStep); break;
                    case PlayerAction.Mute: ToggleMute(); break;
                    case PlayerAction.ToggleFullscreen: ToggleFullscreen(); break;
                    case PlayerAction.ExitFullscreen: ExitFullscreen(); break;
                    case PlayerAction.SpeedUp: ChangeSpeed(1); break;
                    case PlayerAction.SpeedDown: ChangeSpeed(-1); break;
                    case PlayerAction.SpeedReset: ChangeSpeed(0); break;
                    case PlayerAction.FrameStep: if (_mp.State == VLCState.Paused || _mp.State == VLCState.Playing) _mp.NextFrame(); break;
                    case PlayerAction.TogglePlaylist: TogglePlaylist(); break;
                    case PlayerAction.OpenFile: ShowOpenFileDialog(false); break;
                    case PlayerAction.OpenFolder: ShowOpenFolderDialog(false); break;
                    case PlayerAction.Screenshot: TakeScreenshot(); break;
                    case PlayerAction.SearchSubtitles: OpenSubtitleSearch(); break;
                    case PlayerAction.ToggleOnTop: CycleOnTop(); break;
                    case PlayerAction.ToggleMini: ToggleMini(); break;
                    case PlayerAction.Settings: OpenSettings(); break;
                    case PlayerAction.ContextMenu: ShowContextMenu(); break;
                    case PlayerAction.Exit: Close(); break;
                }
            }
            catch (Exception ex) { AppPaths.Log(ex); }
        }

        public void HandleKeyDown(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            if (Gesture.IsModifier(key)) return;
            var mods = Keyboard.Modifiers;

            // The same key press can reach us twice (main window + video overlay window): act only once.
            if (key == _lastKey && e.Timestamp == _lastKeyTimestamp) { e.Handled = true; return; }
            _lastKey = key;
            _lastKeyTimestamp = e.Timestamp;

            if (key == Key.F4 && mods == ModifierKeys.Alt) { e.Handled = true; Close(); return; }

            if (PlaylistList.IsKeyboardFocusWithin && mods == ModifierKeys.None)
            {
                if (key == Key.Delete) { e.Handled = true; RemoveSelected(); return; }
                if (key == Key.Enter && PlaylistList.SelectedItem is PlaylistItem sel)
                {
                    e.Handled = true;
                    PlayIndex(Playlist.IndexOf(sel));
                    return;
                }
            }

            if (InputMap.TryGetKey(Gesture.Format(key, mods), out var action))
            {
                e.Handled = true;
                // Holding a key down must not flip on/off commands again and again
                if (e.IsRepeat && IsToggleAction(action)) return;
                Execute(action);
            }
        }

        bool IsOnUi(object src)
        {
            var d = src as DependencyObject;
            while (d != null)
            {
                if (d == ControlBar || d == PlaylistPanel || d == UpdateBanner || d == CapturesPanel || d == WinButtons || d is ButtonBase || d is Slider || d is ScrollBar) return true;
                if (d == OverlayRoot) return false;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        static bool IsInside(object src, DependencyObject container)
        {
            var d = src as DependencyObject;
            while (d != null)
            {
                if (d == container) return true;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsOnUi(e.OriginalSource)) return;
            // The same click can arrive twice (video overlay window + main window): act only once
            if (e.ChangedButton == _lastMouseButton && e.Timestamp == _lastMouseTimestamp) { e.Handled = true; return; }
            _lastMouseButton = e.ChangedButton;
            _lastMouseTimestamp = e.Timestamp;
            switch (e.ChangedButton)
            {
                case MouseButton.Left:
                    if (e.ClickCount == 2)
                    {
                        _maybeDrag = false;
                        _clickTimer.Stop();
                        // Nothing playing or chosen (start screen) → double-click opens the file browser;
                        // otherwise double-click = full screen on / off (playing, paused, picture, song)
                        if (WelcomePanel.Visibility == Visibility.Visible && _current == null) { ShowOpenFileDialog(false); e.Handled = true; break; }
                        Execute(InputMap.Mouse(MouseTrigger.LeftDoubleClick));
                    }
                    else if (e.ClickCount == 1)
                    {
                        // Possible window drag (decided in MouseMove)
                        _maybeDrag = S.DragToMove && !_isFullscreen && WindowState == WindowState.Normal;
                        _dragStart = e.GetPosition(OverlayRoot);
                        // On the welcome screen a single click does nothing (double-click still works)
                        if (WelcomePanel.Visibility == Visibility.Visible && _current == null) break;
                        if (InputMap.Mouse(MouseTrigger.LeftDoubleClick) == PlayerAction.None)
                            Execute(InputMap.Mouse(MouseTrigger.LeftClick));
                        else { _clickTimer.Stop(); _clickTimer.Start(); }   // wait to see if it's a double-click
                    }
                    e.Handled = true;
                    break;
                case MouseButton.Middle:
                    Execute(InputMap.Mouse(MouseTrigger.MiddleClick)); e.Handled = true; break;
                case MouseButton.XButton1:
                    Execute(InputMap.Mouse(MouseTrigger.XButton1)); e.Handled = true; break;
                case MouseButton.XButton2:
                    Execute(InputMap.Mouse(MouseTrigger.XButton2)); e.Handled = true; break;
            }
        }

        void Overlay_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) _maybeDrag = false;
            if (e.ChangedButton == MouseButton.Right && !IsOnUi(e.OriginalSource))
            {
                Execute(InputMap.Mouse(MouseTrigger.RightClick));
                e.Handled = true;
            }
        }

        void Overlay_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (IsInside(e.OriginalSource, PlaylistPanel)) return;   // let the list scroll
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            var trig = e.Delta > 0 ? (ctrl ? MouseTrigger.CtrlWheelUp : MouseTrigger.WheelUp)
                                   : (ctrl ? MouseTrigger.CtrlWheelDown : MouseTrigger.WheelDown);
            Execute(InputMap.Mouse(trig));
            e.Handled = true;
        }

        void Overlay_MouseMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(OverlayRoot);
            if (_maybeDrag)
            {
                if (e.LeftButton != MouseButtonState.Pressed) _maybeDrag = false;
                else if (_isFullscreen || WindowState != WindowState.Normal) _maybeDrag = false;
                else if (Math.Abs(p.X - _dragStart.X) > 6 || Math.Abs(p.Y - _dragStart.Y) > 6)
                {
                    _maybeDrag = false;
                    _clickTimer.Stop();          // it was a drag, not a click
                    NativeMethods.StartWindowDrag(this);
                    return;
                }
            }
            if (Math.Abs(p.X - _lastMousePos.X) < 1 && Math.Abs(p.Y - _lastMousePos.Y) < 1) return;
            _lastMousePos = p;
            _lastMouseMove = DateTime.Now;
            if (OverlayRoot.Cursor != null) OverlayRoot.Cursor = null;

            // Controls (and the big title) appear when the mouse comes near them,
            // or on any movement if the user chose that in Settings
            double h = OverlayRoot.ActualHeight;
            bool nearControls = p.Y >= h - ControlBar.ActualHeight - 70 || p.Y <= 90;
            if (S.ShowControlsMode == "AnyMove" || nearControls)
            {
                _lastActivity = DateTime.Now;
                if (!_controlsVisible) ShowControls();
            }

            // Mouse rests on the right edge (middle part only, so the window's close/minimize
            // buttons and the corners stay easy to reach) → show the playlist
            if (!_playlistVisible && !_mini && IsOnRightEdge(p)) ShowPlaylist(true);
        }

        void UpdateWindowButtons()
        {
            WinButtons.Visibility = _isFullscreen || _mini || S.WindowFrame == "Borderless" ? Visibility.Visible : Visibility.Collapsed;
            bool big = _isFullscreen || WindowState == WindowState.Maximized;
            WinMaxBtn.Content = big ? "\uE923" : "\uE922";
            WinMaxBtn.ToolTip = Loc.L(_isFullscreen ? "ExitFullscreenTip" : big ? "WinRestore" : "WinMaximize");
            if (_mp != null) UpdateTopBar(IsActiveState(_mp.State) || _opening || _imageMode);
        }

        void WinMin_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        void WinMax_Click(object sender, RoutedEventArgs e)
        {
            if (_isFullscreen) ExitFullscreen();
            else if (_mini) ExitMini();
            else WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            UpdateWindowButtons();
        }

        void WinClose_Click(object sender, RoutedEventArgs e) => Close();

        bool IsOnRightEdge(Point p)
        {
            double w = OverlayRoot.ActualWidth, h = OverlayRoot.ActualHeight;
            double top = 100, bottom = h - ControlBar.ActualHeight - 20;
            return p.X >= w - 16 && p.Y > top && p.Y < bottom;
        }

        // =====================================================================
        //  UI refresh
        // =====================================================================

        void UiTick(object sender, EventArgs e)
        {
            _tick++;
            var st = _mp.State;

            if (_opening && (st == VLCState.Playing || st == VLCState.Paused || st == VLCState.Error || st == VLCState.Ended
                             || (DateTime.Now - _playStarted).TotalSeconds > 10))
                _opening = false;

            if (st != _lastState)
            {
                _lastState = st;
                if (st == VLCState.Playing) { PushVolume(); _consecutiveErrors = 0; }
                RefreshVisualState();
            }

            long len = _mp.Length, t = _mp.Time;
            WatchDamagedFile(st, len, t);

            if (_pendingResumeMs > 0 && st == VLCState.Playing && len > 0 && _mp.IsSeekable)
            {
                long resumeAt = _pendingResumeMs;
                _pendingResumeMs = 0;
                if (resumeAt < len - 5000) SeekTo(resumeAt);   // same path as a manual jump (no bar flicker)
            }

            if (_userSeeking && Mouse.LeftButton == MouseButtonState.Released)
            {
                _userSeeking = false;
                SeekTo((long)SeekBar.Value);
            }

            // A jump is finished when libVLC reports a time near the target (or after 2 s at the latest)
            bool jumping = false;
            if (_seekTarget >= 0)
            {
                if (Math.Abs(t - _seekTarget) < 1500 || (DateTime.Now - _seekAt).TotalSeconds > 2) _seekTarget = -1;
                else jumping = true;
            }

            if (!_userSeeking && !jumping && (st == VLCState.Playing || st == VLCState.Paused))
            {
                if (len > 0)
                {
                    if (Math.Abs(SeekBar.Maximum - len) > 0.5) SeekBar.Maximum = len;
                    SeekBar.Value = Math.Min(Math.Max(t, 0), len);
                }
                UpdateTimeText(t, len);
            }

            if (!_videoChecked && st == VLCState.Playing && t > 0)
            {
                _videoChecked = true;
                PushVolume();   // make sure the saved volume is applied to the new audio output
                bool hv = _mp.VideoTrackCount > 0;
                if (hv != _hasVideo) { _hasVideo = hv; if (hv) _visualizing = false; RefreshVisualState(); }
                if (!_hasVideo) LoadAudioInfo();
            }
            else if (!_hasVideo && AudioArt.Source == null && st == VLCState.Playing && _tick % 8 == 0 && _audioInfoTries < 10)
            {
                _audioInfoTries++;
                LoadAudioInfo();
            }

            ApplyTopmost();

            if (_tick % 20 == 0) SaveCurrentResume();     // every 5 s
            if (_tick % 120 == 0) ResumeStore.Save();     // every 30 s

            // ----- Auto-hide: controls + title disappear shortly after the mouse leaves them -----
            var now = DateTime.Now;
            bool overUi = ControlBar.IsMouseOver || (_playlistVisible && PlaylistPanel.IsMouseOver) || CapturesPanel.IsMouseOver
                          || UpdateBanner.IsMouseOver || _menuOpen || _userSeeking || _dialogOpen;
            if (overUi) _lastActivity = now;
            bool contentShowing = (st == VLCState.Playing && (_hasVideo || _visualizing)) || (_imageMode && !_slidePaused);
            bool wantControls = _mini || !contentShowing || (now - _lastActivity).TotalSeconds < S.AutoHideSeconds;
            if (wantControls && !_controlsVisible) ShowControls();
            else if (!wantControls && _controlsVisible) HideControls();

            bool hideCursor = contentShowing && !overUi && (now - _lastMouseMove).TotalSeconds > Math.Max(1.5, S.AutoHideSeconds);
            var cursor = hideCursor ? Cursors.None : null;
            if (OverlayRoot.Cursor != cursor) OverlayRoot.Cursor = cursor;

            // The playlist opened from the right edge closes shortly after the mouse leaves it
            if (_playlistVisible && PlaylistPanel.IsMouseOver) _lastOverPlaylist = now;
            if (_playlistVisible && _playlistByHover && !S.PlaylistPinned && !PlaylistPanel.IsMouseOver && !_menuOpen && !_dialogOpen
                && (now - _lastOverPlaylist).TotalSeconds > Math.Max(1, S.AutoHideSeconds))
                HidePlaylist();

            // Recording timer
            if (_recording)
            {
                if (st == VLCState.Playing || st == VLCState.Paused) _recLast = Math.Max(0, t);
                RecTimeText.Text = "REC " + Fmt(Math.Max(0, _recLast - _recStart), false);
            }
        }

        void RefreshVisualState()
        {
            if (!Ready) return;
            var st = _mp.State;
            bool active = IsActiveState(st) || _opening || _imageMode;
            WelcomePanel.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            AudioPanel.Visibility = active && !_hasVideo && !_imageMode && !_visualizing && !_mini ? Visibility.Visible : Visibility.Collapsed;
            bool playing = _imageMode ? !_slidePaused : st == VLCState.Playing;
            UpdateTopBar(active);
            PlayPauseButton.Content = playing ? GPause : GPlay;
            PlayPauseButton.ToolTip = Loc.L(playing ? "Pause" : "Play");
            if (!active)
            {
                SeekBar.Value = 0;
                UpdateTimeText(0, 0);
                if (!_controlsVisible) ShowControls();
                if (_current == null) { TitleText.Text = ""; Title = "Egypt.Player"; }
            }
            NativeMethods.KeepAwake(playing && (_hasVideo || _visualizing));
        }

        void LoadAudioInfo()
        {
            if (_media == null) return;
            try
            {
                string title = MediaFormats.FixArabic(_media.Meta(MetadataType.Title));
                string artist = MediaFormats.FixArabic(_media.Meta(MetadataType.Artist));
                string album = MediaFormats.FixArabic(_media.Meta(MetadataType.Album));
                string art = _media.Meta(MetadataType.ArtworkURL);
                AudioTitle.Text = string.IsNullOrWhiteSpace(title) ? _current?.Name : title;
                AudioArtist.Text = string.Join("  —  ", new[] { artist, album }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (_visualizing && S.ShowTopTitle)
                    TopTitleText.Text = string.Join("  —  ", new[] { AudioTitle.Text, artist }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (!string.IsNullOrEmpty(art) && Uri.TryCreate(art, UriKind.Absolute, out var uri) && uri.IsFile && File.Exists(uri.LocalPath))
                {
                    var bmp = new BitmapImage();
                    using (var fs = new FileStream(uri.LocalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = fs;
                        bmp.DecodePixelWidth = 460;
                        bmp.EndInit();
                    }
                    bmp.Freeze();
                    AudioArt.Source = bmp;
                    AudioIcon.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex) { AppPaths.Log(ex); }
        }

        static string Fmt(long ms, bool hours)
        {
            if (ms < 0) ms = 0;
            var ts = TimeSpan.FromMilliseconds(ms);
            return hours ? $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}"
                         : $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}";
        }

        void UpdateTimeText(long t, long len)
        {
            bool h = len >= 3600000 || t >= 3600000;
            if (len <= 0) { TimeText.Text = Fmt(t, h) + " / --:--"; if (t <= 0) TimeText.Text = "00:00 / 00:00"; return; }
            TimeText.Text = (_showRemaining ? "-" + Fmt(len - t, h) : Fmt(t, h)) + " / " + Fmt(len, h);
        }

        void ShowOsd(string text, bool force = false)
        {
            if (string.IsNullOrEmpty(text) || (!S.ShowOsd && !force)) return;
            OsdText.Text = text;
            Osd.BeginAnimation(OpacityProperty, null);
            Osd.Opacity = 1;
            _osdTimer.Stop();
            _osdTimer.Start();
        }

        static void Fade(UIElement el, double to, int ms) =>
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

        void HideControls()
        {
            _controlsVisible = false;
            Fade(ControlBar, 0, 250);
            Fade(TopBar, 0, 250);
            TopBar.IsHitTestVisible = false;
            ControlBar.IsHitTestVisible = false;
        }

        void ShowControls()
        {
            _controlsVisible = true;
            Fade(ControlBar, 1, 120);
            Fade(TopBar, 1, 120);
            TopBar.IsHitTestVisible = true;
            ControlBar.IsHitTestVisible = true;
        }

        void RefreshTexts()
        {
            Renumber();
            UpdateVolumeUi();
            UpdateRepeatShuffleUi();
            UpdatePinUi();
            RefreshVisualState();
        }

        // =====================================================================
        //  Playlist panel
        // =====================================================================

        void TogglePlaylist()
        {
            if (_playlistVisible) HidePlaylist(); else ShowPlaylist(false);
        }

        void ShowPlaylist(bool byHover)
        {
            _playlistByHover = byHover;
            if (_playlistVisible) return;
            _playlistVisible = true;
            PlaylistPanel.Visibility = Visibility.Visible;
            var anim = new DoubleAnimation(PlaylistPanel.Width, 0, TimeSpan.FromMilliseconds(180))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            PlaylistTransform.BeginAnimation(TranslateTransform.XProperty, anim);
            if (_current != null) PlaylistList.ScrollIntoView(_current);
        }

        void HidePlaylist()
        {
            if (!_playlistVisible) return;
            _playlistVisible = false;
            var anim = new DoubleAnimation(0, PlaylistPanel.Width, TimeSpan.FromMilliseconds(160))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            anim.Completed += (s, e) => { if (!_playlistVisible) PlaylistPanel.Visibility = Visibility.Collapsed; };
            PlaylistTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        void UpdatePinUi()
        {
            if (S.PlaylistPinned) PinButton.SetResourceReference(ForegroundProperty, "AccentBrush");
            else PinButton.SetResourceReference(ForegroundProperty, "SubTextBrush");
        }

        void UpdateRepeatShuffleUi()
        {
            RepeatBtn.Content = S.RepeatMode == "One" ? GRepeatOne : GRepeatAll;
            RepeatBtn.SetResourceReference(ForegroundProperty, S.RepeatMode == "Off" ? "SubTextBrush" : "AccentBrush");
            RepeatBtn.ToolTip = Loc.L("Repeat" + S.RepeatMode);
            ShuffleBtn.SetResourceReference(ForegroundProperty, S.Shuffle ? "AccentBrush" : "SubTextBrush");
            ShuffleBtn.ToolTip = Loc.L(S.Shuffle ? "ShuffleOn" : "ShuffleOff");
        }

        void RemoveSelected()
        {
            var sel = PlaylistList.SelectedItems.Cast<PlaylistItem>().ToList();
            if (sel.Count == 0) return;
            bool removingCurrent = _current != null && sel.Contains(_current);
            // items that stay and were before the current one
            int keptBefore = _currentIndex < 0 ? 0 : Playlist.Take(_currentIndex).Count(x => !sel.Contains(x));
            foreach (var it in sel) Playlist.Remove(it);
            _history.Clear();
            _shufflePlayed.Clear();
            if (removingCurrent)
                _currentIndex = keptBefore - 1;   // keep playing it; "Next" continues with what followed it
            else if (_current != null) _currentIndex = Playlist.IndexOf(_current);
            Renumber();
        }

        void ClearPlaylist()
        {
            if (!Ready) return;
            if (_recording) FinishRecording();
            ExitImageMode();
            SaveCurrentResume();
            ResumeStore.Save();
            _opening = false;
            StopAsync(_mp);
            Playlist.Clear();
            _history.Clear();
            _shufflePlayed.Clear();
            _current = null;
            _currentIndex = -1;
            Renumber();
            RefreshVisualState();
        }

        // =====================================================================
        //  Dialogs / menu
        // =====================================================================

        void ShowOpenFileDialog(bool append)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = MediaFormats.DialogFilter(), Title = Loc.L("OpenFile") };
            bool? ok;
            _dialogOpen = true;
            try { ok = dlg.ShowDialog(this); } finally { _dialogOpen = false; }
            if (ok == true) OpenPaths(dlg.FileNames, append);
        }

        void ShowOpenFolderDialog(bool append)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.L("OpenFolder") };
            bool? ok;
            _dialogOpen = true;
            try { ok = dlg.ShowDialog(this); } finally { _dialogOpen = false; }
            if (ok == true) OpenPaths(new[] { dlg.FolderName }, append);
        }

        void OpenSettings()
        {
            if (!Ready) return;
            _subStyleKey = EngineKey();
            int boostBefore = S.BoostLevel;
            var w = new SettingsWindow(_libVLC.Version) { Owner = this };
            _dialogOpen = true;
            bool? r;
            try { r = w.ShowDialog(); } finally { _dialogOpen = false; }
            if (r == true)
            {
                TvShare.Apply(S);
                if (S.BoostLevel != boostBefore) DropVisualEngines();   // songs get the new sound on their next start
                if (EngineKey() != _subStyleKey) ReapplySubtitleStyle();
                InputMap.Rebuild();
                _ = PrewarmVisualAsync();
                ApplyFrameStyle();
                ApplyButtonVisibility();
                UpdateWindowButtons();
                RefreshTexts();
            }
            if (w.InstallerStarted) Close();
            RefreshResumeBadges();
        }

        /// <summary>
        /// New subtitle look: start a fresh engine with it (libVLC reads the look only when its engine starts)
        /// and continue the current video on it from the same second, with the same subtitle.
        /// </summary>
        async void ReapplySubtitleStyle()
        {
            if (!Ready || _rebuildingEngine) return;
            _rebuildingEngine = true;
            try
            {
                bool resume = _current != null && !_imageMode && _mp == _mpMain && IsActiveState(_mp.State);
                long at = resume ? Math.Max(1, _mp.Time) : 0;
                var arr = MainEngineOptions().ToArray();
                LibVLC lib;
                try { lib = await Task.Run(() => new LibVLC(arr)); }
                catch (Exception ex) { AppPaths.Log(ex); return; }

                var oldLib = _libVLC;
                var oldPlayer = _mpMain;
                HideSeekPreview();
                _preview?.Dispose();          // it decodes with the old engine
                _preview = null;
                _libVLC = lib;
                _mpMain = CreatePlayer(lib);
                if (_mp == oldPlayer)
                {
                    _mp = _mpMain;
                    VideoView.MediaPlayer = _mpMain;
                    PushVolume();
                }
                _ = OnEngine(() =>
                {
                    try { oldPlayer.Stop(); } catch { }
                    try { oldPlayer.Dispose(); } catch { }
                });
                // the old engine goes away a little later, when nothing (scene preview, clip saving) can still use it
                _ = Task.Run(async () => { await Task.Delay(30000); try { oldLib.Dispose(); } catch { } });

                if (resume)
                {
                    _restartAtMs = at;
                    PlayIndex(_currentIndex, false);   // the remembered subtitle is added again by PlayIndex
                }
            }
            finally { _rebuildingEngine = false; }
        }

        void LoadSubtitleFile(string file, bool osd)
        {
            if (_current == null || string.IsNullOrEmpty(file)) return;
            if (!IsActiveState(_mp.State)) PlayIndex(_currentIndex, false);
            _mp.AddSlave(MediaSlaveType.Subtitle, MediaFormats.ToFileUri(file), true);
            _subFile = file;
            SubtitleMemory.Set(_current.FullPath, file);   // next time this video opens with it
            if (osd) ShowOsd(Loc.L("SubLoaded"));
        }

        void TakeScreenshot()
        {
            if (!Ready) return;
            if (_imageMode || !_hasVideo || _current == null || !IsActiveState(_mp.State)) return;
            var dir = S.CaptureDir;
            var name = Path.GetFileNameWithoutExtension(_current.Name);
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var at = Fmt(Math.Max(0, _mp.Time), true).Replace(':', '.');
            var file = Path.Combine(dir, $"{name} [{at}] {DateTime.Now:HHmmss}.png");
            if (_mp.TakeSnapshot(0, file, 0, 0))
                new CaptureCard(CapturesPanel, this, true, Path.GetFileName(file)).SetDone(file, Loc.L("ScreenshotSaved"));
        }

        MenuItem MI(string header, PlayerAction a)
        {
            var mi = new MenuItem { Header = header, InputGestureText = InputMap.DisplayFor(a) };
            mi.Click += (s, e) => Execute(a);
            return mi;
        }

        void ShowContextMenu()
        {
            if (!Ready) return;
            var m = new ContextMenu
            {
                FlowDirection = Loc.Instance.FlowDirection,
                PlacementTarget = OverlayRoot,
                Placement = PlacementMode.MousePoint,
            };
            bool active = IsActiveState(_mp.State);

            m.Items.Add(MI(Loc.L("OpenFile"), PlayerAction.OpenFile));
            m.Items.Add(MI(Loc.L("OpenFolder"), PlayerAction.OpenFolder));
            m.Items.Add(new Separator());
            m.Items.Add(MI(Loc.L(_mp.State == VLCState.Playing ? "Pause" : "Play"), PlayerAction.PlayPause));
            m.Items.Add(MI(Loc.L("Stop"), PlayerAction.Stop));
            m.Items.Add(MI(Loc.L("Previous"), PlayerAction.Previous));
            m.Items.Add(MI(Loc.L("Next"), PlayerAction.Next));
            m.Items.Add(new Separator());

            // Audio tracks
            var audio = new MenuItem { Header = Loc.L("AudioTrack") };
            try
            {
                int cur = _mp.AudioTrack;
                foreach (var t in _mp.AudioTrackDescription)
                {
                    int id = t.Id;
                    var mi = new MenuItem { Header = id < 0 ? Loc.L("Default") + " / -" : t.Name, IsChecked = id == cur };
                    mi.Click += (s, e) => _mp.SetAudioTrack(id);
                    audio.Items.Add(mi);
                }
            }
            catch { }
            audio.IsEnabled = audio.Items.Count > 0;
            m.Items.Add(audio);

            // Volume boost (0 = original … 3 = maximum)
            var boost = new MenuItem { Header = Loc.L("BoostLabel") };
            for (int lvl = 0; lvl <= 3; lvl++)
            {
                int level = lvl;
                var mi = new MenuItem { Header = Loc.L("Boost" + level), IsChecked = S.BoostLevel == level };
                mi.Click += (s, e) => SetBoost(level);
                boost.Items.Add(mi);
            }
            m.Items.Add(boost);

            // Subtitles
            var subs = new MenuItem { Header = Loc.L("Subtitles") };
            try
            {
                int cur = _mp.Spu;
                foreach (var t in _mp.SpuDescription)
                {
                    int id = t.Id;
                    var mi = new MenuItem { Header = id < 0 ? "—" : t.Name, IsChecked = id == cur };
                    mi.Click += (s, e) => _mp.SetSpu(id);
                    subs.Items.Add(mi);
                }
            }
            catch { }
            if (subs.Items.Count > 0) subs.Items.Add(new Separator());
            var online = MI(Loc.L("SubSearch") + "…", PlayerAction.SearchSubtitles);
            online.IsEnabled = _current != null;
            subs.Items.Add(online);
            var load = new MenuItem { Header = Loc.L("LoadSubtitle"), IsEnabled = active };
            load.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = MediaFormats.SubtitleFilter(), Title = Loc.L("LoadSubtitle") };
                if (_current != null && !MediaFormats.IsUrl(_current.FullPath))
                    dlg.InitialDirectory = Path.GetDirectoryName(_current.FullPath);
                _dialogOpen = true;
                try { if (dlg.ShowDialog(this) == true) LoadSubtitleFile(dlg.FileName, false); }
                finally { _dialogOpen = false; }
            };
            subs.Items.Add(load);
            m.Items.Add(subs);

            // Speed
            var speed = new MenuItem { Header = Loc.L("Speed") };
            double rate = _mp.Rate;
            foreach (var r in Rates)
            {
                double rr = r;
                var label = rr.ToString("0.##", CultureInfo.InvariantCulture) + "x" + (rr == 1 ? "  (" + Loc.L("Normal") + ")" : "");
                var mi = new MenuItem { Header = label, IsChecked = Math.Abs(rate - rr) < 0.01 };
                mi.Click += (s, e) => SetSpeed(rr);
                speed.Items.Add(mi);
            }
            m.Items.Add(speed);

            // Aspect ratio
            var aspect = new MenuItem { Header = Loc.L("AspectRatio"), IsEnabled = active && _hasVideo };
            string curAr = _mp.AspectRatio ?? "";
            foreach (var ar in new[] { "", "16:9", "4:3", "21:9", "2.35:1", "16:10", "1:1" })
            {
                string a = ar;
                var mi = new MenuItem { Header = a == "" ? Loc.L("Default") : a, IsChecked = curAr == a };
                mi.Click += (s, e) => _mp.AspectRatio = a == "" ? null : a;
                aspect.Items.Add(mi);
            }
            m.Items.Add(aspect);

            m.Items.Add(new Separator());
            m.Items.Add(MI(Loc.L("Fullscreen"), PlayerAction.ToggleFullscreen));
            m.Items.Add(MI(Loc.L(_mini ? "MiniExit" : "MiniEnter"), PlayerAction.ToggleMini));
            m.Items.Add(MI(Loc.L("Playlist"), PlayerAction.TogglePlaylist));
            var onTop = new MenuItem { Header = Loc.L("OnTop") };
            foreach (var mode in new[] { "Never", "Playing", "Always" })
            {
                string md = mode;
                var mi = new MenuItem { Header = Loc.L("OnTop_" + md), IsChecked = S.OnTopMode == md };
                mi.Click += (s, e) => SetOnTop(md);
                onTop.Items.Add(mi);
            }
            m.Items.Add(onTop);
            var shot = MI(Loc.L("Screenshot"), PlayerAction.Screenshot);
            shot.IsEnabled = active && _hasVideo && !_imageMode;
            m.Items.Add(shot);
            var rec = MI(Loc.L(_recording ? "RecStop" : "RecordTip"), PlayerAction.RecordClip);
            rec.IsEnabled = (active && _hasVideo && !_imageMode) || _recording;
            m.Items.Add(rec);
            m.Items.Add(new Separator());
            m.Items.Add(MI(Loc.L("Settings"), PlayerAction.Settings));
            m.Items.Add(MI(Loc.L("Exit"), PlayerAction.Exit));

            m.Opened += (s, e) => _menuOpen = true;
            m.Closed += (s, e) => _menuOpen = false;
            m.IsOpen = true;
        }

        // =====================================================================
        //  Big title at the top
        // =====================================================================

        void UpdateTopBar(bool active)
        {
            bool showTitle = S.ShowTopTitle && active && _current != null && !_mini;
            bool needButtons = _isFullscreen || _mini || S.WindowFrame == "Borderless";   // no title bar in these modes
            TopBar.Visibility = showTitle || needButtons ? Visibility.Visible : Visibility.Collapsed;
            TopTitleText.Visibility = showTitle ? Visibility.Visible : Visibility.Hidden;
            if (!showTitle) return;
            TopTitleText.FontSize = S.TitleFontSize;
            TopTitleText.Text = MediaFormats.IsUrl(_current.FullPath) ? _current.Name : Path.GetFileNameWithoutExtension(_current.Name);
        }

        // =====================================================================
        //  Pictures & slideshow
        // =====================================================================

        void ShowImage(string path)
        {
            if (IsActiveState(_mp.State) || _opening) { _opening = false; StopAsync(_mp); }
            _imageMode = true;
            _hasVideo = true;
            ImagePanel.Visibility = Visibility.Visible;
            try { ImageView.Source = LoadImage(path); }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                ImageView.Source = null;
                ShowOsd(Loc.F("PlayError", _current.Name), true);
            }
            TitleText.Text = _current.Name;
            Title = _current.Name + "  —  Egypt.Player";
            SeekBar.Value = 0;
            TimeText.Text = $"{_currentIndex + 1} / {Playlist.Count}";
            _lastActivity = DateTime.Now.AddSeconds(2);
            RestartSlideshow();
            RefreshVisualState();
        }

        void ExitImageMode()
        {
            if (!_imageMode) return;
            _imageMode = false;
            _slideTimer.Stop();
            ImagePanel.Visibility = Visibility.Collapsed;
            ImageView.Source = null;
        }

        void RestartSlideshow()
        {
            _slideTimer.Stop();
            if (!_imageMode || _slidePaused || Playlist.Count < 2) return;
            _slideTimer.Interval = TimeSpan.FromSeconds(S.SlideshowSeconds);
            _slideTimer.Start();
        }

        /// <summary>Loads a photo, limits huge ones to 4K and turns phone photos the right way up.</summary>
        static BitmapSource LoadImage(string path)
        {
            int rotate = 0, pixelWidth = 0;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var f = dec.Frames[0];
                pixelWidth = f.PixelWidth;
                if (f.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is ushort o)
                    rotate = o == 3 ? 180 : o == 6 ? 90 : o == 8 ? 270 : 0;
            }
            catch { /* no metadata – fine */ }

            var bmp = new BitmapImage();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;     // read now, the file can be closed after
                bmp.StreamSource = stream;
                if (pixelWidth > 3840) bmp.DecodePixelWidth = 3840;
                bmp.EndInit();
            }
            bmp.Freeze();
            if (rotate == 0) return bmp;
            var tb = new TransformedBitmap(bmp, new RotateTransform(rotate));
            tb.Freeze();
            return tb;
        }

        // =====================================================================
        //  Recording a clip
        // =====================================================================

        void ToggleRecord()
        {
            if (!Ready) return;
            if (_recording) { FinishRecording(); return; }
            if (_imageMode || _current == null || !_hasVideo || !IsActiveState(_mp.State) || !_mp.IsSeekable)
            {
                ShowOsd(Loc.L("RecNotAvailable"), true);
                return;
            }
            _recording = true;
            _recPath = _current.FullPath;
            _recStart = Math.Max(0, _mp.Time);
            _recLast = _recStart;
            RecTimeText.Text = "REC 00:00";
            RecBadge.Visibility = Visibility.Visible;
            RecBtn.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30));
            ShowOsd(Loc.L("RecStarted"), true);
        }

        void FinishRecording()
        {
            if (!_recording) return;
            _recording = false;
            RecBadge.Visibility = Visibility.Collapsed;
            RecBtn.ClearValue(ForegroundProperty);
            long a = _recStart, b = _recLast;
            if (_current != null && _current.FullPath == _recPath && IsActiveState(_mp.State)) b = Math.Max(b, _mp.Time);
            if (b < a) (a, b) = (b, a);
            if (b - a < 1000) { ShowOsd(Loc.L("RecTooShort"), true); return; }
            _ = SaveClipAsync(_recPath, a, b);
        }

        async Task SaveClipAsync(string source, long a, long b)
        {
            var card = new CaptureCard(CapturesPanel, this, false, Loc.L("RecSaving"));
            bool h = b >= 3600000;
            card.SetWorking(Fmt(a, h) + "  →  " + Fmt(b, h));
            try
            {
                var file = await ClipRecorder.SaveAsync(_libVLC, source, a, b, S.CaptureDir);
                card.SetDone(file, Loc.F("RecSaved", Fmt(b - a, false)));
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                card.SetError(Loc.F("RecFailed", ex.Message));
            }
        }

        // =====================================================================
        //  Mini player (small window with just the controls — handy for music)
        // =====================================================================

        void ToggleMini() { if (_mini) ExitMini(); else EnterMini(); }

        void EnterMini()
        {
            if (_mini) return;
            if (_isFullscreen) ExitFullscreen();
            _preMiniState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            _preMiniBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _preMiniStyle = WindowStyle;
            _preMinW = MinWidth; _preMinH = MinHeight;
            _mini = true;
            HidePlaylist();

            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            MinWidth = 380; MinHeight = 120;
            bool audio = _current != null && (MediaFormats.IsAudio(_current.FullPath) && !_visualizing);
            Width = 660;
            Height = audio ? 140 : 380;
            var wa = NativeMethods.WorkArea(this) ?? SystemParameters.WorkArea;
            Left = wa.Right - Width - 16;
            Top = wa.Bottom - Height - 16;

            MiniBtn.Content = "\uE92D";
            ApplyButtonVisibility();
            UpdateWindowButtons();
            ApplyTopmost();
            ShowControls();
            RefreshVisualState();
        }

        void ExitMini()
        {
            if (!_mini) return;
            _mini = false;
            WindowStyle = _preMiniStyle;
            MinWidth = _preMinW; MinHeight = _preMinH;
            if (!_preMiniBounds.IsEmpty && _preMiniBounds.Width > 0 && !double.IsInfinity(_preMiniBounds.Width))
            {
                Left = _preMiniBounds.Left; Top = _preMiniBounds.Top; Width = _preMiniBounds.Width; Height = _preMiniBounds.Height;
            }
            if (_preMiniState == WindowState.Maximized) WindowState = WindowState.Maximized;
            MiniBtn.Content = "\uE92C";
            ApplyFrameStyle();
            ApplyButtonVisibility();
            UpdateWindowButtons();
            ApplyTopmost();
            RefreshVisualState();
        }

        // =====================================================================
        //  Always on top / online subtitles
        // =====================================================================

        void ApplyTopmost()
        {
            if (!Ready) return;
            // In full screen the player must be above the Windows taskbar — but only while it is the
            // active app (the video overlay window counts), so Alt+Tab to other programs still works.
            bool appActive = false;
            foreach (Window w in Application.Current.Windows) if (w.IsActive) { appActive = true; break; }
            bool want = (_isFullscreen && appActive)
                        || (_mini && S.MiniOnTop)
                        || S.OnTopMode == "Always"
                        || (S.OnTopMode == "Playing" && _mp.State == VLCState.Playing);
            if (Topmost != want) Topmost = want;
        }

        void SetOnTop(string mode)
        {
            S.OnTopMode = mode;
            ApplyTopmost();
            ShowOsd(Loc.F("OnTopOsd", Loc.L("OnTop_" + mode)));
        }

        void CycleOnTop() =>
            SetOnTop(S.OnTopMode == "Playing" ? "Always" : S.OnTopMode == "Always" ? "Never" : "Playing");

        void OpenSubtitleSearch()
        {
            if (_current == null) { ShowOsd(Loc.L("SubNoVideo")); return; }
            var w = new SubtitleWindow(_current.FullPath, _current.Name) { Owner = this };
            bool? ok;
            _dialogOpen = true;
            try { ok = w.ShowDialog(); } finally { _dialogOpen = false; }
            if (ok == true && !string.IsNullOrEmpty(w.DownloadedPath))
            {
                LoadSubtitleFile(w.DownloadedPath, true);
            }
        }

        // =====================================================================
        //  Updates
        // =====================================================================

        async Task CheckUpdatesInBackground(int delayMs)
        {
            try
            {
                if (!S.AutoCheckUpdates || !AppInfo.CanUpdate || _pendingUpdate != null) return;
                if (delayMs > 0) await Task.Delay(delayMs);
                var info = await UpdateService.CheckAsync();
                S.LastUpdateCheck = DateTime.Now;
                if (info == null || info.VersionText == S.SkippedVersion) return;
                _pendingUpdate = info;
                UpdateBannerText.Text = Loc.F("UpdAvailable", info.VersionText);
                UpdateBanner.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { AppPaths.Log(ex); }   // offline etc. — try again next start
        }

        void UpdateBanner_Click(object sender, RoutedEventArgs e)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            if (_pendingUpdate == null) return;
            if (_isFullscreen) ExitFullscreen();
            var w = new UpdateWindow(_pendingUpdate) { Owner = this };
            _dialogOpen = true;
            try { w.ShowDialog(); } finally { _dialogOpen = false; }
            if (w.InstallerStarted) Close();
        }

        void UpdateBannerClose_Click(object sender, RoutedEventArgs e) => UpdateBanner.Visibility = Visibility.Collapsed;

        // =====================================================================
        //  Window placement
        // =====================================================================

        void RestorePlacement()
        {
            var wa = SystemParameters.WorkArea;
            switch (S.StartupSize)
            {
                case "Maximized":
                    WindowState = WindowState.Maximized;
                    break;
                case "Fullscreen":
                    _startFullscreen = true;
                    break;
                case "Half":
                    Width = Math.Max(MinWidth, wa.Width / 2);
                    Height = Math.Max(MinHeight, wa.Height / 2);
                    WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    break;
                case "Custom":
                    Width = Math.Clamp(S.CustomWidth, MinWidth, Math.Max(MinWidth, wa.Width));
                    Height = Math.Clamp(S.CustomHeight, MinHeight, Math.Max(MinHeight, wa.Height));
                    WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    break;
                default:
                    RestoreLastPlacement();
                    break;
            }
            ApplyFrameStyle();
        }

        /// <summary>Normal window frame, or compact (no title bar).</summary>
        void ApplyFrameStyle()
        {
            var style = S.WindowFrame == "Borderless" ? WindowStyle.None : WindowStyle.SingleBorderWindow;
            if (_isFullscreen) { _prevStyle = style; _prevResize = ResizeMode.CanResize; return; }
            if (_mini) { _preMiniStyle = style; return; }
            WindowStyle = style;
            ResizeMode = ResizeMode.CanResize;
        }

        /// <summary>Shows only the control-bar buttons the user wants; drops less important ones on narrow windows.</summary>
        void ApplyButtonVisibility()
        {
            var hidden = S.HiddenButtons ?? new List<string>();
            double w = ActualWidth > 0 ? ActualWidth : Width;
            bool narrow = w < 900, tiny = w < 720;
            void Set(UIElement el, bool show) => el.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

            Set(PrevBtn, !hidden.Contains("Previous"));
            // «10 10» live in the empty middle of the bar: shown when the window is wide (full screen / maximized)
            bool wide = w >= 1000 && !_mini;
            Set(SkipPanel, !hidden.Contains("SkipButtons") && wide);
            UpdateSkipButtons();
            Set(StopBtn, !hidden.Contains("Stop"));
            Set(NextBtn, !hidden.Contains("Next"));
            Set(MuteButton, !hidden.Contains("Mute"));
            Set(VolDownBtn, !hidden.Contains("VolumeButtons") && !tiny);
            Set(VolUpBtn, !hidden.Contains("VolumeButtons") && !tiny);
            Set(VolumeSlider, !hidden.Contains("VolumeSlider") && !tiny);
            Set(VolumeText, !hidden.Contains("VolumeSlider") && !narrow);
            Set(TimeText, !hidden.Contains("Time"));
            Set(TitleText, !hidden.Contains("Title") && !narrow && SkipPanel.Visibility != Visibility.Visible);
            Set(OpenBtn, !hidden.Contains("OpenFile"));
            Set(SubBtn, !hidden.Contains("Subtitles"));
            Set(ShotBtn, !hidden.Contains("Screenshot") && !tiny);
            Set(RecBtn, !hidden.Contains("Record") && !tiny);
            Set(PlaylistBtn, !hidden.Contains("Playlist"));
            Set(SettingsBtn, !hidden.Contains("Settings"));
            Set(FullscreenButton, !hidden.Contains("Fullscreen"));
            Set(MiniBtn, !hidden.Contains("Mini"));
            if (_mini)
            {
                Set(SubBtn, false); Set(OpenBtn, false); Set(SettingsBtn, false); Set(StopBtn, false);
                Set(ShotBtn, false); Set(RecBtn, false); Set(VolDownBtn, false); Set(VolUpBtn, false); Set(VolumeText, false);
                Set(TitleText, !hidden.Contains("Title"));
                Set(VolumeSlider, !hidden.Contains("VolumeSlider"));
            }
        }

        void RestoreLastPlacement()
        {
            if (S.WinWidth >= 400 && S.WinHeight >= 300)
            {
                var r = new Rect(S.WinLeft, S.WinTop, S.WinWidth, S.WinHeight);
                var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                  SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                Width = S.WinWidth;
                Height = S.WinHeight;
                if (vs.IntersectsWith(r))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = S.WinLeft;
                    Top = S.WinTop;
                }
            }
            if (S.WinMaximized) WindowState = WindowState.Maximized;
        }

        void SavePlacement()
        {
            var r = _mini ? _preMiniBounds : _isFullscreen ? _prevBounds : WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (!r.IsEmpty && r.Width > 0 && !double.IsInfinity(r.Width))
            {
                S.WinLeft = r.Left; S.WinTop = r.Top; S.WinWidth = r.Width; S.WinHeight = r.Height;
            }
            S.WinMaximized = _mini ? _preMiniState == WindowState.Maximized
                           : _isFullscreen ? _prevState == WindowState.Maximized
                           : WindowState == WindowState.Maximized;
        }

        // =====================================================================
        //  Event handlers (XAML)
        // =====================================================================

        void OpenFile_Click(object sender, RoutedEventArgs e) => ShowOpenFileDialog(false);
        void OpenFolder_Click(object sender, RoutedEventArgs e) => ShowOpenFolderDialog(false);
        void PlayPause_Click(object sender, RoutedEventArgs e) => PlayPause();
        void Stop_Click(object sender, RoutedEventArgs e) => StopPlayback();
        void Prev_Click(object sender, RoutedEventArgs e) => PreviousFile();
        void Next_Click(object sender, RoutedEventArgs e) => NextFile();
        void Mute_Click(object sender, RoutedEventArgs e) => ToggleMute();
        void VolUp_Click(object sender, RoutedEventArgs e) => SetVolume(_volume + S.VolumeStep);
        void VolDown_Click(object sender, RoutedEventArgs e) => SetVolume(_volume - S.VolumeStep);
        void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

        // ---------------------------------------------------------------- skip buttons (−N / +N seconds)
        void SkipBack_Click(object sender, RoutedEventArgs e) => Seek(-S.SkipSeconds);
        void SkipFwd_Click(object sender, RoutedEventArgs e) => Seek(S.SkipSeconds);

        int _skipIconFor = -1;

        /// <summary>Round arrow with the number of seconds inside (like YouTube): ↺ back, ↻ forward.</summary>
        static UIElement SkipIcon(int seconds, bool forward)
        {
            var g = new Grid { Width = 34, Height = 34 };
            var arc = new System.Windows.Shapes.Path
            {
                StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse(forward
                    ? "M 26.5,11.5 A 11,11 0 1 1 17,6 M 13,2.2 L 17,6 L 13,9.8"
                    : "M 7.5,11.5 A 11,11 0 1 0 17,6 M 21,2.2 L 17,6 L 21,9.8"),
            };
            arc.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextBrush");
            g.Children.Add(arc);
            var num = new TextBlock
            {
                Text = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = seconds >= 100 ? 8.5 : 10.5,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
            };
            num.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            g.Children.Add(num);
            return g;
        }

        void UpdateSkipButtons()
        {
            int n = S.SkipSeconds;
            if (_skipIconFor == n && SkipBackBtn.Content != null) return;
            _skipIconFor = n;
            SkipBackBtn.Content = SkipIcon(n, false);
            SkipFwdBtn.Content = SkipIcon(n, true);
            SkipBackBtn.ToolTip = Loc.F("SkipBackTip", n);
            SkipFwdBtn.ToolTip = Loc.F("SkipFwdTip", n);
        }

        // ---------------------------------------------------------------- scene preview on the seek bar
        void SeekBar_HoverMove(object sender, MouseEventArgs e)
        {
            if (!Ready || _imageMode || _current == null || SeekBar.Maximum <= 1 || !IsActiveState(_mp.State)) { HideSeekPreview(); return; }
            var p = e.GetPosition(SeekBar);
            double usable = Math.Max(1, SeekBar.ActualWidth - 12);              // the round thumb takes ~6 px each side
            double frac = Math.Clamp((p.X - 6) / usable, 0, 1);
            long t = (long)(frac * SeekBar.Maximum);
            SeekPreviewTime.Text = Fmt(t, SeekBar.Maximum >= 3600000);

            bool pictures = S.SeekPreview && _hasVideo && !MediaFormats.IsUrl(_current.FullPath) && !MediaFormats.IsAudio(_current.FullPath);
            if (pictures)
            {
                try
                {
                    double shown = Math.Round(224 * Math.Clamp(S.SeekPreviewSize, 30, 200) / 100.0);
                    if (Math.Abs(SeekPreviewImage.Width - shown) > 0.5) SeekPreviewImage.Width = shown;
                    var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                    int decodeWidth = (int)Math.Min(480, Math.Round(shown * dpi));
                    if (_preview != null && _preview.DecodeWidth != decodeWidth) { _preview.Dispose(); _preview = null; }
                    _preview ??= new SeekPreview(_libVLC, Dispatcher, decodeWidth, bmp =>
                    {
                        if (SeekPreviewBox.Visibility != Visibility.Visible) return;
                        SeekPreviewImage.Source = bmp;
                        SeekPreviewImage.Visibility = Visibility.Visible;
                    });
                    if (_preview.Path == null || !string.Equals(_preview.Path, _current.FullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        SeekPreviewImage.Source = null;
                        SeekPreviewImage.Visibility = Visibility.Collapsed;
                        _preview.Open(_current.FullPath);
                    }
                    _preview.Request(t);
                }
                catch (Exception ex) { AppPaths.Log(ex); }
            }
            else SeekPreviewImage.Visibility = Visibility.Collapsed;

            SeekPreviewBox.Visibility = Visibility.Visible;
            SeekPreviewBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = SeekPreviewBox.DesiredSize;
            var at = SeekBar.TranslatePoint(new Point(p.X, 0), PreviewCanvas);
            double left = Math.Clamp(at.X - size.Width / 2, 4, Math.Max(4, PreviewCanvas.ActualWidth - size.Width - 4));
            Canvas.SetLeft(SeekPreviewBox, left);
            Canvas.SetTop(SeekPreviewBox, Math.Max(4, at.Y - size.Height - 8));
        }

        void SeekBar_HoverLeave(object sender, MouseEventArgs e) => HideSeekPreview();

        void HideSeekPreview()
        {
            if (SeekPreviewBox.Visibility != Visibility.Collapsed) SeekPreviewBox.Visibility = Visibility.Collapsed;
            _preview?.Idle();          // nothing is decoded while the mouse is away from the bar
        }
        void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
        void PlaylistToggle_Click(object sender, RoutedEventArgs e) => TogglePlaylist();
        void SubSearch_Click(object sender, RoutedEventArgs e) => OpenSubtitleSearch();
        void Screenshot_Click(object sender, RoutedEventArgs e) => TakeScreenshot();
        void Record_Click(object sender, RoutedEventArgs e) => ToggleRecord();
        void Mini_Click(object sender, RoutedEventArgs e) => ToggleMini();
        void AddFiles_Click(object sender, RoutedEventArgs e) => ShowOpenFileDialog(true);
        void AddFolder_Click(object sender, RoutedEventArgs e) => ShowOpenFolderDialog(true);
        void RemoveSelected_Click(object sender, RoutedEventArgs e) => RemoveSelected();
        void ClearPlaylist_Click(object sender, RoutedEventArgs e) => ClearPlaylist();

        void PlaylistClose_Click(object sender, RoutedEventArgs e)
        {
            S.PlaylistPinned = false;
            UpdatePinUi();
            HidePlaylist();
        }

        void Pin_Click(object sender, RoutedEventArgs e)
        {
            S.PlaylistPinned = !S.PlaylistPinned;
            _playlistByHover = false;
            UpdatePinUi();
        }

        void Shuffle_Click(object sender, RoutedEventArgs e)
        {
            S.Shuffle = !S.Shuffle;
            _shufflePlayed.Clear();
            if (_currentIndex >= 0) _shufflePlayed.Add(_currentIndex);
            UpdateRepeatShuffleUi();
            ShowOsd(Loc.L(S.Shuffle ? "ShuffleOn" : "ShuffleOff"));
        }

        void Repeat_Click(object sender, RoutedEventArgs e)
        {
            S.RepeatMode = S.RepeatMode == "Off" ? "All" : S.RepeatMode == "All" ? "One" : "Off";
            UpdateRepeatShuffleUi();
            ShowOsd(Loc.L("Repeat" + S.RepeatMode));
        }

        void LoadPlaylist_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = Loc.L("PlaylistFiles") + "|*.m3u;*.m3u8;*.pls|" + Loc.L("AllFiles") + "|*.*",
                Title = Loc.L("LoadPlaylist"),
            };
            bool? ok;
            _dialogOpen = true;
            try { ok = dlg.ShowDialog(this); } finally { _dialogOpen = false; }
            if (ok == true) OpenPaths(new[] { dlg.FileName }, false);
        }

        void SavePlaylist_Click(object sender, RoutedEventArgs e)
        {
            if (Playlist.Count == 0) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "M3U8|*.m3u8|M3U|*.m3u",
                FileName = "Egypt.Player playlist.m3u8",
                Title = Loc.L("SavePlaylist"),
            };
            bool? ok;
            _dialogOpen = true;
            try { ok = dlg.ShowDialog(this); } finally { _dialogOpen = false; }
            if (ok == true)
            {
                try { PlaylistIO.Save(dlg.FileName, Playlist.Select(p => p.FullPath)); }
                catch (Exception ex) { AppPaths.Log(ex); MessageBox.Show(ex.Message, "Egypt.Player"); }
            }
        }

        void Playlist_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not Visual src) return;
            if (ItemsControl.ContainerFromElement(PlaylistList, src) is ListBoxItem lbi && lbi.DataContext is PlaylistItem it)
            {
                PlayIndex(Playlist.IndexOf(it));
                e.Handled = true;
            }
        }

        void Time_Click(object sender, MouseButtonEventArgs e)
        {
            if (!Ready) return;
            _showRemaining = !_showRemaining;
            UpdateTimeText(_mp.Time, _mp.Length);
            e.Handled = true;
        }

        void Seek_PreviewDown(object sender, MouseButtonEventArgs e) => _userSeeking = true;

        void Seek_PreviewUp(object sender, MouseButtonEventArgs e)
        {
            if (!_userSeeking || !Ready) return;
            _userSeeking = false;
            if (_mp.Length > 0) SeekTo((long)SeekBar.Value);
        }

        void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_userSeeking || !IsLoaded || !Ready) return;
            UpdateTimeText((long)e.NewValue, _mp.Length);
            // live scrubbing while dragging
            if (_mp.IsSeekable && (DateTime.Now - _lastScrub).TotalMilliseconds > 200)
            {
                _lastScrub = DateTime.Now;
                _pendingResumeMs = 0;
                _seekTarget = (long)e.NewValue;
                _seekAt = DateTime.Now;
                _mp.Time = _seekTarget;
            }
        }

        void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingVolume || !IsLoaded) return;
            SetVolume((int)Math.Round(e.NewValue), false);
        }

        void Overlay_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void Overlay_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                OpenPaths(files, (e.KeyStates & DragDropKeyStates.ControlKey) != 0);
            e.Handled = true;
        }

        void Playlist_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) OpenPaths(files, true);
            e.Handled = true;
        }
    }
}
