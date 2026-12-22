using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MediaWidget
{
    internal static class Native
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        public static void MakeToolWindow(IntPtr hwnd, bool noActivate)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW;
            if (noActivate) ex |= WS_EX_NOACTIVATE;
            SetWindowLong(hwnd, GWL_EXSTYLE, ex);
        }

        private static readonly IntPtr HWND_TOP = IntPtr.Zero;
        private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_ASYNCWINDOWPOS = 0x4000;
        private const int GWL_STYLE_ = -16;
        private const int WS_CHILD = 0x40000000;
        private const uint WS_POPUP = 0x80000000;

        // Widget als Kindfenster der Taskleiste

        public static IntPtr TaskbarAt(double x, double y)
        {
            IntPtr found = IntPtr.Zero;
            var cls = new StringBuilder(64);
            EnumWindows((h, _) =>
            {
                cls.Clear();
                GetClassName(h, cls, cls.Capacity);
                if (cls.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return true;
                if (!GetWindowRect(h, out RECT r)) return true;
                if (x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        public static bool EmbedInTaskbar(IntPtr hwnd, IntPtr taskbar)
        {
            if (taskbar == IntPtr.Zero || !IsWindow(taskbar)) return false;
            if (GetParent(hwnd) == taskbar) return true;
            int style = GetWindowLong(hwnd, GWL_STYLE_);
            if ((style & WS_CHILD) == 0) SetWindowLong(hwnd, GWL_STYLE_, (int)((uint)style & ~WS_POPUP) | WS_CHILD);
            SetParent(hwnd, taskbar);
            LastEmbedError = Marshal.GetLastWin32Error();
            return GetParent(hwnd) == taskbar;
        }

        public static int LastEmbedError;

        public static bool IsEmbeddedIn(IntPtr hwnd, IntPtr taskbar) =>
            taskbar != IntPtr.Zero && IsWindow(taskbar) && GetParent(hwnd) == taskbar;

        public static void PlaceInTaskbar(IntPtr hwnd, IntPtr taskbar, int x, int width)
        {
            if (!GetWindowRect(taskbar, out RECT r)) return;
            var p = new POINT { X = r.Left, Y = r.Top };
            ScreenToClient(taskbar, ref p);
            int h = r.Bottom - r.Top;
            if (GetWindowRect(hwnd, out RECT cur) && cur.Left == r.Left + x && cur.Top == r.Top && cur.Right - cur.Left == width && cur.Bottom - cur.Top == h)
                return;
            SetWindowPos(hwnd, HWND_TOP, p.X + x, p.Y, width, h, SWP_NOACTIVATE);
        }

        public static void MakeTopmost(IntPtr hwnd) =>
            SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        public static void RaiseInParent(IntPtr hwnd) =>
            SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);

        public static void SetWindowRegion(IntPtr hwnd, int left, int top, int right, int bottom)
        {
            IntPtr rgn = CreateRectRgn(left, top, Math.Max(left, right), Math.Max(top, bottom));
            if (rgn == IntPtr.Zero) return;
            if (SetWindowRgn(hwnd, rgn, true) == 0) DeleteObject(rgn);
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref POINT p);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        private static uint _lastPid;
        private static bool _lastPidIsShell;

        public static double DpiScaleAt(double x, double y)
        {
            try
            {
                IntPtr mon = MonitorFromPoint(new POINT { X = (int)x, Y = (int)y }, 2);
                if (GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX > 0) return dpiX / 96.0;
            }
            catch { }
            return 1.0;
        }

        public static void MoveWindow(IntPtr hwnd, int x, int y) =>
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

        private const uint SWP_NOZORDER = 0x0004;

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

        public static bool IsForegroundShell()
        {
            IntPtr fg = GetForegroundWindow();
            return fg != IntPtr.Zero && IsShellProcess(fg);
        }

        public static (int x, int y) CursorPos()
        {
            GetCursorPos(out POINT p);
            return (p.X, p.Y);
        }

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

        public static bool IsOwnWindowAt(int x, int y)
        {
            return IsOwnWindow(WindowFromPoint(new POINT { X = x, Y = y }));
        }

        public static IntPtr WindowAt(int x, int y) => WindowFromPoint(new POINT { X = x, Y = y });

        public static IntPtr RootOf(IntPtr hwnd) => hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, 2);

        public static bool IsOwnWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint me = (uint)Environment.ProcessId;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == me) return true;
            var root = GetAncestor(hwnd, 2);
            if (root == IntPtr.Zero) return false;
            GetWindowThreadProcessId(root, out pid);
            return pid == me;
        }

        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        public static RECT WindowRect(IntPtr hwnd)
        {
            GetWindowRect(hwnd, out RECT r);
            return r;
        }

        private static bool IsShellProcess(IntPtr hwnd)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return false;
            if (pid == _lastPid) return _lastPidIsShell;

            bool shell = false;
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                shell = p.ProcessName.ToLowerInvariant() is
                    "explorer" or "searchhost" or "searchapp" or "startmenuexperiencehost" or
                    "shellexperiencehost" or "shellhost" or "textinputhost" or "lockapp" or "widgetboard" or "widgets" or
                    "screenclippinghost" or "snippingtool" or "screensketch" or "polaksmediawidget";
            }
            catch { }

            _lastPid = pid;
            _lastPidIsShell = shell;
            return shell;
        }

        public delegate void WinEventDelegate(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;

        public static IntPtr HookForeground(WinEventDelegate callback) =>
            SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, callback, 0, 0, 0);

        private const int GWL_STYLE = -16;
        private const int WS_SYSMENU = 0x00080000;

        public static void RemoveCaptionButtons(IntPtr hwnd) =>
            SetWindowLong(hwnd, GWL_STYLE, GetWindowLong(hwnd, GWL_STYLE) & ~WS_SYSMENU);

        public static void TrimMemory()
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, -1, -1);
        }

        [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

        public static ImageSource GetProcessIcon(string processName)
        {
            try
            {
                var procs = System.Diagnostics.Process.GetProcessesByName(processName);
                string path = null;
                foreach (var p in procs)
                {
                    path ??= ImagePath(p.Id);
                    p.Dispose();
                }
                if (path == null) return null;

                if (ExtractIconEx(path, 0, out IntPtr large, out IntPtr small, 1) == 0) return null;
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(large != IntPtr.Zero ? large : small,
                        Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally
                {
                    if (large != IntPtr.Zero) DestroyIcon(large);
                    if (small != IntPtr.Zero) DestroyIcon(small);
                }
            }
            catch { return null; }
        }

        private static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(0x1000 , false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
            }
            finally { CloseHandle(h); }
        }

        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string file, int index, out IntPtr large, out IntPtr small, uint count);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

        private const int WS_EX_LAYERED = 0x00080000;

        public static void MakeLayered(IntPtr hwnd)
        {
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED);
            SetLayeredWindowAttributes(hwnd, 0, 255, 2);
        }

        public static void SetAlpha(IntPtr hwnd, double opacity) =>
            SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Clamp(opacity * 255, 0, 255), 2);

        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        public const int AbnFullscreenApp = 2;

        public static uint RegisterAppBar(IntPtr hwnd)
        {
            uint msg = RegisterWindowMessage("PolaksMediaWidgetAppBar");
            var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd, uCallbackMessage = msg };
            SHAppBarMessage(0, ref data);
            return msg;
        }

        public static void UnregisterAppBar(IntPtr hwnd)
        {
            var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd };
            SHAppBarMessage(1, ref data);
        }

        public const int HshellWindowCreated = 1, HshellWindowDestroyed = 2;

        public static uint RegisterMessage(string name) => RegisterWindowMessage(name);

        public static uint RegisterShellHook(IntPtr hwnd)
        {
            if (!RegisterShellHookWindow(hwnd)) return 0;
            return RegisterWindowMessage("SHELLHOOK");
        }

        public static void UnregisterShellHook(IntPtr hwnd) => DeregisterShellHookWindow(hwnd);

        [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr hwnd);
        [DllImport("shell32.dll")] private static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);

        public sealed record ScreenInfo(string DeviceName, Rect Bounds, bool Primary);

        public static System.Collections.Generic.List<ScreenInfo> GetScreens()
        {
            var list = new System.Collections.Generic.List<ScreenInfo>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfoEx(hMon, ref mi))
                {
                    var b = mi.rcMonitor;
                    list.Add(new ScreenInfo(mi.szDevice, new Rect(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top), (mi.dwFlags & 1) != 0));
                }
                return true;
            }, IntPtr.Zero);
            list.Sort((a, b) => a.Primary != b.Primary ? (a.Primary ? -1 : 1) : a.Bounds.Left.CompareTo(b.Bounds.Left));
            return list;
        }

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        public const int BackdropMica = 2, BackdropAcrylic = 3;

        public static bool ApplyBackdrop(Window window, int type)
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            SetDarkMode(hwnd, !Theme.IsLight);

            int round = 2;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

            if (Environment.OSVersion.Version.Build < 22621) return false;

            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;

            var m = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref m);
            return DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int)) == 0;
        }

        public static void SetDarkMode(IntPtr hwnd, bool dark)
        {
            int v = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, sizeof(int));
        }

        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)] private struct MARGINS { public int Left, Right, Top, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }
        private delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoEx(IntPtr hMon, ref MONITORINFOEX mi);

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventDelegate proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        public static string AltGrChar(int vk)
        {
            var state = new byte[256];
            state[0x11] = state[0xA2] = 0x80;
            state[0x12] = state[0xA5] = 0x80;
            var buf = new StringBuilder(8);
            IntPtr layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero));
            uint scan = MapVirtualKeyEx((uint)vk, 0, layout);
            int n = ToUnicodeEx((uint)vk, scan, state, buf, buf.Capacity, 0x4, layout);
            if (n == 0) return null;
            if (n < 0) return buf.Length > 0 ? buf.ToString(0, 1) : "´";
            string s = buf.ToString(0, n);
            return s.Length > 0 && !char.IsControl(s[0]) ? s : null;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);
        [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buf, int size, uint flags, IntPtr layout);
    }
}
