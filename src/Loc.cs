using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace MediaWidget
{
    public static class Loc
    {
        public static bool English { get; private set; }
        public static event Action Changed;

        private static readonly Dictionary<string, (string De, string En)> Texts = new()
        {
            ["Display"] = ("Anzeige", "Display"),
            ["Position"] = ("Position", "Position"),
            ["Sources"] = ("Quellen", "Sources"),
            ["Hotkeys"] = ("Tastenkürzel", "Hotkeys"),
            ["System"] = ("System", "System"),
            ["About"] = ("Über", "About"),
            ["Title"] = ("Titel", "Title"),
            ["Artist"] = ("Künstler", "Artist"),
            ["Cover"] = ("Cover", "Cover"),
            ["Progress"] = ("Fortschrittsbalken", "Progress bar"),
            ["HideSilent"] = ("Bei Stille ausblenden", "Hide when nothing plays"),
            ["HideSilentDesc"] = ("Nach 30 Sekunden ohne Wiedergabe", "After 30 seconds without playback"),
            ["SongToast"] = ("Hinweis bei Songwechsel", "Show song changes"),
            ["SongToastDesc"] = ("Titel kurz in der Taskleiste ausklappen, wenn er ausgeblendet ist", "Briefly show the title in the taskbar when it is hidden"),
            ["Left"] = ("Links", "Left"),
            ["NextToStart"] = ("Neben Start", "Next to Start"),
            ["Right"] = ("Rechts", "Right"),
            ["Side"] = ("Seite", "Side"),
            ["Monitor"] = ("Bildschirm", "Monitor"),
            ["MainMonitor"] = ("{0} · Haupt", "{0} · Main"),
            ["Add"] = ("Hinzufügen", "Add"),
            ["ShowButtons"] = ("Steuerknöpfe standardmäßig anzeigen", "Show controls by default"),
            ["HotkeysHint"] = ("Widget: nur wenn die Maus über dem Widget ist. Global: überall in Windows.", "Widget: only while the mouse is over the widget. Global: everywhere in Windows."),
            ["Autostart"] = ("Mit Windows starten", "Start with Windows"),
            ["Updates"] = ("Nach Updates suchen", "Check for updates"),
            ["UpdatesDesc"] = ("Beim Start auf GitHub prüfen", "Check GitHub on startup"),
            ["Export"] = ("Exportieren", "Export"),
            ["Import"] = ("Importieren", "Import"),
            ["Backup"] = ("Einstellungen sichern", "Back up settings"),
            ["BackupDesc"] = ("Als Datei speichern oder laden", "Save to or load from a file"),
            ["Quit"] = ("Beenden", "Quit"),
            ["QuitWidget"] = ("Widget beenden", "Quit widget"),
            ["Language"] = ("Sprache", "Language"),
            ["LangAuto"] = ("Automatisch", "Automatic"),
            ["Off"] = ("Aus", "Off"),
            ["On"] = ("Ein", "On"),

            ["Shuffle"] = ("Zufallswiedergabe", "Shuffle"),
            ["Repeat"] = ("Wiederholen", "Repeat"),
            ["RepeatList"] = ("Wiederholen: Playlist", "Repeat: playlist"),
            ["RepeatTrack"] = ("Wiederholen: Titel", "Repeat: track"),
            ["RepeatOff"] = ("Wiederholen: Aus", "Repeat: off"),
            ["OpenSpotify"] = ("Spotify öffnen", "Open Spotify"),
            ["Settings"] = ("Einstellungen", "Settings"),
            ["Playing"] = ("Spielt", "Playing"),
            ["Paused"] = ("Pausiert", "Paused"),
            ["NoOtherSources"] = ("Keine weiteren Quellen", "No other sources"),
            ["Media"] = ("Medien", "Media"),
            ["OpenMenu"] = ("Menü öffnen", "Open menu"),
            ["Muted"] = ("🔇 Stumm", "🔇 Muted"),
            ["SoundOn"] = ("🔊 Ton an", "🔊 Sound on"),

            ["ActNext"] = ("Nächster Titel", "Next track"),
            ["ActPrevious"] = ("Vorheriger Titel", "Previous track"),
            ["ActVolumeUp"] = ("Lauter", "Volume up"),
            ["ActVolumeDown"] = ("Leiser", "Volume down"),
            ["ActMute"] = ("Stumm", "Mute"),
            ["ActNextSource"] = ("Quelle wechseln", "Switch source"),
            ["ActVolumeWheel"] = ("Lautstärke per Mausrad", "Volume with mouse wheel"),
            ["SetHotkey"] = ("Kürzel festlegen", "Set hotkey"),
            ["Wheel"] = ("Mausrad", "Mouse wheel"),
            ["WheelUp"] = ("Mausrad hoch", "Wheel up"),
            ["WheelDown"] = ("Mausrad runter", "Wheel down"),
            ["MiddleButton"] = ("Mittlere Maustaste", "Middle mouse button"),
            ["MouseBack"] = ("Maustaste Zurück", "Mouse back"),
            ["MouseForward"] = ("Maustaste Vor", "Mouse forward"),
            ["Space"] = ("Leertaste", "Space"),
            ["MediaPlayPause"] = ("Medien Play/Pause", "Media Play/Pause"),
            ["MediaNext"] = ("Medien Weiter", "Media next"),
            ["MediaPrevious"] = ("Medien Zurück", "Media previous"),
            ["MediaStop"] = ("Medien Stopp", "Media stop"),
            ["VolumeUpKey"] = ("Lauter-Taste", "Volume up key"),
            ["VolumeDownKey"] = ("Leiser-Taste", "Volume down key"),
            ["VolumeMuteKey"] = ("Stumm-Taste", "Mute key"),
            ["ScrollLock"] = ("Rollen", "Scroll Lock"),
            ["Ctrl"] = ("Strg + ", "Ctrl + "),
            ["Shift"] = ("Umschalt + ", "Shift + "),
            ["UsedTwice"] = ("Doppelt vergeben", "Used twice"),
            ["AlreadyUsed"] = ("Bereits belegt", "Already in use"),

            ["NoSources"] = ("Noch keine Quellen erkannt", "No sources found yet"),
            ["SrcHidden"] = ("Ausgeblendet", "Hidden"),
            ["SrcNotOpen"] = ("Nicht geöffnet", "Not open"),
            ["SrcPlaying"] = ("Spielt gerade", "Playing"),
            ["SrcOpen"] = ("Geöffnet", "Open"),
            ["NoHotkeys"] = ("Keine Tastenkürzel", "No hotkeys"),
            ["NoHotkeysDesc"] = ("Mit „Hinzufügen“ ein eigenes Kürzel anlegen", "Use “Add” to create one"),
            ["ScopeGlobalWarn"] = ("Global: funktioniert überall in Windows. Achtung: ohne Strg/Alt/Umschalt/Win ist diese Taste bzw. das Mausrad dann in keinem Programm mehr normal nutzbar", "Global: works everywhere in Windows. Without Ctrl/Alt/Shift/Win this key or the mouse wheel can no longer be used normally in other apps"),
            ["ScopeGlobal"] = ("Global: funktioniert überall in Windows", "Global: works everywhere in Windows"),
            ["ScopeWidget"] = ("Widget: funktioniert nur, wenn die Maus über dem Widget oder dem Menü ist", "Widget: only works while the mouse is over the widget or the menu"),
            ["Remove"] = ("Entfernen", "Remove"),
            ["HoldWheel"] = ("Taste halten + Mausrad drehen …", "Hold a key and turn the wheel …"),
            ["PressKeys"] = ("Tasten drücken …", "Press keys …"),
            ["AltGrBlocked"] = ("Belegt AltGr-Zeichen „{0}“ – Umschalt dazunehmen", "Blocks the AltGr character “{0}”. Add Shift"),
            ["VersionX"] = ("Version {0}", "Version {0}"),
            ["GitHubSoon"] = ("GitHub – folgt", "GitHub – coming soon"),
            ["DownloadUpdate"] = ("Update laden", "Download update"),
            ["UpdateAvailable"] = ("Version {0} ist verfügbar", "Version {0} is available"),
            ["UpToDate"] = ("Aktuell", "Up to date"),
            ["ExportTitle"] = ("Einstellungen exportieren", "Export settings"),
            ["ImportTitle"] = ("Einstellungen importieren", "Import settings"),
            ["SettingsFilter"] = ("Einstellungen (*.json)|*.json", "Settings (*.json)|*.json"),
            ["SettingsFile"] = ("PolaksMediaWidget-Einstellungen", "PolaksMediaWidget-Settings"),
            ["Exported"] = ("Exportiert", "Exported"),
            ["ExportFailed"] = ("Export fehlgeschlagen", "Export failed"),
            ["InvalidFile"] = ("Datei ungültig", "Invalid file"),
        };

        public static string T(string key) => Texts.TryGetValue(key, out var t) ? (English ? t.En : t.De) : key;

        public static string F(string key, params object[] args) => string.Format(T(key), args);

        public static void Apply(string setting)
        {
            English = setting switch
            {
                "en" => true,
                "de" => false,
                _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "de"
            };
            var resources = Application.Current.Resources;
            foreach (var (key, text) in Texts)
                resources["L." + key] = English ? text.En : text.De;
            Changed?.Invoke();
        }
    }
}
