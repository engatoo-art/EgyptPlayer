using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EgyptPlayer.Services;

namespace EgyptPlayer
{
    /// <summary>
    /// A card on the side of the video for a new screenshot or clip:
    /// thumbnail, "Save as…", "Copy", "Show in folder", and drag it to any folder.
    /// </summary>
    public sealed class CaptureCard
    {
        readonly Panel _host;
        readonly Window _owner;
        readonly bool _isImage;
        readonly Border _root;
        readonly TextBlock _title, _status;
        readonly Image _thumb;
        readonly TextBlock _icon;
        readonly StackPanel _buttons;
        readonly DispatcherTimer _life;
        Point _down;
        bool _pressed;

        public string FilePath { get; private set; }

        public CaptureCard(Panel host, Window owner, bool isImage, string title)
        {
            _host = host;
            _owner = owner;
            _isImage = isImage;

            _title = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };
            _status = new TextBlock { FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            _status.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");

            _thumb = new Image { Stretch = Stretch.Uniform, MaxHeight = 150 };
            RenderOptions.SetBitmapScalingMode(_thumb, BitmapScalingMode.HighQuality);
            _icon = new TextBlock
            {
                Text = isImage ? "" : "",
                FontSize = 42,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 14),
            };
            _icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            _icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

            _buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), IsEnabled = false };
            _buttons.Children.Add(Btn("", Loc.L("CapSaveAs"), SaveAs));
            _buttons.Children.Add(Btn("", Loc.L("CapCopy"), Copy));
            _buttons.Children.Add(Btn("", Loc.L("CapShowFolder"), ShowInFolder));

            var close = Btn("", Loc.L("Close"), Remove);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;

            var preview = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = new Grid { Children = { _icon, _thumb } } };
            preview.SetResourceReference(Border.BackgroundProperty, "BgBrush");

            var hint = new TextBlock { Text = Loc.L("CapDragHint"), FontSize = 10, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");

            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _status } };
            header.Children.Add(titles);
            Grid.SetColumn(close, 1);
            header.Children.Add(close);

            stack.Children.Add(header);
            stack.Children.Add(new Border { Height = 8 });
            stack.Children.Add(preview);
            stack.Children.Add(_buttons);
            stack.Children.Add(hint);

            _root = new Border
            {
                Width = 290,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 10, 0, 0),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Child = stack,
                Cursor = Cursors.Hand,
                Opacity = 0,
                FlowDirection = Loc.Instance.FlowDirection,
            };
            _root.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            _root.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            _root.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");

            // Drag the card into Explorer / desktop / WhatsApp … to save or share the file
            _root.PreviewMouseLeftButtonDown += (s, e) => { _pressed = true; _down = e.GetPosition(_root); };
            _root.PreviewMouseLeftButtonUp += (s, e) => _pressed = false;
            _root.MouseMove += OnMouseMove;

            // Disappears by itself after a while, unless the mouse is on it
            _life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(25) };
            _life.Tick += (s, e) => { if (_root.IsMouseOver) return; Remove(); };

            _host.Children.Insert(0, _root);
            for (int i = 0; i < _host.Children.Count; i++)
                _host.Children[i].Visibility = i < 4 ? Visibility.Visible : Visibility.Collapsed;   // show the newest 4
            _root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
        }

        Button Btn(string glyph, string tip, Action click)
        {
            var b = new Button { Content = glyph, ToolTip = tip, Margin = new Thickness(0, 0, 4, 0) };
            b.SetResourceReference(FrameworkElement.StyleProperty, "SmallIconButton");
            b.Click += (s, e) => { click(); e.Handled = true; };
            return b;
        }

        public void SetWorking(string text) => _status.Text = text;

        public void SetDone(string file, string status)
        {
            FilePath = file;
            _title.Text = Path.GetFileName(file);
            _title.ToolTip = file;
            _status.Text = status;
            _buttons.IsEnabled = true;
            if (_isImage) LoadThumb(0);
            _life.Start();
        }

        public void SetError(string message)
        {
            _status.Text = message;
            _status.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            _life.Start();
        }

        /// <summary>libVLC writes snapshots asynchronously, so retry for a moment.</summary>
        void LoadThumb(int attempt)
        {
            try
            {
                if (!File.Exists(FilePath) || new FileInfo(FilePath).Length == 0) throw new IOException();
                _thumb.Source = LoadBitmap(FilePath, 560);
                _icon.Visibility = Visibility.Collapsed;
            }
            catch
            {
                if (attempt < 10)
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    t.Tick += (s, e) => { t.Stop(); LoadThumb(attempt + 1); };
                    t.Start();
                }
            }
        }

        /// <summary>Reads a picture fully into memory (file is not kept open; works with # and % in the name).</summary>
        static BitmapImage LoadBitmap(string path, int decodeWidth)
        {
            var bmp = new BitmapImage();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = fs;
                if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                bmp.EndInit();
            }
            bmp.Freeze();
            return bmp;
        }

        void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_pressed || FilePath == null || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_root);
            if (Math.Abs(p.X - _down.X) < 6 && Math.Abs(p.Y - _down.Y) < 6) return;
            _pressed = false;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { FilePath });
                DragDrop.DoDragDrop(_root, data, DragDropEffects.Copy | DragDropEffects.Move);
                if (!File.Exists(FilePath)) Remove();   // moved somewhere else
            }
            catch (Exception ex) { AppPaths.Log(ex); }
        }

        void SaveAs()
        {
            if (FilePath == null) return;
            var ext = Path.GetExtension(FilePath);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = Path.GetFileName(FilePath),
                Filter = $"{ext.TrimStart('.').ToUpperInvariant()}|*{ext}|{Loc.L("AllFiles")}|*.*",
                Title = Loc.L("CapSaveAs"),
            };
            if (dlg.ShowDialog(_owner) != true) return;
            try
            {
                if (!string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase))
                    File.Copy(FilePath, dlg.FileName, true);
                _status.Text = Loc.F("CapSavedTo", dlg.FileName);
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        void Copy()
        {
            if (FilePath == null) return;
            try
            {
                var data = new DataObject();
                data.SetFileDropList(new StringCollection { FilePath });
                if (_isImage && _thumb.Source is BitmapSource)
                {
                    data.SetImage(LoadBitmap(FilePath, 0));
                }
                Clipboard.SetDataObject(data, true);
                _status.Text = Loc.L("CapCopied");
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        void ShowInFolder()
        {
            if (FilePath == null) return;
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{FilePath}\"") { UseShellExecute = true }); } catch { }
        }

        void Remove()
        {
            _life.Stop();
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            a.Completed += (s, e) =>
            {
                _host.Children.Remove(_root);
                for (int i = 0; i < _host.Children.Count; i++)
                    _host.Children[i].Visibility = i < 4 ? Visibility.Visible : Visibility.Collapsed;
            };
            _root.BeginAnimation(UIElement.OpacityProperty, a);
        }
    }
}
