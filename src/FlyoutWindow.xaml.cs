using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Windows.Media;

namespace MediaWidget
{
    public partial class FlyoutWindow : Window
    {
        private readonly DispatcherTimer _tick;
        private readonly AppAudio _audio = new();
        private readonly IEasingFunction _easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        private IntPtr _hwnd;
        private bool _seeking;
        private bool _volumeDragging;
        private DateTime _volumeTouched;
        private bool _updatingVolume;
        private bool _closing;
        private bool _sourcesOpen;
        private double _bottom;

        private double _slideFrom, _slideTo;
        private DateTime _slideStart;
        private int _slideMs;
        private bool _slideEaseIn;
        private Action _slideDone;
        private bool _slideRunning;

        public DateTime HiddenAt { get; private set; }
        public bool IsOpen => IsVisible && !_closing;

        public FlyoutWindow()
        {
            InitializeComponent();

            _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _tick.Tick += (_, _) =>
            {
                if (App.Media.IsPlaying) UpdateTimeline();
                UpdateVolumeFromSystem();
            };

            SourceInitialized += (_, _) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeToolWindow(_hwnd, noActivate: false);
                Native.RemoveCaptionButtons(_hwnd);
                ApplyBackdrop();
            };
            Theme.Changed += () => { if (IsLoaded) ApplyBackdrop(); };

            Deactivated += (_, _) =>
            {
                App.Log($"Deactivated, seit Öffnen {(DateTime.Now - _shownAt).TotalMilliseconds:0} ms, Klick daneben={_clickedOutside}");
                if (!_closing && !_clickedOutside && (DateTime.Now - _shownAt).TotalMilliseconds < 500)
                {
                    Activate();
                    return;
                }
                HideFlyout();
            };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) HideFlyout(); };
            MouseEnter += (_, _) => App.HotkeyService?.RefreshHover();
            MouseLeave += (_, _) => App.HotkeyService?.RefreshHover();
            SizeChanged += (_, _) => { if (IsVisible && !_slideRunning && !_closing) SetY(_bottom - HeightPx); };
            DpiChanged += (_, e) =>
            {
                _scale = e.NewDpi.DpiScaleX;
                if (IsVisible && !_slideRunning && !_closing) SetY(_bottom - HeightPx);
            };

            App.Media.Changed += OnMediaChanged;

            MakeDraggable(TimelineSlider, () => _seeking = true, () =>
            {
                if (_seeking && App.Media.CanSeek)
                    App.Media.Seek(TimeSpan.FromSeconds(TimelineSlider.Value));
                _seeking = false;
                UpdateTimeline();
            });
            MakeDraggable(VolumeSlider, () => _volumeDragging = true, () =>
            {
                _volumeDragging = false;
                _volumeTouched = DateTime.Now;
            });
            TimelineSlider.ValueChanged += (_, _) => { if (_seeking) PosText.Text = Format(TimeSpan.FromSeconds(TimelineSlider.Value)); };

            VolumeSlider.ValueChanged += (_, e) =>
            {
                if (_updatingVolume) return;
                _volumeTouched = DateTime.Now;
                _audio.Volume = (float)(e.NewValue / 100.0);
                if (_audio.Muted && e.NewValue > 0) _audio.Muted = false;
                UpdateVolumeUi();
            };
        }

        private static void MakeDraggable(Slider slider, Action started, Action finished)
        {
            void SetFromMouse(MouseEventArgs e)
            {
                if (slider.Template.FindName("PART_Track", slider) is Track track)
                    slider.Value = Math.Clamp(track.ValueFromPoint(e.GetPosition(track)), slider.Minimum, slider.Maximum);
            }
            slider.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
            {
                if (!slider.IsEnabled || slider.IsMouseCaptured || !slider.CaptureMouse()) return;
                started();
                SetFromMouse(e);
                e.Handled = true;
            }), true);
            slider.PreviewMouseMove += (_, e) => { if (slider.IsMouseCaptured) SetFromMouse(e); };
            slider.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
            {
                if (!slider.IsMouseCaptured) return;
                SetFromMouse(e);
                slider.ReleaseMouseCapture();
                e.Handled = true;
            }), true);
            slider.LostMouseCapture += (_, _) => finished();
        }

        private void ApplyBackdrop()
        {
            if (Native.ApplyBackdrop(this, Native.BackdropAcrylic)) Backdrop.SetResourceReference(Border.BackgroundProperty, "FlyoutTint");
            else Backdrop.SetResourceReference(Border.BackgroundProperty, "FallbackBg");
        }

        private double _scale = 1, _x, _y;

        private double HeightPx => ActualHeight * _scale;

        private void SetY(double y)
        {
            _y = y;
            if (_hwnd != IntPtr.Zero) Native.MoveWindow(_hwnd, (int)Math.Round(_x), (int)Math.Round(y));
        }

        public void ShowFlyout(double anchorLeft, double anchorRight, bool alignRight, double bottom, Rect screen, double scale, IntPtr foregroundAtClick)
        {
            if (_closing)
            {
                _closing = false;
                Topmost = false;
                SlideWindow(_bottom - HeightPx, 260, easeIn: false, () => Topmost = true);
                Anim.FadeIn(ContentRoot, 200);
                _clickedOutside = false;
                _tick.Start();
                Activate();
                return;
            }

            App.Media.UseTimeline(true);
            UpdateAll(animate: false);
            RefreshAudio();
            _volumeTouched = default;
            UpdateVolumeFromSystem();

            _scale = scale;
            _bottom = bottom;
            double widthPx = Width * scale;
            double left = alignRight ? anchorRight - widthPx : anchorLeft;
            _x = Math.Clamp(left, screen.Left + 8 * scale, screen.Right - widthPx - 8 * scale);

            Topmost = false;
            ContentRoot.Opacity = 0;
            if (_hwnd == IntPtr.Zero)
            {
                Left = -32000;
                Top = -32000;
            }
            Show();
            SetY(_bottom + 60 * scale);
            UpdateLayout();
            _scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _shownAt = DateTime.Now;
            var fg = InputSim.Foreground();
            if (!_clickedOutside && fg != foregroundAtClick && fg != IntPtr.Zero && !Native.IsOwnWindow(fg))
            {
                App.Log("Klick daneben vor dem Öffnen: anderes Fenster im Vordergrund");
                _clickedOutside = true;
            }
            if (_clickedOutside) Dispatcher.BeginInvoke(HideFlyout);
            else Activate();
            App.Log($"ShowFlyout, aktiv={IsActive}, scale={_scale}");
            _tick.Start();

            SlideWindow(_bottom - HeightPx, 300, easeIn: false, () => Topmost = true);
            Anim.FadeIn(ContentRoot, 240);
        }

        private DateTime _shownAt;
        private bool _clickedOutside;

        public event Action HideStarted;

        public void ClickedOutside()
        {
            if (_closing || _clickedOutside) return;
            _clickedOutside = true;
            App.Log($"Klick daneben, sichtbar={IsVisible}, seit Öffnen {(DateTime.Now - _shownAt).TotalMilliseconds:0} ms");
            if (IsVisible) Dispatcher.BeginInvoke(HideFlyout);
        }

        public void HideFlyout()
        {
            App.Log("HideFlyout: " + Environment.StackTrace.Split('\n').Skip(2).Take(3).Aggregate("", (a, b) => a + " | " + b.Trim()));
            if (!IsVisible || _closing) return;
            _closing = true;
            HideStarted?.Invoke();
            HiddenAt = DateTime.Now;
            _tick.Stop();
            Topmost = false;

            ContentRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
            SlideWindow(_bottom + 80 * _scale, 220, easeIn: true, () =>
            {
                if (!_closing) return;
                Hide();
                _closing = false;
                _clickedOutside = false;
                _audio.Release();
                App.Media.UseTimeline(false);
                CollapseSources(animate: false);
                App.HotkeyService?.RefreshHover();
                Dispatcher.BeginInvoke(Native.TrimMemory, DispatcherPriority.ApplicationIdle);
            });
        }

        private void SlideWindow(double to, int ms, bool easeIn, Action done)
        {
            _slideFrom = _y;
            _slideTo = to;
            _slideMs = ms;
            _slideEaseIn = easeIn;
            _slideStart = DateTime.Now;
            _slideDone = done;
            if (!_slideRunning)
            {
                _slideRunning = true;
                CompositionTarget.Rendering += OnSlideFrame;
            }
        }

        private void OnSlideFrame(object sender, EventArgs e)
        {
            double t = Math.Min(1, (DateTime.Now - _slideStart).TotalMilliseconds / _slideMs);
            double eased = _slideEaseIn ? t * t * t : 1 - Math.Pow(1 - t, 3);
            SetY(_slideFrom + (_slideTo - _slideFrom) * eased);
            if (t < 1) return;

            CompositionTarget.Rendering -= OnSlideFrame;
            _slideRunning = false;
            var done = _slideDone;
            _slideDone = null;
            done?.Invoke();
        }

        private void OnMediaChanged(MediaChange change)
        {
            if (!IsVisible) return;
            if (change.HasFlag(MediaChange.Session) && !App.Media.HasSession) { HideFlyout(); return; }

            if (change.HasFlag(MediaChange.Session)) RefreshAudio();
            if (change.HasFlag(MediaChange.Sources) && _sourcesOpen) BuildSourceList();

            UpdateAll(animate: change.HasFlag(MediaChange.Track));

            if (change.HasFlag(MediaChange.Cover) && !change.HasFlag(MediaChange.Track))
                Anim.FadeIn(Cover, 260);
        }

        private DateTime _lastTrackAt;

        private void UpdateAll(bool animate)
        {
            var m = App.Media;

            bool rapid = (DateTime.Now - _lastTrackAt).TotalMilliseconds < 700;
            if (animate) _lastTrackAt = DateTime.Now;
            if (animate && !rapid) Anim.SlideSwap(TrackArea, m.Direction, ApplyTrack, 24);
            else if (animate)
            {
                TrackArea.BeginAnimation(OpacityProperty, null);
                TrackArea.Opacity = 1;
                Anim.EnsureTranslate(TrackArea).BeginAnimation(TranslateTransform.XProperty, null);
                Anim.EnsureTranslate(TrackArea).X = 0;
                ApplyTrack();
            }
            else ApplyTrack();

            var src = m.Active;
            SourceName.Text = src?.Name ?? Loc.T("Media");
            SourceIcon.Source = src?.Icon;
            SourceGlyph.Visibility = src?.Icon == null ? Visibility.Visible : Visibility.Collapsed;
            bool spotify = src?.IsSpotify == true;
            OpenAppBtn.Visibility = spotify ? Visibility.Visible : Visibility.Hidden;

            PlayBtn.Content = m.IsPlaying ? "" : "";
            PrevBtn.Visibility = m.CanPrevious ? Visibility.Visible : Visibility.Collapsed;
            NextBtn.Visibility = m.CanNext ? Visibility.Visible : Visibility.Collapsed;

            ShuffleBtn.IsEnabled = m.ShuffleSupported;
            ShuffleBtn.IsChecked = m.ShuffleActive;

            RepeatBtn.IsEnabled = m.RepeatSupported;
            RepeatBtn.IsChecked = m.RepeatMode != MediaPlaybackAutoRepeatMode.None;
            RepeatBtn.Content = m.RepeatMode == MediaPlaybackAutoRepeatMode.Track ? "" : "";
            RepeatBtn.ToolTip = m.RepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.List => Loc.T("RepeatList"),
                MediaPlaybackAutoRepeatMode.Track => Loc.T("RepeatTrack"),
                _ => Loc.T("RepeatOff")
            };

            TimelineSlider.IsEnabled = m.CanSeek;
            UpdateTimeline();
        }

        private void TrackText_MouseEnter(object sender, MouseEventArgs e) => Anim.StartMarquee(TitleText, TitleHost);
        private void TrackText_MouseLeave(object sender, MouseEventArgs e) => Anim.StopMarquee(TitleText);

        private void ApplyTrack()
        {
            var m = App.Media;
            Anim.StopMarquee(TitleText);
            TitleText.Text = string.IsNullOrWhiteSpace(m.Title) ? (m.Active?.Name ?? Loc.T("Media")) : m.Title;
            ArtistText.Text = m.Artist;
            Cover.Source = m.Cover;
        }

        private void SourceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcesOpen) CollapseSources(animate: true);
            else ExpandSources();
        }

        private void ExpandSources()
        {
            _sourcesOpen = true;
            BuildSourceList();
            _ = App.Media.LoadSourceTitlesAsync();

            SourcesList.Measure(new Size(Width - 36, double.PositiveInfinity));
            double h = SourcesList.DesiredSize.Height;
            SourcesHost.BeginAnimation(HeightProperty,
                new DoubleAnimation(SourcesHost.ActualHeight, h, TimeSpan.FromMilliseconds(260)) { EasingFunction = _easeOut });
            ChevronRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(180, TimeSpan.FromMilliseconds(260)) { EasingFunction = _easeOut });
            Anim.FadeIn(SourcesList, 260);
        }

        private void CollapseSources(bool animate)
        {
            _sourcesOpen = false;
            if (!animate)
            {
                SourcesHost.BeginAnimation(HeightProperty, null);
                SourcesHost.Height = 0;
                ChevronRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                ChevronRotate.Angle = 0;
                return;
            }
            SourcesHost.BeginAnimation(HeightProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = _easeOut });
            ChevronRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = _easeOut });
        }

        private void BuildSourceList()
        {
            SourcesList.Children.Clear();
            var m = App.Media;

            foreach (var src in m.Sources)
            {
                bool active = src == m.Active;

                var icon = new Grid { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center };
                if (src.Icon != null)
                    icon.Children.Add(new Image { Source = src.Icon, Width = 20, Height = 20 });
                else
                    icon.Children.Add(Glyph("", 14, "FgSecondary"));

                var name = new TextBlock { Text = src.Name, FontSize = 13, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
                var sub = new TextBlock { Text = string.IsNullOrWhiteSpace(src.Title) ? (src.IsPlaying ? Loc.T("Playing") : Loc.T("Paused")) : src.Title, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
                var text = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(name);
                text.Children.Add(sub);

                var state = Glyph(src.IsPlaying ? "" : "", 11, active ? "Accent" : "FgSecondary");

                var grid = new Grid { Width = Width - 56 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(text, 1);
                Grid.SetColumn(state, 2);
                grid.Children.Add(icon);
                grid.Children.Add(text);
                grid.Children.Add(state);

                var pill = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-10, 0, 0, 0), Visibility = active ? Visibility.Visible : Visibility.Hidden };
                pill.SetResourceReference(Border.BackgroundProperty, "Accent");
                var row = new Grid();
                row.Children.Add(pill);
                row.Children.Add(grid);

                var btn = new Button { Content = row, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-10, 0, -10, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                btn.SetResourceReference(StyleProperty, "TextButton");
                string id = src.Id;
                btn.Click += (_, _) =>
                {
                    App.Media.Select(id);
                    CollapseSources(animate: true);
                };
                SourcesList.Children.Add(btn);
            }

            if (SourcesList.Children.Count == 0)
            {
                var none = new TextBlock { Text = Loc.T("NoOtherSources"), FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
                none.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
                SourcesList.Children.Add(none);
            }

            if (_sourcesOpen && SourcesHost.ActualHeight > 0)
            {
                SourcesList.Measure(new Size(Width - 36, double.PositiveInfinity));
                SourcesHost.BeginAnimation(HeightProperty,
                    new DoubleAnimation(SourcesList.DesiredSize.Height, TimeSpan.FromMilliseconds(200)) { EasingFunction = _easeOut });
            }
        }

        private static TextBlock Glyph(string text, double size, string brushKey)
        {
            var t = new TextBlock
            {
                Text = text,
                FontSize = size,
                FontFamily = (FontFamily)Application.Current.Resources["IconFont"],
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }

        private void RefreshAudio() => _audio.Refresh(App.Media.Active != null ? SourceInfo.ProcessName(App.Media.Active.Id) : null);

        private void UpdateTimeline()
        {
            if (_seeking) return;
            var m = App.Media;
            double end = Math.Max(1, m.Duration.TotalSeconds);
            TimelineSlider.Maximum = end;
            TimelineSlider.Value = Math.Min(end, m.Position.TotalSeconds);
            PosText.Text = Format(m.Position);
            EndText.Text = Format(m.Duration);
        }

        private void UpdateVolumeFromSystem()
        {
            if (_volumeDragging || (DateTime.Now - _volumeTouched).TotalMilliseconds < 1500) return;
            if (!_audio.Available || (DateTime.Now - _audio.LastRefresh).TotalSeconds > 10) RefreshAudio();
            var v = _audio.Volume;
            _updatingVolume = true;
            VolumeSlider.IsEnabled = v != null;
            MuteBtn.IsEnabled = v != null;
            if (v != null && Math.Abs(VolumeSlider.Value - Math.Round(v.Value * 100)) >= 1)
            {
                App.Log($"Lautstärke von außen: {VolumeSlider.Value:0} → {v.Value * 100:0} ({_audio.ProcessName})");
                VolumeSlider.Value = Math.Round(v.Value * 100);
            }
            _updatingVolume = false;
            UpdateVolumeUi();
        }

        private void UpdateVolumeUi()
        {
            if (!VolumeSlider.IsEnabled)
            {
                VolumeText.Text = "–";
                MuteBtn.Content = "";
                return;
            }
            double v = VolumeSlider.Value;
            VolumeText.Text = ((int)v).ToString();
            MuteBtn.Content = _audio.Muted || v == 0 ? ""
                            : v < 34 ? ""
                            : v < 67 ? ""
                            : "";
        }

        private static string Format(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

        private void Prev_Click(object sender, RoutedEventArgs e) => App.Media.Previous();
        private void PlayPause_Click(object sender, RoutedEventArgs e) => App.Media.TogglePlayPause();
        private void Next_Click(object sender, RoutedEventArgs e) => App.Media.Next();

        private void Shuffle_Click(object sender, RoutedEventArgs e)
        {
            App.Media.ToggleShuffle();
            ShuffleBtn.IsChecked = App.Media.ShuffleActive;
        }

        private void Repeat_Click(object sender, RoutedEventArgs e)
        {
            App.Media.CycleRepeat();
            RepeatBtn.IsChecked = App.Media.RepeatMode != MediaPlaybackAutoRepeatMode.None;
        }

        private void Mute_Click(object sender, RoutedEventArgs e)
        {
            _audio.Muted = !_audio.Muted;
            UpdateVolumeUi();
        }

        private void OpenApp_Click(object sender, RoutedEventArgs e)
        {
            HideFlyout();
            App.OpenUrl("spotify:");
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            HideFlyout();
            App.OpenSettings();
        }
    }
}
