using System.Globalization;

namespace ScreenshotBox.Core;

/// <summary>Zusatztasten; Werte wie MOD_* bei RegisterHotKey und ModifierKeys in WPF.</summary>
[Flags]
public enum HotkeyMods { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>Funktionen mit globalem Tastenkürzel.</summary>
public enum HotkeyAction { Screen, Selection, Toolbar, ScreenClipboard, SelectionClipboard }

/// <summary>Globales Tastenkürzel: Zusatztasten und virtueller Tastencode; Key 0 = ohne Kürzel.</summary>
public readonly record struct Hotkey(HotkeyMods Mods, int Key)
{
    public const int PrintScreen = 0x2C, Pause = 0x13, ScrollLock = 0x91, F1 = 0x70, F24 = 0x87;

    public static readonly Hotkey None = default;
    public bool IsNone => Key == 0;

    /// <summary>Standard wie ⌘⇧3/4/5 am Mac; mit Alt in die Zwischenablage (dort ⌃).</summary>
    public static Hotkey Default(HotkeyAction a)
    {
        const HotkeyMods cs = HotkeyMods.Ctrl | HotkeyMods.Shift;
        return a switch
        {
            HotkeyAction.Screen => new(cs, '3'),
            HotkeyAction.Selection => new(cs, '4'),
            HotkeyAction.Toolbar => new(cs, '5'),
            HotkeyAction.ScreenClipboard => new(cs | HotkeyMods.Alt, '3'),
            HotkeyAction.SelectionClipboard => new(cs | HotkeyMods.Alt, '4'),
            _ => None,
        };
    }

    /// <summary>Umschalt, Strg, Alt, Win und die Feststelltasten taugen nicht als Haupttaste.</summary>
    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x14 or 0x90 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    /// <summary>Einzeln (oder nur mit Umschalt) gehen nur Tasten, die nichts schreiben – sonst wäre die Taste in allen Programmen blockiert.</summary>
    public bool Allowed
    {
        get
        {
            if (Key is <= 0 or > 0xFE || IsModifierKey(Key)) return false;
            if ((Mods & (HotkeyMods.Ctrl | HotkeyMods.Alt | HotkeyMods.Win)) != 0) return true;
            return Key is (>= F1 and <= F24) or PrintScreen or Pause or ScrollLock;
        }
    }

    /// <summary>Form in der Einstellungsdatei, unabhängig von Sprache und Tastaturbelegung: „Ctrl+Shift+4“, „PrintScreen“, „Ctrl+VKBA“.</summary>
    public override string ToString()
    {
        if (IsNone) return "";
        var key = Key switch
        {
            (>= '0' and <= '9') or (>= 'A' and <= 'Z') => ((char)Key).ToString(),
            >= F1 and <= F24 => "F" + (Key - F1 + 1).ToString(CultureInfo.InvariantCulture),
            PrintScreen => "PrintScreen",
            Pause => "Pause",
            ScrollLock => "ScrollLock",
            _ => "VK" + Key.ToString("X2", CultureInfo.InvariantCulture),
        };
        return Join("Ctrl", "Shift", "Alt", "Win", key);
    }

    /// <summary>Liest die Form aus <see cref="ToString"/>; leer = ohne Kürzel. Unbrauchbares (auch von Hand Eingetragenes) ergibt false.</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = None;
        if (text == null) return false;
        if (text.Trim().Length == 0) return true;
        var mods = HotkeyMods.None;
        var key = 0;
        foreach (var raw in text.Split('+'))
        {
            var p = raw.Trim().ToUpperInvariant();
            switch (p)
            {
                case "CTRL": mods |= HotkeyMods.Ctrl; continue;
                case "SHIFT": mods |= HotkeyMods.Shift; continue;
                case "ALT": mods |= HotkeyMods.Alt; continue;
                case "WIN": mods |= HotkeyMods.Win; continue;
            }
            if (key != 0) return false;
            if (p.Length == 1 && p[0] is (>= '0' and <= '9') or (>= 'A' and <= 'Z')) key = p[0];
            else if (p == "PRINTSCREEN") key = PrintScreen;
            else if (p == "PAUSE") key = Pause;
            else if (p == "SCROLLLOCK") key = ScrollLock;
            else if (p.StartsWith('F') && int.TryParse(p[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24) key = F1 + f - 1;
            else if (p.StartsWith("VK") && int.TryParse(p[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var vk)) key = vk;
            else return false;
        }
        var h = new Hotkey(mods, key);
        if (!h.Allowed) return false;
        hotkey = h;
        return true;
    }

    /// <summary>Anzeige in der Programmsprache: „Strg+Umschalt+4“. keyName liefert Tastennamen der aktuellen Tastaturbelegung.</summary>
    public string Label(Func<int, string?>? keyName = null)
    {
        if (IsNone) return Loc.T("ohne", "none");
        return ModsLabel(Mods) + Key switch
        {
            (>= '0' and <= '9') or (>= 'A' and <= 'Z') => ((char)Key).ToString(),
            >= F1 and <= F24 => "F" + (Key - F1 + 1).ToString(CultureInfo.InvariantCulture),
            PrintScreen => Loc.T("Druck", "Print Screen"),
            Pause => "Pause",
            ScrollLock => Loc.T("Rollen", "Scroll Lock"),
            _ => keyName?.Invoke(Key) is { Length: > 0 } n ? n : "VK" + Key.ToString("X2", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Gedrückte Zusatztasten mit abschließendem „+“, auch als Vorschau bei der Eingabe.</summary>
    public static string ModsLabel(HotkeyMods mods) =>
        new Hotkey(mods, 1).Join(Loc.T("Strg", "Ctrl"), Loc.T("Umschalt", "Shift"), "Alt", "Win", "");

    private string Join(string ctrl, string shift, string alt, string win, string key)
    {
        var parts = new List<string>(5);
        if (Mods.HasFlag(HotkeyMods.Win)) parts.Add(win);
        if (Mods.HasFlag(HotkeyMods.Ctrl)) parts.Add(ctrl);
        if (Mods.HasFlag(HotkeyMods.Shift)) parts.Add(shift);
        if (Mods.HasFlag(HotkeyMods.Alt)) parts.Add(alt);
        parts.Add(key);
        return string.Join('+', parts);
    }
}
