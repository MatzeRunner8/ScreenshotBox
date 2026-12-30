using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using ScreenshotBox.Core;

namespace ScreenshotBox;

/// <summary>Anzeigenamen der Tastenkürzel und ihrer Funktionen.</summary>
internal static class HotkeyNames
{
    public static string Action(HotkeyAction a) => a switch
    {
        HotkeyAction.Screen => Loc.T("Ganzen Bildschirm aufnehmen", "Capture Entire Screen"),
        HotkeyAction.Selection => Loc.T("Bereich aufnehmen (Leertaste: Fenster)", "Capture Selected Portion (Space: window)"),
        HotkeyAction.Toolbar when Edition.PicOnly => Loc.T("Leiste öffnen", "Open Toolbar"),
        HotkeyAction.Toolbar => Loc.T("Leiste öffnen / Aufnahme stoppen", "Open Toolbar / Stop Recording"),
        HotkeyAction.ScreenClipboard => Loc.T("Ganzer Bildschirm in die Zwischenablage", "Entire Screen to Clipboard"),
        _ => Loc.T("Bereich in die Zwischenablage", "Selected Portion to Clipboard"),
    };

    public static string Label(Hotkey h) => h.Label(KeyName);

    /// <summary>Tastenname der aktuellen Tastaturbelegung, z. B. „Ü“ oder „BILD-AUF“.</summary>
    private static string? KeyName(int vk)
    {
        var scan = Native.MapVirtualKey((uint)vk, 4 /*MAPVK_VK_TO_VSC_EX*/);
        if (scan == 0) return null;
        // Pfeile, Bild auf/ab, Pos1, Ende, Einfg und Entf ohne diese Kennung hießen wie die Tasten im Ziffernblock.
        var extended = (scan & 0xFF00) != 0 || vk is (>= 0x21 and <= 0x28) or 0x2D or 0x2E;
        var buf = new char[64];
        var n = Native.GetKeyNameText((int)((scan & 0xFF) << 16) | (extended ? 1 << 24 : 0), buf, buf.Length);
        return n == 1 ? char.ToUpper(buf[0]).ToString() : n > 0 ? new string(buf, 0, n) : null; // „ü“ → „Ü“
    }

    /// <summary>Zeichen, das diese Kombination als AltGr schreibt (Strg+Alt+Q = „@“); null = keins.</summary>
    public static string? AltGrCharacter(Hotkey h)
    {
        const HotkeyMods altGr = HotkeyMods.Ctrl | HotkeyMods.Alt;
        if ((h.Mods & ~HotkeyMods.Shift) != altGr) return null;
        var keys = new byte[256];
        foreach (var vk in new[] { 0x11, 0x12, 0xA2, 0xA5 }) keys[vk] = 0x80;
        if (h.Mods.HasFlag(HotkeyMods.Shift)) keys[0x10] = keys[0xA0] = 0x80;
        var buf = new char[8];
        // Kennung 4: Tastaturzustand nicht verändern. Negativ = Akzenttaste, das Zeichen steht trotzdem im Puffer.
        var n = Native.ToUnicodeEx((uint)h.Key, Native.MapVirtualKey((uint)h.Key, 0), keys, buf, buf.Length, 4, Native.GetKeyboardLayout(0));
        return n != 0 && !char.IsControl(buf[0]) ? buf[0].ToString() : null;
    }
}

/// <summary>Tastenkürzel ändern: Kürzel anklicken, neue Kombination drücken. Gilt sofort.
/// Während der Eingabe fängt ein Tastatur-Hook alle Tasten ab: Sonst lösten schon belegte Kombinationen (auch die eigenen und
/// die Druck-Taste von Windows) ihre Funktion aus, statt hier anzukommen.</summary>
internal sealed class HotkeyWindow : Window
{
    private readonly Settings _settings;
    private readonly HotkeyHost _host;
    private readonly Dictionary<HotkeyAction, (Button key, Button clear)> _rows = [];
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 60, Margin = new Thickness(0, 14, 0, 10) };
    private readonly Button _windowsSettings = new() { HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Native.HookProc _hookProc; // Feld, damit der Rückruf nicht aufgeräumt wird
    private readonly HashSet<int> _down = [];
    private IntPtr _hook;
    private HotkeyAction? _recording;
    /// <summary>Taste, mit deren Loslassen die Eingabe endet; vorher träfe ihre Wiederholung das Fenster oder das neue Kürzel.</summary>
    private int _endKey;

    public HotkeyWindow(Settings settings, HotkeyHost host)
    {
        _settings = settings;
        _host = host;
        _hookProc = OnHook;
        Title = Loc.T("Tastenkürzel", "Keyboard Shortcuts") + " – " + Edition.Name;
        FontFamily = Theme.Font;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var a in Enum.GetValues<HotkeyAction>())
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
            var name = HotkeyNames.Action(a);
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var key = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(key, name);
            key.Click += (_, _) => Begin(a);
            var clear = new Button { Content = "✕", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("Kürzel entfernen", "Remove shortcut") };
            System.Windows.Automation.AutomationProperties.SetName(clear, Loc.T("Kürzel entfernen: ", "Remove shortcut: ") + name);
            clear.Click += (_, _) => { Store(a, Hotkey.None); End(); };
            UIElement[] cells = [label, key, clear];
            for (var c = 0; c < cells.Length; c++)
            {
                Grid.SetRow(cells[c], row);
                Grid.SetColumn(cells[c], c);
                grid.Children.Add(cells[c]);
            }
            _rows[a] = (key, clear);
        }

        var reset = new Button { Content = Loc.T("Standard wiederherstellen", "Restore Defaults"), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) =>
        {
            _settings.Hotkeys.Clear();
            _settings.Save();
            End();
        };
        _windowsSettings.Content = Loc.T("Windows-Einstellung …", "Windows Settings…");
        _windowsSettings.Click += (_, _) => Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-keyboard") { UseShellExecute = true });
        var close = new Button { Content = Loc.T("Schließen", "Close"), HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 100, IsCancel = true };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(20, 14, 20, 18),
            Children = { grid, _status, new Grid { Children = { reset, _windowsSettings, close } } },
        };

        // Zurück aus den Windows-Einstellungen: Druck-Taste kann inzwischen frei sein.
        Activated += (_, _) => { if (_hook == IntPtr.Zero && _windowsSettings.IsVisible) End(); };
        Deactivated += (_, _) => { if (_hook != IntPtr.Zero) End(); };
        Closed += (_, _) => { if (_hook != IntPtr.Zero) End(); };
        Refresh();
    }

    private void Begin(HotkeyAction a)
    {
        if (_hook == IntPtr.Zero) _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _hookProc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) { Log.Write("Tastatur-Hook nicht möglich"); return; }
        _recording = a;
        _endKey = 0;
        Refresh();
        ShowMods(a, HotkeyMods.None);
        Status(Loc.T("Neue Tastenkombination drücken. Esc bricht ab, Entf entfernt das Kürzel.", "Press the new shortcut. Esc cancels, Delete removes the shortcut."));
    }

    /// <summary>Tasten wieder freigeben und die Kürzel nach den Einstellungen anmelden.</summary>
    private void End()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _down.Clear();
        _recording = null;
        _endKey = 0;
        _host.Apply();
        Refresh();
    }

    private void Store(HotkeyAction a, Hotkey h)
    {
        _settings.SetHotkey(a, h);
        _settings.Save();
        Log.Write($"Tastenkürzel {a}: {(h.IsNone ? "ohne" : h.ToString())}");
    }

    private IntPtr OnHook(int code, IntPtr msg, IntPtr data)
    {
        if (code < 0) return Native.CallNextHookEx(_hook, code, msg, data);
        var vk = Marshal.ReadInt32(data); // KBDLLHOOKSTRUCT.vkCode
        if (msg.ToInt32() is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN)
        {
            // Wiederholungen übergehen, auch die einer Taste, die schon vorher gedrückt war (Enter auf dem Knopf).
            if (Native.GetAsyncKeyState(vk) < 0 || !_down.Add(vk)) return 1;
            var mods = Mods();
            Dispatcher.BeginInvoke(() => OnKeyDown(vk, mods));
            return 1;
        }
        if (!_down.Remove(vk)) return Native.CallNextHookEx(_hook, code, msg, data);
        var left = Mods();
        Dispatcher.BeginInvoke(() => OnKeyUp(vk, left));
        return 1;
    }

    /// <summary>Gehaltene Zusatztasten. Abgefangene kennt Windows nicht als gedrückt, deshalb zählt auch die eigene Liste.</summary>
    private HotkeyMods Mods()
    {
        bool Held(int both, int left, int right) => _down.Contains(left) || _down.Contains(right) || Native.GetAsyncKeyState(both) < 0;
        var m = HotkeyMods.None;
        if (Held(0x11, 0xA2, 0xA3)) m |= HotkeyMods.Ctrl;
        if (Held(0x10, 0xA0, 0xA1)) m |= HotkeyMods.Shift;
        if (Held(0x12, 0xA4, 0xA5)) m |= HotkeyMods.Alt;
        if (Held(0x5B, 0x5B, 0x5C)) m |= HotkeyMods.Win;
        return m;
    }

    private void OnKeyDown(int vk, HotkeyMods mods)
    {
        if (_recording is not { } a) return;
        const int esc = 0x1B, back = 0x08, del = 0x2E, f4 = 0x73;
        if (vk == f4 && mods == HotkeyMods.Alt) { Close(); return; }
        if (Hotkey.IsModifierKey(vk)) { ShowMods(a, mods); return; }
        if (mods == HotkeyMods.None && vk is (esc or back or del))
        {
            if (vk != esc) Store(a, Hotkey.None);
        }
        else if (!TryStore(a, new Hotkey(mods, vk))) return;
        _recording = null;
        _endKey = vk;
        Refresh();
    }

    private void OnKeyUp(int vk, HotkeyMods mods)
    {
        if (_endKey != 0 && vk == _endKey) End();
        else if (_recording is { } a) ShowMods(a, mods);
    }

    private void ShowMods(HotkeyAction a, HotkeyMods mods) =>
        _rows[a].key.Content = mods == HotkeyMods.None ? Loc.T("Tasten drücken …", "Press keys…") : Hotkey.ModsLabel(mods) + "…";

    /// <summary>Kürzel prüfen und sichern; bei false steht der Grund im Fenster und die Eingabe läuft weiter.</summary>
    private bool TryStore(HotkeyAction a, Hotkey h)
    {
        var label = HotkeyNames.Label(h);
        if (!h.Allowed)
        {
            Status(Loc.T("Bitte mit Strg, Alt oder Win kombinieren. Einzeln gehen nur F1–F24, Druck, Pause und Rollen.",
                "Please combine with Ctrl, Alt or Win. Only F1–F24, Print Screen, Pause and Scroll Lock work alone."), true);
            return false;
        }
        if (HotkeyNames.AltGrCharacter(h) is { } ch)
        {
            Status(Loc.T($"{label} ist dasselbe wie AltGr und schreibt „{ch}“. Dieses Zeichen ginge dann nirgends mehr – bitte eine andere Kombination drücken.",
                $"{label} is the same as AltGr and types “{ch}”. You could no longer type it anywhere – please press another shortcut."), true);
            return false;
        }
        foreach (var other in Enum.GetValues<HotkeyAction>())
        {
            if (other == a || _settings.GetHotkey(other) != h) continue;
            Status(Loc.T($"{label} gehört schon zu „{HotkeyNames.Action(other)}“ – bitte eine andere Kombination drücken.",
                $"{label} is already used for “{HotkeyNames.Action(other)}” – please press another shortcut."), true);
            return false;
        }
        Store(a, h);
        return true;
    }

    private void Refresh()
    {
        foreach (var (a, (key, clear)) in _rows)
        {
            var h = _settings.GetHotkey(a);
            key.Content = HotkeyNames.Label(h);
            clear.IsEnabled = !h.IsNone;
            if (_host.Failed.Contains(a)) key.Foreground = Theme.RecordRed;
            else key.ClearValue(ForegroundProperty);
        }
        var snipping = _host.Failed.Any(a => HotkeyHost.TakenByWindows(_settings.GetHotkey(a)));
        _windowsSettings.Visibility = snipping ? Visibility.Visible : Visibility.Collapsed;
        if (_host.Failed.Count == 0)
        {
            Status(Loc.T($"Zum Ändern ein Kürzel anklicken und die neue Kombination drücken. Die Kürzel wirken, solange {Edition.Name} läuft.",
                $"To change a shortcut, click it and press the new one. Shortcuts work while {Edition.Name} is running."));
            return;
        }
        var text = Loc.T("Von Windows oder einem anderen Programm belegt und deshalb ohne Wirkung: ", "Used by Windows or another program and therefore not working: ")
            + string.Join(", ", _host.Failed.Select(a => HotkeyNames.Label(_settings.GetHotkey(a)))) + ".";
        if (snipping)
            text += Loc.T(" Druck allein öffnet in Windows das Snipping Tool; abschalten unter Barrierefreiheit → Tastatur, oder z. B. Strg+Druck nehmen.",
                " Print Screen alone opens the Windows Snipping Tool; turn that off under Accessibility → Keyboard, or use e.g. Ctrl+Print Screen.");
        Status(text, true);
    }

    private void Status(string text, bool error = false)
    {
        _status.Text = text;
        if (error) _status.Foreground = Theme.RecordRed;
        else _status.ClearValue(TextBlock.ForegroundProperty);
    }
}
