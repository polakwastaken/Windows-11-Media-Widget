using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace MediaWidget
{
    public static class Theme
    {
        public static bool IsLight { get; private set; }
        public static event Action Changed;

        private static bool _applied;
        private static Color _accent;

        public static void Apply()
        {
            bool light = false;
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                light = k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch { }

            Color accent;
            try
            {
                var c = new UISettings().GetColorValue(light ? UIColorType.AccentDark1 : UIColorType.AccentLight2);
                accent = Color.FromArgb(c.A, c.R, c.G, c.B);
            }
            catch
            {
                accent = light ? Color.FromRgb(0x00, 0x5F, 0xB8) : Color.FromRgb(0x60, 0xCD, 0xFF);
            }

            if (_applied && light == IsLight && accent == _accent) return;
            _applied = true;
            IsLight = light;
            _accent = accent;

            var r = Application.Current.Resources;
            r["Fg"] = B(IsLight ? 0xE4000000 : 0xFFFFFFFF);
            r["FgSecondary"] = B(IsLight ? 0x9E000000 : 0xC5FFFFFF);
            r["FgDisabled"] = B(IsLight ? 0x5C000000 : 0x5DFFFFFF);
            r["Hover"] = B(IsLight ? 0x0A000000 : 0x0FFFFFFF);
            r["Pressed"] = B(IsLight ? 0x06000000 : 0x0AFFFFFF);
            r["Accent"] = Frozen(new SolidColorBrush(accent));
            r["OnAccent"] = B(IsLight ? 0xFFFFFFFF : 0xFF000000);
            r["SliderTrack"] = B(IsLight ? 0x72000000 : 0x8BFFFFFF);
            r["ThumbOuter"] = B(IsLight ? 0xFFFFFFFF : 0xFF454545);
            r["CardBg"] = B(IsLight ? 0xB3FFFFFF : 0x0DFFFFFF);
            r["CardStroke"] = B(IsLight ? 0x0F000000 : 0x12FFFFFF);
            r["Divider"] = B(IsLight ? 0x0F000000 : 0x15FFFFFF);
            r["FallbackBg"] = B(IsLight ? 0xFFF3F3F3 : 0xFF2C2C2C);
            r["NavSelected"] = B(IsLight ? 0x0A000000 : 0x0FFFFFFF);
            r["ScrollThumb"] = B(IsLight ? 0x72000000 : 0x8BFFFFFF);
            r["FlyoutTint"] = B(IsLight ? 0x99F3F3F3 : 0xB81C1C1C);

            Changed?.Invoke();
        }

        private static SolidColorBrush B(long argb) =>
            Frozen(new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));

        private static SolidColorBrush Frozen(SolidColorBrush b) { b.Freeze(); return b; }
    }
}
