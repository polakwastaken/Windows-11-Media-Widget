using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MediaWidget
{
    public static class Anim
    {
        private static readonly IEasingFunction EaseIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        public static TranslateTransform EnsureTranslate(UIElement el)
        {
            if (el.RenderTransform is TranslateTransform t) return t;
            t = new TranslateTransform();
            el.RenderTransform = t;
            return t;
        }

        public static void SlideSwap(UIElement el, int direction, Action swap, double distance = 18)
        {
            var t = EnsureTranslate(el);
            double dir = direction < 0 ? -1 : 1;

            var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = EaseIn };
            var moveOut = new DoubleAnimation(-distance * dir, TimeSpan.FromMilliseconds(130)) { EasingFunction = EaseIn };

            fadeOut.Completed += (_, _) =>
            {
                swap();
                el.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = EaseOut });
                t.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(distance * dir, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = EaseOut });
            };

            el.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            t.BeginAnimation(TranslateTransform.XProperty, moveOut);
        }

        public static void FadeSwap(UIElement el, Action swap, double distance = 6)
        {
            var t = EnsureTranslate(el);
            t.BeginAnimation(TranslateTransform.XProperty, null);
            t.X = 0;

            var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseIn };
            var moveOut = new DoubleAnimation(-distance, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseIn };

            fadeOut.Completed += (_, _) =>
            {
                swap();
                el.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = EaseOut });
                t.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = EaseOut });
            };

            el.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            t.BeginAnimation(TranslateTransform.YProperty, moveOut);
        }

        public static void SlideSwitchKnob(System.Windows.Controls.Control toggle, bool on)
        {
            if (toggle.Template?.FindName("knob", toggle) is not FrameworkElement knob) return;
            var from = new Thickness(on ? 4 : 18, 0, 0, 0);
            var to = new Thickness(on ? 18 : 4, 0, 0, 0);
            knob.BeginAnimation(FrameworkElement.MarginProperty,
                new ThicknessAnimation(from, to, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut, FillBehavior = FillBehavior.Stop });
        }

        public static void FadeIn(UIElement el, int ms = 220)
        {
            el.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut });
        }

        public static void FadeOut(UIElement el, int ms, Action done)
        {
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseIn };
            a.Completed += (_, _) => done();
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        public static void StartMarquee(System.Windows.Controls.TextBlock text, FrameworkElement host)
        {
            if (text.Visibility != Visibility.Visible || host.ActualWidth <= 0) return;

            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double full = text.DesiredSize.Width;
            double visible = host.ActualWidth;
            double overflow = full - visible;
            if (overflow <= 2) return;

            text.TextTrimming = TextTrimming.None;
            text.Width = full;
            var t = EnsureTranslate(text);

            double secs = Math.Max(1.5, overflow / 35.0);
            var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.8))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.8 + secs)), new SineEase { EasingMode = EasingMode.EaseInOut }));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8 + secs))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8 + secs * 1.6)), new SineEase { EasingMode = EasingMode.EaseInOut }));
            t.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        public static void StopMarquee(System.Windows.Controls.TextBlock text)
        {
            if (text.RenderTransform is TranslateTransform t && (t.HasAnimatedProperties || t.X != 0))
            {
                double from = t.X;
                t.BeginAnimation(TranslateTransform.XProperty, null);
                t.X = 0;
                if (from < -1)
                    t.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = EaseOut });
            }
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Width = double.NaN;
        }

        public static void Stop(UIElement el)
        {
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 1;
        }
    }
}
