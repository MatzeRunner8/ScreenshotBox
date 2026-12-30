using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using ScreenshotBox.Core;

namespace ScreenshotBox;

/// <summary>Erfasst Bildschirmbereiche und Fenster in physischen Pixeln.</summary>
internal static class CaptureEngine
{
    /// <summary>Bildschirmbereich (physische Koordinaten des virtuellen Desktops).</summary>
    public static BitmapSource CaptureRect(Int32Rect r, bool drawCursor, double scale)
    {
        var screen = Native.GetDC(IntPtr.Zero);
        try
        {
            return Grab(r.Width, r.Height, scale, false, dc =>
            {
                Native.BitBlt(dc, 0, 0, r.Width, r.Height, screen, r.X, r.Y, Native.SRCCOPY | Native.CAPTUREBLT);
                if (drawCursor) DrawCursor(dc, r.X, r.Y);
            });
        }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>Fenster auch wenn verdeckt (PrintWindow), Windows-11-Ecken abgerundet, optional mit Schatten wie im Original.</summary>
    public static BitmapSource CaptureWindow(IntPtr hwnd, bool shadow, double scale)
    {
        Native.GetWindowRect(hwnd, out var full);
        var visible = WindowPicker.VisibleBounds(hwnd);
        int ox = visible.Left - full.Left, oy = visible.Top - full.Top;
        int w = visible.Width, h = visible.Height;
        BitmapSource? img = null;
        if (full.Width > 0 && full.Height > 0)
        {
            var whole = Grab(full.Width, full.Height, scale, true, dc => Native.PrintWindow(hwnd, dc, Native.PW_RENDERFULLCONTENT));
            if (!LooksEmpty(whole)) img = new CroppedBitmap(whole, new Int32Rect(Math.Max(0, ox), Math.Max(0, oy), Math.Min(w, whole.PixelWidth - ox), Math.Min(h, whole.PixelHeight - oy)));
        }
        // Manche Fenster (Videos, alte DirectX-Programme) liefern über PrintWindow nur Schwarz: dann vom Bildschirm.
        img ??= CaptureRect(new Int32Rect(visible.Left, visible.Top, w, h), false, scale);
        var rounded = Environment.OSVersion.Version.Build >= 22000 && !Native.IsZoomed(hwnd);
        var masked = ToBgra(img, rounded ? 8 * scale : 0);
        var result = shadow ? AddShadow(masked, scale) : masked;
        result.Freeze();
        return result;
    }

    public static void SavePng(BitmapSource img, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public static void CopyToClipboard(BitmapSource img)
    {
        var data = new DataObject();
        data.SetImage(img);
        using var ms = new MemoryStream();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        enc.Save(ms);
        // „PNG“ behält die Transparenz (Fensterschatten) für Programme, die es verstehen.
        data.SetData("PNG", new MemoryStream(ms.ToArray()));
        for (var i = 0; i < 5; i++)
        {
            try { Clipboard.SetDataObject(data, true); return; }
            catch (COMException) { Thread.Sleep(60); }
        }
    }

    private static BitmapSource Grab(int w, int h, double scale, bool alpha, Action<IntPtr> draw)
    {
        var screen = Native.GetDC(IntPtr.Zero);
        var mem = Native.CreateCompatibleDC(screen);
        var bmi = new Native.BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32,
        };
        var dib = Native.CreateDIBSection(screen, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = Native.SelectObject(mem, dib);
        try
        {
            draw(mem);
            var stride = w * 4;
            var dpi = 96 * scale;
            var src = BitmapSource.Create(w, h, dpi, dpi, alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, bits, stride * h, stride);
            if (alpha)
            {
                // PrintWindow lässt den Alphakanal meist leer: alles deckend machen.
                var px = new byte[stride * h];
                src.CopyPixels(px, stride, 0);
                for (var i = 3; i < px.Length; i += 4) px[i] = 255;
                src = BitmapSource.Create(w, h, dpi, dpi, PixelFormats.Bgra32, null, px, stride);
            }
            src.Freeze();
            return src;
        }
        finally
        {
            Native.SelectObject(mem, old);
            Native.DeleteObject(dib);
            Native.DeleteDC(mem);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static void DrawCursor(IntPtr dc, int originX, int originY)
    {
        var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        if (!Native.GetCursorInfo(ref ci) || (ci.flags & Native.CURSOR_SHOWING) == 0) return;
        int hx = 0, hy = 0;
        if (Native.GetIconInfo(ci.hCursor, out var ii))
        {
            hx = ii.xHotspot; hy = ii.yHotspot;
            if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
        }
        Native.DrawIconEx(dc, ci.ptScreenPos.X - originX - hx, ci.ptScreenPos.Y - originY - hy, ci.hCursor, 0, 0, 0, IntPtr.Zero, Native.DI_NORMAL);
    }

    private static bool LooksEmpty(BitmapSource b)
    {
        var stride = b.PixelWidth * 4;
        var px = new byte[stride * b.PixelHeight];
        b.CopyPixels(px, stride, 0);
        long sum = 0;
        var step = Math.Max(4, px.Length / 4000 / 4 * 4);
        for (var i = 0; i + 2 < px.Length; i += step) sum += px[i] + px[i + 1] + px[i + 2];
        return sum == 0;
    }

    private static BitmapSource ToBgra(BitmapSource src, double radius)
    {
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        conv.CopyPixels(px, stride, 0);
        if (radius > 0.5)
        {
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double cx = x < radius ? radius : x > w - 1 - radius ? w - 1 - radius : x;
                double cy = y < radius ? radius : y > h - 1 - radius ? h - 1 - radius : y;
                if (cx == x || cy == y) continue;
                var d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                var a = Math.Clamp(radius - d + 0.5, 0, 1);
                var i = (y * w + x) * 4;
                // Vormultipliziert ist es nicht (Bgra32), also nur Alpha setzen.
                px[i + 3] = (byte)(px[i + 3] * a);
            }
        }
        var b = BitmapSource.Create(w, h, src.DpiX, src.DpiY, PixelFormats.Bgra32, null, px, stride);
        b.Freeze();
        return b;
    }

    /// <summary>Weicher Schatten nach unten mit Rand wie bei Fensteraufnahmen im Original.</summary>
    private static BitmapSource AddShadow(BitmapSource img, double scale)
    {
        int padX = (int)Math.Round(40 * scale), padTop = (int)Math.Round(26 * scale), padBottom = (int)Math.Round(56 * scale);
        int w = img.PixelWidth + 2 * padX, h = img.PixelHeight + padTop + padBottom;
        var image = new Image
        {
            Source = img, Width = img.PixelWidth, Height = img.PixelHeight, Stretch = Stretch.Fill,
            Effect = new DropShadowEffect { BlurRadius = 46 * scale, ShadowDepth = 16 * scale, Direction = 270, Opacity = 0.5, Color = Colors.Black, RenderingBias = RenderingBias.Quality },
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var host = new Grid { Width = w, Height = h, Background = Brushes.Transparent };
        image.Margin = new Thickness(padX, padTop, padX, padBottom);
        host.Children.Add(image);
        host.Measure(new Size(w, h));
        host.Arrange(new Rect(0, 0, w, h));
        host.UpdateLayout();
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(host);
        // DPI-Angabe wie die Quelle, damit Betrachter die richtige Größe zeigen.
        var stride = w * 4;
        var px = new byte[stride * h];
        rtb.CopyPixels(px, stride, 0);
        var b = BitmapSource.Create(w, h, img.DpiX, img.DpiY, PixelFormats.Pbgra32, null, px, stride);
        b.Freeze();
        return b;
    }
}

/// <summary>Fenster unter dem Mauszeiger für „Ausgewähltes Fenster aufnehmen“.</summary>
internal static class WindowPicker
{
    private static readonly HashSet<string> SkipClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    public static Native.RECT VisibleBounds(IntPtr hwnd)
    {
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT r, Marshal.SizeOf<Native.RECT>()) == 0 && r.Width > 0)
            return r;
        Native.GetWindowRect(hwnd, out r);
        return r;
    }

    /// <summary>Sichtbare Fenster anderer Programme von vorn nach hinten.</summary>
    public static List<(IntPtr hwnd, Native.RECT rect)> Candidates()
    {
        var own = (uint)Environment.ProcessId;
        var list = new List<(IntPtr, Native.RECT)>();
        var sb = new StringBuilder(256);
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == own) return true;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;
            sb.Clear();
            Native.GetClassName(h, sb, sb.Capacity);
            if (SkipClasses.Contains(sb.ToString())) return true;
            var ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if ((ex & Native.WS_EX_TRANSPARENT) != 0 && (ex & Native.WS_EX_LAYERED) != 0) return true;
            var r = VisibleBounds(h);
            if (r.Width < 24 || r.Height < 24) return true;
            sb.Clear();
            Native.GetWindowText(h, sb, sb.Capacity);
            // Werkzeugfenster ohne Titel sind meist unsichtbare Hilfsfenster.
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0 && sb.Length == 0) return true;
            list.Add((h, r));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static (IntPtr hwnd, Native.RECT rect)? At(List<(IntPtr hwnd, Native.RECT rect)> candidates, int x, int y)
    {
        foreach (var c in candidates)
            if (c.rect.Contains(x, y)) return c;
        return null;
    }
}
