using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace EgyptPlayer.Services
{
    public sealed class ThemeDef
    {
        public string Id { get; init; }
        public Color Bg { get; init; }
        public Color Panel { get; init; }
        public Color Text { get; init; }
        public Color SubText { get; init; }
        public bool Light { get; init; }
    }

    public static class ThemeManager
    {
        public const string DefaultAccent = "#D4AF37";

        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        public static readonly List<ThemeDef> Themes = new List<ThemeDef>
        {
            new ThemeDef { Id = "Black",    Bg = C("#000000"), Panel = C("#141414"), Text = C("#F2F2F2"), SubText = C("#9E9E9E") },
            new ThemeDef { Id = "Midnight", Bg = C("#0B1020"), Panel = C("#151C33"), Text = C("#EEF1F8"), SubText = C("#98A2BD") },
            new ThemeDef { Id = "Graphite", Bg = C("#1E1E20"), Panel = C("#2B2B2E"), Text = C("#F2F2F2"), SubText = C("#A0A0A5") },
            new ThemeDef { Id = "Nile",     Bg = C("#061A1C"), Panel = C("#0E2B2E"), Text = C("#EAF6F5"), SubText = C("#8FB3B0") },
            new ThemeDef { Id = "Desert",   Bg = C("#1A130B"), Panel = C("#2A2014"), Text = C("#F7EEDF"), SubText = C("#B8A88E") },
            new ThemeDef { Id = "Light",    Bg = C("#EFEFEF"), Panel = C("#FFFFFF"), Text = C("#151515"), SubText = C("#5F5F5F"), Light = true },
        };

        public static readonly string[] Accents =
        {
            "#D4AF37", "#E53935", "#1E88E5", "#43A047", "#FB8C00", "#8E24AA", "#00ACC1", "#D81B60", "#9E9E9E"
        };

        /// <summary>Ready-made looks: background + accent colour + how see-through the control bar is.</summary>
        public static readonly (string Id, string Theme, string Accent, double Bar)[] Skins =
        {
            ("EgyptGold", "Black", "#D4AF37", 0.88),
            ("Pharaoh", "Desert", "#E0A040", 0.92),
            ("Nile", "Nile", "#26C6DA", 0.85),
            ("Neon", "Black", "#00E5FF", 0.65),
            ("Glass", "Graphite", "#FFFFFF", 0.5),
            ("Royal", "Midnight", "#B388FF", 0.85),
            ("Ruby", "Black", "#E53935", 0.85),
            ("Forest", "Nile", "#66BB6A", 0.88),
            ("Daylight", "Light", "#1E88E5", 0.92),
        };

        public static ThemeDef Current { get; private set; } = Themes[0];

        public static ThemeDef Get(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];

        public static bool TryParse(string hex, out Color c)
        {
            c = default;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            hex = hex.Trim();
            if (!hex.StartsWith("#")) hex = "#" + hex;
            try { c = (Color)ColorConverter.ConvertFromString(hex); c.A = 255; return true; }
            catch { return false; }
        }

        static Color A(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        public static void Apply(string themeId, string accentHex) => Apply(themeId, accentHex, App.Settings?.BarOpacity ?? 0.88);

        public static void Apply(string themeId, string accentHex, double barOpacity)
        {
            var t = Get(themeId);
            if (!TryParse(accentHex, out var accent)) accent = C(DefaultAccent);
            Current = t;

            var r = Application.Current.Resources;
            void Set(string key, Color col) { var b = new SolidColorBrush(col); b.Freeze(); r[key] = b; }

            Set("BgBrush", t.Bg);
            Set("PanelBrush", t.Panel);
            Set("BarBrush", A(t.Panel, (byte)Math.Round(Math.Clamp(barOpacity, 0.4, 1.0) * 255)));
            Set("TextBrush", t.Text);
            Set("SubTextBrush", t.SubText);
            Set("AccentBrush", accent);
            Set("AccentSoftBrush", A(accent, 0x55));
            double lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
            Set("AccentTextBrush", lum > 0.6 ? Colors.Black : Colors.White);
            Set("HoverBrush", A(t.Text, 0x1A));
            Set("PressedBrush", A(t.Text, 0x2E));
            Set("LineBrush", A(t.Text, 0x22));
            Set("TrackBrush", A(t.Text, 0x40));

            foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
        }

        public static void ApplyTitleBar(Window w) =>
            NativeMethods.StyleTitleBar(w, !Current.Light, Current.Bg, Current.Text);
    }
}
