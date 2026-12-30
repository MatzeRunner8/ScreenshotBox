using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace ScreenshotBox;

/// <summary>Farben der schwebenden Leiste und Miniatur, hell oder dunkel nach Windows-Einstellung (oder --appearance light|dark).</summary>
internal static class Theme
{
    public static string? Forced { get; set; }

    public static bool Dark
    {
        get
        {
            if (Forced == "dark") return true;
            if (Forced == "light") return false;
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }
    }

    public static event Action? Changed;

    public static void Watch()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General) Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke());
        };
    }

    private static SolidColorBrush B(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    // Glasähnliches Material wie die Leiste des Originals (systemMaterialStyle), ohne Unschärfe.
    public static Brush BarBackground => Dark ? B(236, 40, 40, 42) : B(240, 246, 246, 248);
    public static Brush BarBorder => Dark ? B(46, 255, 255, 255) : B(30, 0, 0, 0);
    public static Brush Icon => Dark ? B(235, 255, 255, 255) : B(225, 29, 29, 31);
    public static Brush IconDisabled => Dark ? B(90, 255, 255, 255) : B(80, 0, 0, 0);
    public static Brush Selected => Dark ? B(56, 255, 255, 255) : B(30, 0, 0, 0);
    public static Brush Hover => Dark ? B(26, 255, 255, 255) : B(16, 0, 0, 0);
    public static Brush Separator => Dark ? B(46, 255, 255, 255) : B(36, 0, 0, 0);
    public static Brush Text => Icon;
    public static Brush CaptureButton => Dark ? B(46, 255, 255, 255) : B(255, 255, 255, 255);
    public static Brush CaptureButtonBorder => Dark ? B(0, 0, 0, 0) : B(28, 0, 0, 0);
    public static Brush Accent { get; } = B(255, 10, 132, 255);
    public static Brush WindowHighlight { get; } = B(90, 64, 140, 255);
    public static Brush Dim { get; } = B(80, 0, 0, 0);
    public static Brush RecordRed { get; } = B(255, 255, 59, 48);

    public static FontFamily Font { get; } = new("Segoe UI Variable Text, Segoe UI");
}
