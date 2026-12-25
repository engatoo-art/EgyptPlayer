using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using EgyptPlayer.Services;

namespace EgyptPlayer
{
    public partial class UpdateWindow : Window
    {
        readonly UpdateInfo _info;
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        bool _busy;

        /// <summary>True when the installer was started (the player must close).</summary>
        public bool InstallerStarted { get; private set; }

        public UpdateWindow(UpdateInfo info)
        {
            InitializeComponent();
            _info = info;
            Title = Loc.L("UpdTitle") + "  —  Egypt.Player";
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            Closing += (s, e) => { if (_busy && !InstallerStarted) _cts.Cancel(); };

            NewVersionText.Text = Loc.F("UpdAvailable", info.VersionText);
            CurrentVersionText.Text = Loc.F("UpdCurrent", AppInfo.VersionText);
            NotesText.Text = string.IsNullOrWhiteSpace(info.Notes) ? "—" : info.Notes.Trim();
            if (string.IsNullOrEmpty(info.SetupUrl)) InstallButton.Content = Loc.L("UpdOpenPage");
        }

        async void Install_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            if (string.IsNullOrEmpty(_info.SetupUrl))
            {
                OpenUrl(_info.PageUrl);
                Close();
                return;
            }

            _busy = true;
            InstallButton.IsEnabled = SkipButton.IsEnabled = false;
            Progress.Visibility = Visibility.Visible;
            var progress = new Progress<double>(p =>
            {
                Progress.Value = p;
                StatusText.Text = Loc.F("UpdDownloading", (int)(p * 100));
            });
            try
            {
                StatusText.Text = Loc.F("UpdDownloading", 0);
                var setup = await UpdateService.DownloadAsync(_info, progress, _cts.Token);
                StatusText.Text = Loc.L("UpdStarting");
                // Silent update: Inno Setup closes the player, installs, then reopens it
                // /NORESTART: never reboot the PC by surprise
                Process.Start(new ProcessStartInfo(setup, "/SILENT /SP- /NOCANCEL /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
                InstallerStarted = true;
                DialogResult = true;
            }
            catch (Exception ex) when (!_cts.IsCancellationRequested)
            {
                AppPaths.Log(ex);
                StatusText.Text = Loc.F("UpdError", ex.Message);
                InstallButton.IsEnabled = SkipButton.IsEnabled = true;
                Progress.Visibility = Visibility.Collapsed;
            }
            catch { }
            finally { _busy = false; }
        }

        void Skip_Click(object sender, RoutedEventArgs e)
        {
            App.Settings.SkippedVersion = _info.VersionText;
            App.Settings.Save();
            Close();
        }

        void Later_Click(object sender, RoutedEventArgs e) => Close();

        static void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
