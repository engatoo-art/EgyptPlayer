using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Input;

namespace EgyptPlayer.Services
{
    public enum PlayerAction
    {
        None, PlayPause, Stop, Next, Previous,
        SeekForward, SeekBackward, SeekForwardLong, SeekBackwardLong,
        VolumeUp, VolumeDown, Mute,
        ToggleFullscreen, ExitFullscreen,
        SpeedUp, SpeedDown, SpeedReset, FrameStep,
        TogglePlaylist, OpenFile, OpenFolder, Screenshot, RecordClip, SearchSubtitles, ToggleOnTop, ToggleMini, Settings, ContextMenu, Exit
    }

    public enum MouseTrigger
    {
        LeftClick, LeftDoubleClick, RightClick, MiddleClick,
        WheelUp, WheelDown, CtrlWheelUp, CtrlWheelDown, XButton1, XButton2
    }

    /// <summary>Key gesture ⇄ text ("Ctrl+Shift+O").</summary>
    public static class Gesture
    {
        public static bool IsModifier(Key k) =>
            k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftShift || k == Key.RightShift ||
            k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin || k == Key.None;

        public static string Format(Key key, ModifierKeys mods)
        {
            var sb = new StringBuilder();
            if ((mods & ModifierKeys.Control) != 0) sb.Append("Ctrl+");
            if ((mods & ModifierKeys.Shift) != 0) sb.Append("Shift+");
            if ((mods & ModifierKeys.Alt) != 0) sb.Append("Alt+");
            sb.Append(key.ToString());
            return sb.ToString();
        }

        public static string Display(string g)
        {
            if (string.IsNullOrEmpty(g)) return "";
            var parts = g.Split('+');
            var last = KeyName(parts[parts.Length - 1]);
            return parts.Length == 1 ? last : string.Join("+", parts.Take(parts.Length - 1)) + "+" + last;
        }

        static string KeyName(string s)
        {
            if (!Enum.TryParse<Key>(s, out var k)) return s;
            if (k >= Key.D0 && k <= Key.D9) return ((int)(k - Key.D0)).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return "Num " + (int)(k - Key.NumPad0);
            switch (k)
            {
                case Key.Space: return "Space";
                case Key.Enter: return "Enter";
                case Key.Left: return "←";
                case Key.Right: return "→";
                case Key.Up: return "↑";
                case Key.Down: return "↓";
                case Key.PageUp: return "PageUp";
                case Key.PageDown: return "PageDown";
                case Key.Back: return "Backspace";
                case Key.Escape: return "Esc";
                case Key.OemPeriod: return ".";
                case Key.OemComma: return ",";
                case Key.OemOpenBrackets: return "[";
                case Key.OemCloseBrackets: return "]";
                case Key.OemPlus: return "=";
                case Key.OemMinus: return "-";
                case Key.OemQuestion: return "/";
                case Key.OemSemicolon: return ";";
                case Key.OemQuotes: return "'";
                case Key.OemPipe: return "\\";
                case Key.OemTilde: return "`";
                case Key.Add: return "Num +";
                case Key.Subtract: return "Num -";
                case Key.Multiply: return "Num *";
                case Key.Divide: return "Num /";
                case Key.Apps: return "Menu";
                case Key.CapsLock: return "CapsLock";
                case Key.MediaPlayPause: return "Media Play/Pause";
                case Key.MediaNextTrack: return "Media Next";
                case Key.MediaPreviousTrack: return "Media Previous";
                case Key.MediaStop: return "Media Stop";
                default: return k.ToString();
            }
        }
    }

    public static class InputDefaults
    {
        static string K(Key k, ModifierKeys m = ModifierKeys.None) => Gesture.Format(k, m);

        public static Dictionary<string, List<string>> KeyStrings()
        {
            var d = new Dictionary<PlayerAction, string[]>
            {
                [PlayerAction.PlayPause] = new[] { K(Key.Space), K(Key.MediaPlayPause) },
                [PlayerAction.Stop] = new[] { K(Key.S), K(Key.MediaStop) },
                [PlayerAction.Next] = new[] { K(Key.PageDown), K(Key.MediaNextTrack) },
                [PlayerAction.Previous] = new[] { K(Key.PageUp), K(Key.MediaPreviousTrack) },
                [PlayerAction.SeekForward] = new[] { K(Key.Right) },
                [PlayerAction.SeekBackward] = new[] { K(Key.Left) },
                [PlayerAction.SeekForwardLong] = new[] { K(Key.Right, ModifierKeys.Control) },
                [PlayerAction.SeekBackwardLong] = new[] { K(Key.Left, ModifierKeys.Control) },
                [PlayerAction.VolumeUp] = new[] { K(Key.Up), K(Key.Add) },
                [PlayerAction.VolumeDown] = new[] { K(Key.Down), K(Key.Subtract) },
                [PlayerAction.Mute] = new[] { K(Key.M) },
                [PlayerAction.ToggleFullscreen] = new[] { K(Key.Enter), K(Key.F) },
                [PlayerAction.ExitFullscreen] = new[] { K(Key.Escape) },
                [PlayerAction.SpeedUp] = new[] { K(Key.OemCloseBrackets), K(Key.C) },
                [PlayerAction.SpeedDown] = new[] { K(Key.OemOpenBrackets), K(Key.X) },
                [PlayerAction.SpeedReset] = new[] { K(Key.Back), K(Key.Z) },
                [PlayerAction.FrameStep] = new[] { K(Key.OemPeriod) },
                [PlayerAction.TogglePlaylist] = new[] { K(Key.L), K(Key.F6) },
                [PlayerAction.OpenFile] = new[] { K(Key.O, ModifierKeys.Control) },
                [PlayerAction.OpenFolder] = new[] { K(Key.O, ModifierKeys.Control | ModifierKeys.Shift) },
                [PlayerAction.Screenshot] = new[] { K(Key.E, ModifierKeys.Control) },
                [PlayerAction.RecordClip] = new[] { K(Key.R) },
                [PlayerAction.SearchSubtitles] = new[] { K(Key.S, ModifierKeys.Control | ModifierKeys.Shift) },
                [PlayerAction.ToggleOnTop] = new[] { K(Key.T, ModifierKeys.Control) },
                [PlayerAction.ToggleMini] = new[] { K(Key.M, ModifierKeys.Control) },
                [PlayerAction.Settings] = new[] { K(Key.F5), K(Key.P, ModifierKeys.Control) },
                [PlayerAction.ContextMenu] = new[] { K(Key.Apps) },
                [PlayerAction.Exit] = new[] { K(Key.Q, ModifierKeys.Control) },
            };
            return d.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.ToList());
        }

        public static Dictionary<string, string> MouseStrings() => new Dictionary<string, string>
        {
            [nameof(MouseTrigger.LeftClick)] = nameof(PlayerAction.PlayPause),
            [nameof(MouseTrigger.LeftDoubleClick)] = nameof(PlayerAction.ToggleFullscreen),
            [nameof(MouseTrigger.RightClick)] = nameof(PlayerAction.ContextMenu),
            [nameof(MouseTrigger.MiddleClick)] = nameof(PlayerAction.Mute),
            [nameof(MouseTrigger.WheelUp)] = nameof(PlayerAction.VolumeUp),
            [nameof(MouseTrigger.WheelDown)] = nameof(PlayerAction.VolumeDown),
            [nameof(MouseTrigger.CtrlWheelUp)] = nameof(PlayerAction.SeekForward),
            [nameof(MouseTrigger.CtrlWheelDown)] = nameof(PlayerAction.SeekBackward),
            [nameof(MouseTrigger.XButton1)] = nameof(PlayerAction.SeekBackward),
            [nameof(MouseTrigger.XButton2)] = nameof(PlayerAction.SeekForward),
        };
    }

    /// <summary>Fast lookup tables built from the current settings.</summary>
    public static class InputMap
    {
        static readonly Dictionary<string, PlayerAction> _keys = new Dictionary<string, PlayerAction>();
        static readonly Dictionary<MouseTrigger, PlayerAction> _mouse = new Dictionary<MouseTrigger, PlayerAction>();

        public static void Rebuild()
        {
            var s = App.Settings;
            _keys.Clear();
            foreach (var kv in s.KeyBindings)
                if (Enum.TryParse(kv.Key, out PlayerAction a) && kv.Value != null)
                    foreach (var g in kv.Value)
                        if (!string.IsNullOrEmpty(g)) _keys[g] = a;

            _mouse.Clear();
            foreach (var kv in s.MouseBindings)
                if (Enum.TryParse(kv.Key, out MouseTrigger t) && Enum.TryParse(kv.Value, out PlayerAction a))
                    _mouse[t] = a;
        }

        public static bool TryGetKey(string gesture, out PlayerAction a) => _keys.TryGetValue(gesture, out a);

        public static PlayerAction Mouse(MouseTrigger t) => _mouse.TryGetValue(t, out var a) ? a : PlayerAction.None;

        public static string DisplayFor(PlayerAction a)
        {
            if (App.Settings.KeyBindings.TryGetValue(a.ToString(), out var l) && l != null && l.Count > 0)
                return Gesture.Display(l[0]);
            return "";
        }
    }
}
