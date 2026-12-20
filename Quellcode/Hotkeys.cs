using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;
using System.Windows.Interop;

namespace MediaWidget
{
    public enum HotkeyAction { PlayPause, Next, Previous, VolumeUp, VolumeDown, Mute, ToggleMenu, NextSource, VolumeWheel }

    public sealed class HotkeyBinding
    {
        public HotkeyAction Action { get; set; }
        public int Modifiers { get; set; }
        public int Key { get; set; }
        public int Key2 { get; set; }
        public bool Global { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsCombo => Key2 != 0;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool BlocksNormalUse => Key != 0 && Modifiers == 0 && Key is not (MouseHook.XButton1 or MouseHook.XButton2);

        [System.Text.Json.Serialization.JsonIgnore]
        public bool EffectiveGlobal => Global;

        public string ActionName => Action switch
        {
            HotkeyAction.PlayPause => "Play / Pause",
            HotkeyAction.Next => "Nächster Titel",
            HotkeyAction.Previous => "Vorheriger Titel",
            HotkeyAction.VolumeUp => "Lauter",
            HotkeyAction.VolumeDown => "Leiser",
            HotkeyAction.Mute => "Stumm",
            HotkeyAction.ToggleMenu => "Menü öffnen",
            HotkeyAction.NextSource => "Quelle wechseln",
            HotkeyAction.VolumeWheel => "Lautstärke per Mausrad",
            _ => Action.ToString()
        };

        public string KeyText
        {
            get
            {
                if (Key == 0) return "Kürzel festlegen";
                var sb = new StringBuilder(ModifierText(Modifiers));
                string mouse = Key switch
                {
                    MouseHook.WheelAny => "Mausrad",
                    MouseHook.WheelUp => "Mausrad hoch",
                    MouseHook.WheelDown => "Mausrad runter",
                    MouseHook.MiddleButton => "Mittlere Maustaste",
                    MouseHook.XButton1 => "Maustaste Zurück",
                    MouseHook.XButton2 => "Maustaste Vor",
                    _ => null
                };
                if (mouse != null) return sb.Append(mouse).ToString();
                sb.Append(KeyName(Key));
                if (Key2 != 0) sb.Append(" + ").Append(KeyName(Key2));
                return sb.ToString();
            }
        }

        public static string KeyName(int vk)
        {
            {
                var k = KeyInterop.KeyFromVirtualKey(vk);
                return k switch
                {
                    System.Windows.Input.Key.Space => "Leertaste",
                    System.Windows.Input.Key.Left => "←",
                    System.Windows.Input.Key.Right => "→",
                    System.Windows.Input.Key.Up => "↑",
                    System.Windows.Input.Key.Down => "↓",
                    System.Windows.Input.Key.MediaPlayPause => "Medien Play/Pause",
                    System.Windows.Input.Key.MediaNextTrack => "Medien Weiter",
                    System.Windows.Input.Key.MediaPreviousTrack => "Medien Zurück",
                    System.Windows.Input.Key.MediaStop => "Medien Stopp",
                    System.Windows.Input.Key.VolumeUp => "Lauter-Taste",
                    System.Windows.Input.Key.VolumeDown => "Leiser-Taste",
                    System.Windows.Input.Key.VolumeMute => "Stumm-Taste",
                    System.Windows.Input.Key.Scroll => "Rollen",
                    >= System.Windows.Input.Key.NumPad0 and <= System.Windows.Input.Key.NumPad9 => "Num " + ((int)k - (int)System.Windows.Input.Key.NumPad0),
                    >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 => ((int)k - (int)System.Windows.Input.Key.D0).ToString(),
                    _ => k.ToString()
                };
            }
        }

        public static string ModifierText(int mods)
        {
            var sb = new StringBuilder();
            if ((mods & Hotkeys.ModWin) != 0) sb.Append("Win + ");
            if ((mods & Hotkeys.ModControl) != 0) sb.Append("Strg + ");
            if ((mods & Hotkeys.ModAlt) != 0) sb.Append("Alt + ");
            if ((mods & Hotkeys.ModShift) != 0) sb.Append("Umschalt + ");
            return sb.ToString();
        }

        public static IEnumerable<HotkeyAction> AllActions => (HotkeyAction[])Enum.GetValues(typeof(HotkeyAction));
    }

    public sealed class Hotkeys : IDisposable
    {
        public const int ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8;
        private const int ModNoRepeat = 0x4000;
        private const int WmHotkey = 0x0312;
        private const ushort MaskKey = 0xE8;

        private readonly HwndSource _source;
        private readonly Dictionary<HotkeyBinding, string> _problems = new();

        private sealed class KeyEntry
        {
            public int Id, Mods, Key;
            public HotkeyAction Action;
            public bool Global, Registered;
        }
        private readonly List<KeyEntry> _keys = new();
        private readonly Dictionary<int, KeyEntry> _byId = new();
        private bool _hover;

        private volatile HotkeyBinding[] _mouseBindings = Array.Empty<HotkeyBinding>();
        private MouseHook _mouseHook;

        public Hotkeys()
        {
            var p = new HwndSourceParameters("PolaksMediaWidgetHotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 };
            _source = new HwndSource(p);
            _source.AddHook(WndProc);
        }

        public string Problem(HotkeyBinding b) => _problems.TryGetValue(b, out var p) ? p : null;
        public bool Failed(HotkeyBinding b) => _problems.ContainsKey(b);

        public static bool IsMouseKey(int key) => key is MouseHook.WheelAny or MouseHook.WheelUp or MouseHook.WheelDown or MouseHook.MiddleButton or MouseHook.XButton1 or MouseHook.XButton2;

        private static bool IsWheel(int k) => k is MouseHook.WheelAny or MouseHook.WheelUp or MouseHook.WheelDown;

        private static bool Collides(HotkeyBinding a, HotkeyBinding b)
        {
            if (a.Modifiers != b.Modifiers || a.Key2 != b.Key2) return false;
            if (a.Key == b.Key) return true;
            return (a.Key == MouseHook.WheelAny && IsWheel(b.Key)) || (b.Key == MouseHook.WheelAny && IsWheel(a.Key));
        }

        public void Apply(IEnumerable<HotkeyBinding> bindings)
        {
            foreach (var k in _keys) Unregister(k);
            _keys.Clear();
            _byId.Clear();
            _problems.Clear();
            _hover = IsCursorOverWidget();

            var mouse = new List<HotkeyBinding>();
            var combos = new List<HotkeyBinding>();
            var active = new List<HotkeyBinding>();

            foreach (var b in bindings)
            {
                if (b.Key == 0) continue;
                if (active.Exists(o => Collides(o, b)))
                {
                    _problems[b] = "Doppelt vergeben";
                    continue;
                }
                active.Add(b);

                if (IsMouseKey(b.Key))
                {
                    mouse.Add(b);
                    continue;
                }
                if (b.IsCombo)
                {
                    combos.Add(b);
                    continue;
                }

                var entry = new KeyEntry { Id = _keys.Count + 1, Mods = b.Modifiers, Key = b.Key, Action = b.Action, Global = b.EffectiveGlobal };
                if (!Register(entry))
                {
                    _problems[b] = "Bereits belegt";
                    App.Log($"RegisterHotKey fehlgeschlagen für {b.KeyText} (Fehler {Marshal.GetLastWin32Error()})");
                    continue;
                }
                _keys.Add(entry);
                _byId[entry.Id] = entry;
                if (!entry.Global && !_hover) Unregister(entry);
            }

            _mouseBindings = mouse.ToArray();

            _mouseHook?.Dispose();
            _mouseHook = mouse.Count > 0 ? new MouseHook(OnMouse) : null;

            _comboBindings = combos.ToArray();
            _keyboardHook?.Dispose();
            _keyboardHook = combos.Count > 0 ? new KeyboardHook(OnKey) : null;
        }

        // Zwei-Tasten-Kombinationen

        private volatile HotkeyBinding[] _comboBindings = Array.Empty<HotkeyBinding>();
        private KeyboardHook _keyboardHook;
        private int _prefixKey;
        private bool _prefixUsed;
        private readonly HashSet<int> _swallowKeyUp = new();

        private bool ComboInScope(HotkeyBinding b) => b.EffectiveGlobal || IsCursorOverWidget();

        private bool OnKey(int vk, bool down)
        {
            if (vk == MaskKey) return false;
            var combos = _comboBindings;

            if (!down)
            {
                if (_swallowKeyUp.Remove(vk)) return true;
                if (vk != _prefixKey) return false;
                _prefixKey = 0;
                if (!_prefixUsed)
                {
                    InputSim.OwnKey((ushort)vk, false);
                    InputSim.OwnKey((ushort)vk, true);
                }
                return true;
            }

            if (_prefixKey != 0)
            {
                if (vk == _prefixKey) return true;
                if (IsModifierVk(vk)) return false;
                int mods = MouseHook.CurrentModifiers();
                foreach (var b in combos)
                {
                    if (b.Key != _prefixKey || b.Key2 != vk || b.Modifiers != mods || !ComboInScope(b)) continue;
                    _prefixUsed = true;
                    _swallowKeyUp.Add(vk);
                    MaskModifierRelease(mods);
                    var action = b.Action;
                    _source.Dispatcher.BeginInvoke(() => Execute(action));
                    return true;
                }
                if (!_prefixUsed)
                {
                    int prefix = _prefixKey;
                    _prefixKey = 0;
                    InputSim.OwnKey((ushort)prefix, false);
                    InputSim.OwnKey((ushort)vk, false);
                    return true;
                }
                return false;
            }

            if (IsModifierVk(vk) || combos.Length == 0) return false;
            int m = MouseHook.CurrentModifiers();
            foreach (var b in combos)
            {
                if (b.Key != vk || b.Modifiers != m || !ComboInScope(b)) continue;
                _prefixKey = vk;
                _prefixUsed = false;
                return true;
            }
            return false;
        }

        private static bool IsModifierVk(int vk) =>
            vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

        private bool Register(KeyEntry k)
        {
            if (!k.Registered) k.Registered = RegisterHotKey(_source.Handle, k.Id, k.Mods | ModNoRepeat, k.Key);
            return k.Registered;
        }

        private void Unregister(KeyEntry k)
        {
            if (k.Registered) UnregisterHotKey(_source.Handle, k.Id);
            k.Registered = false;
        }

        public static volatile IntPtr IgnoredWindow;

        public static int FiredCount;

        private static bool IsOverWidget(int x, int y)
        {
            var h = Native.WindowAt(x, y);
            return h != IntPtr.Zero && Native.RootOf(h) != IgnoredWindow && Native.IsOwnWindow(h);
        }

        private static bool IsCursorOverWidget()
        {
            var (x, y) = InputSim.Cursor();
            return IsOverWidget(x, y);
        }

        public void RefreshHover()
        {
            bool hover = IsCursorOverWidget();
            if (hover == _hover) return;
            _hover = hover;
            foreach (var k in _keys)
            {
                if (k.Global) continue;
                if (hover) Register(k);
                else Unregister(k);
            }
        }

        private bool OnMouse(int key, int x, int y)
        {
            var bindings = _mouseBindings;
            if (bindings.Length == 0) return false;
            int mods = MouseHook.CurrentModifiers();
            bool? over = null;
            foreach (var b in bindings)
            {
                if (b.Modifiers != mods) continue;
                bool wheel = b.Key == MouseHook.WheelAny && key is MouseHook.WheelUp or MouseHook.WheelDown;
                if (!wheel && b.Key != key) continue;
                if (!b.EffectiveGlobal && !(over ??= IsOverWidget(x, y))) continue;

                MaskModifierRelease(mods);
                if (wheel)
                {
                    float delta = key == MouseHook.WheelUp ? 0.02f : -0.02f;
                    if (App.DryRun) { System.Threading.Interlocked.Increment(ref FiredCount); App.Log($"  AUSGELÖST: VolumeWheel {(delta > 0 ? "lauter" : "leiser")}"); }
                    else _source.Dispatcher.BeginInvoke(() => App.Widget?.ChangeVolume(delta));
                }
                else
                {
                    var action = b.Action;
                    _source.Dispatcher.BeginInvoke(() => Execute(action));
                }
                return true;
            }
            return false;
        }

        private static void MaskModifierRelease(int mods)
        {
            if ((mods & (ModAlt | ModWin)) == 0) return;
            InputSim.Key(MaskKey, false);
            InputSim.Key(MaskKey, true);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey && _byId.TryGetValue(wParam.ToInt32(), out var entry))
            {
                handled = true;
                if (!entry.Global && !IsCursorOverWidget())
                {
                    RefreshHover();
                    return IntPtr.Zero;
                }
                var action = entry.Action;
                _source.Dispatcher.BeginInvoke(() => Execute(action));
            }
            return IntPtr.Zero;
        }

        private static void Execute(HotkeyAction action)
        {
            if (App.DryRun)
            {
                System.Threading.Interlocked.Increment(ref FiredCount);
                App.Log($"  AUSGELÖST: {action}");
                return;
            }
            try
            {
                var m = App.Media;
                switch (action)
                {
                    case HotkeyAction.PlayPause: m.TogglePlayPause(); break;
                    case HotkeyAction.Next: m.Next(); break;
                    case HotkeyAction.Previous: m.Previous(); break;
                    case HotkeyAction.VolumeUp: App.Widget?.ChangeVolume(0.05f); break;
                    case HotkeyAction.VolumeDown: App.Widget?.ChangeVolume(-0.05f); break;
                    case HotkeyAction.Mute: App.Widget?.ToggleMute(); break;
                    case HotkeyAction.ToggleMenu: App.Widget?.ToggleFlyoutPublic(); break;
                    case HotkeyAction.NextSource: m.SelectNext(); break;
                }
            }
            catch (Exception ex)
            {
                App.Log($"Tastenkürzel {action} fehlgeschlagen: {ex}");
            }
        }

        public void Dispose()
        {
            _mouseHook?.Dispose();
            _mouseHook = null;
            _keyboardHook?.Dispose();
            _keyboardHook = null;
            foreach (var k in _keys) Unregister(k);
            _source.Dispose();
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, int modifiers, int vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }
}
