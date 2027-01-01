using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Divi;

/// <summary>
/// The island: its window, shape, movement, and which view is showing.
/// What the views contain is in MainWindow.Pages.cs.
/// </summary>
public partial class MainWindow : Window
{
    private readonly record struct Shape(double Width, double Height, double Radius);
    private sealed record Alert(UIElement Icon, string Title, string Text, Color Color, Action? Click, bool Glow, (string Name, Action Do)[]? Buttons = null);

    private readonly Settings _settings;
    private readonly Dictionary<FrameworkElement, Shape> _shapes = [];
    private readonly TranslateTransform _viewsShift = new();

    private readonly Spring _width = new(124, 0.27, 0.20);
    private readonly Spring _height = new(34, 0.25, 0.18);
    private readonly Spring _radius = new(17, 0.25, 0);
    /// <summary>0 = in place, below 0 = slid up out of sight.</summary>
    private readonly Spring _slide = new(0, 0.20, 0.10);

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _mouse = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly DispatcherTimer _collapse = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer _alertOver = new();
    private readonly DispatcherTimer _hoverOpen = new();
    private readonly DispatcherTimer _peekOver = new() { Interval = TimeSpan.FromSeconds(2.8) };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private readonly LevelWindow _brightnessLevel = new(left: true);
    private readonly LevelWindow _volumeLevel = new(left: false);

    private Brush _fill = Brushes.Black;
    private Pen? _outline;

    private FrameworkElement? _view;
    private Alert? _alert;
    private bool _open, _keepOpen, _hover, _peek, _beside, _away, _animating;
    private SettingsWindow? _settingsWindow;
    private TimeSpan _lastFrame;
    private long _atTopSince, _leftTopAt, _atBrightnessSince, _atVolumeSince;
    private Native.CursorPoint _lastCursor;
    private long _cursorMovedAt;

    internal MediaService Media { get; }
    internal AudioService Audio { get; }
    internal BrightnessService Brightness { get; }
    internal bool IsDemo { get; set; }

    public MainWindow(Settings settings)
    {
        _settings = settings;
        Media = new MediaService(Dispatcher) { HdCoversOn = () => settings.HdCovers && !IsDemo };
        Audio = new AudioService(Dispatcher);
        Brightness = new BrightnessService(Dispatcher);
        InitializeComponent();
        OpenApps.CouldNotOpen += name => Dispatcher.BeginInvoke(() => CouldNotOpen(name));

        Views.RenderTransform = _viewsShift;
        foreach (FrameworkElement view in new[] { IdleView, CompactView, PeekView, SceneView, AlertView, DropView, PlayerView, TodayView, CalendarView, MonthView, TimerView, ShelfView, ControlsView, SystemView, UsageView })
        {
            view.HorizontalAlignment = HorizontalAlignment.Center;
            view.VerticalAlignment = VerticalAlignment.Top;
            view.RenderTransformOrigin = new Point(0.5, 0);
            view.RenderTransform = new ScaleTransform();
            view.Opacity = 0;
            view.Visibility = Visibility.Hidden;
        }
        Header.Opacity = 0;
        Header.Visibility = Visibility.Hidden;

        BuildPages();
        BuildDots();
        BuildShelf();

        MenuLook.DressAlways(Pill.ContextMenu, _settings);
        _clock.Tick += (_, _) => { UpdateClock(); WatchApps(); Repair(); };
        SeekBar.Moved += UpdateClock;
        _mouse.Tick += (_, _) => WatchMouse();
        _collapse.Tick += (_, _) =>
        {
            // Reaching for a side slider is not leaving: stay open, and look again on the next tick.
            if (IsDemo) { _collapse.Stop(); return; } // The real mouse must not disturb the test pictures.
            if (_open && (TimerWheel.InUse || Ribbon.InUse || SeekBar.Held || TypingReminder || _carrying)) return;
            if (_open && (_beside || !_settings.SlidersAtEdges && (_brightnessLevel.InUse || _volumeLevel.InUse))) return;
            _collapse.Stop();
            SetOpen(_keepOpen);
        };
        _alertOver.Tick += (_, _) =>
        {
            // Not while the mouse is on its way to a button.
            if (_view == AlertView && _alert?.Buttons is not null && Pill.IsMouseOver && !IsDemo) { _alertOver.Interval = TimeSpan.FromSeconds(5); return; }
            _alertOver.Stop();
            _alert = null;
            _asked = null;
            Refresh();
        };
        _peekOver.Tick += (_, _) => { _peekOver.Stop(); _peek = false; Refresh(); };
        _hoverOpen.Tick += (_, _) =>
        {
            _hoverOpen.Stop();
            if (_hoverDot is { IsMouseOver: true } dot) OpenDot(dot);
            else if (Pill.IsMouseOver && !_open && _view != AlertView && _view != DropView) OpenFromPill();
        };
        _save.Tick += (_, _) => { _save.Stop(); _settings.Save(); };
        Media.Changed += Refresh;
        _settings.PropertyChanged += OnSetting;

        if (SystemInfo.Battery() is { } battery && settings.LightMode != LightChoice.Off) LightMode.Set(settings.LightMode, !battery.PluggedIn);
        else LightMode.Set(settings.LightMode, false);
        PaceClocks();

        ApplySettings();
        BuildReminders();
        // Only now: with light mode on from the start, the island must have its shapes before it is drawn anew.
        LightMode.Changed += LightChanged;
        Closed += (_, _) => LightMode.Changed -= LightChanged;
        if (LightMode.Now) LightChanged();
        _clock.Start();

        Loaded += async (_, _) => { if (!IsDemo) await StartServices(); };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Closed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            if (_save.IsEnabled) _settings.Save();
            CloseTaskbar();
            _brightnessLevel.Close();
            _volumeLevel.Close();
            _settingsWindow?.Close();
            Connections.Changed -= FindUsageApps;
            StopOtherApps();
            Audio.Dispose();
            Brightness.Dispose();
        };
    }

    private async Task StartServices()
    {
        _mouse.Start();
        Connections.Changed += FindUsageApps;
        FindUsageApps();
        WatchLevels();
        WatchOtherApps();
        WatchUpdates();
        try { Audio.Start(); }
        catch (Exception) { /* No audio on this PC. */ }
        UpdateLevels();
        UpdateTaskbar();
        UpdateIsland();
        _ = FindRadios();
        await Brightness.StartAsync();
        UpdateLevels();
        for (int i = 0; i < 5; i++)
        {
            try { await Media.StartAsync(); break; }
            catch (Exception) { await Task.Delay(4000); /* Windows is still starting, or has no media API: everything else still works. */ }
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.MakeOverlay(this);
    }

    // ---- Settings -----------------------------------------------------------

    private void OnSetting(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Settings.LightMode)) UpdateLight();
        if (e.PropertyName is nameof(Settings.LightSuggested) or nameof(Settings.FocusWork) or nameof(Settings.FocusBreak)) UpdateFocus();
        else ApplySettings();
        if (e.PropertyName is nameof(Settings.Reminders) or nameof(Settings.TextSize) or nameof(Settings.Clock24)) ShowReminders();
        if (e.PropertyName == nameof(Settings.Shelf) && !_settings.Shelf) _shelf.Clear();
        if (e.PropertyName is nameof(Settings.Design) or nameof(Settings.TextSize) or nameof(Settings.TaskbarLook)) ShowShelf();
        if (IsDemo) return;
        if (e.PropertyName == nameof(Settings.Taskbar)) UpdateTaskbar();
        if (e.PropertyName is nameof(Settings.Taskbar) or nameof(Settings.Island)) UpdateIsland();
        if (e.PropertyName == nameof(Settings.HdCovers)) Media.Refresh();
        if (e.PropertyName == nameof(Settings.SlidersAtEdges))
        {
            // Show the new place right away.
            if (_settings.BrightnessSlider && Brightness.Available) ShowLevel(_brightnessLevel);
            if (_settings.VolumeSlider) ShowLevel(_volumeLevel);
        }
        _save.Stop();
        _save.Start();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ApplySettings);

    /// <summary>Pill size scales everything; text size grows the text and makes just enough room for it.</summary>
    private void ApplySettings()
    {
        double text = _settings.TextSize, extra = text - 1;

        Resources["ClockFont"] = 14 * text;
        Resources["SmallClockFont"] = 13 * text;
        Resources["TitleFont"] = 16 * text;
        Resources["BodyFont"] = 14 * text;
        Resources["TimeFont"] = 12 * text;
        Resources["HeaderClockFont"] = 14.5 * text;
        Resources["BigFont"] = 32 * text;
        Resources["TimerFont"] = 25 * text;
        Resources["BigLine"] = 36 * text;

        Resources["SongFont"] = 18 * text;
        Resources["SongLine"] = 22 * text;
        Resources["SongLines"] = 44 * text + 1;

        Words.TextScale = text;
        double song = 116 + 60 * extra, time = 14 + 18 * text;
        SongRow.Height = new GridLength(song);
        TimeRow.Height = new GridLength(time);
        ElapsedColumn.Width = RemainingColumn.Width = new GridLength(46 * text);

        double open = 396 + 80 * extra;
        _shapes[IdleView] = Sized(124 + 70 * extra, 34 + 12 * extra, 1);
        _shapes[CompactView] = Sized(212 + 70 * extra, 36 + 12 * extra, 1);
        _shapes[PeekView] = Sized(300 + 80 * extra, 60 + 24 * extra, 1);
        _shapes[SceneView] = Sized(296 + 70 * extra, 60 + 26 * extra, 1);
        SizeAlert();
        _shapes[DropView] = Sized(open, 118, 34);
        _shapes[PlayerView] = Sized(open, 60 + song + time, 34);
        _shapes[TodayView] = Sized(open, 130 + 60 * extra, 34);
        _shapes[CalendarView] = Sized(open, CalendarHeight(Math.Min(ReminderRows, Reminders.All.Count)), 34);
        ReminderScroll.Height = Math.Min(ReminderRows, Reminders.All.Count) * RowHeight;
        _shapes[TimerView] = Sized(open, 96 + 86 * text, 34);
        _shapes[ShelfView] = Sized(open, ShelfHeight(1), 34);
        MonthDays.TextScale = text;
        _shapes[MonthView] = Sized(open, MonthHeight(MonthDays.Rows), 34);
        _shapes[ControlsView] = Sized(open, 118 + 72 * text, 34);
        _shapes[SystemView] = _shapes[UsageView] = Sized(open, 208 + 60 * extra, 34);
        foreach (var (view, shape) in _shapes)
        {
            view.Width = shape.Width;
            view.Height = shape.Height;
        }
        SizeShelf();
        Header.Width = _shapes[TodayView].Width;

        // Spare room around the largest view for the spring to overshoot into.
        double gap = IslandShape.TopGap(_settings.Design), scale = _settings.PillSize;
        Stage.Width = _shapes[TodayView].Width + 70;
        Stage.Height = new[] { _shapes.Values.Max(s => s.Height), MonthHeight(6), _settings.Calendar ? CalendarHeight(ReminderRows) : 0, _settings.Shelf ? ShelfHeight(2) : 0 }.Max() + gap + 26;
        Stage.LayoutTransform = new ScaleTransform(scale, scale);
        Views.Margin = new Thickness(0, gap, 0, 0);
        var player = _shapes[PlayerView];
        Backdrop.Home = new Rect((Stage.Width - player.Width) / 2 - 20, gap, player.Width + 40, player.Height + 8);
        Width = Math.Ceiling(Stage.Width * scale);
        Height = Math.Ceiling(Stage.Height * scale);
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = 0;

        Ribbon.Visibility = MonthPanel.Visibility = _settings.Calendar ? Visibility.Visible : Visibility.Collapsed;
        if (!_settings.Timer) { _timer.Cancel(); if (_focus.Part != FocusPart.Off) { ForgetFocusAsk(); _focus.Stop(); } }
        UpdateFocus();
        if (!_settings.VolumeSlider) _volumeLevel.Leave();
        if (!_settings.BrightnessSlider) _brightnessLevel.Leave();

        SetDots();
        ShowPageIcon();
        UpdateLook();
        Refresh();
        AimAt(_view!);
        ApplyShape();
    }

    /// <summary>
    /// While only the background moves, everything in front of it is one finished picture: the graphics card doesn't
    /// draw the cover, the words and the island's edge again for every step. It has the pixels it takes on the screen.
    /// </summary>
    private void KeepContent()
    {
        bool keep = Backdrop.Moving && !_animating;
        if (!keep) Kept.CacheMode = null;
        else if (Kept.CacheMode is not BitmapCache kept || kept.RenderAtScale != _settings.PillSize)
            Kept.CacheMode = new BitmapCache(_settings.PillSize) { SnapsToDevicePixels = true };
    }

    /// <summary>Even whole numbers keep the resting edges sharp. A radius of 1 means fully round ends.</summary>
    private static Shape Sized(double width, double height, double radius)
    {
        width = 2 * Math.Round(width / 2);
        height = 2 * Math.Round(height / 2);
        return new(width, height, radius == 1 ? height / 2 : radius);
    }

    /// <summary>Body colour and outline, which can follow the album artwork.</summary>
    private void UpdateLook()
    {
        byte alpha = (byte)Math.Round(255 * (1 - _settings.Transparency));
        // With one transparency for both, the island is painted as the bar is, with the wallpaper's colour in it.
        var body = _settings is { SameTransparency: true, Taskbar: true }
            ? BarPaint.Base(_settings.Transparency, _settings is { TaskbarFull: false, TaskbarLook: TaskbarLook.Glass } ? Color.FromRgb(0x0B, 0x12, 0x16) : Colors.Black) : Colors.Black;
        var plain = Frozen(Color.FromArgb(alpha, body.R, body.G, body.B));
        bool song = Media.Track?.Art is not null && _settings.Music;

        // Behind music the body lets a little more through, so the cover colours fade into the desktop.
        bool backdrop = _settings.AlbumTint && _settings.Music && Media.Track is not null;
        _fill = backdrop && _view == PlayerView ? Frozen(Color.FromArgb((byte)(alpha * 0.8), 0, 0, 0)) : plain;
        double shown = backdrop && _view == PlayerView ? 1 : 0; // The small island keeps its own colour.
        Backdrop.Moving = shown > 0 && IsVisible && !_away;
        KeepContent();
        Backdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(shown * (1 - _settings.Transparency * 0.6), TimeSpan.FromMilliseconds(220)));

        _outline = null;
        if (_settings.Outline)
        {
            var color = _settings.OutlineFromAlbum && song
                ? Color.FromArgb(0xD0, _accent.Color.R, _accent.Color.G, _accent.Color.B)
                : Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF);
            _outline = new Pen(Frozen(color), _settings.OutlineWidth);
            _outline.Freeze();
        }

        _brightnessLevel.SetLook(plain, _outline, _settings.PillSize, _settings.SlidersAtEdges, _settings.Design);
        _volumeLevel.SetLook(plain, _outline, _settings.PillSize, _settings.SlidersAtEdges, _settings.Design);
        DotLeft.SetLook(plain, _outline);
        DotRight.SetLook(plain, _outline);
        if (!_animating) ApplyShape();
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ---- Opening, closing and hiding ----------------------------------------

    private void Pill_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapse.Stop();
        _shownFor = null; // The mouse came: from here on it closes as usual when the mouse leaves.
        SetHover(true);
        // Opening on hover is the user's choice. Messages still wait for a click, as that click does something.
        if (_settings.OpenOnHover && !_open && !_scene && _view != AlertView && !IsDemo)
            StartHoverWait();
    }

    private void StartHoverWait()
    {
        _hoverOpen.Stop();
        _hoverOpen.Interval = TimeSpan.FromMilliseconds(_settings.HoverWait switch { HoverWait.Quick => 150, HoverWait.Slow => 600, _ => 300 });
        _hoverOpen.Start();
    }

    /// <summary>A click opens the island, or resting on it when that is switched on. Clicks on buttons never get this far.</summary>
    private void Pill_Click(object sender, MouseButtonEventArgs e)
    {
        if (_view == AlertView && _alert?.Click is { } click)
        {
            _alertOver.Stop();
            _alert = null;
            Refresh();
            click();
        }
        else OpenFromPill();
    }

    /// <summary>What the small island shows is what it opens: with the focus timer in it, that is its page.</summary>
    private void OpenFromPill()
    {
        if (!_open && !_scene && _focus.Running && !_timer.Active) { _focusTab = true; UpdateFocus(); GoTo(Page.Timer); }
        SetOpen(true);
    }

    /// <summary>A slight swell says "you can click this".</summary>
    private void SetHover(bool hover)
    {
        if (_hover == hover) return;
        _hover = hover;
        if (!_open && !_scene) AimAt(_view!);
    }

    private void Pill_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoverOpen.Stop();
        SetHover(false);
        if (Pill.ContextMenu is not { IsOpen: true }) _collapse.Start();
    }

    private void Menu_Opened(object sender, RoutedEventArgs e)
    {
        // Without focus, the menu would not close when clicking elsewhere.
        if (PresentationSource.FromVisual((Visual)sender) is HwndSource source) Native.SetForegroundWindow(source.Handle);
    }

    private void Menu_Closed(object sender, RoutedEventArgs e)
    {
        if (!Pill.IsMouseOver) _collapse.Start();
    }

    internal void SetOpen(bool open)
    {
        if (_open == open) return;
        if (open && _scene) return;
        _open = open;
        Pill.Cursor = open ? null : Cursors.Hand;
        if (open) PageOpened(); else PageClosed();
        Refresh();
        if (!open) GiveBack();
        if (!open) Tidy.Soon();
    }

    internal void KeepOpen(bool keep)
    {
        _keepOpen = keep;
        SetOpen(keep);
    }

    /// <param name="click">What a click on it does. Without one, a click opens the island as usual.</param>
    /// <summary>Light in the app's colour, coming from behind its icon on the left.</summary>
    private RadialGradientBrush Glow(Color color)
    {
        // Placed by the message, on a sheet that is larger than the island.
        var (width, height, _) = _shapes[AlertView];
        var icon = new Point((Stage.Width - width) / 2 - 12 + 0.1 * (width + 24), IslandShape.TopGap(_settings.Design) + height / 2);
        var glow = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute, Center = icon, GradientOrigin = icon,
            RadiusX = 0.5 * (width + 24), RadiusY = 1.2 * (height + 24), Transform = _viewsShift,
        };
        glow.GradientStops.Add(new(Color.FromArgb(0x96, color.R, color.G, color.B), 0));
        glow.GradientStops.Add(new(Color.FromArgb(0x50, color.R, color.G, color.B), 0.45));
        glow.GradientStops.Add(new(Color.FromArgb(0, color.R, color.G, color.B), 1));
        return glow;
    }

    internal void ShowAlert(UIElement icon, string title, string text, Color color, double seconds = 3.5, Action? click = null, bool glow = false)
    {
        if (IslandOff) return; // Nowhere to show it.
        PutAskBack();
        Put(new(icon, title, text, color, click, glow), seconds);
    }

    /// <summary>
    /// Notices the mouse resting at the top middle (auto-hide) or beside the island (sliders).
    /// Those spots belong to other apps, so there are no mouse events for them.
    /// </summary>
    private void WatchMouse()
    {
        if (!Native.GetCursorPos(out var raw)) return;
        // A mouse that has rested for a second is looked at less often; the first move brings back full speed.
        // Every wait below is 200 ms or less from the last move, and a slow look still comes within those.
        long tick = Environment.TickCount64;
        if (raw.X != _lastCursor.X || raw.Y != _lastCursor.Y) { _lastCursor = raw; _cursorMovedAt = tick; }
        var pace = TimeSpan.FromMilliseconds(tick - _cursorMovedAt > 1000 ? LightMode.Wait(80, 120) : LightMode.Wait(25, 40));
        if (_mouse.Interval != pace) _mouse.Interval = pace;
        var dpi = VisualTreeHelper.GetDpi(this);
        double x = raw.X / dpi.DpiScaleX, y = raw.Y / dpi.DpiScaleY;
        double screenWidth = SystemParameters.PrimaryScreenWidth, screenHeight = SystemParameters.PrimaryScreenHeight;
        bool onScreen = x >= 0 && x < screenWidth && y >= 0 && y < screenHeight;
        bool dragging = (Native.GetAsyncKeyState(1) & 0x8000) != 0;
        long now = Environment.TickCount64;

        // Auto-hide: the mouse has to rest at the very top for a moment, then the island drops down.
        double half = (_width.Target / 2 + DotRoom) * _settings.PillSize, fromMiddle = Math.Abs(x - screenWidth / 2);
        double reach = _away ? Math.Max(2, HiddenEdge * _settings.PillSize) : (_height.Target + 20) * _settings.PillSize;
        bool atTop = onScreen && fromMiddle < half + 50 && y <= reach;
        if (!atTop) _atTopSince = 0;
        else if (_atTopSince == 0) _atTopSince = now;
        if (atTop && now - _atTopSince >= 40) _leftTopAt = now;
        WatchDrop(dragging || (Native.GetAsyncKeyState(2) & 0x8000) != 0, atTop, onScreen && fromMiddle < half + 60 && y <= (_height.Target + 40) * _settings.PillSize);
        UpdateAway();

        bool busy = dragging || !onScreen || !IsVisible;
        // The whole stretch a slider covers brings it out. It is measured from the island's edge,
        // so it moves outwards while the island is open.
        double pill = _settings.PillSize;
        bool edges = _settings.SlidersAtEdges, middle = !busy && edges && Math.Abs(y - screenHeight / 2) < LevelWindow.FullLength / 2 * pill;
        bool beside = _beside = !busy && !edges && fromMiddle > half + 12 * pill && fromMiddle < half + (LevelSpace + LevelWindow.Length) * pill && y <= (_open ? 46 * pill : 6);
        if (Rested(beside && x < screenWidth / 2 || middle && x <= 1, ref _atBrightnessSince) && _settings.BrightnessSlider && Brightness.Available) ShowLevel(_brightnessLevel);
        if (Rested(beside && x > screenWidth / 2 || middle && x >= screenWidth - 2, ref _atVolumeSince) && _settings.VolumeSlider) ShowLevel(_volumeLevel);
        _brightnessLevel.Follow(onScreen && (beside && x < screenWidth / 2 || middle && x <= 1 || Over(_brightnessLevel)));
        _volumeLevel.Follow(onScreen && (beside && x > screenWidth / 2 || middle && x >= screenWidth - 2 || Over(_volumeLevel)));

        bool Over(Window window) => x >= window.Left && x < window.Left + window.Width && y >= window.Top && y < window.Top + window.Height;

        bool Rested(bool here, ref long since)
        {
            if (!here) { since = 0; return false; }
            if (since == 0) since = now;
            return now - since >= 50;
        }
    }

    /// <summary>How much of the island stays in view while it is hidden.</summary>
    private double HiddenEdge => _settings.HidePeek ? Math.Min(7, _shapes[_view!].Height / 2) : 0;

    internal void UpdateAway()
    {
        if (_scene) return;
        _away = AutoHiding && !_open && !_dropping && _alert is null && _view != PeekView && Environment.TickCount64 - _leftTopAt > 200;
        double target = _away ? -(_shapes[_view!].Height + IslandShape.TopGap(_settings.Design) + (_settings.HidePeek ? -HiddenEdge : 6)) : 0;
        if (_slide.Target == target) return;
        _slide.Target = target;
        UpdateBars();
        Animate();
    }

    // ---- Side sliders -------------------------------------------------------

    private void ShowLevel(LevelWindow level)
    {
        if (!IsVisible) return;
        PlaceLevels();
        level.Appear();
    }

    /// <summary>Space between the island and the sliders, with room for the shoulders of both.</summary>
    private double LevelSpace => _settings.Design switch { IslandDesign.Floating or IslandDesign.Trio => 14, IslandDesign.Facet => 40, _ => 32 };

    private void PlaceLevels()
    {
        double screen = SystemParameters.PrimaryScreenWidth;
        if (_settings.SlidersAtEdges)
        {
            _brightnessLevel.Left = 0;
            _volumeLevel.Left = screen - _volumeLevel.Width;
            _brightnessLevel.Top = _volumeLevel.Top = Math.Round((SystemParameters.PrimaryScreenHeight - _volumeLevel.Height) / 2);
            return;
        }
        double half = (_width.Value / 2 + DotRoom * Math.Clamp(_dots.Value, 0, 1) + LevelSpace - LevelWindow.Shoulder) * _settings.PillSize;
        _brightnessLevel.Left = Math.Round(screen / 2 - half - _brightnessLevel.Width);
        _volumeLevel.Left = Math.Round(screen / 2 + half);
        _brightnessLevel.Top = _volumeLevel.Top = 0;
    }

    // ---- Choosing the view --------------------------------------------------

    private void Refresh()
    {
        UpdateSong();
        UpdateClock();
        if (_alert is { } alert)
        {
            AlertIcon.Content = alert.Icon;
            AlertIcon.Foreground = Frozen(alert.Color);
            AlertTitle.Text = alert.Title;
            AlertText.Text = alert.Text;
            AlertTitle.FontWeight = alert.Glow ? FontWeights.Bold : FontWeights.SemiBold;
            AlertGlow.Fill = alert.Glow && !LightMode.Now ? Glow(alert.Color) : null;
            ShowAlertButtons(alert);
        }

        // A paused song stays reachable by hovering, but the resting pill goes back to the clock.
        bool playing = _settings.Music && Media.Track is not null && Media.IsPlaying;
        if (_scene) return;
        Show(_dropping ? DropView
            : _open ? PageView()
            : _alert is not null ? AlertView
            : _peek && playing ? PeekView
            : playing && !HasDot(DotKind.Media) ? CompactView
            : IdleView);
        UpdateAway();
        UpdateBars();
        UpdateLyrics();
    }

    private void Show(FrameworkElement view)
    {
        if (_view == view) return;
        bool wasPage = _view is not null && IsPage(_view), isPage = IsPage(view);

        if (_view is { } old) Fade(old, 0, 70, 0);
        _view = view;
        Fade(view, 1, 130, 30);
        Grow(view);
        if (wasPage != isPage) Fade(Header, isPage ? 1 : 0, isPage ? 130 : 70, isPage ? 30 : 0);

        AimAt(view);
        UpdateLook();
    }

    private bool IsPage(FrameworkElement view) =>
        view == PlayerView || view == TodayView || view == CalendarView || view == MonthView || view == TimerView || view == ShelfView || view == ControlsView || view == SystemView || view == UsageView;

    private void AimAt(FrameworkElement view)
    {
        var shape = _shapes[view];
        bool swell = _hover && !_open;
        double taller = swell ? 2 : 0;
        _width.Target = shape.Width + (swell ? 10 : 0);
        _height.Target = shape.Height + taller;
        _radius.Target = shape.Radius + taller / 2;
        AimDots(view);
        Animate();
    }

    private static void Fade(UIElement element, double to, int milliseconds, int delay)
    {
        element.IsHitTestVisible = to > 0;
        if (to > 0) element.Visibility = Visibility.Visible;
        var fade = new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds)) { BeginTime = TimeSpan.FromMilliseconds(delay) };
        // Hidden views cost nothing to draw. Skipped if it was shown again meanwhile.
        if (to == 0) fade.Completed += (_, _) => { if (!element.IsHitTestVisible) element.Visibility = Visibility.Hidden; };
        element.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>New content swells into place along with the pill.</summary>
    private static void Grow(UIElement element)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var grow = new DoubleAnimation(0.88, 1, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        element.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        element.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    // ---- Shape animation ----------------------------------------------------

    private void Animate()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            // "Animation effects" is off in Windows settings.
            _width.Snap();
            _height.Snap();
            _radius.Snap();
            _slide.Snap();
            _drop.Snap();
            _dots.Snap();
            ApplyShape();
            return;
        }
        if (_animating) return;
        _animating = true;
        KeepContent();
        _lastFrame = TimeSpan.Zero;
        _frameAt = Environment.TickCount64;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double seconds = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        _frameAt = Environment.TickCount64;

        seconds = Math.Min(seconds, 0.05);
        _width.Advance(seconds);
        _height.Advance(seconds);
        _radius.Advance(seconds);
        _slide.Advance(seconds);
        _drop.Advance(seconds);
        _leftover.Advance(seconds, 0.01);
        _dots.Advance(seconds, 0.004);
        ApplyShape();

        if (_width.Settled && _height.Settled && _radius.Settled && _slide.Settled && _drop.Settled && _leftover.Value == 0 && _dots.Value == _dots.Target)
        {
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
            KeepContent();
        }
    }

    private void ApplyShape()
    {
        if (_loose)
        {
            ApplyLooseShape();
            if (_loose) return;
        }
        double w = Math.Max(1, _width.Value), h = Math.Max(1, _height.Value);
        double top = IslandShape.TopGap(_settings.Design) + _slide.Value;
        var shape = IslandShape.Build(_settings.Design, new Rect((Stage.Width - w) / 2, top, w, h), _radius.Value);
        Pill.Clip = Backdrop.Shape = shape;
        Body.Draw(shape, _fill, _outline);
        _viewsShift.Y = _slide.Value;
        PlaceDots(w, h, top);
        if (_volumeLevel.Shown || _brightnessLevel.Shown) PlaceLevels();
    }

    // ---- App ----------------------------------------------------------------

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    internal void OpenSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this, _settings);
            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; Tidy.Soon(); };
            _settingsWindow.Show();
        }
        _settingsWindow.Activate();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => Close();
}
