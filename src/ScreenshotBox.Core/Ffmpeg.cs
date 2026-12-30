using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenshotBox.Core;

/// <summary>ffmpeg für Bildschirmaufnahmen: eigener Pfad, %APPDATA%\ScreenshotBox\tools, neben der .exe oder im PATH.</summary>
public static class Ffmpeg
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenshotBox/1.0");
        return c;
    }

    public static string ToolsDir
    {
        get { var d = Path.Combine(Paths.DataDir, "tools"); Directory.CreateDirectory(d); return d; }
    }

    private static string Exe => OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

    public static string? Find(Settings s)
    {
        if (!string.IsNullOrWhiteSpace(s.FfmpegPath) && File.Exists(s.FfmpegPath)) return s.FfmpegPath;
        foreach (var dir in new[] { ToolsDir, AppContext.BaseDirectory })
        {
            var p = Path.Combine(dir, Exe);
            if (File.Exists(p)) return p;
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try { var p = Path.Combine(dir.Trim('"'), Exe); if (File.Exists(p)) return p; } catch { }
        }
        return null;
    }

    /// <summary>Lädt ffmpeg (BtbN/FFmpeg-Builds, Release-Zweig, GPL, mit ddagrab) mit SHA-256-Prüfung nach ToolsDir.</summary>
    public static async Task<string> InstallAsync(IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report(Loc.T("Suche neueste ffmpeg-Version …", "Looking up latest ffmpeg …"));
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await Client.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var rel = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct)).RootElement.Clone();
        var names = rel.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("name").GetString() ?? "").ToList();
        var zipName = names.Where(n => Regex.IsMatch(n, @"^ffmpeg-n[\d.]+-latest-win64-gpl-[\d.]+\.zip$")).OrderByDescending(n => n, StringComparer.Ordinal).FirstOrDefault()
                      ?? names.FirstOrDefault(n => n == "ffmpeg-master-latest-win64-gpl.zip")
                      ?? throw new InvalidOperationException(Loc.T("Kein Windows-Paket im ffmpeg-Release", "No Windows package in ffmpeg release"));
        var sums = await Client.GetStringAsync(Asset(rel, "checksums.sha256") ?? throw new InvalidOperationException("checksums.sha256"), ct);
        var hash = sums.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p => p.Length == 2 && p[1].TrimStart('*') == zipName)?[0]
            ?? throw new InvalidOperationException(Loc.T("Prüfsumme fehlt", "Checksum missing"));
        progress?.Report(Loc.T("Lade ffmpeg (ca. 90 MB) …", "Downloading ffmpeg (about 90 MB) …"));
        var tmp = Path.Combine(ToolsDir, Guid.NewGuid().ToString("N") + ".download");
        await using (var fs = File.Create(tmp))
        await using (var net = await Client.GetStreamAsync(Asset(rel, zipName)!, ct))
            await net.CopyToAsync(fs, ct);
        string actual;
        await using (var fs = File.OpenRead(tmp)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
        if (!actual.Equals(hash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(tmp);
            throw new InvalidOperationException(Loc.T("Prüfsumme stimmt nicht – Datei verworfen", "Checksum mismatch – file discarded"));
        }
        using (var archive = ZipFile.OpenRead(tmp))
        {
            var e = archive.Entries.FirstOrDefault(x => x.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("ffmpeg.exe");
            e.ExtractToFile(Path.Combine(ToolsDir, "ffmpeg.exe"), true);
        }
        File.Delete(tmp);
        Log.Write("ffmpeg installiert: " + zipName);
        return Path.Combine(ToolsDir, "ffmpeg.exe");
    }

    private static string? Asset(JsonElement rel, string name) =>
        rel.GetProperty("assets").EnumerateArray().FirstOrDefault(a => a.GetProperty("name").GetString() == name) is { ValueKind: JsonValueKind.Object } a
            ? a.GetProperty("browser_download_url").GetString() : null;

    public static ProcessStartInfo StartInfo(string exe, IEnumerable<string> args, bool stdin = false)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    public static async Task<(int code, string stdout, string stderr)> Run(string exe, IEnumerable<string> args, TimeSpan timeout)
    {
        using var p = Process.Start(StartInfo(exe, args))!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } }
        return (p.HasExited ? p.ExitCode : -1, await o, await e);
    }

    public static async Task<List<string>> MicrophonesAsync(string exe)
    {
        var (_, _, err) = await Run(exe, ["-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy"], TimeSpan.FromSeconds(15));
        return DshowParser.AudioDevices(err);
    }
}
