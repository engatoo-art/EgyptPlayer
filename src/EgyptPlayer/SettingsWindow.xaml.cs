using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EgyptPlayer.Services;

namespace EgyptPlayer
{
    public class KeyRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void On(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

        public PlayerAction Action { get; init; }
        public string Name { get; init; }

        string _k1 = "", _k2 = "";
        public string Key1 { get => _k1; set { _k1 = value ?? ""; On(nameof(Key1)); On(nameof(Key1Display)); } }
        public string Key2 { get => _k2; set { _k2 = value ?? ""; On(nameof(Key2)); On(nameof(Key2Display)); } }
        public string Key1Display => Gesture.Display(_k1);
        public string Key2Display => Gesture.Display(_k2);
    }

    public class ActionOption
    {
        public PlayerAction Action { get; init; }
        public string Name { get; init; }
    }

    public class MouseRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public MouseTrigger Trigger { get; init; }
        public string Name { get; init; }
        public List<ActionOption> Options { get; init; }

        PlayerAction _a;
        public PlayerAction Action
        {
            get => _a;
            set { _a = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Action))); }
        }
    }

    public partial class SettingsWindow : Window
    {
        static AppSettings S => App.Settings;

        readonly ObservableCollection<KeyRow> _keyRows = new ObservableCollection<KeyRow>();
        readonly ObservableCollection<MouseRow> _mouseRows = new ObservableCollection<MouseRow>();
        string _theme, _accent;
        double _bar;
        bool _ready;
        bool _saved;

        static readonly int[] SeekSteps = { 1, 2, 3, 5, 10, 15, 20, 30 };
        static readonly int[] LongSeekSteps = { 20, 30, 60, 90, 120, 300, 600 };
        static readonly int[] SkipSteps = { 3, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 300 };
        static readonly int[] VolumeSteps = { 1, 2, 5, 10 };
        static readonly int[] AutoHideSteps = { 1, 2, 3, 4, 5, 8, 10, 15 };
        static readonly int[] TitleSizes = { 16, 18, 20, 24, 28, 32, 36, 44, 52 };
        static readonly int[] SlideSteps = { 1, 2, 3, 4, 5, 8, 10, 15, 20, 30, 60 };
        static readonly string[] BarButtons =
            { "Previous", "Stop", "SkipButtons", "Next", "Time", "Title", "Mute", "VolumeButtons", "VolumeSlider", "OpenFile", "Subtitles",
              "Screenshot", "Record", "Playlist", "Settings", "Mini", "Fullscreen" };
        readonly Dictionary<string, CheckBox> _buttonChecks = new Dictionary<string, CheckBox>();

        /// <summary>True when an update installer was started from the About page.</summary>
        public bool InstallerStarted { get; private set; }

        public SettingsWindow(string engineVersion)
        {
            InitializeComponent();
            Title = Loc.L("Settings") + "  —  Egypt.Player";
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            Closing += OnClosing;

            // General
            foreach (ComboBoxItem it in LangCombo.Items)
                if ((string)it.Tag == Loc.Instance.Lang) LangCombo.SelectedItem = it;
            foreach (ComboBoxItem it in OnTopCombo.Items)
                if ((string)it.Tag == S.OnTopMode) OnTopCombo.SelectedItem = it;
            if (OnTopCombo.SelectedItem == null) OnTopCombo.SelectedIndex = 0;
            ResumeChk.IsChecked = S.ResumePlayback;
            FolderChk.IsChecked = S.AutoFolderPlaylist;
            SingleChk.IsChecked = S.SingleInstance;
            HwChk.IsChecked = S.HardwareDecoding;
            RememberVolChk.IsChecked = S.RememberVolume;
            BoostCombo.ItemsSource = new[] { Loc.L("Boost0"), Loc.L("Boost1"), Loc.L("Boost2"), Loc.L("Boost3") };
            BoostCombo.SelectedIndex = Math.Clamp(S.BoostLevel, 0, 3);
            InitTvPage();
            FillCombo(SeekCombo, SeekSteps, S.SeekStep);
            FillCombo(LongSeekCombo, LongSeekSteps, S.LongSeekStep);
            FillCombo(SkipCombo, SkipSteps, S.SkipSeconds);
            PreviewSizeSlider.ValueChanged += (s, e) => PreviewSizeText.Text = (int)PreviewSizeSlider.Value + "%";
            PreviewSizeSlider.Value = Math.Clamp(S.SeekPreviewSize, 30, 200);
            PreviewSizeText.Text = (int)PreviewSizeSlider.Value + "%";
            SeekPreviewChk.IsChecked = S.SeekPreview;
            FillCombo(VolStepCombo, VolumeSteps, S.VolumeStep);

            // Window & controls
            SelectByTag(StartupCombo, S.StartupSize);
            CustomWBox.Text = S.CustomWidth.ToString();
            CustomHBox.Text = S.CustomHeight.ToString();
            SelectByTag(FrameCombo, S.WindowFrame);
            DragChk.IsChecked = S.DragToMove;
            OsdChk.IsChecked = S.ShowOsd;
            FillCombo(AutoHideCombo, AutoHideSteps, S.AutoHideSeconds);
            SelectByTag(ControlsModeCombo, S.ShowControlsMode);
            TopTitleChk.IsChecked = S.ShowTopTitle;
            SelectByTag(VisualCombo, S.AudioVisual);
            FillCombo(TitleSizeCombo, TitleSizes, S.TitleFontSize);
            FillCombo(SlideCombo, SlideSteps, S.SlideshowSeconds);
            CaptureFolderBox.Text = S.CaptureDir;
            foreach (var key in BarButtons)
            {
                var cb = new CheckBox { Content = Loc.L("Btn_" + key), Width = 230, IsChecked = !S.HiddenButtons.Contains(key) };
                _buttonChecks[key] = cb;
                ButtonsPanel.Children.Add(cb);
            }

            // Updates
            AutoUpdateChk.IsChecked = S.AutoCheckUpdates;
            if (!AppInfo.CanUpdate) UpdateStatus.Text = Loc.L("UpdNotConfigured");

            // Appearance
            _theme = S.Theme;
            _accent = S.Accent;
            _bar = S.BarOpacity;
            BarOpacitySlider.Value = _bar;
            AutoMiniChk.IsChecked = S.AutoMiniForAudio;
            MiniTopChk.IsChecked = S.MiniOnTop;
            BuildSwatches();
            HexBox.Text = _accent;
            HexBox.TextChanged += (s, e) =>
            {
                if (ThemeManager.TryParse(HexBox.Text, out var c)) HexPreview.Background = new SolidColorBrush(c);
            };
            if (ThemeManager.TryParse(_accent, out var c0)) HexPreview.Background = new SolidColorBrush(c0);

            // Subtitles
            BuildSubKeyRows();
            foreach (var l in SubtitleSearch.Languages)
            {
                var item = new ComboBoxItem { Content = l.Name, Tag = l.Code };
                SubLangCombo.Items.Add(item);
                if (l.Code == S.SubtitleLang) SubLangCombo.SelectedItem = item;
            }
            if (SubLangCombo.SelectedItem == null) SubLangCombo.SelectedIndex = 0;

            // subtitle look
            var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Where(n => !n.StartsWith("@", StringComparison.Ordinal))
                             .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            SubFontCombo.ItemsSource = fonts;
            SubFontCombo.Text = S.SubFont;
            FillCombo(SubSizeCombo, new[] { 50, 60, 70, 80, 90, 100, 110, 120, 140, 160, 180, 200, 250, 300 }, S.SubSize);
            foreach (var (key, val) in new[] { ("SubPosBottom", "Bottom"), ("SubPosMiddle", "Middle"), ("SubPosTop", "Top") })
            {
                var it = new ComboBoxItem { Content = Loc.L(key), Tag = val };
                SubPosCombo.Items.Add(it);
                if (val == S.SubPosition) SubPosCombo.SelectedItem = it;
            }
            if (SubPosCombo.SelectedItem == null) SubPosCombo.SelectedIndex = 0;
            SubBoldChk.IsChecked = S.SubBold;
            void Sample()
            {
                try { SubSample.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(SubFontCombo.Text) ? "Arial" : SubFontCombo.Text); } catch { }
                SubSample.FontSize = 20 * ((SubSizeCombo.SelectedItem as int?) ?? 100) / 100.0;
                SubSample.FontWeight = SubBoldChk.IsChecked == true ? FontWeights.Bold : FontWeights.Normal;
            }
            SubFontCombo.SelectionChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Sample));
            SubFontCombo.LostFocus += (s, e) => Sample();
            SubSizeCombo.SelectionChanged += (s, e) => Sample();
            SubBoldChk.Click += (s, e) => Sample();
            Sample();

            // Keyboard & mouse
            LoadKeyRows(S.KeyBindings);
            KeyList.ItemsSource = _keyRows;
            LoadMouseRows(S.MouseBindings);
            MouseList.ItemsSource = _mouseRows;

            // About
            VersionText.Text = Loc.F("Version", AppInfo.VersionText);
            EngineText.Text = Loc.F("Engine", engineVersion);

            Nav.SelectedIndex = 0;
            _ready = true;
        }

        static void FillCombo(ComboBox cb, int[] values, int current)
        {
            var list = values.ToList();
            if (!list.Contains(current)) { list.Add(current); list.Sort(); }
            cb.ItemsSource = list;
            cb.SelectedItem = current;
        }

        void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var tag = (Nav.SelectedItem as ListBoxItem)?.Tag as string ?? "General";
            PageGeneral.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
            PageAppearance.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
            PageInterface.Visibility = tag == "Interface" ? Visibility.Visible : Visibility.Collapsed;
            PageKeyboard.Visibility = tag == "Keyboard" ? Visibility.Visible : Visibility.Collapsed;
            PageMouse.Visibility = tag == "Mouse" ? Visibility.Visible : Visibility.Collapsed;
            PageAssoc.Visibility = tag == "Assoc" ? Visibility.Visible : Visibility.Collapsed;
            PageTv.Visibility = tag == "Tv" ? Visibility.Visible : Visibility.Collapsed;
            PageSubs.Visibility = tag == "Subs" ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------------- Appearance (live preview) ----------------

        void BuildSwatches()
        {
            ThemePanel.Children.Clear();
            foreach (var t in ThemeManager.Themes)
            {
                var id = t.Id;
                var inner = new Border
                {
                    Width = 128,
                    Height = 74,
                    CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(t.Bg),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, t.Text.R, t.Text.G, t.Text.B)),
                    BorderThickness = new Thickness(1),
                    Child = new Grid
                    {
                        Children =
                        {
                            new Border { Height = 18, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(t.Panel),
                                         CornerRadius = new CornerRadius(0, 0, 7, 7) },
                            new TextBlock { Text = Loc.L("Theme_" + t.Id), Foreground = new SolidColorBrush(t.Text), FontSize = 13,
                                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                            Margin = new Thickness(0, 0, 0, 14) },
                        }
                    }
                };
                var b = new Button { Style = (Style)FindResource("SwatchButton"), Content = inner, Tag = id == _theme ? "sel" : null };
                b.Click += (s, e) => { _theme = id; Preview(); };
                ThemePanel.Children.Add(b);
            }

            SkinPanel.Children.Clear();
            foreach (var sk in ThemeManager.Skins)
            {
                var skin = sk;
                var t = ThemeManager.Get(skin.Theme);
                ThemeManager.TryParse(skin.Accent, out var ac);
                var bar = new Border
                {
                    Height = 22, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 0, 7, 7),
                    Background = new SolidColorBrush(Color.FromArgb((byte)(skin.Bar * 255), t.Panel.R, t.Panel.G, t.Panel.B)),
                    Child = new Border { Height = 4, Margin = new Thickness(10, 0, 40, 0), CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(ac) },
                };
                var card = new Border
                {
                    Width = 128, Height = 74, CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(t.Bg),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, t.Text.R, t.Text.G, t.Text.B)), BorderThickness = new Thickness(1),
                    Child = new Grid
                    {
                        Children =
                        {
                            new TextBlock { Text = Loc.L("Skin_" + skin.Id), Foreground = new SolidColorBrush(ac), FontSize = 13, FontWeight = FontWeights.SemiBold,
                                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) },
                            bar,
                        }
                    }
                };
                bool sel = skin.Theme == _theme && string.Equals(skin.Accent, _accent, StringComparison.OrdinalIgnoreCase) && Math.Abs(skin.Bar - _bar) < 0.01;
                var b = new Button { Style = (Style)FindResource("SwatchButton"), Content = card, Tag = sel ? "sel" : null };
                b.Click += (s, e) =>
                {
                    _theme = skin.Theme; _accent = skin.Accent; _bar = skin.Bar;
                    _ready = false; BarOpacitySlider.Value = _bar; _ready = true;
                    HexBox.Text = _accent;
                    Preview();
                };
                SkinPanel.Children.Add(b);
            }

            AccentPanel.Children.Clear();
            foreach (var hex in ThemeManager.Accents)
            {
                var h = hex;
                ThemeManager.TryParse(h, out var col);
                var b = new Button
                {
                    Style = (Style)FindResource("SwatchButton"),
                    Content = new Ellipse { Width = 34, Height = 34, Fill = new SolidColorBrush(col) },
                    Tag = string.Equals(h, _accent, StringComparison.OrdinalIgnoreCase) ? "sel" : null,
                    ToolTip = h,
                };
                b.Click += (s, e) => { _accent = h; HexBox.Text = h; Preview(); };
                AccentPanel.Children.Add(b);
            }
        }

        void Preview()
        {
            ThemeManager.Apply(_theme, _accent, _bar);
            BuildSwatches();
        }

        void BarOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready) return;
            _bar = Math.Round(e.NewValue, 2);
            ThemeManager.Apply(_theme, _accent, _bar);
        }

        void ApplyHex_Click(object sender, RoutedEventArgs e)
        {
            if (!ThemeManager.TryParse(HexBox.Text, out var c)) return;
            _accent = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            HexBox.Text = _accent;
            Preview();
        }

        // ---------------- Keyboard ----------------

        void LoadKeyRows(Dictionary<string, List<string>> map)
        {
            _keyRows.Clear();
            foreach (PlayerAction a in Enum.GetValues(typeof(PlayerAction)))
            {
                if (a == PlayerAction.None) continue;
                map.TryGetValue(a.ToString(), out var keys);
                keys ??= new List<string>();
                _keyRows.Add(new KeyRow
                {
                    Action = a,
                    Name = Loc.L("Act_" + a),
                    Key1 = keys.Count > 0 ? keys[0] : "",
                    Key2 = keys.Count > 1 ? keys[1] : "",
                });
            }
        }

        void KeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var tb = (TextBox)sender;
            if (tb.DataContext is not KeyRow row) return;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            var mods = Keyboard.Modifiers;
            if (key == Key.Tab && mods == ModifierKeys.None) return;   // keep Tab for navigation
            e.Handled = true;
            if (Gesture.IsModifier(key)) return;

            var g = Gesture.Format(key, mods);
            bool slot1 = (string)tb.Tag == "1";
            KeyStatus.Text = "";

            // A key can belong to one command only
            foreach (var r in _keyRows)
            {
                if (r.Key1 == g && !(r == row && slot1))
                {
                    r.Key1 = "";
                    if (r != row) KeyStatus.Text = Loc.F("KeyMoved", Gesture.Display(g), r.Name);
                }
                if (r.Key2 == g && !(r == row && !slot1))
                {
                    r.Key2 = "";
                    if (r != row) KeyStatus.Text = Loc.F("KeyMoved", Gesture.Display(g), r.Name);
                }
            }
            if (slot1) row.Key1 = g; else row.Key2 = g;
        }

        void KeyClear_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is KeyRow row) { row.Key1 = ""; row.Key2 = ""; }
        }

        void ResetKeys_Click(object sender, RoutedEventArgs e)
        {
            LoadKeyRows(InputDefaults.KeyStrings());
            KeyStatus.Text = "";
        }

        // ---------------- Mouse ----------------

        void LoadMouseRows(Dictionary<string, string> map)
        {
            var options = Enum.GetValues(typeof(PlayerAction)).Cast<PlayerAction>()
                              .Select(a => new ActionOption { Action = a, Name = Loc.L("Act_" + a) }).ToList();
            _mouseRows.Clear();
            foreach (MouseTrigger t in Enum.GetValues(typeof(MouseTrigger)))
            {
                var action = PlayerAction.None;
                if (map.TryGetValue(t.ToString(), out var name)) Enum.TryParse(name, out action);
                _mouseRows.Add(new MouseRow { Trigger = t, Name = Loc.L("Mouse_" + t), Options = options, Action = action });
            }
        }

        void ResetMouse_Click(object sender, RoutedEventArgs e) => LoadMouseRows(InputDefaults.MouseStrings());

        // ---------------- General / associations ----------------

        void ClearHistory_Click(object sender, RoutedEventArgs e)
        {
            ResumeStore.Clear();
            GeneralStatus.Text = Loc.L("HistoryCleared");
        }

        void RegisterAssoc_Click(object sender, RoutedEventArgs e)
        {
            try { FileAssociation.Register(Environment.ProcessPath); AssocStatus.Text = Loc.L("AssocDone"); }
            catch (Exception ex) { AssocStatus.Text = ex.Message; AppPaths.Log(ex); }
        }

        void UnregisterAssoc_Click(object sender, RoutedEventArgs e)
        {
            try { FileAssociation.Unregister(); AssocStatus.Text = Loc.L("UnassocDone"); }
            catch (Exception ex) { AssocStatus.Text = ex.Message; AppPaths.Log(ex); }
        }

        void OpenDefaultApps_Click(object sender, RoutedEventArgs e) => FileAssociation.OpenDefaultApps();

        readonly Dictionary<string, TextBox> _subKeyBoxes = new Dictionary<string, TextBox>();

        void BuildSubKeyRows()
        {
            foreach (var p in SubtitleSearch.Providers)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
                var box = new TextBox
                {
                    FlowDirection = FlowDirection.LeftToRight,
                    Text = p.Name == "SubDL" ? S.SubDLKey : p.Name == "SubSource" ? S.SubSourceKey : S.OpenSubtitlesKey,
                };
                Grid.SetColumn(box, 1);
                var page = p.KeyPage;
                var get = new Button { Style = (Style)FindResource("TextButton"), Content = Loc.L("SubGetKey"), Margin = new Thickness(10, 0, 0, 0) };
                get.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }); } catch { } };
                Grid.SetColumn(get, 2);
                row.Children.Add(label);
                row.Children.Add(box);
                row.Children.Add(get);
                SubKeyRows.Children.Add(row);
                _subKeyBoxes[p.Name] = box;
            }
        }

        // ---------------- Save / cancel ----------------

        void Save_Click(object sender, RoutedEventArgs e)
        {
            bool restartNeeded = (HwChk.IsChecked == true) != S.HardwareDecoding || (SingleChk.IsChecked == true) != S.SingleInstance;

            S.Language = (LangCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "en";
            S.ResumePlayback = ResumeChk.IsChecked == true;
            S.AutoFolderPlaylist = FolderChk.IsChecked == true;
            S.SingleInstance = SingleChk.IsChecked == true;
            S.HardwareDecoding = HwChk.IsChecked == true;
            S.RememberVolume = RememberVolChk.IsChecked == true;
            S.BoostLevel = BoostCombo.SelectedIndex < 0 ? 2 : BoostCombo.SelectedIndex;
            S.TvShare = TvShareChk.IsChecked == true;
            S.TvFolders = _tvFolders.ToList();
            S.TvPin = _tvPin;
            S.OnTopMode = (OnTopCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Playing";
            S.SubDLKey = _subKeyBoxes["SubDL"].Text.Trim();
            S.SubSourceKey = _subKeyBoxes["SubSource"].Text.Trim();
            S.OpenSubtitlesKey = _subKeyBoxes["OpenSubtitles"].Text.Trim();
            S.SubtitleLang = (SubLangCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "ar";
            var font = (SubFontCombo.Text ?? "").Trim();
            S.SubFont = string.IsNullOrWhiteSpace(font) ? "Arial" : font;
            if (SubSizeCombo.SelectedItem is int subSz) S.SubSize = subSz;
            S.SubPosition = (SubPosCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Bottom";
            S.SubBold = SubBoldChk.IsChecked == true;
            if (SeekCombo.SelectedItem is int ss) S.SeekStep = ss;
            if (LongSeekCombo.SelectedItem is int ls) S.LongSeekStep = ls;
            if (SkipCombo.SelectedItem is int sk) S.SkipSeconds = sk;
            S.SeekPreviewSize = (int)Math.Round(PreviewSizeSlider.Value);
            S.SeekPreview = SeekPreviewChk.IsChecked == true;
            if (VolStepCombo.SelectedItem is int vs) S.VolumeStep = vs;

            S.StartupSize = TagOf(StartupCombo, "Remember");
            if (int.TryParse(CustomWBox.Text.Trim(), out int cw)) S.CustomWidth = Math.Clamp(cw, 480, 7680);
            if (int.TryParse(CustomHBox.Text.Trim(), out int ch)) S.CustomHeight = Math.Clamp(ch, 300, 4320);
            S.WindowFrame = TagOf(FrameCombo, "Normal");
            S.DragToMove = DragChk.IsChecked == true;
            S.ShowOsd = OsdChk.IsChecked == true;
            if (AutoHideCombo.SelectedItem is int ah) S.AutoHideSeconds = ah;
            S.ShowControlsMode = TagOf(ControlsModeCombo, "Bottom");
            S.ShowTopTitle = TopTitleChk.IsChecked == true;
            S.AudioVisual = TagOf(VisualCombo, "Spectrum");
            if (TitleSizeCombo.SelectedItem is int ts) S.TitleFontSize = ts;
            if (SlideCombo.SelectedItem is int sl) S.SlideshowSeconds = sl;
            var cf = CaptureFolderBox.Text.Trim();
            var defaultCapture = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Egypt.Player");
            S.CaptureFolder = string.Equals(cf, defaultCapture, StringComparison.OrdinalIgnoreCase) ? "" : cf;
            S.HiddenButtons = _buttonChecks.Where(kv => kv.Value.IsChecked != true).Select(kv => kv.Key).ToList();
            S.AutoCheckUpdates = AutoUpdateChk.IsChecked == true;

            S.Theme = _theme;
            S.Accent = _accent;
            S.BarOpacity = _bar;
            S.AutoMiniForAudio = AutoMiniChk.IsChecked == true;
            S.MiniOnTop = MiniTopChk.IsChecked == true;

            S.KeyBindings = _keyRows.ToDictionary(
                r => r.Action.ToString(),
                r => new[] { r.Key1, r.Key2 }.Where(k => !string.IsNullOrEmpty(k)).ToList());
            S.MouseBindings = _mouseRows.ToDictionary(r => r.Trigger.ToString(), r => r.Action.ToString());

            S.Save();
            ThemeManager.Apply(S.Theme, S.Accent);
            Loc.Instance.SetLanguage(S.Language);

            _saved = true;
            if (restartNeeded) MessageBox.Show(this, Loc.L("RestartNote"), "Egypt.Player", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        // ---------------- Share with TV ----------------

        readonly List<string> _tvFolders = new List<string>();
        string _tvPin;

        void InitTvPage()
        {
            TvShareChk.IsChecked = S.TvShare;
            _tvFolders.Clear();
            _tvFolders.AddRange(S.TvFolders ?? new List<string>());
            _tvPin = string.IsNullOrEmpty(S.TvPin) ? TvShareServer.NewPin() : S.TvPin;
            var addrs = TvShareServer.LocalAddresses();
            TvAddrText.Text = addrs.Count == 0 ? "—" : string.Join("   ", addrs);
            RefreshTvPage();
        }

        void RefreshTvPage()
        {
            TvFolderList.ItemsSource = null;
            TvFolderList.ItemsSource = _tvFolders.ToList();
            TvPinText.Text = _tvPin.Length == 6 ? _tvPin.Substring(0, 3) + " " + _tvPin.Substring(3) : _tvPin;
            if (TvShare.Error == "port") TvStatus.Text = Loc.F("TvPortBusy", TvShareServer.DefaultPort);
            else if (TvShare.Error.Length > 0) TvStatus.Text = TvShare.Error;
            else if (TvShare.IsRunning) TvStatus.Text = _tvFolders.Count == 0 ? Loc.L("TvNoFolders") : Loc.L("TvOn");
            else TvStatus.Text = Loc.L("TvOff");
        }

        void TvAddFolder_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.L("TvAddFolder") };
            if (dlg.ShowDialog(this) != true) return;
            foreach (var f in dlg.FolderNames)
                if (!_tvFolders.Contains(f, StringComparer.OrdinalIgnoreCase)) _tvFolders.Add(f);
            if (_tvFolders.Count > 0) TvShareChk.IsChecked = true;   // adding a folder means "I want to share"
            RefreshTvPage();
        }

        void TvRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (TvFolderList.SelectedItem is string f) _tvFolders.Remove(f);
            RefreshTvPage();
        }

        void TvNewPin_Click(object sender, RoutedEventArgs e)
        {
            _tvPin = TvShareServer.NewPin();
            RefreshTvPage();
        }

        void TvFirewall_Click(object sender, RoutedEventArgs e)
        {
            TvStatus.Text = TvShare.AllowThroughFirewall() ? Loc.L("TvFwOk") : Loc.L("TvFwFail");
        }

        static void SelectByTag(ComboBox cb, string tag)
        {
            foreach (ComboBoxItem it in cb.Items)
                if ((string)it.Tag == tag) { cb.SelectedItem = it; return; }
            cb.SelectedIndex = 0;
        }

        static string TagOf(ComboBox cb, string fallback) => (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

        void BrowseCapture_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.L("CaptureFolder"), InitialDirectory = CaptureFolderBox.Text };
            if (dlg.ShowDialog(this) == true) CaptureFolderBox.Text = dlg.FolderName;
        }

        void StartupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CustomSizePanel != null)
                CustomSizePanel.Visibility = TagOf(StartupCombo, "") == "Custom" ? Visibility.Visible : Visibility.Collapsed;
        }

        async void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (!AppInfo.CanUpdate) { UpdateStatus.Text = Loc.L("UpdNotConfigured"); return; }
            CheckUpdateButton.IsEnabled = false;
            UpdateStatus.Text = Loc.L("UpdChecking");
            try
            {
                var info = await UpdateService.CheckAsync();
                S.LastUpdateCheck = DateTime.Now;
                if (info == null) { UpdateStatus.Text = Loc.L("UpdLatest"); return; }
                UpdateStatus.Text = Loc.F("UpdAvailable", info.VersionText);
                var w = new UpdateWindow(info) { Owner = this };
                w.ShowDialog();
                if (w.InstallerStarted)
                {
                    InstallerStarted = true;
                    Close();
                }
            }
            catch (Exception ex) { AppPaths.Log(ex); UpdateStatus.Text = Loc.F("UpdError", ex.Message); }
            finally { CheckUpdateButton.IsEnabled = true; }
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            // Undo the live colour preview if the user didn't save
            if (!_saved) ThemeManager.Apply(S.Theme, S.Accent);
        }

        void Link_Navigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { AppPaths.Log(ex); }
            e.Handled = true;
        }
    }
}
