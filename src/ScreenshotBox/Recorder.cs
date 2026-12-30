using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ScreenshotBox.Core;

namespace ScreenshotBox;

/// <summary>Bildschirmaufnahme über ffmpeg/ddagrab; Stopp über die Stopp-Pille, das Infobereich-Symbol oder das Kürzel „Leiste“.</summary>
internal sealed class Recorder(Session session)
{
    private Process? _ffmpeg;
    private readonly StringBuilder _log = new();
    private RecordingPill? _pill;
    private ClickHighlighter? _clicks;
    private string? _output;
    private MonitorInfo? _monitor;
    private Int32Rect _rect;
    private bool _stopping;

    public bool IsRecording => _ffmpeg != null;
    public event Action<bool>? StateChanged;

    public async Task StartAsync(MonitorInfo monitor, Int32Rect rect)
    {
        if (IsRecording) return;
        var s = session.Settings;
        var exe = Ffmpeg.Find(s) ?? await DownloadDialog.EnsureFfmpegAsync();
        if (exe == null) return;

        // Auf den Bildschirm begrenzen und in dessen Koordinaten umrechnen (ddagrab arbeitet je Ausgang).
        var b = monitor.Bounds;
        int x = Math.Max(rect.X, b.Left), y = Math.Max(rect.Y, b.Top);
        int r = Math.Min(rect.X + rect.Width, b.Right), btm = Math.Min(rect.Y + rect.Height, b.Bottom);
        int w = RecordCommand.Even(r - x), h = RecordCommand.Even(btm - y);
        _rect = new Int32Rect(x, y, w, h);
        _monitor = monitor;
        _output = System.IO.Path.Combine(Paths.NewTempDir(), FileNamer.Name(true, DateTime.Now, Loc.German));

        var mic = string.IsNullOrEmpty(s.Microphone) ? null : s.Microphone;
        var args = RecordCommand.Build(new RecordRequest(_output, monitor.Output, x - b.Left, y - b.Top, w, h, s.ShowPointer, mic, monitor.Adapter));
        Log.Write("Aufnahme: ffmpeg " + RecordCommand.Join(args));
        _log.Clear();
        var p = new Process { StartInfo = Ffmpeg.StartInfo(exe, args, stdin: true), EnableRaisingEvents = true };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.AppendLine(e.Data); };
        p.Exited += (_, _) => Application.Current.Dispatcher.BeginInvoke(() => { if (!_stopping && _ffmpeg == p) _ = Failed(); });
        try
        {
            p.Start();
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, App.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        _ffmpeg = p;
        _stopping = false;
        if (s.ShowClicks) _clicks = new ClickHighlighter();
        _pill = new RecordingPill(monitor, () => _ = StopAsync());
        _pill.Show();
        StateChanged?.Invoke(true);
    }

    private async Task Failed()
    {
        string text;
        lock (_log) text = _log.ToString();
        Cleanup();
        Log.Write("ffmpeg beendet sich unerwartet:\n" + text);
        await Task.Yield();
        var tail = string.Join("\n", text.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(8));
        MessageBox.Show(Loc.T("Die Bildschirmaufnahme konnte nicht gestartet werden.\n\n", "Screen recording could not be started.\n\n") + tail,
            App.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public async Task StopAsync()
    {
        if (_ffmpeg is not { } p || _stopping) return;
        _stopping = true;
        _pill?.Close();
        _pill = null;
        _clicks?.Dispose();
        _clicks = null;
        // Letztes Bild als Miniatur, bevor ffmpeg die Datei abschließt.
        BitmapSource? preview = null;
        try { preview = CaptureEngine.CaptureRect(_rect, false, _monitor!.Scale); } catch { }
        try
        {
            await p.StandardInput.WriteAsync("q");
            await p.StandardInput.FlushAsync();
            p.StandardInput.Close();
        }
        catch { }
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } }
        }
        var output = _output;
        var monitor = _monitor!;
        Cleanup();
        if (output != null && File.Exists(output) && new FileInfo(output).Length > 0)
        {
            Log.Write("Aufnahme fertig: " + output);
            session.DeliverVideo(output, preview, monitor);
        }
        else
        {
            string text;
            lock (_log) text = _log.ToString();
            Log.Write("Aufnahme ohne Datei:\n" + text);
            MessageBox.Show(Loc.T("Die Bildschirmaufnahme ist leer.", "The screen recording is empty.") + "\n\n" + string.Join("\n", text.Split('\n').TakeLast(6)),
                App.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Cleanup()
    {
        _pill?.Close(); _pill = null;
        _clicks?.Dispose(); _clicks = null;
        _ffmpeg?.Dispose();
        _ffmpeg = null;
        _stopping = false;
        StateChanged?.Invoke(false);
    }

    /// <summary>Beim Beenden des Programms: Aufnahme ordentlich abschließen.</summary>
    public void StopBlocking()
    {
        if (_ffmpeg is not { } p) return;
        try { p.StandardInput.Write("q"); p.StandardInput.Close(); p.WaitForExit(8000); } catch { }
        try { if (!p.HasExited) p.Kill(true); } catch { }
    }
}

/// <summary>Kleine Pille oben mittig mit roter Stopp-Taste und Laufzeit (ersetzt die Stopp-Taste der Mac-Menüleiste), nicht in der Aufnahme sichtbar.</summary>
internal sealed class RecordingPill : Window
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly TextBlock _time = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
    private readonly MonitorInfo _monitor;

    public RecordingPill(MonitorInfo monitor, Action stop)
    {
        _monitor = monitor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Title = Loc.T("Bildschirmaufnahme", "Screen Recording");
        FontFamily = Theme.Font;
        _time.Foreground = Theme.Text;
        _time.FontFeatures();

        var stopButton = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Theme.RecordRed, Cursor = System.Windows.Input.Cursors.Hand,
            Child = new Image { Source = Icons.Get(Icons.Kind.Stop, Brushes.White), Width = 16, Height = 16 },
            ToolTip = Loc.T("Bildschirmvideo stoppen", "Stop Screen Recording"),
        };
        stopButton.MouseLeftButtonUp += (_, _) => stop();
        var dot = new Ellipse { Width = 8, Height = 8, Fill = Theme.RecordRed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.8)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        Content = new Border
        {
            CornerRadius = new CornerRadius(17), Background = Theme.BarBackground, BorderBrush = Theme.BarBorder, BorderThickness = new Thickness(0.8),
            Padding = new Thickness(4), Margin = new Thickness(10),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.3 },
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, _time, stopButton } },
        };
        _tick.Tick += (_, _) => _time.Text = _watch.Elapsed.ToString(_watch.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
        _time.Text = "0:00";
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Native.ExcludeFromCapture(h);
        };
        Loaded += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var b = _monitor.Work;
            int pw = (int)(ActualWidth * _monitor.Scale);
            Native.SetWindowPos(h, Native.HWND_TOPMOST, (b.Left + b.Right - pw) / 2, b.Top + (int)(4 * _monitor.Scale), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            _tick.Start();
        };
        Closed += (_, _) => _tick.Stop();
    }
}

internal static class TextExtensions
{
    /// <summary>Ziffern gleich breit, damit die Laufzeit nicht springt.</summary>
    public static void FontFeatures(this TextBlock t) => System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
}

/// <summary>„Mausklicks einblenden“: kurzer Ring an jeder Klickstelle, der mit aufgenommen wird.</summary>
internal sealed class ClickHighlighter : IDisposable
{
    private readonly Native.HookProc _proc;
    private IntPtr _hook;

    public ClickHighlighter()
    {
        _proc = Hook;
        _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
    }

    private IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (wParam == Native.WM_LBUTTONDOWN || wParam == Native.WM_RBUTTONDOWN))
        {
            var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            Application.Current.Dispatcher.BeginInvoke(() => Ripple(info.pt.X, info.pt.Y));
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static void Ripple(int x, int y)
    {
        var ring = new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(220, 30, 30, 30)), StrokeThickness = 3, Fill = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)) };
        var scale = new ScaleTransform(0.5, 0.5, 0, 0);
        var grid = new Grid { Children = { ring }, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5) };
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            Topmost = true, ShowActivated = false, Width = 44, Height = 44, Left = -32000, Top = -32000, Content = grid,
        };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED);
        };
        w.Show();
        var hwnd = new WindowInteropHelper(w).Handle;
        var s = VisualTreeHelper.GetDpi(w).DpiScaleX;
        int size = (int)(44 * s);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x - size / 2, y - size / 2, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        var d = TimeSpan.FromMilliseconds(420);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.5, 1, d));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.5, 1, d));
        var fade = new DoubleAnimation(1, 0, d) { BeginTime = TimeSpan.FromMilliseconds(120) };
        fade.Completed += (_, _) => w.Close();
        grid.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}

/// <summary>Fragt einmalig, ob ffmpeg geladen werden darf, und zeigt den Fortschritt.</summary>
internal static class DownloadDialog
{
    public static async Task<string?> EnsureFfmpegAsync()
    {
        var answer = MessageBox.Show(
            Loc.T("Für Bildschirmaufnahmen braucht ScreenshotBox ffmpeg (frei, ca. 90 MB, von github.com/BtbN/FFmpeg-Builds, mit SHA-256-Prüfung).\n\nJetzt laden?",
                  "Screen recording needs ffmpeg (free, about 90 MB, from github.com/BtbN/FFmpeg-Builds, verified with SHA-256).\n\nDownload now?"),
            App.Title, MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return null;
        var text = new TextBlock { Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap, MinWidth = 320, Text = Loc.T("ffmpeg wird geladen …", "Downloading ffmpeg…") };
        var win = new Window
        {
            Title = App.Title, Content = text, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, FontFamily = Theme.Font,
        };
        win.Show();
        try
        {
            return await Ffmpeg.InstallAsync(new Progress<string>(t => text.Text = t), CancellationToken.None);
        }
        catch (Exception e)
        {
            Log.Write("ffmpeg-Download: " + e);
            win.Close();
            MessageBox.Show(App.ErrorText(e), App.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
        finally { win.Close(); }
    }
}
