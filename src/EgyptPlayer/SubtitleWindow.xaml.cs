using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EgyptPlayer.Services;

namespace EgyptPlayer
{
    /// <summary>Searches SubDL, SubSource and OpenSubtitles together and downloads the chosen subtitle.</summary>
    public partial class SubtitleWindow : Window
    {
        static AppSettings S => App.Settings;

        readonly string _videoPath;
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        readonly Dictionary<string, TextBox> _keyBoxes = new Dictionary<string, TextBox>();
        Task<string> _hashTask;
        bool _busy;
        SubQuery _lastQuery;

        /// <summary>Full path of the downloaded subtitle file (set when the dialog returns true).</summary>
        public string DownloadedPath { get; private set; }

        public SubtitleWindow(string videoPath, string displayName)
        {
            InitializeComponent();
            _videoPath = videoPath;
            Title = Loc.L("SubSearch") + "  —  Egypt.Player";
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            Closed += (s, e) => _cts.Cancel();

            foreach (var l in SubtitleSearch.Languages)
            {
                var item = new ComboBoxItem { Content = l.Name, Tag = l.Code };
                LangCombo.Items.Add(item);
                if (l.Code == S.SubtitleLang) LangCombo.SelectedItem = item;
            }
            if (LangCombo.SelectedItem == null) LangCombo.SelectedIndex = 0;

            BuildKeyRows();
            QueryBox.Text = SubtitleSearch.CleanQuery(displayName);
            KeyPanel.Visibility = SubtitleSearch.AnyKey ? Visibility.Collapsed : Visibility.Visible;

            // OpenSubtitles file hash, computed in the background (reads only 128 KB)
            _hashTask = Task.Run(() => OpenSubtitlesProvider.ComputeHash(_videoPath));

            Loaded += async (s, e) =>
            {
                if (SubtitleSearch.AnyKey) await RunSearch();
                else _keyBoxes.Values.FirstOrDefault()?.Focus();
            };
        }

        void BuildKeyRows()
        {
            KeyRows.Children.Clear();
            _keyBoxes.Clear();
            foreach (var p in SubtitleSearch.Providers)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var label = new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
                var box = new TextBox { FlowDirection = FlowDirection.LeftToRight, Text = KeyOf(p.Name) };
                Grid.SetColumn(box, 1);
                var page = p.KeyPage;
                var get = new Button { Style = (Style)FindResource("TextButton"), Content = Loc.L("SubGetKey"), Margin = new Thickness(10, 0, 0, 0) };
                get.Click += (s, e) => OpenUrl(page);
                Grid.SetColumn(get, 2);

                row.Children.Add(label);
                row.Children.Add(box);
                row.Children.Add(get);
                KeyRows.Children.Add(row);
                _keyBoxes[p.Name] = box;
            }
        }

        static string KeyOf(string provider) => provider switch
        {
            "SubDL" => S.SubDLKey,
            "SubSource" => S.SubSourceKey,
            _ => S.OpenSubtitlesKey,
        };

        string Lang => (LangCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "en";

        async Task RunSearch()
        {
            if (_busy) return;
            if (!SubtitleSearch.AnyKey) { KeyPanel.Visibility = Visibility.Visible; return; }
            SetBusy(true, Loc.L("SubSearching"));
            ResultList.ItemsSource = null;
            try
            {
                var (title, season, episode) = SubtitleSearch.ParseQuery(QueryBox.Text);
                _lastQuery = new SubQuery
                {
                    Title = title,
                    Season = season,
                    Episode = episode,
                    Hash = await _hashTask,
                    Lang = Lang,
                    VideoPath = _videoPath,
                };
                var (list, errors) = await SubtitleSearch.SearchAllAsync(_lastQuery, _cts.Token);
                if (_cts.IsCancellationRequested) return;

                ResultList.ItemsSource = list;
                if (list.Count > 0) ResultList.SelectedIndex = 0;
                var lines = new List<string> { list.Count > 0 ? Loc.F("SubFound", list.Count) : Loc.L("SubNone") };
                lines.AddRange(errors.Select(x => ErrorText(x.Provider, x.Error)));
                StatusText.Text = string.Join("\n", lines);

                if (S.SubtitleLang != Lang) { S.SubtitleLang = Lang; S.Save(); }
            }
            catch (Exception ex) when (!_cts.IsCancellationRequested) { StatusText.Text = ErrorText("", ex); }
            catch { }
            finally { if (IsLoaded) SetBusy(false, null); }
        }

        async Task RunDownload()
        {
            if (_busy || ResultList.SelectedItem is not SubResult r || _lastQuery == null) return;
            SetBusy(true, Loc.L("SubDownloading"));
            try
            {
                var provider = SubtitleSearch.Get(r.Source);
                var (raw, name) = await provider.DownloadAsync(r, _cts.Token);
                var (data, subName) = SubtitleFiles.Unpack(raw, name, _lastQuery);
                var lang = string.IsNullOrEmpty(r.Language) ? _lastQuery.Lang : r.Language.ToLowerInvariant();
                data = SubtitleFiles.ToUtf8(data, _lastQuery.Lang);
                DownloadedPath = SubtitleFiles.Save(data, subName, _videoPath, lang);
                DialogResult = true;
            }
            catch (Exception ex) when (!_cts.IsCancellationRequested) { StatusText.Text = ErrorText(r.Source, ex); }
            catch { }
            finally { if (IsLoaded) SetBusy(false, null); }
        }

        static string ErrorText(string provider, Exception ex)
        {
            AppPaths.Log(ex);
            string p = string.IsNullOrEmpty(provider) ? "Egypt.Player" : provider;
            if (ex is SubtitleApiException api)
            {
                if (api.Status == HttpStatusCode.Unauthorized || api.Status == HttpStatusCode.Forbidden) return Loc.F("SubErrKey", p);
                if ((int)api.Status == 406 || (int)api.Status == 429) return Loc.F("SubErrQuota", p);
                return Loc.F("SubErrNet", p, api.Message);
            }
            if (ex is TaskCanceledException) return Loc.F("SubErrNet", p, "timeout");
            return Loc.F("SubErrNet", p, ex.Message);
        }

        void SetBusy(bool busy, string text)
        {
            _busy = busy;
            SearchButton.IsEnabled = !busy;
            DownloadButton.IsEnabled = !busy && ResultList.SelectedItem != null;
            Cursor = busy ? Cursors.Wait : null;
            if (text != null) StatusText.Text = text;
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        async void Search_Click(object sender, RoutedEventArgs e) => await RunSearch();
        async void Download_Click(object sender, RoutedEventArgs e) => await RunDownload();

        async void ResultList_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && ResultList.SelectedItem != null) await RunDownload();
        }

        void ResultList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            DownloadButton.IsEnabled = !_busy && ResultList.SelectedItem != null;

        async void QueryBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; await RunSearch(); }
        }

        async void SaveKey_Click(object sender, RoutedEventArgs e)
        {
            S.SubDLKey = _keyBoxes["SubDL"].Text.Trim();
            S.SubSourceKey = _keyBoxes["SubSource"].Text.Trim();
            S.OpenSubtitlesKey = _keyBoxes["OpenSubtitles"].Text.Trim();
            S.Save();
            if (!SubtitleSearch.AnyKey) return;
            KeyPanel.Visibility = Visibility.Collapsed;
            await RunSearch();
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
