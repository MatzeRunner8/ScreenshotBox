using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenshotBox.Core;

public static class Loc
{
    public static bool German { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";
    public static string T(string de, string en) => German ? de : en;
}

public static class Paths
{
    public static string DataDir
    {
        get
        {
            // SCREENSHOTBOX_DATA: eigener Datenordner für Testläufe neben der normal benutzten Fassung.
            var d = TestDataDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenshotBox");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string? TestDataDir { get; } = Environment.GetEnvironmentVariable("SCREENSHOTBOX_DATA") is { Length: > 0 } d ? d : null;

    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>Zwischenablage vor dem Verschieben an den Zielort (wie „Write screenshot to temporary location“ im Original).</summary>
    public static string NewTempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "ScreenshotBox", Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(d);
        return d;
    }
}

public static class Log
{
    private static readonly object Gate = new();
    public static string FilePath => Path.Combine(Paths.DataDir, "log.txt");

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000) fi.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

/// <summary>Aufnahmearten der Leiste, Reihenfolge wie im Original (CAPTURESCREEN … VIDEOSELECTION).</summary>
public enum CaptureMode { Screen, Window, Selection, RecordScreen, RecordSelection }

public static class CaptureModes
{
    public static bool IsVideo(this CaptureMode m) => m is CaptureMode.RecordScreen or CaptureMode.RecordSelection;
    public static bool IsSelection(this CaptureMode m) => m is CaptureMode.Selection or CaptureMode.RecordSelection;
}

/// <summary>Ziel „Sichern unter“. Bildschirmfoto und Bildschirmaufnahme haben getrennte Ziele (location-screenshot / location-screenrecording).</summary>
public enum Target { Desktop, Documents, Clipboard, Paint, Viewer, Player, Custom }

public sealed class SavedSelection
{
    public string Monitor { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
}

public sealed class Settings
{
    public CaptureMode Mode { get; set; } = CaptureMode.Selection;
    public Target ScreenshotTarget { get; set; } = Target.Desktop;
    public Target RecordingTarget { get; set; } = Target.Desktop;
    public string ScreenshotFolder { get; set; } = "";
    public string RecordingFolder { get; set; } = "";
    /// <summary>0, 5 oder 10 Sekunden.</summary>
    public int Timer { get; set; }
    public bool ShowThumbnail { get; set; } = true;
    public bool RememberSelection { get; set; } = true;
    public bool ShowPointer { get; set; }
    public bool ShowClicks { get; set; }
    public string Microphone { get; set; } = "";
    public SavedSelection? Selection { get; set; }
    public double? ToolbarX { get; set; }
    public double? ToolbarY { get; set; }
    public string FfmpegPath { get; set; } = "";
    /// <summary>Nur vom Standard abweichende Tastenkürzel, z. B. "Selection": "PrintScreen"; leerer Text = ohne Kürzel.</summary>
    public Dictionary<string, string> Hotkeys { get; set => field = value ?? []; } = [];

    public Hotkey GetHotkey(HotkeyAction a) =>
        Hotkeys.TryGetValue(a.ToString(), out var text) && Hotkey.TryParse(text, out var h) ? h : Hotkey.Default(a);

    public void SetHotkey(HotkeyAction a, Hotkey h)
    {
        if (h == Hotkey.Default(a)) Hotkeys.Remove(a.ToString());
        else Hotkeys[a.ToString()] = h.ToString();
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath => Path.Combine(Paths.DataDir, "settings.json");

    public static Settings Load(string? path = null)
    {
        try
        {
            var p = path ?? FilePath;
            if (File.Exists(p)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(p), Json) ?? new();
        }
        catch (Exception e) { Log.Write("Einstellungen unlesbar: " + e.Message); }
        return new();
    }

    public void Save(string? path = null)
    {
        try
        {
            var p = path ?? FilePath;
            File.WriteAllText(p + ".tmp", JsonSerializer.Serialize(this, Json));
            File.Move(p + ".tmp", p, true);
        }
        catch (Exception e) { Log.Write("Einstellungen nicht gesichert: " + e.Message); }
    }

    /// <summary>Ordner für eine Datei des Ziels; null bei Zwischenablage.</summary>
    public string? FolderFor(bool video)
    {
        var t = video ? RecordingTarget : ScreenshotTarget;
        var custom = video ? RecordingFolder : ScreenshotFolder;
        return t switch
        {
            Target.Desktop => Paths.Desktop,
            Target.Documents => Paths.Documents,
            Target.Clipboard => null,
            Target.Custom when Directory.Exists(custom) => custom,
            Target.Custom => Paths.Desktop,
            // Paint, Fotos, Medienwiedergabe: Datei bleibt im Zwischenordner und wird dort geöffnet.
            _ => Paths.NewTempDir(),
        };
    }
}
