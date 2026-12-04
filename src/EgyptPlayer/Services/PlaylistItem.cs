using System;
using System.ComponentModel;
using System.IO;

namespace EgyptPlayer.Services
{
    public sealed class PlaylistItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void On(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

        public PlaylistItem(string path)
        {
            FullPath = path;
            if (MediaFormats.IsUrl(path))
            {
                try
                {
                    var u = new Uri(path);
                    var last = Uri.UnescapeDataString(u.Segments.Length > 0 ? u.Segments[u.Segments.Length - 1] : "").Trim('/');
                    Name = string.IsNullOrEmpty(last) ? u.Host : last;
                }
                catch { Name = path; }
            }
            else
            {
                Name = Path.GetFileName(path);
                if (string.IsNullOrEmpty(Name)) Name = path;
            }
        }

        public string FullPath { get; }
        public string Name { get; }

        int _number;
        public int Number { get => _number; set { if (_number != value) { _number = value; On(nameof(Number)); } } }

        bool _isCurrent;
        public bool IsCurrent { get => _isCurrent; set { if (_isCurrent != value) { _isCurrent = value; On(nameof(IsCurrent)); } } }

        string _resume = "";
        public string ResumeText { get => _resume; set { if (_resume != value) { _resume = value ?? ""; On(nameof(ResumeText)); } } }
    }
}
