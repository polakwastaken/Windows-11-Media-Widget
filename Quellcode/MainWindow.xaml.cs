using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MediaWidget
{
    public partial class MainWindow : Window
    {
        private const double Gap = 4;
        private const double FixedPartsWidth = 30 + 14 + 18 + 6;
        private const double ButtonsWidth = 90;

        private sealed class TaskbarLayout
        {
            public Rect Taskbar;
            public Rect? Frame;
            public Rect? Weather;
            public double? CenterLeft;
            public double? CenterRight;
            public double? TrayLeft;
        }

        private readonly IntPtr _hwnd;
        private IntPtr _taskbarHwnd;
        private readonly HwndSource _helper;
        private readonly DispatcherTimer _raiseTimer;
        private readonly EventHandler _displayChanged;
        private readonly UserPreferenceChangedEventHandler _preferenceChanged;
        private bool IsLoadedForDisplayChange = true;
        private readonly DispatcherTimer _guardTimer;
        private readonly DispatcherTimer _layoutTimer;
        private readonly Native.WinEventDelegate _foregroundProc;
        private IntPtr _foregroundHook;

        private bool _layoutReady;
        private bool _buttonsVisible;
        private TaskbarLayout _layout;
        private string _layoutMonitor;
        private FlyoutWindow _flyout;
        private MouseHook _flyoutClickHook;

        public bool IsRightAligned => App.Settings.Placement is "Right" or "Start";

        public MainWindow()
        {
            InitializeComponent();

            try { _ = InputMethod.Current.HandwritingState; } catch (System.Runtime.InteropServices.COMException) { }

            _hwnd = new WindowInteropHelper(this).EnsureHandle();
            Native.MakeToolWindow(_hwnd, noActivate: true);

            _buttonsVisible = App.Settings.ButtonsVisibleByDefault;
            ApplySettings();
            BuildContextMenu();

            App.Media.Changed += OnMediaChanged;
            Root.SizeChanged += (_, _) =>
            {
                if (ProgressTrack.Visibility == Visibility.Visible) AlignProgressTrack();
            };
            LayoutUpdated += (_, _) => UpdateRegion();
            DpiChanged += (_, _) => Dispatcher.BeginInvoke(PositionWindow, DispatcherPriority.Loaded);
            _displayChanged = (_, _) => Dispatcher.BeginInvoke(() =>
            {
                RecreateWidget("Bildschirmänderung");
            });
            SystemEvents.DisplaySettingsChanged += _displayChanged;

            _foregroundProc = (_, _, _, _, _, _, _) =>
            {
                CloseMenuIfForegroundChanged();
                if (IsVisible) Native.RaiseInParent(_hwnd);
            };
            _foregroundHook = Native.HookForeground(_foregroundProc);

            _guardTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
            _guardTimer.Tick += (_, _) => UpdateVisibility();
            _guardTimer.Start();

            _layoutTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(2) };
            _layoutTimer.Tick += async (_, _) => await RelayoutAsync();
            _layoutTimer.Start();

            _helper = new HwndSource(new HwndSourceParameters("PolaksMediaWidgetHelper")
            {
                WindowStyle = unchecked((int)0x80000000),
                ExtendedWindowStyle = 0x80 | 0x08000000,
                Width = 0, Height = 0
            });
            _helper.AddHook(WndProc);
            _shellHookMessage = Native.RegisterShellHook(_helper.Handle);
            HwndSource.FromHwnd(_hwnd)?.AddHook(ChildWndProc);

            _raiseTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };
            _raiseTimer.Tick += (_, _) =>
            {
                if (!_layoutReady) return;
                if (_taskbarHwnd != IntPtr.Zero && !Native.IsWindow(_taskbarHwnd))
                {
                    RecreateWidget("Taskleiste verschwunden (Explorer-Neustart?)");
                    return;
                }
                if (!Native.IsEmbeddedIn(_hwnd, _taskbarHwnd))
                {
                    if (!_layoutBusy) _ = RelayoutAsync();
                }
                else if (IsVisible) Native.RaiseInParent(_hwnd);
            };
            _raiseTimer.Start();

            _relayoutDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
            _relayoutDebounce.Tick += async (_, _) =>
            {
                _relayoutDebounce.Stop();
                await RelayoutAsync();
            };
            _preferenceChanged = (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _relayoutDebounce.Stop();
                _relayoutDebounce.Start();
            });
            SystemEvents.UserPreferenceChanged += _preferenceChanged;

            Closed += (_, _) => Cleanup();

            _ = InitLayoutAsync();
        }

        public void ApplySettings()
        {
            var s = App.Settings;
            bool anyText = s.ShowTitle || s.ShowArtist;

            if (!_revealing)
            {
                TitleText.Visibility = s.ShowTitle ? Visibility.Visible : Visibility.Collapsed;
                UpdateArtistVisibility();
                InfoPanel.Visibility = anyText ? Visibility.Visible : Visibility.Collapsed;
                CoverBox.Visibility = s.ShowCover ? Visibility.Visible : Visibility.Collapsed;
                InfoArea.Visibility = s.ShowCover || anyText ? Visibility.Visible : Visibility.Collapsed;
            }

            ApplyOrder();
            SetButtonsVisible(_buttonsVisible);
            UpdateProgressState();
            if (App.Media != null) UpdateSilence();

            if (_layoutReady && _layoutMonitor != (App.TestMonitor ?? s.Monitor))
                _ = RelayoutAsync();
            else
                PositionWindow();
        }

        private void ApplyOrder()
        {
            if (Row.Children[0] == InfoArea) return;
            Row.Children.Clear();
            Row.Children.Add(InfoArea);
            Row.Children.Add(ButtonsPanel);
            Row.Children.Add(ToggleBtn);
        }

        public void SetButtonsVisible(bool visible)
        {
            _buttonsVisible = visible;
            ButtonsPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            bool collapseLeft = visible != IsRightAligned;
            ToggleBtn.Content = collapseLeft ? "\uE76B" : "\uE76C";
            PositionWindow();
        }

        private void UpdateArtistVisibility()
        {
            bool showVolume = _volumeHint != null;
            ArtistText.Visibility = showVolume || ((App.Settings.ShowArtist || _revealing) && !string.IsNullOrEmpty(ArtistText.Text))
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private readonly AppAudio _audio = new();
        private DispatcherTimer _volumeHintTimer;
        private string _volumeHint;
        private DispatcherTimer _progressTimer;
        private bool _usingTimeline;

        private void Root_MouseEnter(object sender, MouseEventArgs e)
        {
            HoverLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
            Anim.StartMarquee(TitleText, TitleHost);
            App.HotkeyService?.RefreshHover();
        }

        private void Root_MouseLeave(object sender, MouseEventArgs e)
        {
            HoverLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
            Anim.StopMarquee(TitleText);
            App.HotkeyService?.RefreshHover();
        }

        private void Root_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                App.Media.TogglePlayPause();
                e.Handled = true;
            }
        }
        public void ChangeVolume(float delta)
        {
            string proc = App.Media.Active != null ? SourceInfo.ProcessName(App.Media.Active.Id) : null;
            if (_audio.NeedsRefresh(proc)) _audio.Refresh(proc);
            var v = _audio.Volume;
            if (v == null) { ShowVolumeHint("🔊 –"); return; }
            float nv = Math.Clamp(v.Value + delta, 0f, 1f);
            _audio.Volume = nv;
            if (_audio.Muted && delta > 0) _audio.Muted = false;
            ShowVolumeHint($"🔊 {Math.Round(nv * 100)} %");
        }

        public void ToggleMute()
        {
            string proc = App.Media.Active != null ? SourceInfo.ProcessName(App.Media.Active.Id) : null;
            if (_audio.NeedsRefresh(proc)) _audio.Refresh(proc);
            if (!_audio.Available) return;
            _audio.Muted = !_audio.Muted;
            ShowVolumeHint(_audio.Muted ? "🔇 Stumm" : "🔊 Ton an");
        }

        private void ShowVolumeHint(string text)
        {
            if (_volumeHint == null && InfoPanel.IsVisible && InfoPanel.ActualWidth > 0)
                InfoPanel.Width = InfoPanel.ActualWidth;
            _volumeHint = text;
            ArtistText.Text = text;
            UpdateArtistVisibility();

            if (_volumeHintTimer == null)
            {
                _volumeHintTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
                _volumeHintTimer.Tick += VolumeHintElapsed;
            }
            _volumeHintTimer.Stop();
            _volumeHintTimer.Start();
        }

        private void VolumeHintElapsed(object sender, EventArgs e)
        {
            _volumeHintTimer.Stop();
            _volumeHint = null;
            ArtistText.Text = App.Media.Artist;
            UpdateArtistVisibility();
            Anim.FadeIn(ArtistText, 200);
            if (!double.IsNaN(InfoPanel.Width))
            {
                double before = !double.IsNaN(InfoArea.Width) ? InfoArea.Width : InfoArea.ActualWidth;
                InfoPanel.Width = double.NaN;
                if (InfoArea.Visibility == Visibility.Visible && before > 0 && !_revealing) AnimateInfoWidth(before);
            }
        }

        private void UpdateProgressState()
        {
            bool want = App.Settings.ShowProgress && IsVisible && !_hiding && App.Media.HasSession;
            ProgressTrack.Visibility = App.Settings.ShowProgress ? Visibility.Visible : Visibility.Collapsed;

            if (want != _usingTimeline)
            {
                _usingTimeline = want;
                App.Media.UseTimeline(want);
            }

            if (_progressTimer == null)
            {
                _progressTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
                _progressTimer.Tick += (_, _) => UpdateProgress();
            }
            if (want && App.Media.IsPlaying) _progressTimer.Start();
            else _progressTimer.Stop();
            UpdateProgress();
        }

        private void AlignProgressTrack()
        {
            double left = Row.Margin.Left;
            if (CoverBox.Visibility == Visibility.Visible) left += CoverBox.Width + CoverBox.Margin.Right;
            if (InfoPanel.Visibility == Visibility.Visible) left += InfoPanel.Margin.Left;
            else left = Row.Margin.Left + 4;
            var margin = new Thickness(left, 0, 8, 3);
            if (ProgressTrack.Margin != margin) ProgressTrack.Margin = margin;
        }

        private void UpdateProgress()
        {
            AlignProgressTrack();
            var m = App.Media;
            double frac = m.Duration.TotalSeconds > 0 ? Math.Clamp(m.Position.TotalSeconds / m.Duration.TotalSeconds, 0, 1) : 0;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (Math.Abs(frac - ProgressScale.ScaleX) * ProgressTrack.ActualWidth * scale < 1) return;
            if (Math.Abs(frac - ProgressScale.ScaleX) > 0.05)
                ProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(frac, TimeSpan.FromMilliseconds(250)) { FillBehavior = FillBehavior.Stop });
            ProgressScale.ScaleX = frac;
        }

        public void ToggleFlyoutPublic() => ToggleFlyout();

        private void OnMediaChanged(MediaChange change)
        {
            var sp = App.Media;

            if (change.HasFlag(MediaChange.Session))
                UpdateVisibility();

            if (change.HasFlag(MediaChange.Track))
            {
                bool infoShown = InfoArea.Visibility == Visibility.Visible && !_concealing;
                bool rapid = (DateTime.Now - _lastTrackAt).TotalMilliseconds < 700;
                _lastTrackAt = DateTime.Now;

                if (rapid && infoShown && IsVisible && !_hiding) ApplyTrackRapid();
                else if (IsVisible && !_hiding && _hasShownTrack && infoShown) Anim.FadeSwap(InfoArea, ApplyTrackSmooth);
                else ApplyTrack();
                _hasShownTrack = true;
            }
            else if (change.HasFlag(MediaChange.Cover))
            {
                Cover.Source = sp.Cover;
                Anim.FadeIn(Cover, 260);
            }

            if (change.HasFlag(MediaChange.Playback) || change.HasFlag(MediaChange.Session))
            {
                PlayPauseBtn.Content = sp.IsPlaying ? "\uE769" : "\uE768";
                PrevBtn.Visibility = sp.CanPrevious ? Visibility.Visible : Visibility.Collapsed;
                NextBtn.Visibility = sp.CanNext ? Visibility.Visible : Visibility.Collapsed;
            }

            if ((change & (MediaChange.Playback | MediaChange.Session | MediaChange.Timeline | MediaChange.Track)) != 0)
                UpdateProgressState();

            if ((change & (MediaChange.Playback | MediaChange.Session)) != 0)
                UpdateSilence();

            if (change.HasFlag(MediaChange.Track) && !change.HasFlag(MediaChange.Session))
                RevealTrack();
        }

        public async Task RunSpamTestAsync()
        {
            for (int i = 0; i < 100 && !IsVisible; i++) await Task.Delay(100);
            await Task.Delay(9000);
            var idle0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            await Task.Delay(3900);
            var idle1 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            App.Log($"Leerlauf CPU={(idle1 - idle0).TotalMilliseconds:0} ms in 3,9 s");

            App.Log("Spam-Start");
            var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            for (int i = 0; i < 20; i++)
            {
                App.Media.SimulateTrack(i % 2 == 0 ? "Ein ziemlich langer Songtitel Nummer " + i : "Kurz " + i, "Künstler " + i);
                await Task.Delay(120);
            }
            await Task.Delay(1500);
            var cpu1 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            App.Log($"Spam-Ende CPU={(cpu1 - cpu0).TotalMilliseconds:0} ms in ~3,9 s");
        }

        public async Task RunSelfTestAsync()
        {
            for (int i = 0; i < 100 && !IsVisible; i++) await Task.Delay(100);

            void State(string step)
            {
                var r = ScreenRect;
                App.Log($"[{step}] sichtbar={IsVisible} hiding={_hiding} knöpfe={ButtonsPanel.IsVisible} knopfBreite={ButtonsPanel.ActualWidth:0} " +
                        $"info={InfoArea.Visibility}/{InfoArea.ActualWidth:0} opacity={Opacity:0.00} revealing={_revealing} session={App.Media.HasSession} still={_silentHidden} rect=[{r.Left},{r.Top},{r.Right},{r.Bottom}]");
            }

            State("Start");

            async Task Measure(string label, Action action)
            {
                var lefts = new System.Collections.Generic.List<int>();
                var rights = new System.Collections.Generic.List<int>();
                var until = DateTime.Now.AddMilliseconds(1600);
                action();
                while (DateTime.Now < until)
                {
                    var r = ScreenRect;
                    lefts.Add(r.Left);
                    rights.Add(r.Right);
                    await Task.Delay(15);
                }
                int maxJump = 0;
                for (int i = 1; i < lefts.Count; i++) maxJump = Math.Max(maxJump, Math.Abs(lefts[i] - lefts[i - 1]));
                int rightMoves = 0;
                for (int i = 1; i < rights.Count; i++) if (rights[i] != rights[i - 1]) rightMoves++;
                App.Log($"[{label}] Messungen={lefts.Count} linkerRand {lefts[0]}→{lefts[^1]} größterSprung={maxJump}px rechterRandBewegt={rightMoves}x");
            }

            await Measure("Lang einblenden", () => App.Media.SimulateTrack("Ein sehr sehr langer Songtitel mit vielen Wörtern", "Künstler mit langem Namen"));
            await Task.Delay(1000);
            await Measure("Lang → Kurz", () => App.Media.SimulateTrack("Salt", "Ava Max"));
            await Task.Delay(800);
            await Measure("Kurz → Lang", () => App.Media.SimulateTrack("Noch ein wirklich extrem langer Titel zum Testen", "Irgendwer"));
            await Task.Delay(5500);
            State("Nach Lang/Kurz-Test");

            for (int n = 1; n <= 3; n++)
            {
                OnMediaChanged(MediaChange.Track);
                await Task.Delay(500);
                State($"Wechsel {n} +0,5s");
                await Task.Delay(2000);
                State($"Wechsel {n} +2,5s");
                await Task.Delay(3000);
                State($"Wechsel {n} +5,5s");
            }

            OnMediaChanged(MediaChange.Track);
            await Task.Delay(200);
            OnMediaChanged(MediaChange.Track);
            await Task.Delay(200);
            OnMediaChanged(MediaChange.Track);
            await Task.Delay(800);
            State("Schnelle Wechsel +1,2s");
            await Task.Delay(5000);
            State("Schnelle Wechsel +6s");

            OnMediaChanged(MediaChange.Track);
            await Task.Delay(1500);
            State("Wechsel vor Menü");
            ToggleFlyout();
            await Task.Delay(1500);
            State("Menü offen");
            _flyout?.HideFlyout();
            await Task.Delay(1500);
            State("Menü zu");

            SetButtonsVisible(false);
            await Task.Delay(800);
            State("Knöpfe eingeklappt");
            SetButtonsVisible(true);
            await Task.Delay(800);
            State("Knöpfe ausgeklappt");

            App.Log("Selbsttest fertig");
        }

        private bool _revealing;
        private bool _concealing;
        private DispatcherTimer _revealTimer;

        public void RevealTrack()
        {
            if (!App.Settings.ShowSongToast || App.Settings.ShowTitle) return;
            if (!IsVisible || _hiding || _flyout?.IsOpen == true || string.IsNullOrWhiteSpace(App.Media.Title)) return;

            if (_revealTimer == null)
            {
                _revealTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                _revealTimer.Tick += (_, _) =>
                {
                    if (Root.IsMouseOver) return;
                    ConcealTrack();
                };
            }
            _revealTimer.Stop();
            _revealTimer.Start();

            if (_revealing && !_concealing) return;
            _revealing = true;
            _concealing = false;

            ApplyTrack();
            InfoArea.Visibility = Visibility.Visible;
            CoverBox.Visibility = Visibility.Visible;
            InfoPanel.Visibility = Visibility.Visible;
            TitleText.Visibility = Visibility.Visible;
            UpdateArtistVisibility();
            InfoArea.ClipToBounds = true;

            double from = !double.IsNaN(InfoArea.Width) ? InfoArea.Width
                        : InfoArea.ActualWidth > 0 && InfoArea.IsVisible ? InfoArea.ActualWidth : 0;
            InfoArea.BeginAnimation(WidthProperty, null);
            InfoArea.Width = from;
            double to = NaturalInfoWidth();

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease };
            grow.Completed += (_, _) =>
            {
                if (!_revealing || _concealing) return;
                InfoArea.BeginAnimation(WidthProperty, null);
                InfoArea.Width = double.NaN;
            };
            InfoArea.BeginAnimation(WidthProperty, grow);
            InfoArea.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)));
            Anim.EnsureTranslate(InfoArea).BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
        }

        private void ConcealTrack()
        {
            _revealTimer?.Stop();
            if (!_revealing || _concealing) return;
            _concealing = true;

            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var shrink = new DoubleAnimation(InfoArea.ActualWidth, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease };
            shrink.Completed += (_, _) =>
            {
                if (!_concealing) return;
                _revealing = false;
                _concealing = false;
                InfoArea.BeginAnimation(WidthProperty, null);
                InfoArea.Width = double.NaN;
                InfoArea.BeginAnimation(OpacityProperty, null);
                InfoArea.Opacity = 1;
                InfoArea.ClipToBounds = false;
                ApplySettings();
                Native.RaiseInParent(_hwnd);
            };
            InfoArea.BeginAnimation(WidthProperty, shrink);
            InfoArea.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
            Anim.EnsureTranslate(InfoArea).BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(14, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
        }

        private void CancelReveal()
        {
            if (!_revealing) return;
            _revealTimer?.Stop();
            _revealing = false;
            _concealing = false;
            InfoArea.BeginAnimation(WidthProperty, null);
            InfoArea.Width = double.NaN;
            InfoArea.BeginAnimation(OpacityProperty, null);
            InfoArea.Opacity = 1;
            InfoArea.ClipToBounds = false;
            Anim.EnsureTranslate(InfoArea).BeginAnimation(TranslateTransform.XProperty, null);
            Anim.EnsureTranslate(InfoArea).BeginAnimation(TranslateTransform.YProperty, null);
            Anim.EnsureTranslate(InfoArea).Y = 0;
            ApplySettings();
        }

        private bool _hasShownTrack;
        private bool _hiding;

        private double NaturalInfoWidth()
        {
            foreach (UIElement el in new UIElement[] { TitleText, ArtistText, TitleHost, InfoPanel, CoverBox })
                el.InvalidateMeasure();

            double width = 0;
            if (CoverBox.Visibility == Visibility.Visible) width += CoverBox.Width + CoverBox.Margin.Left + CoverBox.Margin.Right;
            if (InfoPanel.Visibility == Visibility.Visible)
            {
                InfoPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                width += InfoPanel.DesiredSize.Width;
            }
            return width;
        }

        private DateTime _lastTrackAt;
        private DispatcherTimer _settleTimer;
        private DispatcherTimer _throttleTimer;
        private bool _throttlePending;

        private void ApplyTrackRapid()
        {
            double frozen = !double.IsNaN(InfoArea.Width) ? InfoArea.Width : InfoArea.ActualWidth;
            InfoArea.BeginAnimation(WidthProperty, null);
            InfoArea.BeginAnimation(OpacityProperty, null);
            InfoArea.Opacity = 1;
            var t = Anim.EnsureTranslate(InfoArea);
            t.BeginAnimation(TranslateTransform.XProperty, null);
            t.BeginAnimation(TranslateTransform.YProperty, null);
            t.X = 0;
            t.Y = 0;
            InfoArea.Width = frozen;
            InfoArea.ClipToBounds = true;

            if (_throttleTimer == null)
            {
                _throttleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _throttleTimer.Tick += (_, _) =>
                {
                    _throttleTimer.Stop();
                    if (!_throttlePending) return;
                    _throttlePending = false;
                    ApplyTrack();
                    _throttleTimer.Start();
                };
            }
            if (_throttleTimer.IsEnabled) _throttlePending = true;
            else
            {
                ApplyTrack();
                _throttleTimer.Start();
            }

            if (_settleTimer == null)
            {
                _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _settleTimer.Tick += (_, _) =>
                {
                    _settleTimer.Stop();
                    if (_throttlePending)
                    {
                        _throttlePending = false;
                        _throttleTimer.Stop();
                        ApplyTrack();
                    }
                    if (_concealing || InfoArea.Visibility != Visibility.Visible) return;
                    AnimateInfoWidth(!double.IsNaN(InfoArea.Width) ? InfoArea.Width : InfoArea.ActualWidth);
                };
            }
            _settleTimer.Stop();
            _settleTimer.Start();
        }

        private void ApplyTrackSmooth()
        {
            double before = !double.IsNaN(InfoArea.Width) ? InfoArea.Width : InfoArea.ActualWidth;
            if (_concealing || before <= 0)
            {
                ApplyTrack();
                return;
            }

            InfoArea.BeginAnimation(WidthProperty, null);
            InfoArea.Width = before;
            ApplyTrack();
            AnimateInfoWidth(before);
        }

        private void AnimateInfoWidth(double before)
        {
            InfoArea.BeginAnimation(WidthProperty, null);
            InfoArea.Width = before;
            double after = NaturalInfoWidth();
            if (Math.Abs(after - before) < 1)
            {
                InfoArea.Width = double.NaN;
                if (!_revealing) InfoArea.ClipToBounds = false;
                return;
            }

            InfoArea.ClipToBounds = true;
            var anim = new DoubleAnimation(before, after, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            anim.Completed += (_, _) =>
            {
                if (_concealing) return;
                InfoArea.BeginAnimation(WidthProperty, null);
                InfoArea.Width = double.NaN;
                if (!_revealing) InfoArea.ClipToBounds = false;
            };
            InfoArea.BeginAnimation(WidthProperty, anim);
        }

        private void ApplyTrack()
        {
            var m = App.Media;
            Anim.StopMarquee(TitleText);
            TitleText.Text = string.IsNullOrWhiteSpace(m.Title) ? (m.Active?.Name ?? "Medien") : m.Title;
            if (_volumeHint == null) ArtistText.Text = m.Artist;
            UpdateArtistVisibility();
            Cover.Source = m.Cover;
            if (Root.IsMouseOver) Anim.StartMarquee(TitleText, TitleHost);
        }

        private void Prev_Click(object sender, RoutedEventArgs e) => App.Media.Previous();
        private void PlayPause_Click(object sender, RoutedEventArgs e) => App.Media.TogglePlayPause();
        private void Next_Click(object sender, RoutedEventArgs e) => App.Media.Next();
        private void Toggle_Click(object sender, RoutedEventArgs e) => SetButtonsVisible(!_buttonsVisible);

        public async Task OpenFlyoutWhenReadyAsync()
        {
            for (int i = 0; i < 50 && !IsVisible; i++) await Task.Delay(100);
            if (IsVisible) ToggleFlyout();
        }

        private void InfoArea_Click(object sender, MouseButtonEventArgs e) => ToggleFlyout();

        private void ToggleFlyout()
        {
            if (!IsVisible || _hiding) return;
            if (_flyout?.IsOpen == true)
            {
                _flyout.HideFlyout();
                return;
            }
            if (_flyout != null && !_flyout.IsVisible && (DateTime.Now - _flyout.HiddenAt).TotalMilliseconds < 300) return;

            var foreground = InputSim.Foreground();
            bool clickedEarly = false;
            _flyoutClickHook ??= MouseHook.ForClicks((key, x, y) =>
            {
                if (Native.IsOwnWindowAt(x, y)) return;
                if (_flyout == null) clickedEarly = true;
                else _flyout.ClickedOutside();
            });
            if (_flyout == null)
            {
                _flyout = new FlyoutWindow();
                _flyout.HideStarted += () =>
                {
                    _flyoutClickHook?.Dispose();
                    _flyoutClickHook = null;
                };
                if (clickedEarly) _flyout.ClickedOutside();
            }

            CancelReveal();
            var a = Anchor();
            _flyout.ShowFlyout(a.left, a.right, IsRightAligned, a.bottom, a.bounds, a.scale, foreground);
        }

        private (double left, double right, double bottom, Rect bounds, double scale) Anchor()
        {
            var me = ScreenRect;
            double scale = TaskbarScale();
            var screens = Native.GetScreens();
            var cx = (me.Left + me.Right) / 2.0;
            var cy = (me.Top + me.Bottom) / 2.0;
            var monitor = screens.FirstOrDefault(m => m.Bounds.Contains(new Point(cx, cy))) ?? screens.FirstOrDefault(m => m.Primary);
            var bounds = monitor?.Bounds ?? new Rect(0, 0, 1920, 1080);
            double taskbarTop = _layout?.Taskbar.Top ?? bounds.Bottom - 48 * scale;
            return (me.Left, me.Right, taskbarTop - 12 * scale, bounds, scale);
        }

        private uint _shellHookMessage;
        private readonly uint _taskbarCreatedMessage = Native.RegisterMessage("TaskbarCreated");

        public async Task RecoverTaskbarAsync()
        {
            Native.UnregisterShellHook(_helper.Handle);
            _shellHookMessage = Native.RegisterShellHook(_helper.Handle);
            _layout = null;
            for (int i = 0; i < 15; i++)
            {
                await UpdateTaskbarLayoutAsync();
                if (_layout != null) break;
                await Task.Delay(500);
            }
            PositionWindow();
            UpdateVisibility();
        }
        private DispatcherTimer _relayoutDebounce;

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
            {
                Dispatcher.BeginInvoke(async () =>
                {
                    await Task.Delay(1000);
                    await RecoverTaskbarAsync();
                });
            }
            else if (_shellHookMessage != 0 && msg == _shellHookMessage)
            {
                int code = wParam.ToInt32() & 0x7FFF;
                if (code is Native.HshellWindowCreated or Native.HshellWindowDestroyed)
                {
                    _relayoutDebounce.Stop();
                    _relayoutDebounce.Start();
                }
            }
            return IntPtr.Zero;
        }

        private DispatcherTimer _silenceTimer;
        private bool _silentHidden;
        private bool _silentReturn;

        private void UpdateSilence()
        {
            if (_silenceTimer == null)
            {
                _silenceTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
                _silenceTimer.Tick += (_, _) =>
                {
                    _silenceTimer.Stop();
                    if (_flyout?.IsOpen == true || App.Media.IsPlaying)
                    {
                        if (!App.Media.IsPlaying) _silenceTimer.Start();
                        return;
                    }
                    _silentHidden = true;
                    UpdateVisibility();
                };
            }

            bool silent = !App.TestMode && App.Settings.HideWhenPaused && App.Media.HasSession && !App.Media.IsPlaying;
            if (!silent)
            {
                _silenceTimer.Stop();
                if (_silentHidden)
                {
                    _silentHidden = false;
                    _silentReturn = true;
                    UpdateVisibility();
                }
                return;
            }

            if (!_silentHidden && !_silenceTimer.IsEnabled) _silenceTimer.Start();
        }

        private void UpdateVisibility()
        {
            bool show = _layoutReady && App.Media.HasSession && !_silentHidden && Native.IsEmbeddedIn(_hwnd, _taskbarHwnd);

            if (show && (!IsVisible || _hiding))
            {
                if (!IsVisible)
                {
                    Opacity = 0;
                    Show();
                    PositionWindow();
                }
                _hiding = false;
                Anim.FadeIn(this, _silentReturn ? 450 : 220);
                _silentReturn = false;
            }
            else if (!show && IsVisible && !_hiding)
            {
                _hiding = true;
                _flyout?.HideFlyout(); CancelReveal();
                Anim.FadeOut(this, _silentHidden ? 600 : 160, () =>
                {
                    if (!_hiding) return;
                    Hide();
                    _hiding = false;
                });
            }

            if (IsVisible && !_hiding) Native.RaiseInParent(_hwnd);
            UpdateProgressState();
        }

        private async Task InitLayoutAsync()
        {
            for (int i = 0; i < 15; i++)
            {
                await UpdateTaskbarLayoutAsync();
                if (_layout != null && (_layout.Weather != null || _layout.TrayLeft != null)) break;
                await Task.Delay(300);
            }
            _layoutReady = true;
            PositionWindow();
            UpdateVisibility();
        }

        public async Task RelayoutAsync()
        {
            await UpdateTaskbarLayoutAsync();
            PositionWindow();
        }

        private bool _layoutBusy;

        private async Task UpdateTaskbarLayoutAsync()
        {
            if (_layoutBusy) return;
            _layoutBusy = true;
            try { await UpdateTaskbarLayoutCoreAsync(); }
            finally { _layoutBusy = false; }
        }

        private async Task UpdateTaskbarLayoutCoreAsync()
        {
            string wanted = App.TestMonitor ?? App.Settings.Monitor;
            var screens = Native.GetScreens();
            var target = screens.FirstOrDefault(s => s.DeviceName == wanted) ?? screens.FirstOrDefault(s => s.Primary);
            if (target == null) return;

            var fresh = await Task.Run(() => ReadTaskbar(target.Bounds));

            if (fresh == null)
            {
                if (target.Primary) return;
                var primary = screens.FirstOrDefault(s => s.Primary);
                if (primary == null) return;
                fresh = await Task.Run(() => ReadTaskbar(primary.Bounds));
                if (fresh == null) return;
            }

            if (_layout == null || _layoutMonitor != wanted || _layout.Taskbar != fresh.Taskbar)
            {
                _layout = fresh;
            }
            else
            {
                if (fresh.Weather != null) _layout.Weather = fresh.Weather;
                if (fresh.CenterLeft != null) _layout.CenterLeft = fresh.CenterLeft;
                if (fresh.CenterRight != null) _layout.CenterRight = fresh.CenterRight;
                if (fresh.TrayLeft != null) _layout.TrayLeft = fresh.TrayLeft;
                if (fresh.Frame != null) _layout.Frame = fresh.Frame;
            }
            _layoutMonitor = wanted;
        }

        private static TaskbarLayout ReadTaskbar(Rect monitor)
        {
            try
            {
                var cache = new CacheRequest();
                cache.Add(AutomationElement.AutomationIdProperty);
                cache.Add(AutomationElement.ClassNameProperty);
                cache.Add(AutomationElement.BoundingRectangleProperty);

                AutomationElement tray = null;
                Rect trayRect = Rect.Empty;
                AutomationElementCollection items;

                using (cache.Activate())
                {
                    var trays = AutomationElement.RootElement.FindAll(TreeScope.Children,
                        new OrCondition(
                            new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"),
                            new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_SecondaryTrayWnd")));

                    foreach (AutomationElement t in trays)
                    {
                        var r = t.Cached.BoundingRectangle;
                        if (!r.IsEmpty && monitor.Contains(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2)))
                        {
                            tray = t;
                            trayRect = r;
                            break;
                        }
                    }
                    if (tray == null) return null;

                    System.Windows.Automation.Condition Id(string id) => new PropertyCondition(AutomationElement.AutomationIdProperty, id);
                    items = tray.FindAll(TreeScope.Descendants, new OrCondition(
                        Id("WidgetsButton"), Id("StartButton"), Id("SearchButton"), Id("TaskViewButton"),
                        Id("SystemTrayIcon"), Id("NotifyItemIcon"),
                        new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer"),
                        new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskbarFrame")));
                }

                var layout = new TaskbarLayout { Taskbar = trayRect };

                foreach (AutomationElement el in items)
                {
                    string id, cls;
                    Rect r;
                    try
                    {
                        var c = el.Cached;
                        id = c.AutomationId ?? "";
                        cls = c.ClassName ?? "";
                        r = c.BoundingRectangle;
                    }
                    catch { continue; }
                    if (r.IsEmpty || r.Width <= 0 || r.Top < trayRect.Top - 2) continue;

                    if (cls == "Taskbar.TaskbarFrame")
                    {
                        if (r.Height > 10) layout.Frame = r;
                    }
                    else if (id == "WidgetsButton")
                    {
                        if (r.Width > 20 && r.Width < 600) layout.Weather = r;
                    }
                    else if (id is "StartButton" or "SearchButton" or "TaskViewButton" || cls == "Taskbar.TaskListButtonAutomationPeer")
                    {
                        layout.CenterLeft = Math.Min(layout.CenterLeft ?? double.MaxValue, r.Left);
                        layout.CenterRight = Math.Max(layout.CenterRight ?? double.MinValue, r.Right);
                    }
                    else if (id is "SystemTrayIcon" or "NotifyItemIcon")
                    {
                        layout.TrayLeft = Math.Min(layout.TrayLeft ?? double.MaxValue, r.Left);
                    }
                }
                return layout;
            }
            catch { return null; }
        }

        private double TaskbarScale()
        {
            if (_layout == null) return VisualTreeHelper.GetDpi(this).DpiScaleX;
            var tb = _layout.Taskbar;
            return Native.DpiScaleAt(tb.Left + tb.Width / 2, tb.Top + tb.Height / 2);
        }

        private void PositionWindow()
        {
            if (_layout == null || _cleanedUp) return;

            var tb = _layout.Taskbar;
            double scale = TaskbarScale();
            double gap = Gap * scale, pad = 8 * scale;

            double anchor, available;
            if (App.Settings.Placement == "Start")
            {
                anchor = (_layout.CenterLeft ?? (tb.Left + tb.Right) / 2) - gap;
                double limit = _layout.Weather is Rect w ? w.Right + gap : tb.Left + pad;
                available = anchor - limit;
            }
            else if (IsRightAligned)
            {
                anchor = (_layout.TrayLeft ?? tb.Right - pad) - gap;
                double limit = _layout.CenterRight is double cr ? cr + pad : tb.Left + pad;
                available = anchor - limit;
            }
            else
            {
                anchor = _layout.Weather is Rect w2 ? w2.Right + gap : tb.Left + pad;
                double limit = _layout.CenterLeft is double cl ? cl - pad : tb.Right - pad;
                available = limit - anchor;
            }

            double availableDip = available / scale;
            double fixedWidth = FixedPartsWidth + (_buttonsVisible ? ButtonsWidth : 0);
            InfoPanel.MaxWidth = Math.Clamp(availableDip - fixedWidth, 40, 170);
            Root.MaxWidth = Math.Max(60, availableDip);

            if (!EnsureEmbedded(tb)) return;

            var tbWindow = Native.WindowRect(_taskbarHwnd);
            double local = anchor - tbWindow.Left;
            int width = (int)Math.Ceiling(Math.Max(60 * scale, available)) + 2;
            int x = IsRightAligned ? (int)Math.Round(local) - width : (int)Math.Round(local);
            x = Math.Max(0, Math.Min(x, tbWindow.Right - tbWindow.Left - width));
            Native.PlaceInTaskbar(_hwnd, _taskbarHwnd, x, width);

            double top = 0;
            if (_layout.Frame is Rect frame)
            {
                double frameTop = (frame.Top - tbWindow.Top) / scale;
                top = Math.Max(0, frameTop + (frame.Height / scale - Root.Height) / 2);
            }
            Root.HorizontalAlignment = IsRightAligned ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            Root.Margin = new Thickness(0, top, 0, 0);
            Root.VerticalAlignment = _layout.Frame != null ? VerticalAlignment.Top : VerticalAlignment.Center;
            UpdateRegion();
        }

        private bool EnsureEmbedded(Rect tb)
        {
            IntPtr taskbar = Native.TaskbarAt(tb.Left + tb.Width / 2, tb.Top + tb.Height / 2);
            if (taskbar == IntPtr.Zero) return false;
            if (Native.IsEmbeddedIn(_hwnd, taskbar))
            {
                _taskbarHwnd = taskbar;
                return true;
            }
            if (_taskbarHwnd != IntPtr.Zero && _taskbarHwnd != taskbar && Native.IsWindow(_taskbarHwnd))
            {
                RecreateWidget("Anderer Bildschirm");
                return false;
            }
            Native.MoveWindow(_hwnd, (int)tb.Left, (int)tb.Top);
            if (!Native.EmbedInTaskbar(_hwnd, taskbar))
            {
                if (++_embedFailures >= 4) RecreateWidget("Einhängen scheitert wiederholt");
                else App.Log($"Einhängen in die Taskleiste fehlgeschlagen (Fehler {Native.LastEmbedError}, Taskleiste {taskbar}, Fenster {_hwnd}) – neuer Versuch folgt");
                return false;
            }
            _embedFailures = 0;
            App.Log("Widget in die Taskleiste eingehängt");
            _taskbarHwnd = taskbar;
            Dispatcher.BeginInvoke(UpdateVisibility, DispatcherPriority.Background);
            return true;
        }

        private int _embedFailures;
        private (int, int, int, int) _region;
        private bool _cleanedUp;

        private void Cleanup()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            App.Media.Changed -= OnMediaChanged;
            _raiseTimer.Stop();
            _guardTimer.Stop();
            _layoutTimer.Stop();
            _relayoutDebounce.Stop();
            _silenceTimer?.Stop();
            _progressTimer?.Stop();
            _flyoutClickHook?.Dispose();
            _menuClickHook?.Dispose();
            _menuEscHook?.Dispose();
            try { _flyout?.Close(); } catch { }
            if (_foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(_foregroundHook);
            SystemEvents.DisplaySettingsChanged -= _displayChanged;
            SystemEvents.UserPreferenceChanged -= _preferenceChanged;
            Native.UnregisterShellHook(_helper.Handle);
            _helper.Dispose();
        }

        private void RecreateWidget(string reason)
        {
            if (!IsLoadedForDisplayChange) return;
            IsLoadedForDisplayChange = false;
            Cleanup();
            Dispatcher.BeginInvoke(() => App.ReplaceWidget(this, reason));
        }

        private void UpdateRegion()
        {
            if (_taskbarHwnd == IntPtr.Zero || !Root.IsLoaded) return;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            Point topLeft;
            try { topLeft = Root.TransformToAncestor(this).Transform(new Point(0, 0)); }
            catch (InvalidOperationException) { return; }
            var region = ((int)Math.Floor(topLeft.X * scale), (int)Math.Floor(topLeft.Y * scale),
                (int)Math.Ceiling((topLeft.X + Root.ActualWidth) * scale), (int)Math.Ceiling((topLeft.Y + Root.ActualHeight) * scale));
            if (region == _region) return;
            _region = region;
            Native.SetWindowRegion(_hwnd, region.Item1, region.Item2, region.Item3, region.Item4);
        }

        internal Native.RECT ScreenRect
        {
            get
            {
                if (!Root.IsLoaded || PresentationSource.FromVisual(Root) == null) return default;
                var a = Root.PointToScreen(new Point(0, 0));
                var b = Root.PointToScreen(new Point(Root.ActualWidth, Root.ActualHeight));
                return new Native.RECT { Left = (int)a.X, Top = (int)a.Y, Right = (int)b.X, Bottom = (int)b.Y };
            }
        }

        private IntPtr ChildWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case 0x0021:
                    handled = true;
                    return new IntPtr(3);
                case 0x02E3:
                    Dispatcher.BeginInvoke(PositionWindow, DispatcherPriority.Loaded);
                    break;
                case 0x003D:
                case 0x0281:
                case 0x0282:
                    handled = true;
                    return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        private IntPtr _menuHwnd;
        private IntPtr _menuForeground;
        private MouseHook _menuClickHook;
        private KeyboardHook _menuEscHook;
        private (int x, int y)? _menuPendingClick;

        public bool ContextMenuOpen => Root.ContextMenu?.IsOpen == true;

        public async Task RunMenuTestAsync()
        {
            for (int i = 0; i < 100 && !IsVisible; i++) await Task.Delay(100);
            await Task.Delay(1500);
            for (int round = 1; round <= 2; round++)
            {
                Root.ContextMenu.PlacementTarget = Root;
                Root.ContextMenu.IsOpen = true;
                await Task.Delay(2000);
                App.Log($"MENUTEST {round} nach 2s offen={ContextMenuOpen}");
                for (int i = 0; i < 80 && ContextMenuOpen; i++) await Task.Delay(100);
                App.Log($"MENUTEST {round} ende offen={ContextMenuOpen}");
            }
            App.Log("MENUTEST fertig");
        }

        private void CloseMenuIfForegroundChanged()
        {
            if (Root.ContextMenu?.IsOpen != true) return;
            var fg = InputSim.Foreground();
            if (fg == _menuHwnd || fg == _hwnd || fg == _menuForeground) return;
            App.Log("Kontextmenü geschlossen: anderes Fenster im Vordergrund");
            Root.ContextMenu.IsOpen = false;
        }

        private void BuildContextMenu()
        {
            var menu = new ContextMenu();
            var open = new MenuItem { Header = "Menü öffnen" };
            open.Click += (_, _) => ToggleFlyout();
            var settings = new MenuItem { Header = "Einstellungen" };
            settings.Click += (_, _) => App.OpenSettings();
            var exit = new MenuItem { Header = "Beenden" };
            exit.Click += (_, _) => App.Quit();
            menu.Items.Add(open);
            menu.Items.Add(settings);
            menu.Items.Add(new Separator());
            menu.Items.Add(exit);
            void CloseMenu(string reason)
            {
                App.Log("Kontextmenü geschlossen: " + reason);
                Dispatcher.BeginInvoke(() => menu.IsOpen = false);
            }
            bool InsideMenu(int x, int y)
            {
                var m = Native.WindowRect(_menuHwnd);
                return x >= m.Left && x < m.Right && y >= m.Top && y < m.Bottom;
            }
            void StartMenuWatch()
            {
                if (_menuClickHook != null) return;
                _menuPendingClick = null;
                _menuClickHook = MouseHook.ForClicks((key, x, y) =>
                {
                    if (_menuHwnd == IntPtr.Zero) _menuPendingClick ??= (x, y);
                    else if (!InsideMenu(x, y)) CloseMenu("Klick daneben");
                });
            }
            void StopMenuWatch()
            {
                _menuClickHook?.Dispose();
                _menuEscHook?.Dispose();
                _menuClickHook = null;
                _menuPendingClick = null;
            }
            void StopMenuWatchIfClosed() => Dispatcher.BeginInvoke(() => { if (!menu.IsOpen) StopMenuWatch(); }, DispatcherPriority.Background);
            Root.PreviewMouseRightButtonDown += (_, _) => { if (!menu.IsOpen) StartMenuWatch(); };
            Root.PreviewMouseRightButtonUp += (_, _) => StopMenuWatchIfClosed();
            Root.ContextMenuOpening += (_, _) =>
            {
                StartMenuWatch();
                StopMenuWatchIfClosed();
            };
            menu.Opened += (_, _) =>
            {
                _menuHwnd = (PresentationSource.FromVisual(menu) as HwndSource)?.Handle ?? IntPtr.Zero;
                _menuForeground = InputSim.Foreground();
                _menuEscHook ??= new KeyboardHook((vk, down) =>
                {
                    if (vk != 0x1B) return false;
                    if (down) Dispatcher.BeginInvoke(() => CloseMenu("Esc"));
                    return true;
                });
                StartMenuWatch();
                App.Log("Kontextmenü offen");
                if (_menuPendingClick is { } p && (_menuHwnd == IntPtr.Zero || !InsideMenu(p.x, p.y))) CloseMenu("Klick daneben beim Öffnen");
                _menuPendingClick = null;
            };
            menu.Closed += (_, _) =>
            {
                _menuEscHook?.Dispose();
                _menuEscHook = null;
                _menuHwnd = IntPtr.Zero;
                StopMenuWatch();
                App.Log("Kontextmenü zu");
            };
            Root.ContextMenu = menu;
        }
    }
}
