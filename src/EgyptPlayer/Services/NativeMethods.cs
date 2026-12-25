using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

// Windows DLLs used through P/Invoke are only ever loaded from System32 (never from the app or current folder)
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace EgyptPlayer.Services
{
    internal static class NativeMethods
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(int dwProcessId);

        [DllImport("user32.dll")]
        public static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        static extern bool ReleaseCapture();

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);

        /// <summary>Full bounds (in WPF units) of the monitor the window is on.</summary>
        public static Rect? MonitorBounds(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return null;
                var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfo(mon, ref mi)) return null;
                var src = PresentationSource.FromVisual(w);
                var m = src?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                var tl = m.Transform(new Point(mi.rcMonitor.Left, mi.rcMonitor.Top));
                var br = m.Transform(new Point(mi.rcMonitor.Right, mi.rcMonitor.Bottom));
                return new Rect(tl, br);
            }
            catch { return null; }
        }

        /// <summary>Work area (screen minus the taskbar, in WPF units) of the monitor the window is on.</summary>
        public static Rect? WorkArea(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return null;
                var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfo(mon, ref mi)) return null;
                var src = PresentationSource.FromVisual(w);
                var m = src?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                return new Rect(m.Transform(new Point(mi.rcWork.Left, mi.rcWork.Top)), m.Transform(new Point(mi.rcWork.Right, mi.rcWork.Bottom)));
            }
            catch { return null; }
        }

        /// <summary>Hides a window from the screen for a moment (no flicker while it changes size).</summary>
        public static void Cloak(Window w, bool on)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int v = on ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 13 /* DWMWA_CLOAK */, ref v, 4);
            }
            catch { }
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>Starts the native "move window" loop, as if the title bar were dragged.</summary>
        public static void StartWindowDrag(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                System.Windows.Input.Mouse.Capture(null);
                ReleaseCapture();
                SendMessage(hwnd, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
            }
            catch { }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        public static extern int StrCmpLogicalW(string a, string b);

        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint esFlags);

        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001, ES_DISPLAY_REQUIRED = 0x00000002;
        static bool _awake;

        /// <summary>Prevents the screen from sleeping while a video plays.</summary>
        public static void KeepAwake(bool on)
        {
            if (on == _awake) return;
            _awake = on;
            try { SetThreadExecutionState(on ? ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED : ES_CONTINUOUS); } catch { }
        }

        public static void NotifyAssocChanged()
        {
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        /// <summary>Dark title bar (Win10 2004+) and caption color (Win11).</summary>
        public static void StyleTitleBar(Window w, bool dark, Color caption, Color text)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int d = dark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref d, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref d, 4);
                int c = caption.R | (caption.G << 8) | (caption.B << 16);
                DwmSetWindowAttribute(hwnd, 35, ref c, 4);
                int t = text.R | (text.G << 8) | (text.B << 16);
                DwmSetWindowAttribute(hwnd, 36, ref t, 4);
            }
            catch { }
        }
    }
}
