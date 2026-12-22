using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace MediaWidget
{
    public static class Updater
    {
        public static bool Checked { get; private set; }
        public static bool UpdateAvailable { get; private set; }
        public static string LatestVersion { get; private set; }
        public static string ReleaseUrl { get; private set; }
        public static event Action StateChanged;

        public static Version Current => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

        public static bool HasRepo => TryParseRepo(App.GitHubUrl, out _, out _);

        public static async Task CheckAsync()
        {
            if (!TryParseRepo(App.GitHubUrl, out string owner, out string repo)) return;
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PolaksMediaWidget");
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                string json = await http.GetStringAsync($"https://api.github.com/repos/{owner}/{repo}/releases/latest");

                using var doc = JsonDocument.Parse(json);
                string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                ReleaseUrl = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() : App.GitHubUrl;
                LatestVersion = tag.TrimStart('v', 'V');

                UpdateAvailable = Version.TryParse(LatestVersion, out var latest) && latest > Current;
                Checked = true;
            }
            catch
            {
                Checked = false;
            }
            StateChanged?.Invoke();
        }

        private static bool TryParseRepo(string url, out string owner, out string repo)
        {
            owner = repo = null;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
            if (!uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase)) return false;
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts.Length < 2) return false;
            owner = parts[0];
            repo = parts[1].EndsWith(".git") ? parts[1][..^4] : parts[1];
            return owner.Length > 0 && repo.Length > 0;
        }
    }
}
