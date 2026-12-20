using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MediaWidget
{
    public partial class SettingsWindow : Window
    {
        private HotkeyBinding _capturing;
        private Button _captureButton;

        public SettingsWindow()
        {
            InitializeComponent();

            var s = App.Settings;
            ShowTitleSwitch.IsChecked = s.ShowTitle;
            ShowArtistSwitch.IsChecked = s.ShowArtist;
            ShowCoverSwitch.IsChecked = s.ShowCover;
            ShowProgressSwitch.IsChecked = s.ShowProgress;
            HidePausedSwitch.IsChecked = s.HideWhenPaused;
            ToastSwitch.IsChecked = s.ShowSongToast;
            ButtonsSwitch.IsChecked = s.ButtonsVisibleByDefault;
            UpdatesSwitch.IsChecked = s.CheckUpdates;
            AutostartSwitch.IsChecked = AppSettings.AutostartEnabled;
            PlaceLeft.IsChecked = s.Placement is not ("Right" or "Start");
            PlaceStart.IsChecked = s.Placement == "Start";
            PlaceRight.IsChecked = s.Placement == "Right";
            BuildMonitorList();
            BuildSourcesList();
            BuildHotkeysList();
            UpdateAbout();

            SourceInitialized += (_, _) =>
            {
                ApplyBackdrop();
                Hotkeys.IgnoredWindow = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            };
            Closed += (_, _) => Hotkeys.IgnoredWindow = IntPtr.Zero;
            Loaded += (_, _) => ShowPage(PageDisplay);
            PreviewKeyDown += OnPreviewKeyDown;
            PreviewKeyUp += OnPreviewKeyUp;
            PreviewMouseWheel += OnPreviewMouseWheel;
            PreviewMouseDown += OnPreviewMouseDown;
            Deactivated += (_, _) => CancelCapture();
            Theme.Changed += OnThemeChanged;
            App.Media.Changed += OnMediaChanged;
            Updater.StateChanged += OnUpdaterChanged;
            Closed += (_, _) =>
            {
                Theme.Changed -= OnThemeChanged;
                App.Media.Changed -= OnMediaChanged;
                Updater.StateChanged -= OnUpdaterChanged;
            };
        }

        private void OnThemeChanged() => ApplyBackdrop();
        private void OnUpdaterChanged() => Dispatcher.BeginInvoke(UpdateAbout);

        private void OnMediaChanged(MediaChange change)
        {
            if (change.HasFlag(MediaChange.Sources) && PageSources.Visibility == Visibility.Visible)
                UpdateSourcesList();
        }

        private void ApplyBackdrop()
        {
            if (Native.ApplyBackdrop(this, Native.BackdropMica)) Backdrop.Background = Brushes.Transparent;
            else Backdrop.SetResourceReference(Border.BackgroundProperty, "FallbackBg");
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (Pages == null) return;
            FrameworkElement target =
                sender == NavPosition ? PagePosition :
                sender == NavSources ? PageSources :
                sender == NavHotkeys ? PageHotkeys :
                sender == NavSystem ? PageSystem :
                sender == NavAbout ? PageAbout : PageDisplay;
            if (target == PageSources) BuildSourcesList();
            CancelCapture();
            ShowPage(target);
        }

        private void ShowPage(FrameworkElement target)
        {
            foreach (FrameworkElement page in Pages.Children)
                page.Visibility = page == target ? Visibility.Visible : Visibility.Collapsed;

            var shift = Anim.EnsureTranslate(target);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            target.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            shift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        }

        private void Setting_Click(object sender, RoutedEventArgs e)
        {
            var s = App.Settings;
            bool buttonsBefore = s.ButtonsVisibleByDefault;

            s.ShowTitle = ShowTitleSwitch.IsChecked == true;
            s.ShowArtist = ShowArtistSwitch.IsChecked == true;
            s.ShowCover = ShowCoverSwitch.IsChecked == true;
            s.ShowProgress = ShowProgressSwitch.IsChecked == true;
            s.HideWhenPaused = HidePausedSwitch.IsChecked == true;
            s.ShowSongToast = ToastSwitch.IsChecked == true;
            s.ButtonsVisibleByDefault = ButtonsSwitch.IsChecked == true;
            s.CheckUpdates = UpdatesSwitch.IsChecked == true;

            App.SettingsChanged();
            if (buttonsBefore != s.ButtonsVisibleByDefault)
                App.Widget?.SetButtonsVisible(s.ButtonsVisibleByDefault);
        }

        private void BuildMonitorList()
        {
            MonitorPanel.Children.Clear();
            var screens = Native.GetScreens();
            string current = App.Settings.Monitor;
            bool anyChecked = false;

            for (int i = 0; i < screens.Count; i++)
            {
                var sc = screens[i];
                bool isChecked = sc.DeviceName == current || (string.IsNullOrEmpty(current) && sc.Primary);
                anyChecked |= isChecked;

                var rb = new RadioButton
                {
                    GroupName = "Monitor",
                    Content = sc.Primary ? $"{i + 1} · Haupt" : $"{i + 1}",
                    Tag = sc.Primary ? "" : sc.DeviceName,
                    IsChecked = isChecked,
                    Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0)
                };
                rb.SetResourceReference(StyleProperty, "Segment");
                rb.Click += Monitor_Click;
                MonitorPanel.Children.Add(rb);
            }

            if (!anyChecked && MonitorPanel.Children.Count > 0)
                ((RadioButton)MonitorPanel.Children[0]).IsChecked = true;
        }

        private DockPanel NewRow(UIElement icon, UIElement right, string title, string desc = null)
        {
            var row = new DockPanel { Style = (Style)Resources["Row"] };
            row.Children.Add(icon);
            if (right != null)
            {
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
            }
            var label = new StackPanel { Style = (Style)Resources["RowLabel"] };
            label.Children.Add(new TextBlock { Text = title, Style = (Style)Resources["RowTitle"], TextTrimming = TextTrimming.CharacterEllipsis });
            if (desc != null) label.Children.Add(new TextBlock { Text = desc, Style = (Style)Resources["RowDesc"], TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(label);
            return row;
        }

        private TextBlock IconGlyph(string glyph) => new() { Text = glyph, Style = (Style)Resources["RowIcon"] };

        private void AddSeparatorIfNeeded(Panel group)
        {
            if (group.Children.Count > 0) group.Children.Add(new Border { Style = (Style)Resources["Sep"] });
        }

        private sealed class SourceRow
        {
            public Image Icon;
            public TextBlock Glyph, Title, Desc;
            public ToggleButton Toggle;
        }
        private readonly Dictionary<string, SourceRow> _sourceRows = new();
        private readonly HashSet<string> _iconRequested = new();

        private void BuildSourcesList()
        {
            SourcesGroup.Children.Clear();
            _sourceRows.Clear();
            var running = App.Media.Sources.ToDictionary(x => x.Id);
            var known = App.Settings.KnownSources
                .OrderByDescending(k => running.ContainsKey(k.Key))
                .ThenBy(k => k.Value, StringComparer.CurrentCultureIgnoreCase)
                .Select(k => k.Key)
                .ToList();

            foreach (var id in known) AddSourceRow(id);
            if (known.Count == 0)
                SourcesGroup.Children.Add(NewRow(IconGlyph(""), null, "Noch keine Quellen erkannt"));
            UpdateSourcesList();
        }

        private void AddSourceRow(string id)
        {
            if (_sourceRows.Count == 0) SourcesGroup.Children.Clear();
            var r = new SourceRow
            {
                Icon = new Image { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed },
                Glyph = IconGlyph(""),
                Title = new TextBlock { Style = (Style)Resources["RowTitle"], TextTrimming = TextTrimming.CharacterEllipsis },
                Desc = new TextBlock { Style = (Style)Resources["RowDesc"], TextTrimming = TextTrimming.CharacterEllipsis },
                Toggle = new ToggleButton { IsChecked = !App.Settings.IsHidden(id), VerticalAlignment = VerticalAlignment.Center }
            };
            RenderOptions.SetBitmapScalingMode(r.Icon, BitmapScalingMode.HighQuality);
            r.Toggle.SetResourceReference(StyleProperty, "ToggleSwitch");
            r.Toggle.Click += (_, _) =>
            {
                App.Settings.SetHidden(id, r.Toggle.IsChecked != true);
                App.Media.SyncSources();
                UpdateSourcesList();
            };

            var iconHost = new Grid { Width = 20, VerticalAlignment = VerticalAlignment.Center };
            iconHost.Children.Add(r.Glyph);
            iconHost.Children.Add(r.Icon);

            var row = new DockPanel { Style = (Style)Resources["Row"] };
            row.Children.Add(iconHost);
            DockPanel.SetDock(r.Toggle, Dock.Right);
            row.Children.Add(r.Toggle);
            var label = new StackPanel { Style = (Style)Resources["RowLabel"] };
            label.Children.Add(r.Title);
            label.Children.Add(r.Desc);
            row.Children.Add(label);

            AddSeparatorIfNeeded(SourcesGroup);
            SourcesGroup.Children.Add(row);
            _sourceRows[id] = r;
        }

        private void UpdateSourcesList()
        {
            var running = App.Media.Sources.ToDictionary(x => x.Id);
            foreach (var (id, storedName) in App.Settings.KnownSources)
            {
                if (!_sourceRows.TryGetValue(id, out var r))
                {
                    AddSourceRow(id);
                    r = _sourceRows[id];
                }
                running.TryGetValue(id, out var src);
                bool hidden = App.Settings.IsHidden(id);

                r.Title.Text = src?.Name ?? storedName;
                r.Desc.Text = hidden ? "Ausgeblendet" : src == null ? "Nicht geöffnet" : src.IsPlaying ? "Spielt gerade" : "Geöffnet";
                if (r.Toggle.IsChecked != !hidden) r.Toggle.IsChecked = !hidden;

                var icon = src?.Icon ?? SourceInfo.CachedIcon(id);
                if (icon == null && _iconRequested.Add(id)) _ = LoadSourceIconAsync(id);
                if (!ReferenceEquals(r.Icon.Source, icon)) r.Icon.Source = icon;
                r.Icon.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;
                r.Glyph.Visibility = icon != null ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private async System.Threading.Tasks.Task LoadSourceIconAsync(string id)
        {
            await SourceInfo.DescribeAsync(id);
            if (PageSources.Visibility == Visibility.Visible) UpdateSourcesList();
        }

        private void BuildHotkeysList()
        {
            HotkeysGroup.Children.Clear();
            var list = App.Settings.Hotkeys;

            foreach (var b in list.ToList())
            {
                AddSeparatorIfNeeded(HotkeysGroup);
                HotkeysGroup.Children.Add(CreateHotkeyRow(b));
            }

            if (list.Count == 0)
            {
                var empty = NewRow(IconGlyph(""), null, "Keine Tastenkürzel", "Mit „Hinzufügen“ ein eigenes Kürzel anlegen");
                HotkeysGroup.Children.Add(empty);
            }
        }

        private static string ScopeTip(HotkeyBinding b) => b.Global
            ? (b.BlocksNormalUse
                ? "Global: funktioniert überall in Windows. Achtung: ohne Strg/Alt/Umschalt/Win ist diese Taste bzw. das Mausrad dann in keinem Programm mehr normal nutzbar"
                : "Global: funktioniert überall in Windows")
            : "Widget: funktioniert nur, wenn die Maus über dem Widget oder dem Menü ist";

        private DockPanel CreateHotkeyRow(HotkeyBinding b)
        {
            var actionBtn = new Button { VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(1) };
            actionBtn.SetResourceReference(StyleProperty, "TextButton");
            var actionContent = new StackPanel { Orientation = Orientation.Horizontal };
            actionContent.Children.Add(new TextBlock { Text = b.ActionName, VerticalAlignment = VerticalAlignment.Center, MinWidth = 96 });
            actionContent.Children.Add(new TextBlock { Text = "", FontSize = 9, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontFamily = (FontFamily)Application.Current.Resources["IconFont"] });
            actionBtn.Content = actionContent;
            actionBtn.Click += (_, _) => ShowActionMenu(actionBtn, b);

            var keyBtn = new Button { VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 6, 12, 6), BorderThickness = new Thickness(1), Margin = new Thickness(8, 0, 0, 0), Width = 172 };
            keyBtn.SetResourceReference(StyleProperty, "TextButton");
            keyBtn.Content = new TextBlock { Text = b.KeyText, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = b.KeyText };
            keyBtn.Click += (_, _) => StartCapture(b, keyBtn);

            var delBtn = new Button { Content = "", Margin = new Thickness(6, 0, -6, 0), ToolTip = "Entfernen" };
            delBtn.SetResourceReference(StyleProperty, "IconButtonLarge");
            delBtn.Click += (_, _) =>
            {
                App.Settings.Hotkeys.Remove(b);
                App.Settings.Save();
                App.ApplyHotkeys();
                BuildHotkeysList();
            };

            var scopeSwitch = new ToggleButton
            {
                Content = b.EffectiveGlobal ? "Global" : "Widget",
                IsChecked = b.EffectiveGlobal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = ScopeTip(b)
            };
            scopeSwitch.SetResourceReference(StyleProperty, "MiniToggleSwitch");
            ToolTipService.SetShowOnDisabled(scopeSwitch, true);
            scopeSwitch.Click += (_, _) =>
            {
                b.Global = scopeSwitch.IsChecked == true;
                scopeSwitch.Content = b.Global ? "Global" : "Widget";
                scopeSwitch.ToolTip = ScopeTip(b);
                Anim.SlideSwitchKnob(scopeSwitch, b.Global);
                App.Settings.Save();
                App.ApplyHotkeys();
            };

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(scopeSwitch);
            right.Children.Add(keyBtn);
            right.Children.Add(delBtn);

            var row = new DockPanel { Style = (Style)Resources["Row"] };
            row.Children.Add(IconGlyph(""));
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);

            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 8, 16, 8), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(actionBtn);
            if (App.HotkeyService?.Problem(b) is { } problem)
            {
                var warn = new TextBlock { Text = problem, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x99, 0xA4)), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(warn);
            }
            row.Children.Add(left);
            return row;
        }

        private void ShowActionMenu(Button anchor, HotkeyBinding binding)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
            foreach (var action in HotkeyBinding.AllActions)
            {
                var probe = new HotkeyBinding { Action = action };
                var item = new MenuItem { Header = probe.ActionName, IsChecked = binding.Action == action };
                item.Click += (_, _) =>
                {
                    bool wasWheel = binding.Action == HotkeyAction.VolumeWheel;
                    binding.Action = action;
                    if (wasWheel != (action == HotkeyAction.VolumeWheel)) binding.Key = 0;
                    App.Settings.Save();
                    App.ApplyHotkeys();
                    BuildHotkeysList();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private void AddHotkey_Click(object sender, RoutedEventArgs e)
        {
            var used = App.Settings.Hotkeys.Select(h => h.Action).ToHashSet();
            var action = HotkeyBinding.AllActions.FirstOrDefault(a => !used.Contains(a));
            var binding = new HotkeyBinding { Action = action };
            App.Settings.Hotkeys.Add(binding);
            App.Settings.Save();

            if (App.Settings.Hotkeys.Count == 1) HotkeysGroup.Children.Clear();
            AddSeparatorIfNeeded(HotkeysGroup);
            var row = CreateHotkeyRow(binding);
            HotkeysGroup.Children.Add(row);
            Anim.FadeIn(row, 260);
        }

        public async System.Threading.Tasks.Task RunHotkeyTestAsync()
        {
            var original = App.Settings.Hotkeys;
            App.Settings.Hotkeys = new System.Collections.Generic.List<HotkeyBinding>();
            NavHotkeys.IsChecked = true;
            Activate();
            await System.Threading.Tasks.Task.Delay(800);

            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (InputSim.Foreground() != hwnd)
            {
                InputSim.BringToFront(hwnd);
                await System.Threading.Tasks.Task.Delay(400);
            }
            if (InputSim.Foreground() != hwnd)
            {
                App.Log("ABBRUCH: Einstellungsfenster ist nicht im Vordergrund");
                App.Settings.Hotkeys = original;
                return;
            }

            var cases = new (string name, HotkeyAction action, ushort[] mods, ushort key, int wheel, bool repeat, string expect)[]
            {
                ("Strg+Alt+P", HotkeyAction.PlayPause, new ushort[] { 0x11, 0x12 }, 0x50, 0, false, "Strg + Alt + P"),
                ("Strg+Umschalt+F5", HotkeyAction.Next, new ushort[] { 0x11, 0x10 }, 0x74, 0, false, "Strg + Umschalt + F5"),
                ("Alt+E", HotkeyAction.Previous, new ushort[] { 0x12 }, 0x45, 0, false, "Alt + E"),
                ("Strg+Pfeil rechts", HotkeyAction.VolumeUp, new ushort[] { 0x11 }, 0x27, 0, false, "Strg + →"),
                ("Strg+Alt+Umschalt+M (gehalten)", HotkeyAction.Mute, new ushort[] { 0x11, 0x12, 0x10 }, 0x4D, 0, true, "Strg + Alt + Umschalt + M"),
                ("Strg+7", HotkeyAction.VolumeDown, new ushort[] { 0x11 }, 0x37, 0, false, "Strg + 7"),
                ("E allein", HotkeyAction.ToggleMenu, Array.Empty<ushort>(), 0x45, 0, false, "E"),
                ("Strg+Alt+Q = AltGr @ (abgelehnt, nur DE-Layout)", HotkeyAction.ToggleMenu, new ushort[] { 0x11, 0x12 }, 0x51, 0, false,
                    Native.AltGrChar(0x51) != null ? "Kürzel festlegen" : "Strg + Alt + Q"),
                ("Alt+Mausrad 3 Raster", HotkeyAction.VolumeWheel, new ushort[] { 0x12 }, 0, 3, false, "Alt + Mausrad"),
                ("Strg+Mausrad runter", HotkeyAction.NextSource, new ushort[] { 0x11 }, 0, -2, false, "Strg + Mausrad runter"),
                ("Mausrad hoch allein (nur Widget)", HotkeyAction.Mute, Array.Empty<ushort>(), 0, 1, false, "Mausrad hoch")
            };

            var r = Native.WindowRect(hwnd);
            var cursorBefore = InputSim.Cursor();
            InputSim.MoveCursor((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);

            var bindings = new System.Collections.Generic.List<HotkeyBinding>();
            int ok = 0;
            foreach (var c in cases)
            {
                var b = new HotkeyBinding { Action = c.action, Global = true };
                App.Settings.Hotkeys.Add(b);
                bindings.Add(b);
                BuildHotkeysList();
                StartCapture(b, new Button { Content = new TextBlock() });
                await System.Threading.Tasks.Task.Delay(350);

                foreach (var m in c.mods) { InputSim.Key(m, false); await System.Threading.Tasks.Task.Delay(30); }
                if (c.key != 0)
                {
                    InputSim.Key(c.key, false);
                    if (c.repeat)
                    {
                        await System.Threading.Tasks.Task.Delay(40);
                        InputSim.Key(c.key, false);
                        await System.Threading.Tasks.Task.Delay(40);
                        InputSim.Key(c.key, false);
                    }
                    await System.Threading.Tasks.Task.Delay(30);
                    InputSim.Key(c.key, true);
                }
                else
                {
                    for (int i = 0; i < Math.Abs(c.wheel); i++)
                    {
                        InputSim.Wheel(c.wheel > 0 ? 120 : -120);
                        await System.Threading.Tasks.Task.Delay(40);
                    }
                }
                for (int i = c.mods.Length - 1; i >= 0; i--) { InputSim.Key(c.mods[i], true); await System.Threading.Tasks.Task.Delay(30); }
                await System.Threading.Tasks.Task.Delay(450);

                bool pass = b.KeyText == c.expect;
                if (pass) ok++;
                App.Log($"[Aufnahme {c.name}] erkannt='{b.KeyText}' erwartet='{c.expect}' -> {(pass ? "OK" : "FEHLER")}");
                if (_capturing != null) CancelCapture();
            }
            App.Log($"Aufnahme: {ok}/{cases.Length} korrekt");

            App.ApplyHotkeys();
            await System.Threading.Tasks.Task.Delay(400);
            foreach (var b in bindings)
                if (App.HotkeyService?.Failed(b) == true) App.Log($"Nicht registrierbar (belegt): {b.KeyText}");

            App.Log("Auslösen:");
            foreach (var c in cases)
            {
                if (c.expect == "Kürzel festlegen") continue;
                App.Log($"  drücke {c.name}");
                foreach (var m in c.mods) { InputSim.Key(m, false); await System.Threading.Tasks.Task.Delay(30); }
                if (c.key != 0)
                {
                    InputSim.Key(c.key, false);
                    await System.Threading.Tasks.Task.Delay(30);
                    InputSim.Key(c.key, true);
                }
                else
                {
                    InputSim.Wheel(c.wheel > 0 ? 120 : -120);
                    await System.Threading.Tasks.Task.Delay(40);
                    InputSim.Wheel(c.wheel > 0 ? 120 : -120);
                }
                for (int i = c.mods.Length - 1; i >= 0; i--) { InputSim.Key(c.mods[i], true); await System.Threading.Tasks.Task.Delay(30); }
                await System.Threading.Tasks.Task.Delay(400);
            }

            void SetScope(bool keyboardGlobal, bool wheelGlobal)
            {
                foreach (var b in bindings)
                {
                    if (b.Key == 0x50) b.Global = keyboardGlobal;
                    else if (b.Key == MouseHook.WheelAny) b.Global = wheelGlobal;
                    else if (!(b.Modifiers == 0 && b.Key == MouseHook.WheelUp)) b.Global = true;
                }
                App.ApplyHotkeys();
            }
            async System.Threading.Tasks.Task<int> PressAsync()
            {
                int before = Hotkeys.FiredCount;
                InputSim.Key(0x11, false); InputSim.Key(0x12, false);
                InputSim.Key(0x50, false); await System.Threading.Tasks.Task.Delay(30); InputSim.Key(0x50, true);
                InputSim.Key(0x12, true); InputSim.Key(0x11, true);
                await System.Threading.Tasks.Task.Delay(100);
                InputSim.Key(0x12, false);
                InputSim.Wheel(120);
                await System.Threading.Tasks.Task.Delay(40);
                InputSim.Key(0x12, true);
                await System.Threading.Tasks.Task.Delay(400);
                return Hotkeys.FiredCount - before;
            }
            async System.Threading.Tasks.Task<int> PlainWheelAsync()
            {
                int before = Hotkeys.FiredCount;
                InputSim.Wheel(120);
                await System.Threading.Tasks.Task.Delay(400);
                return Hotkeys.FiredCount - before;
            }
            var plain = bindings.Find(b => b.Modifiers == 0 && b.Key == MouseHook.WheelUp);
            if (plain != null)
            {
                plain.Global = true;
                bool canGlobal = plain.EffectiveGlobal;
                App.Log($"[Mausrad allein global möglich] {canGlobal} -> {(canGlobal ? "OK" : "FEHLER")}");
                plain.Global = false;
            }

            SetScope(keyboardGlobal: false, wheelGlobal: true);
            int plainOutside = await PlainWheelAsync();
            App.Log($"[Mausrad allein außerhalb] ausgelöst={plainOutside} erwartet=0 -> {(plainOutside == 0 ? "OK" : "FEHLER")}");
            int mixed = await PressAsync();
            App.Log($"[Nur-Widget gemischt, außerhalb] ausgelöst={mixed} erwartet=1 -> {(mixed == 1 ? "OK" : "FEHLER")}");
            SetScope(keyboardGlobal: true, wheelGlobal: false);
            mixed = await PressAsync();
            App.Log($"[Nur-Widget gemischt umgekehrt, außerhalb] ausgelöst={mixed} erwartet=1 -> {(mixed == 1 ? "OK" : "FEHLER")}");
            SetScope(keyboardGlobal: false, wheelGlobal: false);
            int outside = await PressAsync();
            App.Log($"[Nur-Widget außerhalb] ausgelöst={outside} erwartet=0 -> {(outside == 0 ? "OK" : "FEHLER")}");
            if (App.Widget?.IsVisible == true)
            {
                var w = App.Widget.ScreenRect;
                InputSim.MoveCursor((w.Left + w.Right) / 2, (w.Top + w.Bottom) / 2);
                await System.Threading.Tasks.Task.Delay(300);
                App.HotkeyService?.RefreshHover();
                int inside = await PressAsync();
                App.Log($"[Nur-Widget über Widget] ausgelöst={inside} erwartet=2 -> {(inside == 2 ? "OK" : "FEHLER")}");
                int plainInside = await PlainWheelAsync();
                App.Log($"[Mausrad allein über Widget] ausgelöst={plainInside} erwartet=1 -> {(plainInside == 1 ? "OK" : "FEHLER")}");
            }
            else App.Log("[Nur-Widget über Widget] übersprungen – Widget nicht sichtbar");

            InputSim.MoveCursor((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            InputSim.BringToFront(hwnd);
            await System.Threading.Tasks.Task.Delay(300);
            async System.Threading.Tasks.Task<string> CaptureAsync(HotkeyBinding target, Func<System.Threading.Tasks.Task> press)
            {
                App.Settings.Hotkeys.Add(target);
                bindings.Add(target);
                BuildHotkeysList();
                StartCapture(target, new Button { Content = new TextBlock() });
                await System.Threading.Tasks.Task.Delay(350);
                await press();
                await System.Threading.Tasks.Task.Delay(450);
                if (_capturing != null) CancelCapture();
                return target.KeyText;
            }
            async System.Threading.Tasks.Task KLAsync()
            {
                InputSim.Key(0x4B, false); await System.Threading.Tasks.Task.Delay(60);
                InputSim.Key(0x4C, false); await System.Threading.Tasks.Task.Delay(30);
                InputSim.Key(0x4C, true); await System.Threading.Tasks.Task.Delay(30);
                InputSim.Key(0x4B, true);
            }
            var combo = new HotkeyBinding { Action = HotkeyAction.Next, Global = true };
            string comboText = await CaptureAsync(combo, KLAsync);
            App.Log($"[Aufnahme K halten + L] erkannt='{comboText}' erwartet='K + L' -> {(comboText == "K + L" ? "OK" : "FEHLER")}");
            var single = new HotkeyBinding { Action = HotkeyAction.Previous, Global = true };
            string singleText = await CaptureAsync(single, async () => { InputSim.Key(0x4A, false); await System.Threading.Tasks.Task.Delay(30); InputSim.Key(0x4A, true); });
            App.Log($"[Aufnahme J allein] erkannt='{singleText}' erwartet='J' -> {(singleText == "J" ? "OK" : "FEHLER")}");

            App.ApplyHotkeys();
            await System.Threading.Tasks.Task.Delay(400);
            string seen = "";
            KeyEventHandler spy = (_, e) => { if (!e.IsRepeat && e.Key is Key.K or Key.L) seen += e.Key; };
            PreviewKeyDown += spy;
            int f0 = Hotkeys.FiredCount;
            await KLAsync();
            await System.Threading.Tasks.Task.Delay(400);
            int comboFired = Hotkeys.FiredCount - f0;
            App.Log($"[K + L auslösen] ausgelöst={comboFired} erwartet=1, beim Programm angekommen='{seen}' erwartet='' -> {(comboFired == 1 && seen == "" ? "OK" : "FEHLER")}");
            seen = "";
            f0 = Hotkeys.FiredCount;
            InputSim.Key(0x4B, false); await System.Threading.Tasks.Task.Delay(30); InputSim.Key(0x4B, true);
            await System.Threading.Tasks.Task.Delay(400);
            int prefixFired = Hotkeys.FiredCount - f0;
            App.Log($"[K allein (Vorschalt-Taste)] ausgelöst={prefixFired} erwartet=0, angekommen='{seen}' erwartet='K' -> {(prefixFired == 0 && seen == "K" ? "OK" : "FEHLER")}");
            seen = "";
            InputSim.Key(0x4B, false); await System.Threading.Tasks.Task.Delay(40);
            InputSim.Key(0x4D, false); await System.Threading.Tasks.Task.Delay(30); InputSim.Key(0x4D, true); await System.Threading.Tasks.Task.Delay(30);
            InputSim.Key(0x4B, true);
            await System.Threading.Tasks.Task.Delay(400);
            App.Log($"[K + M (keine Kombi)] angekommen='{seen}' erwartet='K' (K kommt vor M an) -> {(seen == "K" ? "OK" : "FEHLER")}");
            PreviewKeyDown -= spy;
            f0 = Hotkeys.FiredCount;
            InputSim.Key(0x4A, false); await System.Threading.Tasks.Task.Delay(30); InputSim.Key(0x4A, true);
            await System.Threading.Tasks.Task.Delay(400);
            int singleFired = Hotkeys.FiredCount - f0;
            App.Log($"[J allein auslösen] ausgelöst={singleFired} erwartet=1 -> {(singleFired == 1 ? "OK" : "FEHLER")}");

            InputSim.MoveCursor(cursorBefore.x, cursorBefore.y);
            App.Settings.Hotkeys = original;
            App.ApplyHotkeys();
            BuildHotkeysList();
            App.Log("Tastenkürzel-Test fertig");
        }

        private void StartCapture(HotkeyBinding binding, Button button)
        {
            CancelCapture();
            _capturing = binding;
            _captureButton = button;
            _pendingKey = 0;
            App.HotkeyService?.Apply(Array.Empty<HotkeyBinding>());
            _ignoreWheelUntil = DateTime.Now.AddMilliseconds(250);
            SetCaptureText(binding.Action == HotkeyAction.VolumeWheel ? "Taste halten + Mausrad drehen …" : "Tasten drücken …");
            button.SetResourceReference(ForegroundProperty, "Accent");
        }

        private void SetCaptureText(string text)
        {
            if (_captureButton?.Content is TextBlock t) t.Text = text;
        }

        private void CancelCapture()
        {
            if (_capturing == null) return;
            SetCaptureText(_capturing.KeyText);
            _captureButton.SetResourceReference(ForegroundProperty, "Fg");
            _capturing = null;
            _captureButton = null;
            _pendingKey = 0;
            App.ApplyHotkeys();
        }

        private void Commit(int mods, int key, int key2 = 0)
        {
            _capturing.Modifiers = mods;
            _capturing.Key = key;
            _capturing.Key2 = key2;
            _pendingKey = 0;
            _capturing = null;
            _captureButton = null;
            App.Settings.Save();
            BuildHotkeysList();
            ApplyHotkeysWhenReleased();
        }

        private System.Windows.Threading.DispatcherTimer _releaseTimer;
        private DateTime _releaseDeadline;

        private void ApplyHotkeysWhenReleased()
        {
            _releaseDeadline = DateTime.Now.AddSeconds(3);
            if (_releaseTimer == null)
            {
                _releaseTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                _releaseTimer.Tick += (_, _) =>
                {
                    bool released = MouseHook.CurrentModifiers() == 0 && !MouseHook.AnyKeyDown();
                    if (!released && DateTime.Now < _releaseDeadline) return;
                    _releaseTimer.Stop();
                    if (_capturing == null) App.ApplyHotkeys();
                };
            }
            _releaseTimer.Stop();
            _releaseTimer.Start();
        }

        private static bool IsModifier(Key key) =>
            key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

        private int _pendingKey, _pendingMods;

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_capturing == null) return;
            e.Handled = true;
            if (e.IsRepeat) return;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            int mods = MouseHook.CurrentModifiers();
            if (key == Key.Escape && mods == 0) { CancelCapture(); return; }

            if (IsModifier(key))
            {
                if (_pendingKey == 0) SetCaptureText(HotkeyBinding.ModifierText(mods) + "…");
                return;
            }

            if (_capturing.Action == HotkeyAction.VolumeWheel)
            {
                SetCaptureText("Taste halten + Mausrad drehen …");
                return;
            }

            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (_pendingKey != 0)
            {
                if (vk != _pendingKey) Commit(_pendingMods, _pendingKey, vk);
                return;
            }

            if (mods == (Hotkeys.ModControl | Hotkeys.ModAlt) && Native.AltGrChar(vk) is { } altGr)
            {
                SetCaptureText($"Belegt AltGr-Zeichen „{altGr}“ – Umschalt dazunehmen");
                return;
            }

            _pendingKey = vk;
            _pendingMods = mods;
            SetCaptureText(HotkeyBinding.ModifierText(mods) + HotkeyBinding.KeyName(vk) + " + …");
        }

        private void OnPreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (_capturing == null) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (_pendingKey != 0)
            {
                if (KeyInterop.VirtualKeyFromKey(key) == _pendingKey) Commit(_pendingMods, _pendingKey);
                return;
            }
            int mods = MouseHook.CurrentModifiers();
            SetCaptureText(mods == 0 ? "Tasten drücken …" : HotkeyBinding.ModifierText(mods) + "…");
        }

        private DateTime _ignoreWheelUntil;

        private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            bool inGesture = DateTime.Now < _ignoreWheelUntil;
            if (App.DryRun) App.Log($"  Mausrad-Ereignis: delta={e.Delta} erfassung={_capturing != null} geste={inGesture} mods={MouseHook.CurrentModifiers()}");
            if (_capturing == null)
            {
                if (inGesture)
                {
                    e.Handled = true;
                    _ignoreWheelUntil = DateTime.Now.AddMilliseconds(450);
                }
                return;
            }

            e.Handled = true;
            _ignoreWheelUntil = DateTime.Now.AddMilliseconds(450);
            if (inGesture) return;

            int mods = MouseHook.CurrentModifiers();
            int key = _capturing.Action == HotkeyAction.VolumeWheel
                ? MouseHook.WheelAny
                : e.Delta > 0 ? MouseHook.WheelUp : MouseHook.WheelDown;
            Commit(mods, key);
        }

        private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_capturing == null) return;
            int mods = MouseHook.CurrentModifiers();
            switch (e.ChangedButton)
            {
                case MouseButton.XButton1:
                    e.Handled = true;
                    Commit(mods, MouseHook.XButton1);
                    break;
                case MouseButton.XButton2:
                    e.Handled = true;
                    Commit(mods, MouseHook.XButton2);
                    break;
                case MouseButton.Middle:
                    e.Handled = true;
                    Commit(mods, MouseHook.MiddleButton);
                    break;
                case MouseButton.Left when !_captureButton.IsMouseOver:
                    CancelCapture();
                    break;
            }
        }

        private void UpdateAbout()
        {
            var v = Updater.Current;
            VersionText.Text = $"Version {v.Major}.{v.Minor}.{v.Build}";

            if (!Updater.HasRepo)
            {
                GitHubBtn.IsEnabled = false;
                GitHubText.Text = "GitHub – folgt";
                UpdateText.Visibility = Visibility.Collapsed;
                return;
            }

            GitHubBtn.IsEnabled = true;
            if (Updater.UpdateAvailable)
            {
                GitHubText.Text = "Update laden";
                UpdateText.Text = $"Version {Updater.LatestVersion} ist verfügbar";
                UpdateText.Visibility = Visibility.Visible;
            }
            else
            {
                GitHubText.Text = "GitHub";
                UpdateText.Text = Updater.Checked ? "Aktuell" : "";
                UpdateText.Visibility = Updater.Checked ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void Placement_Click(object sender, RoutedEventArgs e)
        {
            App.Settings.Placement = PlaceRight.IsChecked == true ? "Right" : PlaceStart.IsChecked == true ? "Start" : "Left";
            App.SettingsChanged();
        }

        private void Monitor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb)
            {
                App.Settings.Monitor = rb.Tag as string ?? "";
                App.SettingsChanged();
            }
        }

        private void Autostart_Click(object sender, RoutedEventArgs e)
        {
            AppSettings.AutostartEnabled = AutostartSwitch.IsChecked == true;
            AutostartSwitch.IsChecked = AppSettings.AutostartEnabled;
        }

        private void Quit_Click(object sender, RoutedEventArgs e) => App.Quit();

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Einstellungen exportieren",
                FileName = $"PolaksMediaWidget-Einstellungen-{DateTime.Now:yyyy-MM-dd}.json",
                Filter = "Einstellungen (*.json)|*.json",
                DefaultExt = ".json"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                App.Settings.Export(dlg.FileName);
                BackupStatus.Text = "Exportiert";
            }
            catch
            {
                BackupStatus.Text = "Export fehlgeschlagen";
            }
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Einstellungen importieren",
                Filter = "Einstellungen (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var imported = AppSettings.Import(dlg.FileName);
                App.Settings.CopyFrom(imported);
                App.SettingsChanged();
                App.Widget?.SetButtonsVisible(App.Settings.ButtonsVisibleByDefault);
                App.ApplyHotkeys();
                App.Media.SyncSources();
                Close();
                App.OpenSettings();
            }
            catch
            {
                BackupStatus.Text = "Datei ungültig";
            }
        }

        private void GitHub_Click(object sender, RoutedEventArgs e)
        {
            string url = Updater.UpdateAvailable ? Updater.ReleaseUrl : App.GitHubUrl;
            if (!string.IsNullOrWhiteSpace(url)) App.OpenUrl(url);
        }
    }
}
