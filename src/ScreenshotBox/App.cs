using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using ScreenshotBox.Core;

namespace ScreenshotBox;

/// <summary>Ausgabe: volle Fassung oder ScreenShotBoxPIC (nur Bilder, ohne Bildschirmvideo; Build-Schalter PICONLY).</summary>
internal static class Edition
{
#if PICONLY
    public static readonly bool PicOnly = true;
    public const string Name = "ScreenShotBoxPIC";
#else
    public static readonly bool PicOnly = false;
    public const string Name = "ScreenshotBox";
#endif
}

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Nur eine Instanz: ein zweiter Start öffnet in der laufenden die Leiste.
        var instance = Edition.Name + (Paths.TestDataDir == null ? "" : ".Test");
        using var mutex = new Mutex(true, instance + ".Single." + Environment.UserName, out var first);
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".Show." + Environment.UserName);
        if (!first)
        {
            if (!args.Contains("--tray")) showEvent.Set();
            return 0;
        }
        var app = new App(args, showEvent);
        return app.Run();
    }
}

public sealed class App : Application
{
    private readonly string[] _args;
    private readonly EventWaitHandle _showEvent;
    private Session _session = null!;
    private Tray? _tray;
    private HotkeyHost _hotkeys = null!;
    private HotkeyWindow? _hotkeyWindow;

    internal App(string[] args, EventWaitHandle showEvent)
    {
        _args = args;
        _showEvent = showEvent;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static int Build => Assembly.GetExecutingAssembly().GetName().Version?.Revision ?? 0;
    public static string Title => $"{Edition.Name} {Version} (Build {Build})";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) =>
        {
            Log.Write("Absturz: " + a.Exception);
            MessageBox.Show(ErrorText(a.Exception), Title, MessageBoxButton.OK, MessageBoxImage.Error);
            a.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("Absturz: " + a.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("Aufgabe: " + a.Exception.Message); a.SetObserved(); };

        var i = Array.IndexOf(_args, "--appearance");
        if (i >= 0 && i + 1 < _args.Length) Theme.Forced = _args[i + 1].ToLowerInvariant();
        var lang = Array.IndexOf(_args, "--lang");
        if (lang >= 0 && lang + 1 < _args.Length) Loc.German = _args[lang + 1].StartsWith("de", StringComparison.OrdinalIgnoreCase);
#pragma warning disable WPF0001
        ThemeMode = Theme.Forced switch { "dark" => ThemeMode.Dark, "light" => ThemeMode.Light, _ => ThemeMode.System };
#pragma warning restore WPF0001
        Theme.Watch();

        Log.Write("— " + Title + " — " + Environment.ProcessPath);
        _session = new Session(Settings.Load());
        _tray = new Tray(_session, Quit);
        if (!Edition.PicOnly) _session.Recorder.StateChanged += rec => _tray.SetRecording(rec);
        _hotkeys = new HotkeyHost(_session);
        if (_hotkeys.Failed.Count > 0)
            _tray.Notify(Loc.T("Diese Tastenkürzel sind schon von einem anderen Programm belegt: ", "These shortcuts are already used by another program: ")
                + string.Join(", ", _hotkeys.Failed.Select(a => HotkeyNames.Label(_session.Settings.GetHotkey(a))))
                + Loc.T(". Ändern: Optionen → Tastenkürzel …", ". Change them in Options → Keyboard Shortcuts…"));

        var waiter = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.BeginInvoke(() => _session.ShowToolbar());
        }) { IsBackground = true, Name = "ShowWaiter" };
        waiter.Start();

        // Wie beim Original öffnet ein Programmstart die Leiste; --tray (Autostart) startet still.
        if (!_args.Contains("--tray")) _session.ShowToolbar();
    }

    private void Quit()
    {
        _session.Recorder.StopBlocking();
        ThumbnailWindow.FlushOnExit();
        _session.End();
        _hotkeys.Dispose();
        _tray?.Dispose();
        _session.Settings.Save();
        Log.Write("Beendet");
        Shutdown();
    }

    /// <summary>Lesbarer Fehlertext; manche Ausnahmen (z. B. FileNotFoundException) kommen ohne Meldung.</summary>
    internal static string ErrorText(Exception e)
    {
        var msg = string.IsNullOrWhiteSpace(e.Message) ? e.GetType().Name : e.Message;
        if (e is System.IO.FileNotFoundException f && !string.IsNullOrEmpty(f.FileName)) msg += "\n" + f.FileName;
        return msg + "\n\n" + Loc.T("Details stehen in ", "Details are in ") + Log.FilePath;
    }

    /// <summary>Fenster „Tastenkürzel“ (Optionen der Leiste und Menü im Infobereich).</summary>
    internal void ShowHotkeySettings()
    {
        _session.Cancel(); // Leiste und Ebenen lägen sonst darüber
        if (_hotkeyWindow == null)
        {
            _hotkeyWindow = new HotkeyWindow(_session.Settings, _hotkeys);
            _hotkeyWindow.Closed += (_, _) => _hotkeyWindow = null;
            _hotkeyWindow.Show();
        }
        _hotkeyWindow.Activate();
    }

    internal static void About()
    {
        var s = ((App)Current)._session.Settings;
        var keys = Enum.GetValues<HotkeyAction>().Where(a => !s.GetHotkey(a).IsNone)
            .Select(a => HotkeyNames.Label(s.GetHotkey(a)) + "  " + HotkeyNames.Action(a));
        MessageBox.Show(
            $"{Edition.Name}\n{Loc.T("Version", "Version")} {Version} (Build {Build})\n\n" +
            (Edition.PicOnly
                ? Loc.T("Bildschirmfotos wie unter macOS – nur Bilder, keine Videos.\n\n", "Screenshots like on macOS – pictures only, no video.\n\n")
                : Loc.T("Bildschirmfotos und Bildschirmvideos wie unter macOS.\n\n", "Screenshots and screen recordings like on macOS.\n\n")) +
            string.Join("\n", keys),
            Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}

/// <summary>Symbol im Infobereich; während der Aufnahme rotes Stopp-Symbol wie die Stopp-Taste in der Mac-Menüleiste.
/// Direkt über Shell_NotifyIcon statt WinForms, damit die .exe ohne WinForms auskommt (deutlich kleiner).</summary>
internal sealed class Tray : IDisposable
{
    private const int WM_TRAY = 0x8001; // WM_APP + 1
    private readonly HwndSource _source;
    private readonly IntPtr _normal;
    private readonly IntPtr _recording;
    private readonly Session _session;
    private readonly Action _quit;
    private readonly uint _taskbarCreated = TrayNative.RegisterWindowMessage("TaskbarCreated");
    private IntPtr _icon;
    private string _tip = App.Title;

    public Tray(Session session, Action quit)
    {
        _session = session;
        _quit = quit;
        // Unsichtbares Popup-Fenster (nicht nur für Nachrichten), damit das Menü Vordergrund bekommt und beim Wegklicken schließt.
        _source = new HwndSource(new HwndSourceParameters("ScreenshotBoxTray") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000) });
        _source.AddHook(WndProc);
        var size = TrayNative.GetSystemMetrics(49); // SM_CXSMICON
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
        {
            var ico = new byte[s!.Length];
            s.ReadExactly(ico);
            _normal = FromIco(ico, size);
        }
        _recording = FromPng(StopIconPng(size * 2), size);
        _icon = _normal;
        Add();
    }

    private void Add() => Send(0 /*NIM_ADD*/, 0x1 | 0x2 | 0x4);

    private void Send(uint message, uint flags, string? info = null)
    {
        var d = new TrayNative.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<TrayNative.NOTIFYICONDATAW>(), hWnd = _source.Handle, uID = 1,
            uFlags = flags, uCallbackMessage = WM_TRAY, hIcon = _icon, szTip = _tip,
        };
        if (info != null) { d.szInfo = info; d.szInfoTitle = App.Title; d.dwInfoFlags = 0x2; /*NIIF_WARNING*/ }
        TrayNative.Shell_NotifyIconW(message, ref d);
    }

    public void Notify(string text) => Send(1 /*NIM_MODIFY*/, 0x10 /*NIF_INFO*/, text.Length > 255 ? text[..255] : text);

    public void SetRecording(bool on)
    {
        _icon = on ? _recording : _normal;
        _tip = on ? Loc.T("Bildschirmvideo stoppen", "Stop Screen Recording") : App.Title;
        Send(1, 0x2 | 0x4);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _taskbarCreated) Add(); // Explorer neu gestartet
        if (msg != WM_TRAY) return IntPtr.Zero;
        switch ((int)lParam)
        {
            case 0x0202: // WM_LBUTTONUP
                if (_session.Recorder.IsRecording) _ = _session.Recorder.StopAsync();
                else _session.ShowToolbar();
                break;
            case 0x0205: // WM_RBUTTONUP
                ShowMenu();
                break;
        }
        handled = true;
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        void Item(string text, HotkeyAction? hotkey, Action act)
        {
            var i = new System.Windows.Controls.MenuItem { Header = text };
            if (hotkey is { } a && _session.Settings.GetHotkey(a) is { IsNone: false } h) i.InputGestureText = HotkeyNames.Label(h);
            i.Click += (_, _) => act();
            menu.Items.Add(i);
        }
        Item(Loc.T("Bildschirmfoto …", "Screenshot…"), HotkeyAction.Toolbar, _session.ShowToolbar);
        Item(Loc.T("Ganzen Bildschirm aufnehmen", "Capture Entire Screen"), HotkeyAction.Screen, () => _session.CaptureAllScreensNow(false));
        Item(Loc.T("Bereich aufnehmen", "Capture Selected Portion"), HotkeyAction.Selection, () => _session.ShowCrosshair(false));
        menu.Items.Add(new System.Windows.Controls.Separator());
        Item(Loc.T("Tastenkürzel …", "Keyboard Shortcuts…"), null, ((App)Application.Current).ShowHotkeySettings);
        var autostart = new System.Windows.Controls.MenuItem { Header = Loc.T("Mit Windows starten", "Start with Windows"), IsCheckable = true, IsChecked = Autostart.Enabled };
        autostart.Click += (_, _) => Autostart.Enabled = autostart.IsChecked;
        menu.Items.Add(autostart);
        Item(Loc.T("Über ", "About ") + Edition.Name, null, App.About);
        menu.Items.Add(new System.Windows.Controls.Separator());
        Item(Loc.T("Beenden", "Quit"), null, _quit);
        Native.SetForegroundWindow(_source.Handle);
        menu.IsOpen = true;
    }

    /// <summary>Passenden PNG-Eintrag aus der .ico wählen (kleinster ≥ Zielgröße).</summary>
    private static IntPtr FromIco(byte[] ico, int size)
    {
        int count = BitConverter.ToUInt16(ico, 4), best = -1, bestSize = int.MaxValue;
        for (var i = 0; i < count; i++)
        {
            var w = ico[6 + 16 * i] == 0 ? 256 : ico[6 + 16 * i];
            if (w >= size && w < bestSize) { best = i; bestSize = w; }
        }
        if (best < 0) best = count - 1;
        var len = BitConverter.ToInt32(ico, 6 + 16 * best + 8);
        var off = BitConverter.ToInt32(ico, 6 + 16 * best + 12);
        return FromPng(ico.AsSpan(off, len).ToArray(), size);
    }

    private static IntPtr FromPng(byte[] png, int size) =>
        TrayNative.CreateIconFromResourceEx(png, (uint)png.Length, true, 0x00030000, size, size, 0);

    private static byte[] StopIconPng(int px)
    {
        var v = new System.Windows.Media.DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawEllipse(Theme.RecordRed, null, new Point(px / 2.0, px / 2.0), px * 0.47, px * 0.47);
            dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(px * 0.31, px * 0.31, px * 0.38, px * 0.38));
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(v);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var ms = new System.IO.MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public void Dispose()
    {
        Send(2 /*NIM_DELETE*/, 0);
        TrayNative.DestroyIcon(_normal);
        TrayNative.DestroyIcon(_recording);
        _source.Dispose();
    }
}

internal static class TrayNative
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);
    [DllImport("user32.dll")] public static extern IntPtr CreateIconFromResourceEx(byte[] bits, uint size, bool icon, uint version, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
}

internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Edition.Name) != null;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue(Edition.Name, $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue(Edition.Name, false);
        }
    }
}

/// <summary>Meldet die Tastenkürzel aus den Einstellungen bei Windows an (Standard: Strg+Umschalt+3/4/5, mit Alt in die Zwischenablage).</summary>
internal sealed class HotkeyHost : IDisposable
{
    private readonly HwndSource _source;
    private readonly Session _session;
    private readonly List<int> _ids = [];

    /// <summary>Funktionen, deren Kürzel schon belegt ist.</summary>
    public List<HotkeyAction> Failed { get; } = [];

    public HotkeyHost(Session session)
    {
        _session = session;
        _source = new HwndSource(new HwndSourceParameters("ScreenshotBoxHotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        _source.AddHook(WndProc);
        Apply();
    }

    /// <summary>Alle Kürzel nach den aktuellen Einstellungen neu anmelden.</summary>
    public void Apply()
    {
        Unregister();
        Failed.Clear();
        foreach (var a in Enum.GetValues<HotkeyAction>())
        {
            var h = _session.Settings.GetHotkey(a);
            if (h.IsNone) continue;
            var id = (int)a + 1;
            var ok = Native.RegisterHotKey(_source.Handle, id, (uint)h.Mods | Native.MOD_NOREPEAT, (uint)h.Key);
            if (ok) _ids.Add(id);
            if (!ok || TakenByWindows(h)) Failed.Add(a);
        }
        if (Failed.Count > 0) Log.Write("Tastenkürzel belegt: " + string.Join(", ", Failed.Select(a => _session.Settings.GetHotkey(a))));
    }

    /// <summary>Druck allein: Windows 11 nimmt die Anmeldung an, öffnet aber trotzdem das Snipping Tool, solange die Einstellung
    /// unter Barrierefreiheit → Tastatur an ist. Dort ist sie ab Werk an, der Wert fehlt dann; unter Windows 10 ist sie ab Werk aus.</summary>
    public static bool TakenByWindows(Hotkey h)
    {
        if (h != new Hotkey(HotkeyMods.None, Hotkey.PrintScreen)) return false;
        using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
        return k?.GetValue("PrintScreenKeyForSnippingEnabled") is int v ? v != 0 : Environment.OSVersion.Version.Build >= 22000;
    }

    private void Unregister()
    {
        foreach (var id in _ids) Native.UnregisterHotKey(_source.Handle, id);
        _ids.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_HOTKEY) return IntPtr.Zero;
        handled = true;
        switch ((HotkeyAction)(wParam.ToInt32() - 1))
        {
            case HotkeyAction.Screen: _session.CaptureAllScreensNow(false); break;
            case HotkeyAction.Selection: _session.ShowCrosshair(false); break;
            case HotkeyAction.Toolbar: _session.ShowToolbar(); break;
            case HotkeyAction.ScreenClipboard: _session.CaptureAllScreensNow(true); break;
            case HotkeyAction.SelectionClipboard: _session.ShowCrosshair(true); break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.Dispose();
    }
}
