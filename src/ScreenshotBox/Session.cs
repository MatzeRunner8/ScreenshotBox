using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenshotBox.Core;
using CaptureMode = ScreenshotBox.Core.CaptureMode;

namespace ScreenshotBox;

/// <summary>Steuert Leiste, Auswahl-Ebenen, Timer, Aufnahme und Ablage – entspricht InteractiveSession im Original.</summary>
internal sealed class Session
{
    public Settings Settings { get; }
    public Recorder Recorder { get; }
    public List<string>? CachedMicrophones { get; private set; }

    private ToolbarWindow? _toolbar;
    private readonly List<OverlayWindow> _overlays = [];
    private List<MonitorInfo> _monitors = [];
    private IntPtr _previousForeground;
    private bool _crosshair;
    private bool _crosshairClipboard;
    private bool _busy;
    /// <summary>Auswahl dieser Sitzung, damit sie einen Moduswechsel übersteht.</summary>
    private (string monitor, Int32Rect px)? _sessionSelection;

    public Session(Settings settings)
    {
        Settings = settings;
        // ScreenShotBoxPIC teilt die Einstellungen mit der vollen Fassung; ein dort gewählter Videomodus wird hier zum Foto.
        if (Edition.PicOnly && Settings.Mode.IsVideo())
            Settings.Mode = Settings.Mode == CaptureMode.RecordSelection ? CaptureMode.Selection : CaptureMode.Screen;
        Recorder = new Recorder(this);
    }

    public bool Active => _toolbar != null || _overlays.Count > 0;

    // ───── Öffnen und Schließen ─────

    /// <summary>Kürzel „Leiste“ bzw. Programmstart: Leiste mit zuletzt gewähltem Modus.</summary>
    public void ShowToolbar()
    {
        if (Recorder.IsRecording) { _ = Recorder.StopAsync(); return; }
        if (_busy) return;
        if (Active) { End(); }
        _previousForeground = Native.GetForegroundWindow();
        _crosshair = false;
        _sessionSelection = null;
        CreateOverlays();
        _toolbar = new ToolbarWindow(this);
        _toolbar.Closed += (_, _) => _toolbar = null;
        _toolbar.Show();
        _toolbar.Activate();
        SetMode(Settings.Mode);
    }

    /// <summary>Kürzel „Bereich“: Fadenkreuz ohne Leiste, Aufnahme beim Loslassen (Leertaste wechselt zur Fensterauswahl).</summary>
    public void ShowCrosshair(bool clipboard)
    {
        if (Recorder.IsRecording || _busy) return;
        if (Active) End();
        _crosshair = true;
        _crosshairClipboard = clipboard;
        CreateOverlays();
        foreach (var o in _overlays) o.SetMode(OverlayMode.Crosshair);
        var here = _overlays.FirstOrDefault(o => o.Monitor == Monitors.AtCursor(_monitors)) ?? _overlays[0];
        here.Activate();
        here.Focus();
    }

    /// <summary>Kürzel „Ganzer Bildschirm“: alle Bildschirme sofort.</summary>
    public void CaptureAllScreensNow(bool clipboard)
    {
        if (Recorder.IsRecording || _busy) return;
        if (Active) End();
        _monitors = Monitors.All();
        CaptureScreens(_monitors, clipboard);
    }

    private void CreateOverlays()
    {
        _monitors = Monitors.All();
        foreach (var m in _monitors)
        {
            var o = new OverlayWindow(m);
            o.ScreenClicked += ov => OnScreenClicked(ov.Monitor);
            o.WindowClicked += (h, alt) =>
            {
                var clip = _crosshair && _crosshairClipboard;
                Run(() => CaptureWindow(h, !alt, clip));
            };
            o.SelectionStarted += ov => { foreach (var other in _overlays) if (other != ov) other.ClearSelection(); };
            o.CrosshairDone += (ov, _) =>
            {
                var clip = _crosshair && _crosshairClipboard;
                if (ov.SelectionPixels is { } px) Run(() => CaptureSelection(px, ov.Monitor, clip));
            };
            o.KeyPressed += HandleKey;
            o.Interacted += RaiseAll;
            o.Show();
            _overlays.Add(o);
        }
    }

    public void Cancel() => End();

    public void End()
    {
        RememberSelection();
        foreach (var o in _overlays) o.Close();
        _overlays.Clear();
        _toolbar?.Close();
        _toolbar = null;
    }

    /// <summary>Leiste über den Ebenen halten.</summary>
    public void RaiseAll() => _toolbar?.BringToFront();

    // ───── Modus und Tasten ─────

    public void SetMode(CaptureMode mode)
    {
        if (_overlays.FirstOrDefault(o => o.SelectionPixels != null) is { SelectionPixels: { } cur } curOv)
            _sessionSelection = (curOv.Monitor.Device, cur);
        Settings.Mode = mode;
        Settings.Save();
        _toolbar?.SetMode(mode);
        Rect? initial = null;
        OverlayWindow? owner = null;
        if (mode == CaptureMode.RecordSelection)
        {
            // Bestehende Auswahl behalten, sonst die gemerkte, sonst mittig auf dem Hauptbildschirm.
            owner = _overlays.FirstOrDefault(o => o.Selection != null);
            initial = owner?.Selection;
            if (owner == null && _sessionSelection is { } ss)
            {
                owner = _overlays.FirstOrDefault(o => o.Monitor.Device == ss.monitor);
                if (owner != null) initial = owner.FromPixels(ss.px.X, ss.px.Y, ss.px.Width, ss.px.Height);
            }
            if (owner == null && Settings.RememberSelection && Settings.Selection is { } saved)
            {
                owner = _overlays.FirstOrDefault(o => o.Monitor.Device == saved.Monitor);
                if (owner != null) initial = owner.FromPixels(saved.X, saved.Y, saved.W, saved.H);
            }
            if (owner == null)
            {
                owner = _overlays.FirstOrDefault(o => o.Monitor.Primary) ?? _overlays.FirstOrDefault();
                if (owner != null)
                {
                    var b = owner.Monitor.Bounds;
                    double w = b.Width / owner.Monitor.Scale, h = b.Height / owner.Monitor.Scale;
                    initial = new Rect(w * 0.3, h * 0.28, w * 0.4, h * 0.36);
                }
            }
        }
        foreach (var o in _overlays)
        {
            var om = mode switch
            {
                CaptureMode.Screen or CaptureMode.RecordScreen => OverlayMode.Screen,
                CaptureMode.Window => OverlayMode.Window,
                // Foto: Rahmen jedes Mal neu ziehen, Loslassen nimmt ihn auf (wie beim Kürzel „Bereich“).
                CaptureMode.Selection => OverlayMode.Crosshair,
                _ => OverlayMode.Selection,
            };
            o.SetMode(om, o == owner ? initial : null);
        }
        RaiseAll();
    }

    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Escape:
                End();
                break;
            case Key.Enter or Key.Return:
                if (!_crosshair) CaptureButton();
                break;
            case Key.Space when _crosshair:
                // Wie im Original: Leertaste schaltet zwischen Bereich und Fenster um.
                foreach (var o in _overlays) o.SetMode(o.Mode == OverlayMode.Window ? OverlayMode.Crosshair : OverlayMode.Window);
                break;
        }
    }

    // ───── Auslösen ─────

    public void CaptureButton()
    {
        switch (Settings.Mode)
        {
            case CaptureMode.Screen:
                var all = _monitors;
                Run(() => CaptureScreens(all, false));
                break;
            case CaptureMode.Window:
                var fg = _previousForeground;
                if (fg != IntPtr.Zero && Native.IsWindowVisible(fg)) Run(() => CaptureWindow(fg, true, false));
                break;
            case CaptureMode.Selection:
                break; // löst beim Loslassen des Rahmens aus (CrosshairDone)
            case CaptureMode.RecordScreen:
                var m = ToolbarMonitor();
                Run(() => _ = Recorder.StartAsync(m, new Int32Rect(m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, m.Bounds.Height)), video: true);
                break;
            case CaptureMode.RecordSelection:
                var ov = _overlays.FirstOrDefault(o => o.Selection != null);
                if (ov?.SelectionPixels is { } px)
                {
                    var mon = ov.Monitor;
                    Run(() => _ = Recorder.StartAsync(mon, px), video: true);
                }
                break;
        }
    }

    private void OnScreenClicked(MonitorInfo m)
    {
        if (Settings.Mode == CaptureMode.RecordScreen)
            Run(() => _ = Recorder.StartAsync(m, new Int32Rect(m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, m.Bounds.Height)), video: true);
        else Run(() => CaptureScreens([m], false));
    }

    private MonitorInfo ToolbarMonitor()
    {
        if (_toolbar != null)
        {
            var h = new System.Windows.Interop.WindowInteropHelper(_toolbar).Handle;
            Native.GetWindowRect(h, out var r);
            var cx = (r.Left + r.Right) / 2; var cy = (r.Top + r.Bottom) / 2;
            var m = _monitors.FirstOrDefault(x => x.Bounds.Contains(cx, cy));
            if (m != null) return m;
        }
        return _monitors.FirstOrDefault(x => x.Primary) ?? _monitors[0];
    }

    /// <summary>Ebenen schließen, Timer abwarten, dann auslösen.</summary>
    private void Run(Action capture, bool video = false)
    {
        if (_busy) return;
        _busy = true;
        RememberSelection();
        var center = TimerCenter();
        End();
        var seconds = _crosshair ? 0 : Settings.Timer;
        _crosshair = false;
        async void Go()
        {
            try
            {
                if (seconds > 0) await CountdownWindow.RunAsync(seconds, center);
                // Kurz warten, bis die geschlossenen Ebenen wirklich vom Bildschirm sind.
                Native.DwmFlush();
                await Task.Delay(video ? 60 : 120);
                capture();
            }
            catch (Exception e)
            {
                Log.Write("Aufnahme fehlgeschlagen: " + e);
                MessageBox.Show(e.Message, App.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _busy = false; }
        }
        Go();
    }

    private Point TimerCenter()
    {
        var ov = _overlays.FirstOrDefault(o => o.SelectionPixels != null);
        if (ov?.SelectionPixels is { } r) return new Point(r.X + r.Width / 2.0, r.Y + r.Height / 2.0);
        var m = _monitors.FirstOrDefault(x => x.Primary) ?? _monitors.FirstOrDefault();
        return m == null ? new Point(0, 0) : new Point((m.Bounds.Left + m.Bounds.Right) / 2.0, (m.Bounds.Top + m.Bounds.Bottom) / 2.0);
    }

    private void RememberSelection()
    {
        var ov = _overlays.FirstOrDefault(o => o.SelectionPixels != null && o.Mode == OverlayMode.Selection);
        if (ov?.SelectionPixels is not { } r) return;
        Settings.Selection = new SavedSelection { Monitor = ov.Monitor.Device, X = r.X, Y = r.Y, W = r.Width, H = r.Height };
        Settings.Save();
    }

    // ───── Erfassen ─────

    private void CaptureScreens(List<MonitorInfo> monitors, bool clipboard)
    {
        var when = DateTime.Now;
        var shots = monitors.Select(m => (m, img: CaptureEngine.CaptureRect(m.Rect, Settings.ShowPointer, m.Scale))).ToList();
        Sound.Shutter();
        for (var i = 0; i < shots.Count; i++)
            Deliver(shots[i].img, shots[i].m, clipboard, when, shots.Count > 1 ? i + 1 : 0, last: i == shots.Count - 1);
    }

    private void CaptureSelection(Int32Rect r, MonitorInfo monitor, bool clipboard)
    {
        var img = CaptureEngine.CaptureRect(r, Settings.ShowPointer, monitor.Scale);
        Sound.Shutter();
        Deliver(img, monitor, clipboard, DateTime.Now);
    }

    private void CaptureWindow(IntPtr hwnd, bool shadow, bool clipboard)
    {
        var r = WindowPicker.VisibleBounds(hwnd);
        var m = _monitors.FirstOrDefault(x => x.Bounds.Contains((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)) ?? _monitors[0];
        var img = CaptureEngine.CaptureWindow(hwnd, shadow, m.Scale);
        Sound.Shutter();
        Deliver(img, m, clipboard, DateTime.Now);
    }

    /// <summary>In die Zwischenablage oder als Datei über die schwebende Miniatur an den Zielort.</summary>
    public void Deliver(BitmapSource img, MonitorInfo monitor, bool clipboard, DateTime when, int index = 0, bool last = true)
    {
        if (clipboard || Settings.ScreenshotTarget == Target.Clipboard)
        {
            CaptureEngine.CopyToClipboard(img);
            Log.Write("Bildschirmfoto in Zwischenablage");
            return;
        }
        var name = FileNamer.Name(false, when, Loc.German, index);
        var temp = Path.Combine(Paths.NewTempDir(), name);
        CaptureEngine.SavePng(img, temp);
        var item = new CaptureItem(this, temp, false, img, monitor);
        if (Settings.ShowThumbnail && last) ThumbnailWindow.Present(item);
        else item.Finish();
    }

    public void DeliverVideo(string tempPath, BitmapSource? preview, MonitorInfo monitor)
    {
        var item = new CaptureItem(this, tempPath, true, preview, monitor);
        if (Settings.ShowThumbnail && preview != null) ThumbnailWindow.Present(item);
        else item.Finish();
    }

    public async Task LoadMicrophonesAsync()
    {
        var exe = Ffmpeg.Find(Settings);
        if (exe == null) { CachedMicrophones = []; return; }
        try { CachedMicrophones = await Ffmpeg.MicrophonesAsync(exe); }
        catch (Exception e) { Log.Write("Mikrofone: " + e.Message); CachedMicrophones = []; }
    }
}

/// <summary>Eine Aufnahme zwischen Zwischenordner und Zielort (Miniatur, Markierung, Kürzen).</summary>
internal sealed class CaptureItem(Session session, string tempPath, bool video, BitmapSource? preview, MonitorInfo monitor)
{
    public string TempPath { get; private set; } = tempPath;
    public bool Video { get; } = video;
    public BitmapSource? Preview { get; set; } = preview;
    public MonitorInfo Monitor { get; } = monitor;
    public Session Session { get; } = session;
    public bool Done { get; private set; }
    public string? FinalPath { get; private set; }

    public void ReplaceImage(BitmapSource img)
    {
        CaptureEngine.SavePng(img, TempPath);
        Preview = img;
    }

    /// <summary>Wie „Moving temporary item to final location“: an das eingestellte Ziel.</summary>
    public void Finish(Target? overrideTarget = null)
    {
        if (Done) return;
        Done = true;
        var s = Session.Settings;
        var target = overrideTarget ?? (Video ? s.RecordingTarget : s.ScreenshotTarget);
        try
        {
            switch (target)
            {
                case Target.Clipboard when !Video:
                    if (Preview != null) CaptureEngine.CopyToClipboard(Preview);
                    DeleteTemp();
                    return;
                case Target.Paint when !Video:
                    Process.Start(new ProcessStartInfo("mspaint.exe") { ArgumentList = { TempPath }, UseShellExecute = true });
                    FinalPath = TempPath;
                    return;
                case Target.Viewer or Target.Player:
                    Process.Start(new ProcessStartInfo(TempPath) { UseShellExecute = true });
                    FinalPath = TempPath;
                    return;
            }
            var folder = target switch
            {
                Target.Documents => Paths.Documents,
                Target.Custom => Directory.Exists(Video ? s.RecordingFolder : s.ScreenshotFolder) ? (Video ? s.RecordingFolder : s.ScreenshotFolder) : Paths.Desktop,
                _ => Paths.Desktop,
            };
            var dest = FileNamer.Unique(folder, Path.GetFileName(TempPath));
            File.Move(TempPath, dest);
            FinalPath = dest;
            TryDeleteDir(Path.GetDirectoryName(TempPath));
            Log.Write("Gesichert: " + dest);
        }
        catch (Exception e)
        {
            Log.Write("Sichern fehlgeschlagen: " + e.Message);
            MessageBox.Show(Loc.T("Die Aufnahme konnte nicht gesichert werden:\n", "The capture could not be saved:\n") + e.Message + "\n\n" + TempPath,
                App.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Herausgezogen: Zielprogramm hat die Datei, nichts mehr sichern.</summary>
    public void Dropped()
    {
        if (Done) return;
        Done = true;
        Log.Write("Herausgezogen: " + TempPath);
    }

    public void Delete()
    {
        if (Done) return;
        Done = true;
        DeleteTemp();
    }

    private void DeleteTemp()
    {
        try { File.Delete(TempPath); } catch { }
        TryDeleteDir(Path.GetDirectoryName(TempPath));
    }

    private static void TryDeleteDir(string? d)
    {
        try { if (d != null && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
    }

    public void ShowInExplorer()
    {
        var p = FinalPath ?? TempPath;
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", p }, UseShellExecute = false });
    }
}
