using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenshotBox.Core;

/// <summary>Dateinamen wie im Original: „Bildschirmfoto 2026-11-06 um 14.23.05.png“ bzw. „Screenshot 2026-11-06 at 14.23.05.png“.</summary>
public static class FileNamer
{
    public static string Base(bool video, DateTime when, bool german)
    {
        var kind = video ? (german ? "Bildschirmaufnahme" : "Screen Recording") : (german ? "Bildschirmfoto" : "Screenshot");
        var at = german ? "um" : "at";
        return $"{kind} {when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {at} {when.ToString("HH.mm.ss", CultureInfo.InvariantCulture)}";
    }

    /// <summary>Name mit Endung; index &gt; 0 hängt „(index)“ an (mehrere Bildschirme gleichzeitig).</summary>
    public static string Name(bool video, DateTime when, bool german, int index = 0)
    {
        var b = Base(video, when, german);
        if (index > 0) b += $" ({index})";
        return b + (video ? ".mp4" : ".png");
    }

    /// <summary>Freier Pfad im Ordner: „Name.png“, sonst „Name 2.png“, „Name 3.png“ …</summary>
    public static string Unique(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; ; i++)
        {
            path = Path.Combine(folder, $"{stem} {i}{ext}");
            if (!File.Exists(path)) return path;
        }
    }
}

public sealed record RecordRequest(
    string OutputPath,
    int OutputIndex,
    int X, int Y, int Width, int Height,
    bool DrawMouse,
    string? Microphone,
    int Adapter = 0,
    int Fps = 30);

/// <summary>Baut die ffmpeg-Befehlszeile. Bild kommt über ddagrab (Desktop Duplication, physische Pixel je Bildschirm).</summary>
public static class RecordCommand
{
    /// <summary>H.264 mit yuv420p braucht gerade Kantenlängen.</summary>
    public static int Even(int v) => Math.Max(2, v & ~1);

    public static List<string> Build(RecordRequest r)
    {
        var w = Even(r.Width);
        var h = Even(r.Height);
        var grab = string.Create(CultureInfo.InvariantCulture,
            $"ddagrab=output_idx={r.OutputIndex}:framerate={r.Fps}:draw_mouse={(r.DrawMouse ? 1 : 0)}:offset_x={Math.Max(0, r.X)}:offset_y={Math.Max(0, r.Y)}:video_size={w}x{h},hwdownload,format=bgra,format=yuv420p[v]");
        var args = new List<string> { "-hide_banner", "-loglevel", "warning", "-y" };
        if (!string.IsNullOrEmpty(r.Microphone))
        {
            args.AddRange(["-thread_queue_size", "1024", "-f", "dshow", "-i", "audio=" + r.Microphone]);
        }
        // ddagrab nimmt sonst die Standard-Grafikkarte; Bildschirme an einer zweiten Karte brauchen ihr eigenes Gerät.
        if (r.Adapter > 0) args.AddRange(["-init_hw_device", $"d3d11va=sbx:{r.Adapter}", "-filter_hw_device", "sbx"]);
        args.AddRange(["-filter_complex", grab, "-map", "[v]"]);
        if (!string.IsNullOrEmpty(r.Microphone)) args.AddRange(["-map", "0:a", "-c:a", "aac", "-b:a", "160k"]);
        args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p",
            "-movflags", "+faststart", r.OutputPath]);
        return args;
    }

    /// <summary>Kürzen ohne Neukodierung (Kürzen-Fenster).</summary>
    public static List<string> Trim(string input, TimeSpan start, TimeSpan end, string output) =>
    [
        "-hide_banner", "-loglevel", "warning", "-y",
        "-ss", start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
        "-to", end.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
        "-i", input, "-c", "copy", "-movflags", "+faststart", output,
    ];

    /// <summary>Für Anzeige und Protokoll: Argumente so quoten, wie Windows sie erwartet.</summary>
    public static string Join(IEnumerable<string> args)
    {
        var sb = new StringBuilder();
        foreach (var a in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(a.Length > 0 && !a.Any(c => c is ' ' or '"' or '\t') ? a : "\"" + a.Replace("\"", "\\\"") + "\"");
        }
        return sb.ToString();
    }
}

/// <summary>Liest Mikrofone aus „ffmpeg -list_devices true -f dshow -i dummy“.</summary>
public static class DshowParser
{
    private static readonly Regex Line = new("\"(?<name>[^\"]+)\"\\s*\\((?<kind>audio|video|none)\\)", RegexOptions.Compiled);
    private static readonly Regex Old = new("\"(?<name>[^\"]+)\"", RegexOptions.Compiled);

    public static List<string> AudioDevices(string stderr)
    {
        var result = new List<string>();
        var inAudioSection = false;
        foreach (var raw in stderr.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase)) { inAudioSection = true; continue; }
            if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase)) { inAudioSection = false; continue; }
            var m = Line.Match(line);
            if (m.Success)
            {
                if (m.Groups["kind"].Value == "audio") Add(m.Groups["name"].Value);
                continue;
            }
            // Ältere ffmpeg-Ausgabe ohne „(audio)“-Kennung, nach Abschnitten getrennt.
            if (inAudioSection && (m = Old.Match(line)).Success) Add(m.Groups["name"].Value);
        }
        return result;

        void Add(string n) { if (!result.Contains(n)) result.Add(n); }
    }
}
