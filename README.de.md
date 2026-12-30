# ScreenshotBox

Bildschirmfotos und Bildschirmvideos für Windows 10/11 x64, bedient wie die Bildschirmfoto-Leiste von macOS.
Eine portable EXE, keine Installation, keine Administratorrechte.

**Download:** [Releases](https://github.com/MatzeRunner8/ScreenshotBox/releases/latest).
English: [README.md](README.md)

<p align="center">
  <img src="docs/screenshots/de/capture.png" alt="ScreenshotBox: Ein gestrichelter Rahmen wird über den Bildschirm gezogen, daneben steht seine Größe 900 × 440, darunter die schwebende Leiste" width="720">
</p>

## Welche Datei?

| Datei | Inhalt | Voraussetzung |
|---|---|---|
| `ScreenshotBox.exe` | Bilder und Video, etwa 36 MB | keine |
| `ScreenshotBox-NET.exe` | dasselbe, 0,6 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) |
| `ScreenShotBoxPIC.exe` | nur Bilder, etwa 36 MB | keine |
| `ScreenShotBoxPIC-NET.exe` | nur Bilder, 0,6 MB | .NET 10 Desktop Runtime (x64) |

Die Dateien sind nicht signiert, deshalb warnt Windows eventuell beim ersten Start. Die SHA-256-Prüfsummen stehen bei jedem Release.

## Funktionen

- **Aufnehmen:** ganzer Bildschirm, ein einzelnes Fenster (mit runden Ecken und Schatten) oder ein Bereich. Rahmen ziehen, loslassen, fertig.
- **Tastenkürzel:** global und frei änderbar, siehe unten
- **Sichern unter** Schreibtisch, Dokumente, Zwischenablage, Paint, Fotos oder einem beliebigen Ordner; auf Wunsch mit Timer von 5 oder 10 Sekunden
- **Schwebende Miniatur** nach jedem Bild: anklicken zum Markieren (Stift, Marker, Formen, Text, Zuschneiden, Drehen), in ein anderes Programm ziehen oder wegwischen
- **Bildschirmvideo** eines Bildschirms oder Bereichs, auf Wunsch mit Mikrofon, Mauszeiger und sichtbaren Klicks
- Deutsch und Englisch (folgt Windows), helle und dunkle Darstellung

## Tastenkürzel

| Standard | Funktion |
|---|---|
| Strg+Umschalt+3 | ganzen Bildschirm aufnehmen |
| Strg+Umschalt+4 | Rahmen ziehen (Leertaste wechselt zur Fensterauswahl) |
| Strg+Umschalt+5 | Leiste öffnen oder Aufnahme stoppen |
| Strg+Umschalt+Alt+3 / 4 | wie 3 / 4, aber in die Zwischenablage |

Ändern unter **Optionen → Tastenkürzel …** oder per Rechtsklick auf das Symbol im Infobereich: Kürzel anklicken und die neue Kombination drücken.
Kürzel, die schon ein anderes Programm benutzt, erscheinen rot. Sie wirken, solange ScreenshotBox läuft; „Mit Windows starten“ steht im Menü des Symbols.

<p align="center">
  <img src="docs/screenshots/de/shortcuts.png" alt="Fenster „Tastenkürzel“ mit fünf Funktionen, jeweils mit Kürzel und einem Knopf zum Entfernen" width="560">
</p>

Die Druck-Taste allein öffnet unter Windows 11 das Snipping Tool, auch wenn ein Programm sie angemeldet hat. Abschalten lässt sich das unter
Einstellungen → Barrierefreiheit → Tastatur; Strg+Druck geht ohne Umstellung.

## Datenschutz

- Keine Statistik, keine Update-Prüfung, kein Konto.
- Ins Internet geht das Programm nur, um [FFmpeg](https://github.com/BtbN/FFmpeg-Builds) (etwa 90 MB) für Bildschirmvideos zu laden. Das geschieht erst nach
  Zustimmung, wird gegen die veröffentlichte SHA-256-Prüfsumme geprüft und entfällt, wenn FFmpeg schon installiert ist. Die PIC-Fassung hat kein Video und geht nie ins Internet.
- Einstellungen und Protokoll liegen in `%APPDATA%\ScreenshotBox`.

## Grenzen

- Der Systemton wird nicht aufgenommen, nur ein Mikrofon.
- Ein Rahmen bleibt innerhalb eines Bildschirms.

## Bauen

- Windows: `build-windows.ps1` (.NET-10-SDK)
- macOS: `build-windows.sh` (.NET-10-SDK, Xcode-Befehlszeilenwerkzeuge für die Symbole)

Beide führen zuerst die Kern-Tests aus und legen vier EXE-Dateien in `dist` ab. Startparameter: `--tray`, `--lang de|en`, `--appearance light|dark`.
Für Testläufe neben einer benutzten Fassung: Umgebungsvariable `SCREENSHOTBOX_DATA=<Ordner>` (eigene Einstellungen, eigene Einzelinstanz).

## Hintergrund

ScreenshotBox ist ein eigenständiges Programm mit eigenem Code, eigenen Symbolen und eigener Oberfläche. Es hat nichts mit Apple oder Microsoft zu tun und
enthält außer der .NET-Laufzeit keinen Code von ihnen.

## Lizenz

MIT, siehe [LICENSE](LICENSE).
