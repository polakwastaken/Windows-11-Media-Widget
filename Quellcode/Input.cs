using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace MediaWidget
{
    public sealed class MouseHook : IDisposable
    {
        public const int WheelAny = -3, WheelUp = -1, WheelDown = -2, MiddleButton = 0x04, XButton1 = 0x05, XButton2 = 0x06;
        public const int LeftButton = 0x01, RightButton = 0x02;

        private const int WhMouseLl = 14;
        private const int WmMouseWheel = 0x020A, WmMButtonDown = 0x0207, WmMButtonUp = 0x0208, WmXButtonDown = 0x020B, WmXButtonUp = 0x020C;
        private const int WmLButtonDown = 0x0201, WmRButtonDown = 0x0204;
        private const int WmQuit = 0x0012;

        private readonly Func<int, int, int, bool> _handler;
        private readonly Action<int, int, int> _clickHandler;
        private readonly Dispatcher _dispatcher;
        private readonly LowLevelMouseProc _proc;
        private readonly Thread _thread;
        private volatile uint _threadId;
        private IntPtr _hook;
        private int _swallowUp;
        private int _disposed;

        public MouseHook(Func<int, int, int, bool> handler) : this(handler, null) { }

        public static MouseHook ForClicks(Action<int, int, int> clickHandler) => new(null, clickHandler);

        private MouseHook(Func<int, int, int, bool> handler, Action<int, int, int> clickHandler)
        {
            _handler = handler;
            _clickHandler = clickHandler;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _proc = Callback;
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "MouseHook" };
            _thread.Start();
            ready.Wait(2000);
        }

        private void Run(ManualResetEventSlim ready)
        {
            _threadId = GetCurrentThreadId();
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
            _hook = SetWindowsHookEx(WhMouseLl, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) App.Log($"Maus-Hook konnte nicht installiert werden (Fehler {Marshal.GetLastWin32Error()})");
            ready.Set();

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code < 0) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
            int msg = wParam.ToInt32();

            if (_clickHandler != null)
            {
                if (msg is WmLButtonDown or WmRButtonDown)
                {
                    var click = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    int button = msg == WmLButtonDown ? LeftButton : RightButton;
                    _dispatcher.BeginInvoke(() => _clickHandler(button, click.x, click.y), DispatcherPriority.Send);
                }
                return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
            }

            if ((msg == WmMButtonUp && _swallowUp == MiddleButton) || (msg == WmXButtonUp && _swallowUp is XButton1 or XButton2))
            {
                _swallowUp = 0;
                return new IntPtr(1);
            }

            if (msg is WmMouseWheel or WmMButtonDown or WmXButtonDown)
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                int high = (short)(data.mouseData >> 16);
                int key = msg switch
                {
                    WmMouseWheel => high > 0 ? WheelUp : WheelDown,
                    WmMButtonDown => MiddleButton,
                    _ => high == 1 ? XButton1 : XButton2
                };

                bool swallow;
                try { swallow = _handler(key, data.x, data.y); }
                catch (Exception ex) { App.Log("Maus-Hook-Fehler: " + ex); swallow = false; }
                if (swallow)
                {
                    if (key > 0) _swallowUp = key;
                    return new IntPtr(1);
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        public static int CurrentModifiers()
        {
            int mods = 0;
            if (Down(0x11)) mods |= Hotkeys.ModControl;
            if (Down(0x12)) mods |= Hotkeys.ModAlt;
            if (Down(0x10)) mods |= Hotkeys.ModShift;
            if (Down(0x5B) || Down(0x5C)) mods |= Hotkeys.ModWin;
            return mods;
        }

        private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        public static bool AnyKeyDown()
        {
            for (int vk = 0x08; vk <= 0xFE; vk++)
            {
                if (vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xE8) continue;
                if (Down(vk)) return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        private delegate IntPtr LowLevelMouseProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, LowLevelMouseProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
        [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr wParam, IntPtr lParam);
    }

    public sealed class KeyboardHook : IDisposable
    {
        public static readonly IntPtr OwnInputTag = new(0x504D5701);

        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
        private const int WmQuit = 0x0012;

        private readonly Func<int, bool, bool> _handler;
        private readonly LowLevelKeyboardProc _proc;
        private volatile uint _threadId;
        private IntPtr _hook;
        private int _disposed;

        public KeyboardHook(Func<int, bool, bool> handler)
        {
            _handler = handler;
            _proc = Callback;
            using var ready = new ManualResetEventSlim();
            new Thread(() => Run(ready)) { IsBackground = true, Name = "KeyboardHook" }.Start();
            ready.Wait(2000);
        }

        private void Run(ManualResetEventSlim ready)
        {
            _threadId = GetCurrentThreadId();
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
            _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) App.Log($"Tastatur-Hook konnte nicht installiert werden (Fehler {Marshal.GetLastWin32Error()})");
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int msg = wParam.ToInt32();
                bool down = msg is WmKeyDown or WmSysKeyDown;
                bool up = msg is WmKeyUp or WmSysKeyUp;
                if (down || up)
                {
                    var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if (data.extra != OwnInputTag)
                    {
                        bool swallow;
                        try { swallow = _handler((int)data.vk, down); }
                        catch (Exception ex) { App.Log("Tastatur-Hook-Fehler: " + ex); swallow = false; }
                        if (swallow) return new IntPtr(1);
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT { public uint vk, scan, flags, time; public IntPtr extra; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
        [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr wParam, IntPtr lParam);
    }

    internal static class InputSim
    {
        private const uint InputMouse = 0, InputKeyboard = 1;
        private const uint KeyUpFlag = 0x0002, ExtendedFlag = 0x0001, WheelFlag = 0x0800;

        public static void Key(ushort vk, bool up) => Key(vk, up, IntPtr.Zero);

        public static void OwnKey(ushort vk, bool up) => Key(vk, up, KeyboardHook.OwnInputTag);

        private static void Key(ushort vk, bool up, IntPtr extra)
        {
            bool extended = vk is >= 0x21 and <= 0x2E;
            var input = new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = (up ? KeyUpFlag : 0) | (extended ? ExtendedFlag : 0), dwExtraInfo = extra } }
            };
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }

        public static void Wheel(int delta)
        {
            var input = new INPUT
            {
                type = InputMouse,
                U = new InputUnion { mi = new MOUSEINPUT { mouseData = unchecked((uint)delta), dwFlags = WheelFlag } }
            };
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }

        public static IntPtr Foreground() => GetForegroundWindow();

        public static void BringToFront(IntPtr hwnd)
        {
            IntPtr fg = GetForegroundWindow();
            uint fgThread = GetWindowThreadProcessId(fg, IntPtr.Zero);
            uint myThread = GetCurrentThreadId();
            bool attached = fgThread != myThread && AttachThreadInput(myThread, fgThread, true);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            if (attached) AttachThreadInput(myThread, fgThread, false);
        }

        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);

        public static (int x, int y) Cursor()
        {
            GetCursorPos(out POINT p);
            return (p.X, p.Y);
        }

        public static void MoveCursor(int x, int y) => SetCursorPos(x, y);

        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion U; }
        [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    }
}
