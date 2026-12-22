using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace MediaWidget
{
    public sealed class AppSettings
    {
        public bool ShowTitle { get; set; } = true;
        public bool ShowArtist { get; set; } = true;
        public bool ShowCover { get; set; } = true;
        public bool ButtonsVisibleByDefault { get; set; } = true;
        public bool ShowProgress { get; set; } = false;
        public bool HideWhenPaused { get; set; } = true;
        public bool ShowSongToast { get; set; } = true;
        public bool CheckUpdates { get; set; } = true;
        public List<HotkeyBinding> Hotkeys { get; set; } = new();
        public string Placement { get; set; } = "Left";

        public string Monitor { get; set; } = "";
        public string Language { get; set; } = "";

        public Dictionary<string, string> KnownSources { get; set; } = new();
        public List<string> HiddenSources { get; set; } = new();

        public bool IsHidden(string id) => HiddenSources.Contains(id);

        public void SetHidden(string id, bool hidden)
        {
            HiddenSources.Remove(id);
            if (hidden) HiddenSources.Add(id);
            Save();
        }

        public void RememberSource(string id, string name)
        {
            if (KnownSources.TryGetValue(id, out var existing) && existing == name) return;
            KnownSources[id] = name;
            Save();
        }

        private static readonly string Folder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PolaksMediaWidget");
        private static readonly string FilePath = Path.Combine(Folder, "settings.json");

        private static readonly string BackupPath = FilePath + ".bak";
        private static readonly string TempPath = FilePath + ".tmp";

        public static AppSettings Load()
        {
            foreach (var path in new[] { FilePath, BackupPath })
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                    if (s != null) return s;
                }
                catch { }
            }
            return new AppSettings();
        }

        public void Save()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(TempPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
                    if (File.Exists(FilePath)) File.Replace(TempPath, FilePath, BackupPath, ignoreMetadataErrors: true);
                    else File.Move(TempPath, FilePath);
                    return;
                }
                catch
                {
                    System.Threading.Thread.Sleep(50);
                }
            }
        }

        public void Export(string path)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }

        public static AppSettings Import(string path)
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
            if (s == null) throw new InvalidDataException();
            s.KnownSources ??= new();
            s.HiddenSources ??= new();
            s.Hotkeys ??= new();
            if (s.Placement is not ("Left" or "Right" or "Start")) s.Placement = "Left";
            return s;
        }

        public void CopyFrom(AppSettings o)
        {
            foreach (var p in typeof(AppSettings).GetProperties())
                if (p.CanRead && p.CanWrite) p.SetValue(this, p.GetValue(o));
        }

        public static void RefreshAutostartPath()
        {
            if (AutostartEnabled) AutostartEnabled = true;
        }

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "Polaks Media Widget";

        public static bool AutostartEnabled
        {
            get
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                    return k?.GetValue(RunValueName) != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                    if (k == null) return;
                    if (value) k.SetValue(RunValueName, $"\"{Environment.ProcessPath}\" --autostart");
                    else k.DeleteValue(RunValueName, throwOnMissingValue: false);
                }
                catch { }
            }
        }
    }
}
