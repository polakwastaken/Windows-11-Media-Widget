<p align="center">
  <img src="docs/icon.png" width="96" alt="Polaks Media Widget">
</p>

<h1 align="center">Polaks Media Widget</h1>

<p align="center">
  Medien-Widget für die Windows-11-Taskleiste. Zeigt an, was gerade läuft, und steuert Spotify, YouTube und andere Apps.<br>
  <sub>Media widget for the Windows 11 taskbar. <a href="#english">English below.</a></sub>
</p>

<p align="center">
  <a href="https://github.com/polakwastaken/Windows-11-Media-Widget/releases/latest"><img src="https://img.shields.io/github/v/release/polakwastaken/Windows-11-Media-Widget?label=Version" alt="Version"></a>
  <img src="https://img.shields.io/badge/Windows-11-0078D4" alt="Windows 11">
  <img src="https://img.shields.io/badge/.NET-8-512BD4" alt=".NET 8">
</p>

<p align="center">
  <img src="docs/taskbar.png" alt="Widget in der Taskleiste">
</p>

<p align="center">
  <img src="docs/menu.png" alt="Großes Menü" width="320">
</p>

## Funktionen

- **In der Taskleiste:** wahlweise neben dem Wetter, neben dem Start-Knopf oder neben dem Infobereich, auch auf dem zweiten Bildschirm.
  Bei Spielen, Videos oder Remotedesktop im Vollbild ist es zusammen mit der Taskleiste weg.
- **Großes Menü:** Cover, Zeitleiste, Shuffle, Wiederholen und Lautstärke pro App
- **Mehrere Quellen:** Spotify, Browser (YouTube), YouTube Music, Media Player und alle anderen Apps mit Windows-Mediensteuerung.
  Jede Quelle lässt sich einzeln ausblenden.
- **Tastenkürzel:** einzelne Tasten, Kombinationen wie `K + L`, Mausrad, mittlere Maustaste oder Seitentasten.
  Jedes Kürzel gilt entweder nur über dem Widget oder überall in Windows.
- **Windows-11-Optik:** Acryl, Mica, Akzentfarbe, hell und dunkel
- **Songwechsel-Hinweis** in der Taskleiste, ausblenden nach 30 Sekunden ohne Wiedergabe
- **Deutsch und Englisch:** richtet sich nach der Windows-Sprache, umstellbar in den Einstellungen
- **Sparsam:** etwa 1 % eines CPU-Kerns bei laufender Musik

## Bedienung

| | |
|---|---|
| Klick auf Cover oder Titel | Großes Menü öffnen |
| Mittlere Maustaste | Play / Pause |
| Pfeil am Rand | Steuerknöpfe ein- und ausklappen |
| Rechtsklick | Menü, Einstellungen, Beenden |

## Einstellungen

<p align="center">
  <img src="docs/settings-display.png" alt="Einstellungen: Anzeige" width="420">
  <img src="docs/settings-hotkeys.png" alt="Einstellungen: Tastenkürzel" width="420">
</p>

## Installation

1. Unter [**Releases**](https://github.com/polakwastaken/Windows-11-Media-Widget/releases) eine der beiden Dateien herunterladen:
   - `PolaksMediaWidget.exe`: klein (ca. 25 MB), braucht die [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
   - `PolaksMediaWidget-Standalone.exe`: größer (ca. 85 MB), läuft ohne weitere Installation
2. Starten. Die Einstellungen gehen auf, das Widget erscheint, sobald Musik läuft.
3. Unter **System** den Punkt **Mit Windows starten** einschalten. Beim Autostart erscheint nur das Widget.

Startet man das Programm, während es schon läuft, öffnen sich die Einstellungen. Neue Versionen zeigt es unter **Über** an.

**Voraussetzung:** Windows 11

## Selbst bauen

```powershell
./build.ps1
```

Dafür wird das [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) gebraucht, die Dateien landen in `publish/`.
Bei einem Git-Tag `v*` baut GitHub Actions beide Varianten und hängt sie ans Release.

## Lizenz

[MIT](LICENSE): Das Programm darf frei genutzt, verändert und weitergegeben werden. Wer es oder Teile davon
veröffentlicht, muss den Hinweis auf den ursprünglichen Autor (polakwastaken) beibehalten.

---

<a id="english"></a>

## English

**Polaks Media Widget** shows what's playing in Spotify, browsers (YouTube), YouTube Music and any other app with
Windows media controls. It sits in the Windows 11 taskbar next to the weather, the Start button or the system tray.

- Hides together with the taskbar in fullscreen games, videos and Remote Desktop
- Large flyout with cover, seek bar, shuffle, repeat and per-app volume
- Several media sources, each of them can be hidden
- Hotkeys: single keys, combos like `K + L`, mouse wheel, middle and side buttons, either only over the widget or system-wide
- Windows 11 look: acrylic, mica, accent colour, light and dark
- German and English, follows the Windows language or can be set in the settings
- Uses about 1 % of one CPU core while music is playing

Download the latest `.exe` from [Releases](https://github.com/polakwastaken/Windows-11-Media-Widget/releases).
The small build needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0), the
`-Standalone` build runs without it. The interface is in German for now.

Licensed under [MIT](LICENSE): free to use, modify and share, as long as the original author (polakwastaken) stays credited.
