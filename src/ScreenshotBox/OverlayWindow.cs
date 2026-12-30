using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using ScreenshotBox.Core;

namespace ScreenshotBox;

/// <summary>Crosshair: Rahmen ziehen, Loslassen löst aus (Foto). Selection: Rahmen mit Griffen zum Nachstellen (Video).</summary>
internal enum OverlayMode { Screen, Window, Selection, Crosshair }

/// <summary>Durchsichtige Ebene über genau einem Bildschirm: Bildschirm anklicken, Fenster hervorheben oder Bereich aufziehen.</summary>
internal sealed class OverlayWindow : Window
{
    public MonitorInfo Monitor { get; }
    public OverlayMode Mode { get; private set; }
    /// <summary>Auswahl in DIP dieser Ebene; null = keine.</summary>
    public Rect? Selection { get; private set; }

    public event Action<OverlayWindow>? ScreenClicked;
    public event Action<IntPtr, bool>? WindowClicked;
    public event Action<OverlayWindow>? SelectionStarted;
    public event Action<OverlayWindow, Rect>? CrosshairDone;
    public event Action<Key>? KeyPressed;
    public event Action? Interacted;

    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private readonly Path _dim = new() { Fill = Theme.Dim, IsHitTestVisible = false };
    private readonly Rectangle _frame = new() { IsHitTestVisible = false, StrokeThickness = 1, SnapsToDevicePixels = true };
    private readonly Rectangle _frameDash = new() { IsHitTestVisible = false, StrokeThickness = 1, Stroke = Brushes.Black, StrokeDashArray = [4, 4], SnapsToDevicePixels = true };
    private readonly Rectangle _windowTint = new() { Fill = Theme.WindowHighlight, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Border _label = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(200, 30, 30, 30)), CornerRadius = new CornerRadius(5),
        Padding = new Thickness(6, 2, 6, 3), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock _labelText = new() { Foreground = Brushes.White, FontSize = 11, FontFamily = new FontFamily("Segoe UI Variable Small, Segoe UI") };
    private readonly Ellipse[] _handles = new Ellipse[8];
    private List<(IntPtr hwnd, Native.RECT rect)> _windows = [];
    private (IntPtr hwnd, Native.RECT rect)? _hoverWindow;

    private enum Drag { None, Create, Move, Resize }
    private Drag _drag;
    private int _handle;
    private Point _start;
    private Rect _startRect;

    public OverlayWindow(MonitorInfo monitor)
    {
        Monitor = monitor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Left = -32000; Top = -32000; Width = 10; Height = 10;
        Title = "ScreenshotBox Overlay";

        _label.Child = _labelText;
        _canvas.Children.Add(_windowTint);
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_frame);
        _canvas.Children.Add(_frameDash);
        for (var i = 0; i < 8; i++)
        {
            _handles[i] = new Ellipse
            {
                Width = 9, Height = 9, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), StrokeThickness = 0.8,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            };
            _canvas.Children.Add(_handles[i]);
        }
        _canvas.Children.Add(_label);
        _frame.Stroke = Brushes.White;
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
            // Taucht nie in den eigenen Aufnahmen auf.
            Native.ExcludeFromCapture(h);
            Place();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Loaded += (_, _) => { Place(); Render(); };
        SizeChanged += (_, _) => Render();
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonDown += (_, _) => { if (Mode == OverlayMode.Crosshair) KeyPressed?.Invoke(Key.Escape); };
        PreviewKeyDown += (_, e) => { KeyPressed?.Invoke(e.Key == Key.System ? e.SystemKey : e.Key); e.Handled = true; };
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void Place()
    {
        var b = Monitor.Bounds;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, Native.SWP_NOACTIVATE);
    }

    /// <summary>Tatsächlicher Maßstab DIP→Pixel dieser Ebene.</summary>
    public double Scale
    {
        get
        {
            var s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return s > 0 ? s : Monitor.Scale;
        }
    }

    public void SetMode(OverlayMode mode, Rect? selection = null)
    {
        Mode = mode;
        Selection = mode is OverlayMode.Selection ? selection : null;
        _drag = Drag.None;
        if (mode == OverlayMode.Window) _windows = WindowPicker.Candidates();
        _hoverWindow = null;
        Cursor = mode switch
        {
            OverlayMode.Screen => CursorFactory.Camera,
            OverlayMode.Window => CursorFactory.Camera,
            _ => Cursors.Cross,
        };
        if (mode == OverlayMode.Window) UpdateHover();
        Render();
    }

    public void ClearSelection()
    {
        Selection = null;
        Render();
    }

    /// <summary>Auswahl in physischen Pixeln des virtuellen Desktops.</summary>
    public Int32Rect? SelectionPixels
    {
        get
        {
            if (Selection is not { } r) return null;
            var s = Scale;
            int x = (int)Math.Round(r.X * s), y = (int)Math.Round(r.Y * s);
            int w = (int)Math.Round(r.Width * s), h = (int)Math.Round(r.Height * s);
            return new Int32Rect(Monitor.Bounds.Left + x, Monitor.Bounds.Top + y, Math.Max(1, w), Math.Max(1, h));
        }
    }

    public Rect FromPixels(int x, int y, int w, int h)
    {
        var s = Scale;
        return new Rect((x - Monitor.Bounds.Left) / s, (y - Monitor.Bounds.Top) / s, w / s, h / s);
    }

    private Rect Bounds => new(0, 0, ActualWidth > 0 ? ActualWidth : Monitor.Bounds.Width / Scale, ActualHeight > 0 ? ActualHeight : Monitor.Bounds.Height / Scale);

    private int HandleAt(Point p)
    {
        if (Selection is not { } r) return -1;
        var pts = HandlePoints(r);
        for (var i = 0; i < 8; i++)
            if (Math.Abs(p.X - pts[i].X) <= 8 && Math.Abs(p.Y - pts[i].Y) <= 8) return i;
        // Auch die Kanten greifen, nicht nur die Punkte.
        const double t = 5;
        if (p.Y > r.Top && p.Y < r.Bottom)
        {
            if (Math.Abs(p.X - r.Left) <= t) return 7;
            if (Math.Abs(p.X - r.Right) <= t) return 3;
        }
        if (p.X > r.Left && p.X < r.Right)
        {
            if (Math.Abs(p.Y - r.Top) <= t) return 1;
            if (Math.Abs(p.Y - r.Bottom) <= t) return 5;
        }
        return -1;
    }

    /// <summary>0 oben links, im Uhrzeigersinn bis 7 links Mitte.</summary>
    private static Point[] HandlePoints(Rect r) =>
    [
        new(r.Left, r.Top), new(r.Left + r.Width / 2, r.Top), new(r.Right, r.Top), new(r.Right, r.Top + r.Height / 2),
        new(r.Right, r.Bottom), new(r.Left + r.Width / 2, r.Bottom), new(r.Left, r.Bottom), new(r.Left, r.Top + r.Height / 2),
    ];

    private static readonly Cursor[] HandleCursors =
        [Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE, Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE];

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Interacted?.Invoke();
        var p = e.GetPosition(_canvas);
        switch (Mode)
        {
            case OverlayMode.Screen:
                ScreenClicked?.Invoke(this);
                return;
            case OverlayMode.Window:
                UpdateHover();
                if (_hoverWindow is { } w)
                    WindowClicked?.Invoke(w.hwnd, Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
                return;
        }
        _start = p;
        if (Mode == OverlayMode.Selection && Selection is { } r)
        {
            _handle = HandleAt(p);
            if (_handle >= 0) { _drag = Drag.Resize; _startRect = r; CaptureMouse(); return; }
            if (r.Contains(p)) { _drag = Drag.Move; _startRect = r; CaptureMouse(); return; }
        }
        _drag = Drag.Create;
        Selection = new Rect(p, p);
        SelectionStarted?.Invoke(this);
        CaptureMouse();
        Render();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(_canvas);
        var b = Bounds;
        p = new Point(Math.Clamp(p.X, 0, b.Width), Math.Clamp(p.Y, 0, b.Height));
        if (Mode == OverlayMode.Window) { UpdateHover(); return; }
        if (Mode == OverlayMode.Screen) return;
        switch (_drag)
        {
            case Drag.None:
                if (Mode == OverlayMode.Selection && Selection is { } r)
                {
                    var h = HandleAt(p);
                    Cursor = h >= 0 ? HandleCursors[h] : r.Contains(p) ? Cursors.SizeAll : Cursors.Cross;
                }
                if (Mode == OverlayMode.Crosshair) ShowCoords(p);
                return;
            case Drag.Create:
                Selection = new Rect(_start, p);
                break;
            case Drag.Move:
                var dx = Math.Clamp(p.X - _start.X, -_startRect.Left, b.Width - _startRect.Right);
                var dy = Math.Clamp(p.Y - _start.Y, -_startRect.Top, b.Height - _startRect.Bottom);
                Selection = new Rect(_startRect.X + dx, _startRect.Y + dy, _startRect.Width, _startRect.Height);
                break;
            case Drag.Resize:
                double l = _startRect.Left, t = _startRect.Top, rr = _startRect.Right, bb = _startRect.Bottom;
                if (_handle is 0 or 6 or 7) l = p.X;
                if (_handle is 2 or 3 or 4) rr = p.X;
                if (_handle is 0 or 1 or 2) t = p.Y;
                if (_handle is 4 or 5 or 6) bb = p.Y;
                Selection = new Rect(new Point(l, t), new Point(rr, bb));
                break;
        }
        Render();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        var was = _drag;
        _drag = Drag.None;
        ReleaseMouseCapture();
        if (Selection is { } r && (r.Width < 4 || r.Height < 4))
        {
            // Nur geklickt statt gezogen: Auswahl verwerfen (Fadenkreuz) bzw. die alte behalten.
            Selection = was == Drag.Create && Mode == OverlayMode.Selection ? null : Selection;
            if (Mode == OverlayMode.Crosshair) Selection = null;
            Render();
            return;
        }
        Render();
        if (Mode == OverlayMode.Crosshair && Selection is { } done) CrosshairDone?.Invoke(this, done);
    }

    private void UpdateHover()
    {
        Native.GetCursorPos(out var cp);
        var hit = WindowPicker.At(_windows, cp.X, cp.Y);
        if (hit?.hwnd == _hoverWindow?.hwnd) return;
        _hoverWindow = hit;
        Render();
    }

    private void ShowCoords(Point p)
    {
        var s = Scale;
        _labelText.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)(p.X * s)}\n{(int)(p.Y * s)}");
        _labelText.TextAlignment = TextAlignment.Left;
        _label.Background = Brushes.Transparent;
        _labelText.Foreground = Brushes.White;
        _labelText.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 2, ShadowDepth = 0, Opacity = 1 };
        _label.Visibility = Visibility.Visible;
        Canvas.SetLeft(_label, p.X + 10);
        Canvas.SetTop(_label, p.Y + 6);
    }

    private void Render()
    {
        var b = Bounds;
        _windowTint.Visibility = Visibility.Collapsed;
        foreach (var h in _handles) h.Visibility = Visibility.Collapsed;
        _frame.Visibility = _frameDash.Visibility = Visibility.Collapsed;
        _dim.Data = null;
        if (Mode != OverlayMode.Crosshair || _drag != Drag.None) _label.Visibility = Visibility.Collapsed;

        if (Mode == OverlayMode.Window && _hoverWindow is { } w)
        {
            // Fensterteil auf diesem Bildschirm hervorheben.
            var r = FromPixels(w.rect.Left, w.rect.Top, w.rect.Width, w.rect.Height);
            r.Intersect(b);
            if (!r.IsEmpty)
            {
                _windowTint.Visibility = Visibility.Visible;
                Canvas.SetLeft(_windowTint, r.X); Canvas.SetTop(_windowTint, r.Y);
                _windowTint.Width = r.Width; _windowTint.Height = r.Height;
            }
            return;
        }

        if (Mode is OverlayMode.Selection or OverlayMode.Crosshair)
        {
            if (Selection is not { } sel)
            {
                // Ohne Auswahl im Leistenmodus ist der ganze Bildschirm abgedunkelt; im Fadenkreuz-Modus nichts.
                if (Mode == OverlayMode.Selection) _dim.Data = new RectangleGeometry(b);
                return;
            }
            var outer = new RectangleGeometry(b);
            var inner = new RectangleGeometry(sel);
            if (Mode == OverlayMode.Selection) _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
            else _dim.Data = inner; // Fadenkreuz: ausgewählter Bereich grau getönt wie im Original.
            foreach (var f in new[] { _frame, _frameDash })
            {
                f.Visibility = Visibility.Visible;
                Canvas.SetLeft(f, sel.X - 0.5); Canvas.SetTop(f, sel.Y - 0.5);
                f.Width = sel.Width + 1; f.Height = sel.Height + 1;
            }
            if (Mode == OverlayMode.Selection)
            {
                var pts = HandlePoints(sel);
                for (var i = 0; i < 8; i++)
                {
                    _handles[i].Visibility = Visibility.Visible;
                    Canvas.SetLeft(_handles[i], pts[i].X - 4.5);
                    Canvas.SetTop(_handles[i], pts[i].Y - 4.5);
                }
            }
            if (_drag is Drag.Create or Drag.Resize)
            {
                var s = Scale;
                _labelText.Effect = null;
                _label.Background = new SolidColorBrush(Color.FromArgb(200, 30, 30, 30));
                _labelText.Text = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(sel.Width * s)} × {Math.Round(sel.Height * s)}");
                _label.Visibility = Visibility.Visible;
                _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var lx = Math.Min(sel.Right + 8, b.Width - _label.DesiredSize.Width - 4);
                var ly = Math.Min(sel.Bottom + 8, b.Height - _label.DesiredSize.Height - 4);
                Canvas.SetLeft(_label, lx); Canvas.SetTop(_label, ly);
            }
        }
    }
}

/// <summary>Kamera-Mauszeiger für Bildschirm- und Fensterauswahl, zur Laufzeit gezeichnet.</summary>
internal static class CursorFactory
{
    private static Cursor? _camera;
    public static Cursor Camera => _camera ??= Build();

    private static Cursor Build()
    {
        try
        {
            const int size = 32;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var outline = new Pen(Brushes.White, 2.2);
                var body = new RectangleGeometry(new Rect(5, 10, 22, 15), 3, 3);
                var top = new RectangleGeometry(new Rect(11, 7, 9, 5), 1.5, 1.5);
                var shape = new CombinedGeometry(GeometryCombineMode.Union, body, top);
                dc.DrawGeometry(Brushes.Black, outline, shape);
                dc.DrawEllipse(Brushes.White, null, new Point(16, 17.5), 5, 5);
                dc.DrawEllipse(Brushes.Black, null, new Point(16, 17.5), 3, 3);
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[size * size * 4];
            rtb.CopyPixels(px, size * 4, 0);
            // .cur-Datei im Speicher: ICONDIR + Eintrag + BITMAPINFOHEADER + Pixel (unten nach oben) + AND-Maske.
            using var ms = new System.IO.MemoryStream();
            using var w = new System.IO.BinaryWriter(ms);
            var maskStride = 4;
            var imgSize = 40 + px.Length + maskStride * size;
            w.Write((short)0); w.Write((short)2); w.Write((short)1);
            w.Write((byte)size); w.Write((byte)size); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)16); w.Write((short)17); // Hotspot in der Linsenmitte
            w.Write(imgSize); w.Write(22);
            w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(px.Length + maskStride * size); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (var y = size - 1; y >= 0; y--) w.Write(px, y * size * 4, size * 4);
            w.Write(new byte[maskStride * size]);
            w.Flush();
            ms.Position = 0;
            return new Cursor(ms);
        }
        catch { return Cursors.Hand; }
    }
}
