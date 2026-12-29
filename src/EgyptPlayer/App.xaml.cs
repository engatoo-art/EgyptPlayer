using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using EgyptPlayer.Services;
using Microsoft.Win32;

namespace EgyptPlayer
{
    public partial class App : Application
    {
        public static AppSettings Settings { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var args = e.Args ?? Array.Empty<string>();

            // Called by the installer right after copying the files: libVLC writes its list of ~300 codec
            // plugins (plugins.dat), so the player and songs start fast from the very first time.
            if (args.Length > 0 && args[0] == "--build-plugin-cache")
            {
                var job = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        LibVLCSharp.Shared.Core.Initialize();
                        using var lib = new LibVLCSharp.Shared.LibVLC("--reset-plugins-cache", "--quiet");
                    }
                    catch (Exception ex) { AppPaths.Log(ex); }
                });
                job.Wait(TimeSpan.FromMinutes(3));       // never keep the installer waiting forever
                Environment.Exit(0);
                return;
            }

            // Called by the installer / uninstaller
            if (args.Length > 0 && (args[0] == "--register-assoc" || args[0] == "--unregister-assoc"))
            {
                try
                {
                    if (args[0] == "--register-assoc") FileAssociation.Register(Environment.ProcessPath);
                    else FileAssociation.Unregister();
                }
                catch (Exception ex) { AppPaths.Log(ex); }
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (s, ex) => { AppPaths.Log(ex.Exception); ex.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, ex) => { if (ex.ExceptionObject is Exception x) AppPaths.Log(x); };
            // a background job that failed must never take the whole player down
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, ex) => { AppPaths.Log(ex.Exception); ex.SetObserved(); };

            Settings = AppSettings.Load();

            if (Settings.SingleInstance)
            {
                if (SingleInstance.IsFirst())
                    // Listen at once: files double-clicked while we are still starting are kept, not lost
                    SingleInstance.StartServer(files => Dispatcher.BeginInvoke(new Action(() => DeliverExternal(files))));
                else if (SingleInstance.Send(args))
                {
                    Shutdown();
                    return;
                }
            }

            ResumeStore.Load();
            ThemeManager.Apply(Settings.Theme, Settings.Accent);

            // Language: chosen in the installer, or asked on first run
            var fromInstaller = ReadInstallerLanguage();
            if (fromInstaller != null) Settings.Language = fromInstaller;
            if (string.IsNullOrEmpty(Settings.Language))
            {
                var lw = new LanguageWindow();
                lw.ShowDialog();
                Settings.Language = lw.Selected ?? "en";
            }
            Settings.Save();
            Loc.Instance.SetLanguage(Settings.Language);

            InputMap.Rebuild();

            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnWindowPreviewKeyDown));

            var main = new MainWindow(args);
            MainWindow = main;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            main.Show();
            _main = main;
            foreach (var f in _earlyFiles) main.ReceiveExternal(f);
            _earlyFiles.Clear();
        }

        static MainWindow _main;
        static readonly List<string[]> _earlyFiles = new List<string[]>();

        /// <summary>Files sent by a second launch (e.g. double-clicking another video). Runs on the UI thread.</summary>
        static void DeliverExternal(string[] files)
        {
            if (_main != null) _main.ReceiveExternal(files);
            else _earlyFiles.Add(files);            // main window not created yet
        }

        /// <summary>The installer writes the language picked during setup (once).</summary>
        static string ReadInstallerLanguage()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\EgyptPlayer", true);
                if (k == null) return null;
                var pending = k.GetValue("LanguagePending");
                var lang = k.GetValue("Language") as string;
                if (pending == null) return null;
                k.DeleteValue("LanguagePending", false);
                return lang == "ar" || lang == "en" || lang == "fr" ? lang : null;
            }
            catch { return null; }
        }

        /// <summary>Routes keys from the main window and its video overlay window to the player.</summary>
        static void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled) return;
            if (Current?.MainWindow is not MainWindow mw) return;
            if (sender is not Window w) return;
            // The video overlay window belongs to the LibVLCSharp assembly; our own dialogs keep their keys
            bool overlay = w.Owner == mw && w.GetType().Assembly != typeof(App).Assembly;
            if (w == mw || overlay) mw.HandleKeyDown(e);
        }
    }
}
