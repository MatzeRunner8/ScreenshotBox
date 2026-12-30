using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ScreenshotBox.Core;
using CaptureMode = ScreenshotBox.Core.CaptureMode;

namespace ScreenshotBox;

/// <summary>Schwebende Leiste wie nach ⌘⇧5: Schließen | Bildschirm, Fenster, Bereich | Video Bildschirm, Video Bereich | Optionen, Aufnehmen.</summary>
internal sealed class ToolbarWindow : Window
{
    private readonly Session _session;
    private readonly Dictionary<CaptureMode, Border> _modeButtons = [];
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly Border _root;
    private readonly TextBlock _captureText = new();
    private readonly TextBlock _optionsText = new();
    private Border _captureButton = null!;
    private Border _optionsButton = null!;
    private Image _optionsChevron = null!;

    public ToolbarWindow(Session session)
    {
        _session = session;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        ShowInTaskbar = false;
        Title = App.Title;
        FontFamily = Theme.Font;
        UseLayoutRounding = true;

        _root = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(0.8),
            Padding = new Thickness(6),
            Margin = new Thickness(24),
            Child = _row,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.35 },
        };
        Content = _root;
        Build();
        Theme.Changed += Rebuild;

        _root.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource == _root || e.OriginalSource == _row)
            {
                try { DragMove(); } catch { }
                _session.Settings.ToolbarX = Left;
                _session.Settings.ToolbarY = Top;
                _session.Settings.Save();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Escape or Key.Enter or Key.Return or Key.Space) { _session.HandleKey(key); e.Handled = true; }
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
            Native.ExcludeFromCapture(h);
        };
        Loaded += (_, _) => PlaceInitially();
        Closed += (_, _) => Theme.Changed -= Rebuild;
    }

    private void Rebuild()
    {
        Build();
        SetMode(_session.Settings.Mode);
    }

    private void Build()
    {
        _row.Children.Clear();
        _modeButtons.Clear();
        _root.Background = Theme.BarBackground;
        _root.BorderBrush = Theme.BarBorder;

        _row.Children.Add(IconButton(Icons.Kind.Close, Loc.T("Schließen", "Close"), () => _session.Cancel(), 36));
        _row.Children.Add(Sep());
        AddMode(CaptureMode.Screen, Icons.Kind.Screen, Loc.T("Bildschirmfoto aufnehmen", "Capture Entire Screen"));
        AddMode(CaptureMode.Window, Icons.Kind.Window, Loc.T("Ausgewähltes Fenster aufnehmen", "Capture Selected Window"));
        AddMode(CaptureMode.Selection, Icons.Kind.Selection, Loc.T("Bildschirmfoto des Bereichs aufnehmen", "Capture Selected Portion"));
        if (!Edition.PicOnly)
        {
            _row.Children.Add(Sep());
            AddMode(CaptureMode.RecordScreen, Icons.Kind.RecordScreen, Loc.T("Bildschirmvideo aufnehmen", "Record Entire Screen"));
            AddMode(CaptureMode.RecordSelection, Icons.Kind.RecordSelection, Loc.T("Bildschirmvideo des Bereichs aufnehmen", "Record Selected Portion"));
        }
        _row.Children.Add(Sep());

        _optionsText.Text = Loc.T("Optionen", "Options");
        _optionsText.Foreground = Theme.Text;
        _optionsText.FontSize = 13;
        _optionsText.VerticalAlignment = VerticalAlignment.Center;
        _optionsChevron = new Image { Source = Icons.Get(Icons.Kind.Chevron, Theme.Icon, 1.8), Width = 16, Height = 16, Margin = new Thickness(2, 1, 0, 0) };
        var optionsContent = new StackPanel { Orientation = Orientation.Horizontal, Children = { _optionsText, _optionsChevron } };
        _optionsButton = Pressable(optionsContent, OpenOptions, new Thickness(10, 0, 8, 0));
        _optionsButton.ToolTip = Loc.T("Optionen", "Options");
        _row.Children.Add(_optionsButton);

        _captureText.Foreground = Theme.Text;
        _captureText.FontSize = 13;
        _captureText.FontWeight = FontWeights.SemiBold;
        _captureText.VerticalAlignment = VerticalAlignment.Center;
        _captureButton = Pressable(_captureText, () => _session.CaptureButton(), new Thickness(14, 0, 14, 0));
        _captureButton.Background = Theme.CaptureButton;
        _captureButton.BorderBrush = Theme.CaptureButtonBorder;
        _captureButton.BorderThickness = new Thickness(0.8);
        _captureButton.Margin = new Thickness(6, 4, 2, 4);
        _row.Children.Add(_captureButton);
    }

    private void AddMode(CaptureMode mode, Icons.Kind kind, string tip)
    {
        var b = IconButton(kind, tip, () => _session.SetMode(mode), 42);
        _modeButtons[mode] = b;
        _row.Children.Add(b);
    }

    private UIElement Sep() => new Border { Width = 1, Height = 26, Background = Theme.Separator, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

    private Border IconButton(Icons.Kind kind, string tip, Action click, double width)
    {
        var img = new Image { Source = Icons.Get(kind, Theme.Icon), Width = kind == Icons.Kind.Close ? 22 : 26, Height = kind == Icons.Kind.Close ? 22 : 26 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var b = Pressable(img, click, new Thickness(0));
        b.Width = width;
        b.ToolTip = tip;
        AutomationProperties(b, tip);
        return b;
    }

    private static void AutomationProperties(UIElement e, string name) => System.Windows.Automation.AutomationProperties.SetName(e, name);

    private Border Pressable(UIElement child, Action click, Thickness padding)
    {
        var b = new Border
        {
            Height = 40, CornerRadius = new CornerRadius(9), Padding = padding, Margin = new Thickness(1, 0, 1, 0),
            Background = Brushes.Transparent, Child = child, Cursor = Cursors.Arrow, Focusable = false,
        };
        b.MouseEnter += (_, _) => { if (b.Tag is not true) b.Background = b == _captureButton ? Theme.CaptureButton : Theme.Hover; };
        b.MouseLeave += (_, _) => { if (b.Tag is not true) b.Background = b == _captureButton ? Theme.CaptureButton : Brushes.Transparent; };
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; b.Opacity = 0.7; };
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            b.Opacity = 1;
            if (b.IsMouseOver) click();
        };
        return b;
    }

    public void SetMode(CaptureMode mode)
    {
        foreach (var (m, b) in _modeButtons)
        {
            var on = m == mode;
            b.Tag = on;
            b.Background = on ? Theme.Selected : Brushes.Transparent;
        }
        // Beim Foto des Bereichs löst der gezogene Rahmen selbst aus; der Knopf ist dort nur Hinweis.
        var button = mode != CaptureMode.Selection;
        _captureButton.IsHitTestVisible = button;
        _captureButton.Opacity = button ? 1 : 0.6;
        UpdateCaptureLabel();
    }

    public void UpdateCaptureLabel(int? countdown = null)
    {
        var s = _session.Settings;
        var verb = s.Mode.IsVideo() ? Loc.T("Aufnehmen", "Record") : Loc.T("Aufnehmen", "Capture");
        if (s.Mode == CaptureMode.Selection)
        {
            _captureText.Text = (s.Timer > 0 ? $"⏱{s.Timer}s " : "") + Loc.T("Rahmen ziehen", "Drag a Frame");
            return;
        }
        if (countdown is { } c) _captureText.Text = Loc.T($"{c} Sek.", $"{c}s");
        else if (s.Timer > 0)
        {
            // Wie „CaptureTimer“/„RecordTimer“ im Original: „⏱5s aufnehmen“ bzw. „Capture ⏱5s“.
            _captureText.Text = Loc.German ? $"⏱{s.Timer}s {verb.ToLowerInvariant()}" : $"{verb} ⏱{s.Timer}s";
        }
        else _captureText.Text = verb;
    }

    private void PlaceInitially()
    {
        var s = _session.Settings;
        var wa = SystemParameters.WorkArea;
        if (s.ToolbarX is { } x && s.ToolbarY is { } y && x > SystemParameters.VirtualScreenLeft - 50 && y > SystemParameters.VirtualScreenTop - 50 &&
            x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40)
        {
            Left = x; Top = y;
            return;
        }
        // Wie im Original unten mittig mit etwas Abstand zum Rand.
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - wa.Height / 14;
    }

    public void BringToFront()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) Native.BringToTop(h);
    }

    // ───── Optionen-Menü ─────

    private void OpenOptions()
    {
        var s = _session.Settings;
        var video = s.Mode.IsVideo();
        var menu = new ContextMenu { PlacementTarget = _optionsButton, Placement = PlacementMode.Top, FontFamily = Theme.Font };

        Header(menu, Loc.T("Sichern unter", "Save to"));
        var target = video ? s.RecordingTarget : s.ScreenshotTarget;
        void TargetItem(Target t, string label)
        {
            Check(menu, label, target == t, () =>
            {
                if (video) s.RecordingTarget = t; else s.ScreenshotTarget = t;
                s.Save();
            });
        }
        TargetItem(Target.Desktop, Loc.T("Schreibtisch", "Desktop"));
        TargetItem(Target.Documents, Loc.T("Dokumente", "Documents"));
        if (!video)
        {
            TargetItem(Target.Clipboard, Loc.T("Zwischenablage", "Clipboard"));
            TargetItem(Target.Paint, "Paint");
            TargetItem(Target.Viewer, Loc.T("Fotos", "Photos"));
        }
        else TargetItem(Target.Player, Loc.T("Medienwiedergabe", "Media Player"));
        var custom = video ? s.RecordingFolder : s.ScreenshotFolder;
        if (!string.IsNullOrEmpty(custom) && Directory.Exists(custom))
            TargetItem(Target.Custom, Path.GetFileName(custom.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : custom);
        menu.Items.Add(Item(Loc.T("Anderer Speicherort …", "Other Location…"), () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Sichern unter", "Save to") };
            if (Directory.Exists(custom)) dlg.InitialDirectory = custom;
            if (dlg.ShowDialog() == true)
            {
                if (video) { s.RecordingFolder = dlg.FolderName; s.RecordingTarget = Target.Custom; }
                else { s.ScreenshotFolder = dlg.FolderName; s.ScreenshotTarget = Target.Custom; }
                s.Save();
                Log.Write("Eigener Speicherort: " + dlg.FolderName);
            }
            _session.RaiseAll();
        }));

        menu.Items.Add(new Separator());
        Header(menu, Loc.T("Timer", "Timer"));
        foreach (var t in new[] { 0, 5, 10 })
        {
            var label = t == 0 ? Loc.T("Ohne", "None") : Loc.T($"{t} Sekunden", $"{t} Seconds");
            Check(menu, label, s.Timer == t, () => { s.Timer = t; s.Save(); UpdateCaptureLabel(); });
        }

        if (video)
        {
            menu.Items.Add(new Separator());
            Header(menu, Loc.T("Mikrofon", "Microphone"));
            Check(menu, Loc.T("Ohne", "None"), string.IsNullOrEmpty(s.Microphone), () => { s.Microphone = ""; s.Save(); });
            var mics = _session.CachedMicrophones;
            if (mics == null)
            {
                menu.Items.Add(new MenuItem { Header = Loc.T("Suche Mikrofone …", "Looking for microphones…"), IsEnabled = false });
                _ = _session.LoadMicrophonesAsync();
            }
            else foreach (var m in mics)
                Check(menu, m, s.Microphone == m, () => { s.Microphone = m; s.Save(); });
        }

        menu.Items.Add(new Separator());
        Header(menu, Loc.T("Optionen", "Options"));
        Check(menu, Loc.T("Schwebende Miniatur anzeigen", "Show Floating Thumbnail"), s.ShowThumbnail, () => { s.ShowThumbnail = !s.ShowThumbnail; s.Save(); });
        // Beim Foto wird der Rahmen jedes Mal neu gezogen; gemerkt wird nur der Videobereich.
        if (video) Check(menu, Loc.T("Letzte Auswahl merken", "Remember Last Selection"), s.RememberSelection, () => { s.RememberSelection = !s.RememberSelection; s.Save(); });
        Check(menu, Loc.T("Mauszeiger anzeigen", "Show Mouse Pointer"), s.ShowPointer, () => { s.ShowPointer = !s.ShowPointer; s.Save(); });
        if (video) Check(menu, Loc.T("Mausklicks einblenden", "Show Mouse Clicks"), s.ShowClicks, () => { s.ShowClicks = !s.ShowClicks; s.Save(); });

        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("Tastenkürzel …", "Keyboard Shortcuts…"), () => Dispatcher.BeginInvoke(((App)Application.Current).ShowHotkeySettings)));

        menu.Closed += (_, _) => _session.RaiseAll();
        menu.IsOpen = true;
    }

    private static void Header(ContextMenu m, string text) =>
        m.Items.Add(new MenuItem { Header = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Opacity = 0.6 }, IsEnabled = false });

    private static MenuItem Item(string text, Action click)
    {
        var i = new MenuItem { Header = text };
        i.Click += (_, _) => click();
        return i;
    }

    private static void Check(ContextMenu m, string text, bool on, Action click)
    {
        var i = new MenuItem { Header = text, IsCheckable = true, IsChecked = on };
        i.Click += (_, _) => click();
        m.Items.Add(i);
    }
}
