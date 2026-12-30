# ScreenshotBox

Screenshots and screen recordings for Windows 10/11 x64, operated like the macOS screenshot toolbar.
One portable EXE, no installation, no administrator rights.

**Download:** [Releases](https://github.com/MatzeRunner8/ScreenshotBox/releases/latest).
Deutsch: [README.de.md](README.de.md)

<p align="center">
  <img src="docs/screenshots/en/capture.png" alt="ScreenshotBox: a dashed frame is being dragged across the screen, its size 900 × 440 shown next to it, the floating toolbar below" width="720">
</p>

## Which file?

| File | Contents | Requires |
|---|---|---|
| `ScreenshotBox.exe` | pictures and video, about 36 MB | nothing |
| `ScreenshotBox-NET.exe` | the same, 0.6 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) |
| `ScreenShotBoxPIC.exe` | pictures only, about 36 MB | nothing |
| `ScreenShotBoxPIC-NET.exe` | pictures only, 0.6 MB | .NET 10 Desktop Runtime (x64) |

The files are not signed, so Windows may warn at the first start. SHA-256 checksums are listed with each release.

## Features

- **Capture:** entire screen, a single window (with rounded corners and shadow) or a portion of the screen. Drag a frame, let go, done.
- **Keyboard shortcuts:** global and freely changeable, see below
- **Save to** desktop, documents, clipboard, Paint, Photos or any folder; optional timer of 5 or 10 seconds
- **Floating thumbnail** after each picture: click it to mark up (pen, highlighter, shapes, text, crop, rotate), drag it into another program, or swipe it away
- **Screen recording** of a screen or a portion, optionally with microphone, mouse pointer and visible clicks
- German and English (follows Windows), light and dark appearance

## Keyboard shortcuts

| Default | Action |
|---|---|
| Ctrl+Shift+3 | capture the entire screen |
| Ctrl+Shift+4 | drag a frame (Space switches to window selection) |
| Ctrl+Shift+5 | open the toolbar, or stop a recording |
| Ctrl+Shift+Alt+3 / 4 | same as 3 / 4, but to the clipboard |

To change them, open **Options → Keyboard Shortcuts…** or right-click the tray icon, click a shortcut and press the new one.
Shortcuts that another program already uses are shown in red. They work while ScreenshotBox is running; "Start with Windows" is in the tray menu.

<p align="center">
  <img src="docs/screenshots/en/shortcuts.png" alt="Keyboard Shortcuts window with five actions, each with its shortcut and a button to remove it" width="560">
</p>

Print Screen on its own opens the Windows Snipping Tool on Windows 11, even if a program has registered the key. Turn that off under
Settings → Accessibility → Keyboard, or use Ctrl+Print Screen.

## Privacy

- No statistics, no update check, no account.
- The only internet access is the download of [FFmpeg](https://github.com/BtbN/FFmpeg-Builds) (about 90 MB) for screen recordings. It happens only after you
  agree, is checked against its published SHA-256 checksum, and is skipped if FFmpeg is already installed. The PIC version has no video and never goes online.
- Settings and log are in `%APPDATA%\ScreenshotBox`.

## Limits

- System sound is not recorded, only a microphone.
- A frame stays within one screen.

## Building

- Windows: `build-windows.ps1` (.NET 10 SDK)
- macOS: `build-windows.sh` (.NET 10 SDK, Xcode command line tools for the icons)

Both run the core tests first and put four EXE files into `dist`. Start parameters: `--tray`, `--lang de|en`, `--appearance light|dark`.
For test runs next to an instance in use, set the environment variable `SCREENSHOTBOX_DATA=<folder>` (own settings, own single instance).

## Background

ScreenshotBox is an independent program with its own code, icons and interface. It is not affiliated with Apple or Microsoft and contains no code from them
apart from the .NET runtime.

## License

MIT, see [LICENSE](LICENSE).
