using System.Windows;
using EgyptPlayer.Services;

namespace EgyptPlayer
{
    /// <summary>Shown on first run when the language wasn't chosen in the installer.</summary>
    public partial class LanguageWindow : Window
    {
        public string Selected { get; private set; }

        public LanguageWindow()
        {
            InitializeComponent();
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
        }

        void Lang_Click(object sender, RoutedEventArgs e)
        {
            Selected = (sender as FrameworkElement)?.Tag as string ?? "en";
            Close();
        }
    }
}
