using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ScreenshotBox.Core;
using Path = System.Windows.Shapes.Path;

namespace ScreenshotBox;

/// <summary>Markierung eines Bildschirmfotos (ScreenshotAnnotationWindow im Original). Zeichnet in Bildpixeln.</summary>
internal sealed class MarkupWindow : Window
{
    private enum Tool { None, Pen, Highlighter, Rect, Ellipse, Line, Arrow, Text, Crop }

    private readonly CaptureItem _item;
    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private readonly Image _base = new() { Stretch = Stretch.Fill };
    private readonly Viewbox _view = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(16) };
    private readonly Stack<Action> _undo = new();
    private readonly Dictionary<Tool, Border> _toolButtons = [];
    private BitmapSource _image;
    private Tool _tool = Tool.None;
    private Color _color = Color.FromRgb(255, 59, 48);
    private double _width = 4;
    private Point _start;
    private Shape? _shape;
    private Polyline? _line;
    private Rectangle? _cropRect;
    private TextBox? _editing;
    private bool _changed;
    private bool _finished;
    private Border _colorSwatch = null!;
    private Border _shapeButton = null!;

    private static readonly Color[] Palette =
    [
        Color.FromRgb(255, 59, 48), Color.FromRgb(255, 149, 0), Color.FromRgb(255, 204, 0), Color.FromRgb(52, 199, 89),
        Color.FromRgb(0, 122, 255), Color.FromRgb(175, 82, 222), Colors.Black, Colors.White,
    ];

    public MarkupWindow(CaptureItem item)
    {
        _item = item;
        _image = item.Preview!;
        Title = System.IO.Path.GetFileNameWithoutExtension(item.TempPath);
        FontFamily = Theme.Font;
        Topmost = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var wa = SystemParameters.WorkArea;
        double scale = _image.DpiX / 96.0;
        double iw = _image.PixelWidth / scale, ih = _image.PixelHeight / scale;
        var fit = Math.Min(1, Math.Min(wa.Width * 0.8 / iw, (wa.Height * 0.8 - 60) / ih));
        Width = Math.Max(640, iw * fit + 40);
        Height = Math.Max(420, ih * fit + 100);

        _canvas.Children.Add(_base);
        _view.Child = _canvas;
        var toolbar = BuildToolbar();
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        root.Children.Add(new Border { Background = Theme.Dark ? new SolidColorBrush(Color.FromRgb(30, 30, 30)) : new SolidColorBrush(Color.FromRgb(236, 236, 236)), Child = _view });
        Content = root;
        SetBase(_image);

        _canvas.MouseLeftButtonDown += OnDown;
        _canvas.MouseMove += OnMove;
        _canvas.MouseLeftButtonUp += OnUp;
        PreviewKeyDown += OnKey;
        Closing += (_, _) => { if (!_finished) Finish(); };
    }

    private double PixelsPerDip => _view.ActualWidth > 0 ? Math.Max(1, _image.PixelWidth / Math.Min(_view.ActualWidth, _image.PixelWidth)) : 1;

    private void SetBase(BitmapSource img)
    {
        _image = img;
        _base.Source = img;
        _base.Width = img.PixelWidth; _base.Height = img.PixelHeight;
        _canvas.Width = img.PixelWidth; _canvas.Height = img.PixelHeight;
    }

    // ───── Leiste ─────

    private UIElement BuildToolbar()
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
        left.Children.Add(ToolButton(Tool.Pen, Icons.Kind.Pen, Loc.T("Skizzieren", "Sketch")));
        left.Children.Add(ToolButton(Tool.Highlighter, Icons.Kind.Highlighter, Loc.T("Hervorheben", "Highlight")));
        _shapeButton = Button(Icons.Kind.Shape, Loc.T("Formen", "Shapes"), ShapeMenu);
        left.Children.Add(_shapeButton);
        left.Children.Add(ToolButton(Tool.Text, Icons.Kind.Text, Loc.T("Text", "Text")));
        left.Children.Add(Sep());
        _colorSwatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderBrush = Theme.BarBorder, BorderThickness = new Thickness(1) };
        var colorButton = Wrap(_colorSwatch, Loc.T("Farbe", "Color"), ColorMenu);
        left.Children.Add(colorButton);
        left.Children.Add(Button(Icons.Kind.Line, Loc.T("Linienstärke", "Line Width"), WidthMenu));
        left.Children.Add(Sep());
        left.Children.Add(ToolButton(Tool.Crop, Icons.Kind.Crop, Loc.T("Zuschneiden", "Crop")));
        left.Children.Add(Button(Icons.Kind.Rotate, Loc.T("Nach links drehen", "Rotate Left"), Rotate));
        left.Children.Add(Button(Icons.Kind.Undo, Loc.T("Widerrufen", "Undo"), Undo));
        UpdateSwatch();

        var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6), HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(Button(Icons.Kind.Copy, Loc.T("Kopieren", "Copy"), () => CaptureEngine.CopyToClipboard(Flatten())));
        right.Children.Add(Button(Icons.Kind.Trash, Loc.T("Löschen", "Delete"), DeleteCapture));
        var done = new Button { Content = Loc.T("Fertig", "Done"), Padding = new Thickness(16, 4, 16, 5), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (TryFindResource("AccentButtonStyle") is Style accent) done.Style = accent;
        done.Click += (_, _) => { Finish(); Close(); };
        right.Children.Add(done);

        var grid = new Grid { Background = Theme.BarBackground };
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static UIElement Sep() => new Border { Width = 1, Height = 22, Background = Theme.Separator, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

    private Border Wrap(UIElement child, string tip, Action click)
    {
        var b = new Border { Width = 36, Height = 32, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, Child = child, ToolTip = tip, Margin = new Thickness(1, 0, 1, 0) };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.MouseEnter += (_, _) => { if (b.Tag is not true) b.Background = Theme.Hover; };
        b.MouseLeave += (_, _) => { if (b.Tag is not true) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, _) => click();
        return b;
    }

    private Border Button(Icons.Kind kind, string tip, Action click) =>
        Wrap(new Image { Source = Icons.Get(kind, Theme.Icon), Width = 20, Height = 20 }, tip, click);

    private Border ToolButton(Tool tool, Icons.Kind kind, string tip)
    {
        var b = Button(kind, tip, () => SelectTool(_tool == tool ? Tool.None : tool));
        _toolButtons[tool] = b;
        return b;
    }

    private void SelectTool(Tool t)
    {
        CommitText();
        _tool = t;
        foreach (var (k, b) in _toolButtons) { b.Tag = k == t; b.Background = k == t ? Theme.Selected : Brushes.Transparent; }
        var shape = t is Tool.Rect or Tool.Ellipse or Tool.Line or Tool.Arrow;
        _shapeButton.Tag = shape;
        _shapeButton.Background = shape ? Theme.Selected : Brushes.Transparent;
        _canvas.Cursor = t switch { Tool.None => Cursors.Arrow, Tool.Text => Cursors.IBeam, _ => Cursors.Cross };
    }

    private void ShapeMenu()
    {
        var m = new ContextMenu { PlacementTarget = _shapeButton, Placement = PlacementMode.Bottom };
        foreach (var (tool, kind, de, en) in new[] { (Tool.Rect, Icons.Kind.Rect, "Rechteck", "Rectangle"), (Tool.Ellipse, Icons.Kind.Ellipse, "Oval", "Oval"), (Tool.Line, Icons.Kind.Line, "Linie", "Line"), (Tool.Arrow, Icons.Kind.Arrow, "Pfeil", "Arrow") })
        {
            var i = new MenuItem { Header = Loc.T(de, en), Icon = new Image { Source = Icons.Get(kind, Theme.Icon), Width = 16, Height = 16 }, IsChecked = _tool == tool };
            i.Click += (_, _) => SelectTool(tool);
            m.Items.Add(i);
        }
        m.IsOpen = true;
    }

    private void ColorMenu()
    {
        var panel = new WrapPanel { Width = 4 * 30, Margin = new Thickness(6) };
        var popup = new Popup { PlacementTarget = _colorSwatch, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        foreach (var c in Palette)
        {
            var sw = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(c), Margin = new Thickness(4), BorderBrush = Theme.BarBorder, BorderThickness = new Thickness(c == _color ? 3 : 1), Cursor = Cursors.Hand };
            sw.MouseLeftButtonUp += (_, _) => { _color = c; UpdateSwatch(); popup.IsOpen = false; };
            panel.Children.Add(sw);
        }
        popup.Child = new Border { Background = Theme.BarBackground, BorderBrush = Theme.BarBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = panel };
        popup.IsOpen = true;
    }

    private void WidthMenu()
    {
        var m = new ContextMenu();
        foreach (var (w, de, en) in new[] { (2.0, "Dünn", "Thin"), (4.0, "Mittel", "Medium"), (8.0, "Dick", "Thick") })
        {
            var i = new MenuItem { Header = Loc.T(de, en), IsCheckable = true, IsChecked = Math.Abs(_width - w) < 0.1 };
            i.Click += (_, _) => _width = w;
            m.Items.Add(i);
        }
        m.IsOpen = true;
    }

    private void UpdateSwatch() => _colorSwatch.Background = new SolidColorBrush(_color);

    // ───── Zeichnen ─────

    private Brush Stroke => new SolidColorBrush(_color);

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_canvas);
        if (_tool == Tool.Text) { BeginText(p); e.Handled = true; return; }
        CommitText();
        if (_tool == Tool.None) return;
        _start = p;
        var k = PixelsPerDip;
        switch (_tool)
        {
            case Tool.Pen:
            case Tool.Highlighter:
                var hl = _tool == Tool.Highlighter;
                _line = new Polyline
                {
                    Stroke = hl ? new SolidColorBrush(Color.FromArgb(110, 255, 230, 0)) : Stroke,
                    StrokeThickness = (hl ? 18 : _width) * k,
                    StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    Points = { p },
                };
                Add(_line);
                break;
            case Tool.Rect: _shape = new Rectangle { Stroke = Stroke, StrokeThickness = _width * k }; Add(_shape); break;
            case Tool.Ellipse: _shape = new Ellipse { Stroke = Stroke, StrokeThickness = _width * k }; Add(_shape); break;
            case Tool.Line:
            case Tool.Arrow:
                _shape = new Path { Stroke = Stroke, StrokeThickness = _width * k, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                Add(_shape);
                break;
            case Tool.Crop:
                _cropRect = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2 * k, StrokeDashArray = [3, 2], Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
                _canvas.Children.Add(_cropRect);
                break;
        }
        _canvas.CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(_canvas);
        var r = new Rect(_start, p);
        if (_line != null) _line.Points.Add(p);
        else if (_shape is Rectangle or Ellipse) { Canvas.SetLeft(_shape, r.X); Canvas.SetTop(_shape, r.Y); _shape.Width = r.Width; _shape.Height = r.Height; }
        else if (_shape is Path path) path.Data = _tool == Tool.Arrow ? ArrowGeometry(_start, p, path.StrokeThickness) : new LineGeometry(_start, p);
        else if (_cropRect != null) { Canvas.SetLeft(_cropRect, r.X); Canvas.SetTop(_cropRect, r.Y); _cropRect.Width = r.Width; _cropRect.Height = r.Height; }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        _canvas.ReleaseMouseCapture();
        if (_cropRect != null)
        {
            var r = new Rect(Canvas.GetLeft(_cropRect), Canvas.GetTop(_cropRect), _cropRect.Width, _cropRect.Height);
            _canvas.Children.Remove(_cropRect);
            _cropRect = null;
            if (!double.IsNaN(r.X) && r.Width > 8 && r.Height > 8) Crop(r);
        }
        _line = null;
        _shape = null;
    }

    private static Geometry ArrowGeometry(Point a, Point b, double thickness)
    {
        var v = b - a;
        if (v.Length < 1) return new LineGeometry(a, b);
        v.Normalize();
        var head = Math.Max(12, thickness * 4);
        var n = new Vector(-v.Y, v.X);
        var g = new PathGeometry();
        var f = new PathFigure { StartPoint = a, IsClosed = false };
        f.Segments.Add(new LineSegment(b, true));
        g.Figures.Add(f);
        var h = new PathFigure { StartPoint = b - v * head + n * head * 0.6, IsClosed = false };
        h.Segments.Add(new LineSegment(b, true));
        h.Segments.Add(new LineSegment(b - v * head - n * head * 0.6, true));
        g.Figures.Add(h);
        return g;
    }

    private void Add(UIElement el)
    {
        _canvas.Children.Add(el);
        _changed = true;
        _undo.Push(() => _canvas.Children.Remove(el));
    }

    private void BeginText(Point p)
    {
        CommitText();
        var k = PixelsPerDip;
        _editing = new TextBox
        {
            MinWidth = 80 * k, FontSize = 22 * k, Foreground = Stroke, Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderThickness = new Thickness(1 * k), BorderBrush = Stroke, AcceptsReturn = true, Padding = new Thickness(2 * k),
        };
        Canvas.SetLeft(_editing, p.X); Canvas.SetTop(_editing, p.Y);
        _canvas.Children.Add(_editing);
        _editing.Loaded += (_, _) => _editing?.Focus();
        _editing.KeyDown += (_, e) => { if (e.Key == Key.Escape) { CommitText(); e.Handled = true; } };
    }

    private void CommitText()
    {
        if (_editing is not { } box) return;
        _editing = null;
        _canvas.Children.Remove(box);
        if (string.IsNullOrWhiteSpace(box.Text)) return;
        var tb = new TextBlock { Text = box.Text, FontSize = box.FontSize, Foreground = box.Foreground, FontFamily = Theme.Font, FontWeight = FontWeights.SemiBold, Padding = box.Padding };
        Canvas.SetLeft(tb, Canvas.GetLeft(box)); Canvas.SetTop(tb, Canvas.GetTop(box));
        Add(tb);
    }

    // ───── Bild ändern ─────

    private BitmapSource Flatten()
    {
        CommitText();
        int w = _image.PixelWidth, h = _image.PixelHeight;
        _canvas.Measure(new Size(w, h));
        _canvas.Arrange(new Rect(0, 0, w, h));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_canvas);
        _view.InvalidateMeasure();
        var stride = w * 4;
        var px = new byte[stride * h];
        rtb.CopyPixels(px, stride, 0);
        var b = BitmapSource.Create(w, h, _image.DpiX, _image.DpiY, PixelFormats.Pbgra32, null, px, stride);
        b.Freeze();
        return b;
    }

    private void ReplaceBase(BitmapSource img)
    {
        var oldImage = _image;
        var oldChildren = _canvas.Children.Cast<UIElement>().Where(c => c != _base).ToList();
        foreach (var c in oldChildren) _canvas.Children.Remove(c);
        SetBase(img);
        _changed = true;
        _undo.Push(() =>
        {
            foreach (var c in _canvas.Children.Cast<UIElement>().Where(c => c != _base).ToList()) _canvas.Children.Remove(c);
            SetBase(oldImage);
            foreach (var c in oldChildren) _canvas.Children.Add(c);
        });
    }

    private void Crop(Rect r)
    {
        var flat = Flatten();
        var ir = new Int32Rect((int)Math.Max(0, r.X), (int)Math.Max(0, r.Y), 0, 0);
        ir.Width = (int)Math.Min(r.Width, flat.PixelWidth - ir.X);
        ir.Height = (int)Math.Min(r.Height, flat.PixelHeight - ir.Y);
        if (ir.Width < 2 || ir.Height < 2) return;
        var c = new CroppedBitmap(flat, ir);
        c.Freeze();
        ReplaceBase(c);
        SelectTool(Tool.None);
    }

    private void Rotate()
    {
        var t = new TransformedBitmap(Flatten(), new RotateTransform(-90));
        t.Freeze();
        ReplaceBase(t);
    }

    private void Undo()
    {
        CommitText();
        if (_undo.Count > 0) _undo.Pop()();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_editing != null) return;
        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { Undo(); e.Handled = true; }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { CaptureEngine.CopyToClipboard(Flatten()); e.Handled = true; }
        else if (e.Key is Key.Escape or Key.Enter) { Finish(); Close(); e.Handled = true; }
        else if (e.Key == Key.Delete) { DeleteCapture(); e.Handled = true; }
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        try
        {
            if (_changed) _item.ReplaceImage(Flatten());
            _item.Finish();
        }
        catch (Exception ex) { Log.Write("Markierung sichern: " + ex.Message); }
    }

    private void DeleteCapture()
    {
        _finished = true;
        _item.Delete();
        Close();
    }
}

/// <summary>Kürzen einer Bildschirmaufnahme (ScreenRecordingTrimWindow im Original): gelber Rahmen mit Griffen.</summary>
internal sealed class TrimWindow : Window
{
    private readonly CaptureItem _item;
    private readonly MediaElement _media = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Stretch = Stretch.Uniform };
    private readonly Grid _track = new() { Height = 44, Margin = new Thickness(12, 0, 12, 0) };
    private readonly Border _frame = new() { BorderBrush = new SolidColorBrush(Color.FromRgb(255, 204, 0)), BorderThickness = new Thickness(10, 3, 10, 3), CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Rectangle _playhead = new() { Width = 2, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly Image _playIcon = new() { Width = 18, Height = 18 };
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private double _start, _end = 1;
    private bool _playing;
    private bool _finished;
    private TimeSpan Duration => _media.NaturalDuration.HasTimeSpan ? _media.NaturalDuration.TimeSpan : TimeSpan.Zero;

    public TrimWindow(CaptureItem item)
    {
        _item = item;
        Title = System.IO.Path.GetFileNameWithoutExtension(item.TempPath);
        Width = 900; Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Font;
        _media.Source = new Uri(item.TempPath);

        var play = new Button { Content = _playIcon, Width = 40, Height = 34, Margin = new Thickness(12, 0, 0, 0) };
        play.Click += (_, _) => TogglePlay();
        _playIcon.Source = Icons.Get(Icons.Kind.Play, Theme.Icon);
        _track.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128)), CornerRadius = new CornerRadius(5) });
        _track.Children.Add(_frame);
        _track.Children.Add(_playhead);
        _track.MouseLeftButtonDown += OnTrackDown;
        _track.MouseMove += OnTrackMove;
        _track.MouseLeftButtonUp += (_, _) => { _track.ReleaseMouseCapture(); _dragging = 0; };
        _track.SizeChanged += (_, _) => Layout();

        var cancel = new Button { Content = Loc.T("Abbrechen", "Cancel"), Padding = new Thickness(14, 4, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => { Finish(trim: false); Close(); };
        var trim = new Button { Content = Loc.T("Kürzen", "Trim"), Padding = new Thickness(14, 4, 14, 5) };
        if (TryFindResource("AccentButtonStyle") is Style accent) trim.Style = accent;
        trim.Click += async (_, _) => { trim.IsEnabled = false; await FinishAsync(trim: true); Close(); };
        var delete = new Button { Content = new Image { Source = Icons.Get(Icons.Kind.Trash, Theme.Icon), Width = 18, Height = 18 }, Width = 40, Height = 34, ToolTip = Loc.T("Löschen", "Delete") };
        delete.Click += (_, _) => { _finished = true; _media.Close(); _item.Delete(); Close(); };

        var bottom = new Grid { Margin = new Thickness(0, 10, 12, 12) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(play, 0); bottom.Children.Add(play);
        Grid.SetColumn(_track, 1); bottom.Children.Add(_track);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { delete, new Border { Width = 12 }, cancel, trim } };
        Grid.SetColumn(buttons, 2); bottom.Children.Add(buttons);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new Border { Background = Brushes.Black, Child = _media });
        Content = root;

        _media.MediaOpened += (_, _) => { _media.Pause(); Layout(); };
        _media.MediaEnded += (_, _) => { _playing = false; _media.Pause(); _playIcon.Source = Icons.Get(Icons.Kind.Play, Theme.Icon); };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { _media.Play(); _media.Pause(); _timer.Start(); };
        Closing += (_, _) => { if (!_finished) Finish(trim: false); };
        Closed += (_, _) => _timer.Stop();
    }

    private int _dragging; // 1 Anfang, 2 Ende, 3 Abspielposition

    private double Fraction(MouseEventArgs e) => Math.Clamp(e.GetPosition(_track).X / Math.Max(1, _track.ActualWidth), 0, 1);

    private void OnTrackDown(object sender, MouseButtonEventArgs e)
    {
        var f = Fraction(e);
        var tol = 14 / Math.Max(1, _track.ActualWidth);
        _dragging = Math.Abs(f - _start) < tol ? 1 : Math.Abs(f - _end) < tol ? 2 : 3;
        _track.CaptureMouse();
        OnTrackMove(sender, e);
    }

    private void OnTrackMove(object sender, MouseEventArgs e)
    {
        if (_dragging == 0 || e.LeftButton != MouseButtonState.Pressed) return;
        var f = Fraction(e);
        if (_dragging == 1) _start = Math.Min(f, _end - 0.02);
        else if (_dragging == 2) _end = Math.Max(f, _start + 0.02);
        var seek = _dragging switch { 1 => _start, 2 => _end, _ => Math.Clamp(f, _start, _end) };
        _media.Position = TimeSpan.FromSeconds(Duration.TotalSeconds * seek);
        Layout();
    }

    private void Layout()
    {
        var w = _track.ActualWidth;
        _frame.Margin = new Thickness(w * _start, 0, 0, 0);
        _frame.Width = Math.Max(24, w * (_end - _start));
        var pos = Duration.TotalSeconds > 0 ? _media.Position.TotalSeconds / Duration.TotalSeconds : 0;
        _playhead.Margin = new Thickness(Math.Clamp(w * pos, 0, Math.Max(0, w - 2)), 0, 0, 0);
    }

    private void Tick()
    {
        if (_playing && Duration.TotalSeconds > 0 && _media.Position.TotalSeconds >= Duration.TotalSeconds * _end)
        {
            _media.Pause();
            _playing = false;
            _playIcon.Source = Icons.Get(Icons.Kind.Play, Theme.Icon);
        }
        Layout();
    }

    private void TogglePlay()
    {
        if (_playing) { _media.Pause(); _playing = false; }
        else
        {
            var pos = Duration.TotalSeconds > 0 ? _media.Position.TotalSeconds / Duration.TotalSeconds : 0;
            if (pos < _start || pos >= _end - 0.005) _media.Position = TimeSpan.FromSeconds(Duration.TotalSeconds * _start);
            _media.Play();
            _playing = true;
        }
        _playIcon.Source = Icons.Get(_playing ? Icons.Kind.Pause : Icons.Kind.Play, Theme.Icon);
    }

    private void Finish(bool trim) => _ = FinishAsync(trim);

    private async Task FinishAsync(bool trim)
    {
        if (_finished) return;
        _finished = true;
        var duration = Duration;
        _media.Stop();
        _media.Close();
        _media.Source = null;
        if (trim && duration > TimeSpan.Zero && (_start > 0.001 || _end < 0.999) && Ffmpeg.Find(_item.Session.Settings) is { } exe)
        {
            var output = _item.TempPath + ".trim.mp4";
            var (code, _, err) = await Ffmpeg.Run(exe, RecordCommand.Trim(_item.TempPath, duration * _start, duration * _end, output), TimeSpan.FromMinutes(5));
            if (code == 0 && File.Exists(output))
            {
                // Windows gibt die Datei nach dem Schließen des Players manchmal erst kurz danach frei.
                for (var i = 0; i < 10; i++)
                {
                    try { File.Move(output, _item.TempPath, true); break; }
                    catch (IOException) { await Task.Delay(200); }
                }
            }
            else Log.Write("Kürzen fehlgeschlagen: " + err);
        }
        else await Task.Delay(300); // Player-Sperre auf der Datei abklingen lassen.
        _item.Finish();
    }
}
