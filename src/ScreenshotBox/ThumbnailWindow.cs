using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ScreenshotBox.Core;

namespace ScreenshotBox;

/// <summary>Schwebende Miniatur unten rechts: nach 5 s sichern, anklicken = Markieren/Kürzen, ziehen = herausziehen, nach rechts wischen = sofort sichern.</summary>
internal sealed class ThumbnailWindow : Window
{
    private static ThumbnailWindow? _current;
    // Wie thumbnailExpiration im Original.
    private static readonly TimeSpan Expiration = TimeSpan.FromSeconds(5);

    private readonly CaptureItem _item;
    private readonly DispatcherTimer _timer = new() { Interval = Expiration };
    private readonly TranslateTransform _slide = new();
    private Point? _down;
    private bool _dragging;
    private bool _closing;

    public static void Present(CaptureItem item)
    {
        // Eine neue Aufnahme sichert die vorige sofort.
        _current?.Dismiss(save: true);
        _current = new ThumbnailWindow(item);
        _current.Show();
    }

    private ThumbnailWindow(CaptureItem item)
    {
        _item = item;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "ScreenshotBox";
        FontFamily = Theme.Font;

        var src = item.Preview!;
        double max = 200, maxH = 140;
        var ratio = (double)src.PixelWidth / Math.Max(1, src.PixelHeight);
        double w = max, h = max / ratio;
        if (h > maxH) { h = maxH; w = h * ratio; }

        var image = new Image { Source = src, Width = w, Height = h, Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var frame = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = Theme.Dark ? new SolidColorBrush(Color.FromRgb(50, 50, 52)) : Brushes.White,
            BorderBrush = Theme.BarBorder, BorderThickness = new Thickness(0.8),
            Margin = new Thickness(22),
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = 0.4 },
            RenderTransform = _slide,
        };
        var clip = new Border { CornerRadius = new CornerRadius(7.5), ClipToBounds = true, Child = image };
        clip.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 7.5, 7.5);
        var grid = new Grid { Children = { clip } };
        if (item.Video)
        {
            grid.Children.Add(new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
                Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new Image { Source = Icons.Get(Icons.Kind.Play, Brushes.White), Width = 16, Height = 16, Margin = new Thickness(2, 0, 0, 0) },
            });
        }
        frame.Child = grid;
        Content = frame;
        Cursor = Cursors.Arrow;

        _timer.Tick += (_, _) => { if (!IsMouseOver) Dismiss(save: true); };
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => { if (!_closing) { _timer.Interval = TimeSpan.FromSeconds(2); _timer.Start(); } };
        MouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); CaptureMouse(); };
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, e) => { e.Handled = true; ShowMenu(); };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Native.ExcludeFromCapture(hwnd);
        };
        Loaded += (_, _) =>
        {
            PlaceOnMonitor();
            // Von rechts hereingleiten.
            _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(ActualWidth, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _timer.Start();
        };
    }

    private void PlaceOnMonitor()
    {
        // Arbeitsbereich des Bildschirms der Aufnahme, in DIP dieses Fensters.
        var m = _item.Monitor;
        var wa = m.Work;
        var hwnd = new WindowInteropHelper(this).Handle;
        int pw = (int)Math.Round(ActualWidth * m.Scale), ph = (int)Math.Round(ActualHeight * m.Scale);
        int x = wa.Right - pw + (int)(6 * m.Scale), y = wa.Bottom - ph + (int)(6 * m.Scale);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_down is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        var dx = p.X - d.X; var dy = p.Y - d.Y;
        if (!_dragging && dx > 6 && Math.Abs(dy) < Math.Abs(dx))
        {
            // Wischen nach rechts: Miniatur folgt dem Finger.
            _slide.BeginAnimation(TranslateTransform.XProperty, null);
            _slide.X = dx;
            return;
        }
        if (!_dragging && (Math.Abs(dx) > 6 || Math.Abs(dy) > 6) && dx <= 6)
        {
            _dragging = true;
            ReleaseMouseCapture();
            _timer.Stop();
            DragOut();
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_down is not { } d) return;
        _down = null;
        var dx = e.GetPosition(this).X - d.X;
        if (_slide.X > 40 || dx > 40) { Dismiss(save: true); return; }
        if (_slide.X > 0) { _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160))); return; }
        if (!_dragging && Math.Abs(dx) < 6) Open();
    }

    private void DragOut()
    {
        var data = new DataObject();
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { _item.TempPath });
        if (!_item.Video && _item.Preview != null) data.SetImage(_item.Preview);
        Opacity = 0.5;
        var effect = DragDrop.DoDragDrop(this, data, DragDropEffects.Copy | DragDropEffects.Move);
        Opacity = 1;
        _dragging = false;
        if (effect != DragDropEffects.None)
        {
            _item.Dropped();
            Dismiss(save: false);
        }
        else _timer.Start();
    }

    private void Open()
    {
        _timer.Stop();
        _closing = true;
        if (_current == this) _current = null;
        Close();
        if (_item.Video) new TrimWindow(_item).Show();
        else new MarkupWindow(_item).Show();
    }

    private void ShowMenu()
    {
        _timer.Stop();
        var menu = new ContextMenu { FontFamily = Theme.Font };
        void Add(string text, Action a)
        {
            var i = new MenuItem { Header = text };
            i.Click += (_, _) => a();
            menu.Items.Add(i);
        }
        Add(Loc.T("Auf dem Schreibtisch sichern", "Save to Desktop"), () => { _item.Finish(Target.Desktop); Dismiss(false); });
        Add(Loc.T("In „Dokumente“ sichern", "Save to Documents"), () => { _item.Finish(Target.Documents); Dismiss(false); });
        if (!_item.Video)
        {
            Add(Loc.T("In Zwischenablage sichern", "Save to Clipboard"), () => { _item.Finish(Target.Clipboard); Dismiss(false); });
            menu.Items.Add(new Separator());
            Add(Loc.T("In „Paint“ öffnen", "Open in Paint"), () => { _item.Finish(Target.Paint); Dismiss(false); });
            Add(Loc.T("In „Fotos“ öffnen", "Open in Photos"), () => { _item.Finish(Target.Viewer); Dismiss(false); });
        }
        else
        {
            menu.Items.Add(new Separator());
            Add(Loc.T("In „Medienwiedergabe“ öffnen", "Open in Media Player"), () => { _item.Finish(Target.Player); Dismiss(false); });
        }
        Add(Loc.T("Im Explorer anzeigen", "Show in Explorer"), () => { _item.Finish(); _item.ShowInExplorer(); Dismiss(false); });
        menu.Items.Add(new Separator());
        Add(_item.Video ? Loc.T("Kürzen", "Trim") : Loc.T("Markierung", "Markup"), Open);
        Add(Loc.T("Löschen", "Delete"), () => { _item.Delete(); Dismiss(false); });
        Add(Loc.T("Schließen", "Close"), () => Dismiss(true));
        menu.Closed += (_, _) => { if (!_closing) _timer.Start(); };
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    public void Dismiss(bool save)
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        if (_current == this) _current = null;
        if (save) _item.Finish();
        // Nach rechts hinausgleiten.
        var anim = new DoubleAnimation(_slide.X, ActualWidth + 20, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        anim.Completed += (_, _) => Close();
        _slide.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    /// <summary>Beim Beenden: offene Miniatur sofort sichern.</summary>
    public static void FlushOnExit()
    {
        if (_current is { } c) { c._item.Finish(); c._closing = true; c.Close(); _current = null; }
    }
}

/// <summary>Countdown in der Mitte des Aufnahmebereichs, nicht in der Aufnahme sichtbar.</summary>
internal sealed class CountdownWindow : Window
{
    private readonly TextBlock _text = new() { FontSize = 54, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    private CountdownWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Width = 120; Height = 120;
        _text.Foreground = Theme.Text;
        _text.FontFamily = Theme.Font;
        Content = new Border { CornerRadius = new CornerRadius(22), Background = Theme.BarBackground, BorderBrush = Theme.BarBorder, BorderThickness = new Thickness(0.8), Child = _text };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED);
            Native.ExcludeFromCapture(h);
        };
    }

    public static async Task RunAsync(int seconds, Point centerPx)
    {
        var w = new CountdownWindow();
        w.Show();
        var h = new WindowInteropHelper(w).Handle;
        var scale = VisualTreeHelper.GetDpi(w).DpiScaleX;
        int size = (int)(120 * scale);
        Native.SetWindowPos(h, Native.HWND_TOPMOST, (int)centerPx.X - size / 2, (int)centerPx.Y - size / 2, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        for (var i = seconds; i > 0; i--)
        {
            w._text.Text = i.ToString();
            Sound.Tick();
            await Task.Delay(1000);
        }
        w.Close();
    }
}
