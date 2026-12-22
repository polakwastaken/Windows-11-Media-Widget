using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace MediaWidget
{
    public static class SourceInfo
    {
        private static readonly (string process, string name)[] GeckoBrowsers =
        {
            ("firefox", "Firefox"), ("zen", "Zen Browser"), ("floorp", "Floorp"), ("librewolf", "LibreWolf"), ("waterfox", "Waterfox")
        };

        private static bool IsHexId(string id) =>
            id.Length == 16 && id.All(c => char.IsDigit(c) || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'));

        private static (string process, string name)? _geckoCache;
        private static DateTime _geckoCacheTime;

        private static (string process, string name)? RunningGecko()
        {
            if ((DateTime.UtcNow - _geckoCacheTime).TotalSeconds < 10) return _geckoCache;
            (string process, string name)? found = null;
            foreach (var g in GeckoBrowsers)
            {
                var procs = System.Diagnostics.Process.GetProcessesByName(g.process);
                bool running = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (running) { found = g; break; }
            }
            _geckoCache = found;
            _geckoCacheTime = DateTime.UtcNow;
            return found;
        }

        public static string FallbackName(string id)
        {
            if (IsHexId(id) && RunningGecko() is { } gecko) return gecko.name;
            string l = id.ToLowerInvariant();
            if (l.Contains("spotify")) return "Spotify";
            if (l.Contains("youtube")) return "YouTube Music";
            if (l.Contains("_crx_")) return "Web-App";
            if (l.StartsWith("chrome")) return "Google Chrome";
            if (l.Contains("msedge")) return "Microsoft Edge";
            if (l.Contains("opera")) return "Opera";
            if (l.Contains("firefox") || l == "308046b0af4a39cb") return "Firefox";
            if (l.Contains("brave")) return "Brave";
            if (l.Contains("vlc")) return "VLC";
            if (l.Contains("zunemusic") || l.Contains("media player")) return "Media Player";

            string s = id;
            int bang = s.IndexOf('!');
            if (bang > 0) s = s[..bang];
            int us = s.IndexOf('_');
            if (us > 0) s = s[..us];
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = Path.GetFileNameWithoutExtension(s);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
            return s.Length > 0 ? char.ToUpper(s[0]) + s[1..] : id;
        }

        public static string ProcessName(string id)
        {
            if (IsHexId(id) && RunningGecko() is { } gecko) return gecko.process;
            string l = id.ToLowerInvariant();
            if (l.Contains("spotify")) return "Spotify";
            if (l.StartsWith("chrome") || l.Contains("_crx_")) return "chrome";
            if (l.Contains("msedge")) return "msedge";
            if (l.Contains("opera")) return "opera";
            if (l.Contains("firefox") || l == "308046b0af4a39cb") return "firefox";
            if (l.Contains("brave")) return "brave";
            if (l.Contains("vlc")) return "vlc";
            if (l.EndsWith(".exe")) return Path.GetFileNameWithoutExtension(id);
            return null;
        }

        private static readonly Dictionary<string, ImageSource> IconCache = new();

        public static ImageSource CachedIcon(string id) => IconCache.TryGetValue(id, out var i) ? i : null;

        public static async Task<(string name, ImageSource icon)> DescribeAsync(string id)
        {
            string name = null;
            ImageSource icon = null;

            bool packaged = id.Contains('!');
            string proc = ProcessName(id);
            if (!packaged && proc != null) icon = Native.GetProcessIcon(proc);

            try
            {
                var info = AppInfo.GetFromAppUserModelId(id);
                name = info?.DisplayInfo?.DisplayName;
                if (icon == null)
                {
                    var logo = info?.DisplayInfo?.GetLogo(new Size(64, 64));
                    if (logo != null) icon = TrimTransparent(await LoadImageAsync(logo, 64));
                }
            }
            catch { }

            if (icon == null && packaged && proc != null) icon = Native.GetProcessIcon(proc);
            if (icon != null) IconCache[id] = icon;
            return (name, icon);
        }

        private static ImageSource TrimTransparent(ImageSource image)
        {
            if (image is not BitmapSource src) return image;
            try
            {
                var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (px[(y * w + x) * 4 + 3] > 24)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                if (maxX < 0) return image;
                int size = Math.Max(maxX - minX + 1, maxY - minY + 1);
                if (size >= w * 0.9) return image;
                int cx = (minX + maxX + 1) / 2, cy = (minY + maxY + 1) / 2;
                int left = Math.Clamp(cx - size / 2, 0, w - size), top = Math.Clamp(cy - size / 2, 0, h - size);
                var cropped = new CroppedBitmap(bgra, new System.Windows.Int32Rect(left, top, size, size));
                cropped.Freeze();
                return cropped;
            }
            catch { return image; }
        }

        public static async Task<ImageSource> LoadImageAsync(IRandomAccessStreamReference reference, int decodeWidth) =>
            (await LoadImageWithSignatureAsync(reference, decodeWidth)).image;

        public static async Task<(ImageSource image, long signature)> LoadImageWithSignatureAsync(IRandomAccessStreamReference reference, int decodeWidth)
        {
            try
            {
                using var ras = await reference.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                if (ms.Length == 0) return (null, 0);

                ulong hash = 14695981039346656037;
                byte[] buffer = ms.GetBuffer();
                for (int i = 0; i < (int)ms.Length; i++)
                {
                    hash ^= buffer[i];
                    hash *= 1099511628211;
                }
                ms.Position = 0;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                ms.Dispose();
                return (bmp, (long)hash);
            }
            catch { return (null, 0); }
        }
    }
}
