using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.Networking.Connectivity;

namespace Divi;

/// <summary>
/// What is on the taskbar, in four looks. Start, network, sound and notifications open the parts
/// of Windows they always did, with the keys a keyboard has for them.
/// </summary>
public sealed partial class TaskbarWindow
{
    private const byte A = 0x41, N = 0x4E, D = 0x44, V = 0x56;

    private readonly List<(Smooth Room, AppButton Button)> _buttons = [];
    private readonly HashSet<IntPtr> _calling = [];
    private IntPtr _front;
    private ContextMenu? _menu;
    private Button? _caret;
    private Border? _corner;
    private bool _namesFit = true;
    private int _openCount = -1;

    private StackPanel _bar = new(), _apps = new();
    private Segment? _musicIsland;
    private Grid _music = new();
    private Border _cover = new();
    private Icon _pause = new(), _sound = new(), _network = new();
    private BarBattery _battery = new(BatteryStyle.Outside);
    private Button _batteryButton = new();
    private long _batteryReadAt;
    private (int Percent, bool PluggedIn)? _demoBattery = (76, false);
    private TextBlock _time = new();
    private TextBlock? _date, _song, _artist, _weekday, _day;
    private StackPanel? _today;
    private Button? _clock;
    private Button _start = new(), _bell = new(), _clip = new();

    private void Build()
    {
        _previews?.Leave(now: true);
        var look = _settings.TaskbarLook;
        _buttons.Clear();
        _musicIsland = null;
        _date = _song = _artist = _weekday = _day = null;
        _today = null;
        _clock = null;

        bool full = Full, isGlass = look == TaskbarLook.Glass && !full;
        var background = _settings.TaskbarBackground;
        var fill = Fill(_settings);
        Brush edge = isGlass ? new LinearGradientBrush(Tint(0x78, 0xFFFFFF), Tint(0x28, 0xFFFFFF), 90) : new SolidColorBrush(Tint(full ? (byte)0x30 : (byte)0x50, 0xFFFFFF));
        edge.Freeze();
        // The strip with nothing behind it has no line: it would float on its own over the wallpaper.
        var outline = _settings.Outline && !(full && background == TaskbarBackground.Transparent) ? new Pen(edge, _settings.OutlineWidth) : null;
        outline?.Freeze();

        _apps = Row();
        var apps = Row(_start = Press(new Icon("squares-four", 33), 50, "Start", () => OpenBox(BoxKind.Start, () => Keys(WinKey))), SearchButton(), _apps);
        var music = new Smooth { Child = _music = Music(look) };
        _network = new Icon("wifi-high", 20);
        _sound = new Icon("speaker-high", 20);
        var caret = new Icon("caret-right", 14) { RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new RotateTransform(-90) };
        // Network and sound are two buttons side by side, so only the one under the mouse lights up.
        // Both open the same Quick Settings of Windows, as they always did.
        _caret = Press(caret, 32, "Hidden icons", () => OpenBox(BoxKind.Hidden, HiddenIcons));
        _battery = new BarBattery(_settings.TaskbarBatteryStyle);
        _batteryButton = Press(_battery, double.NaN, "Battery", () => OpenBox(BoxKind.Quick, () => Keys(WinKey, A)));
        _batteryButton.Padding = new(0);
        _batteryButton.Margin = new(5, 0, 3, 0);
        _clip = Press(new Icon("clipboard", 20), 36, "Clipboard", () => OpenBox(BoxKind.Clipboard, () => Keys(WinKey, V)));
        var status = Row(_caret, _clip, Press(_network, 36, "Network", OpenNetwork), Press(_sound, 36, "Sound", OpenSound), _batteryButton);
        var bell = _bell = Press(new Icon("bell", 20), 40, "Notifications", OpenNotifications);

        _bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = _settings.TaskbarLeft ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Margin = new(_settings.TaskbarLeft ? Gap : 0, 0, 0, Attached ? 0 : Gap),
        };
        if (full)
        {
            // One strip across the screen. A vertical panel lets its only part take the whole width.
            _bar.Orientation = Orientation.Vertical;
            _bar.HorizontalAlignment = HorizontalAlignment.Stretch;
            _bar.Margin = new(0);
            var end = Row(music, status);
            if (look == TaskbarLook.Notch)
            {
                // The big time stays in the middle, the apps start at the left.
                _time = new TextBlock { FontSize = 24, FontWeight = FontWeights.Bold };
                status.Children.Add(bell);
                Add(new Spread { Children = { apps, (_clock = Press(_time, double.NaN, "Calendar", OpenCalendar)), end } }, new(10, 0, 18, 0), full: true);
            }
            else
            {
                status.Children.Add(Clock());
                status.Children.Add(bell);
                bool left = _settings.TaskbarLeft;
                Add(new Spread { Children = { left ? apps : new Border(), left ? new Border() : apps, end } }, new(10, 0, 18, 0), full: true);
            }
        }
        else if (look == TaskbarLook.Notch)
        {
            _time = new TextBlock { FontSize = 27, FontWeight = FontWeights.Bold };
            _today = Words(out _weekday, out _day);
            _today.Margin = new(6, 0, 12, 0);
            status.Children.Add(bell);
            // Apps, music, time: each only as wide as it needs. The room around a part is its own, so it goes when the part does.
            _music.Margin = new(16, 0, 0, 0);
            _clock = Press(_time, double.NaN, "Calendar", OpenCalendar);
            _clock.Margin = new(12, 0, 10, 0);
            Add(Row(apps, music, _clock, _today, status), new(18, 0, 16, 0));
        }
        else
        {
            status.Children.Add(Clock());
            status.Children.Add(bell);
            if (look == TaskbarLook.Trio)
            {
                Add(apps, new(12, 0, 12, 0));
                _musicIsland = Add(music, new(13, 0, 10, 0));
                Add(status, new(12, 0, 12, 0));
                foreach (FrameworkElement part in _bar.Children) part.Margin = new(6, 0, 6, 0);
            }
            else
            {
                var line = new Border { Width = 1, Height = 28, Margin = new(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Tint(0x38, 0xFFFFFF)) };
                Add(Row(apps, line, music, status), look == TaskbarLook.Facet ? new(20, 0, 18, 0) : new(14, 0, 14, 0));
            }
        }

        _stage.Children.Clear();
        _stage.Children.Add(_bar);
        _stage.Children.Add(_corner = Corner());
        UseGlass();
        ShowClipboard();

        ShowSong();
        ShowSound();
        ShowTime();
        ShowBattery();

        Segment Add(UIElement content, Thickness room, bool full = false)
        {
            var segment = new Segment(look, fill, outline, room, content, full, shadow: full && background == TaskbarBackground.Transparent) { Height = Body };
            _bar.Children.Add(segment);
            return segment;
        }
    }

    /// <summary>What the bar is painted with. Icons and words are never see-through.</summary>
    internal static Brush Fill(Settings settings)
    {
        double clear = SeeThrough(settings);
        Brush fill = settings.TaskbarFull
            ? settings.TaskbarBackground switch
            {
                TaskbarBackground.Opaque => new SolidColorBrush(Tint(0xFF, 0x0E0E10)),
                TaskbarBackground.Translucent => new SolidColorBrush(Coloured(clear, clear, 0x0A0E12)),
                _ => Brushes.Transparent,
            }
            : settings.TaskbarLook == TaskbarLook.Glass ? new LinearGradientBrush(Coloured(clear, clear * 1.1, 0x101820), Coloured(clear, clear * 0.9, 0x060C10), 90) // A little lighter at the top.
            : new SolidColorBrush(Coloured(clear, clear, 0));
        if (fill.CanFreeze) fill.Freeze();
        return fill;

        // Black at one end of the slider, and more and more of the wallpaper's colour to the other.
        static Color Coloured(double clear, double gone, int plain) => BarPaint.WithAlpha(BarPaint.Base(clear, Tint(0xFF, plain)), 1 - gone);
    }

    /// <summary>How much shows through the bar: what was chosen, or else what this look has by itself.</summary>
    internal static double SeeThrough(Settings settings) => settings switch
    {
        { TaskbarFull: true, TaskbarBackground: TaskbarBackground.Opaque } => 0,
        { TaskbarFull: true, TaskbarBackground: TaskbarBackground.Transparent } => 1,
        { TaskbarTransparency: { } chosen } => chosen,
        { TaskbarFull: true } => Windows10.Here ? 0.18 : Settings.MaxTransparency,
        { TaskbarLook: TaskbarLook.Glass } => Windows10.Here ? 0.2 : Settings.MaxTransparency,
        _ => 0,
    };

    private void Repaint()
    {
        var fill = Fill(_settings);
        foreach (var segment in _bar.Children.OfType<Segment>()) segment.Paint(fill);
    }

    private static Color Tint(byte alpha, int rgb) => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static StackPanel Row(params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var part in parts) row.Children.Add(part);
        return row;
    }

    /// <param name="lights">Lights already placed in the face. Without them, one comes right behind it.</param>
    private static Button Press(UIElement face, double width, string name, Action click, List<UIElement>? lights = null)
    {
        if (lights is null) face = BarButtons.Lit((FrameworkElement)face, lights = []);
        var button = new Button { Style = BarButtons.Plain, Content = face, Width = width, Height = 48, Foreground = Brushes.White, ToolTip = name, VerticalAlignment = VerticalAlignment.Center };
        BarButtons.Glow(button, face, lights);
        AutomationProperties.SetName(button, name);
        ToolTipService.SetPlacement(button, PlacementMode.Top);
        button.Click += (_, _) => click();
        return button;
    }

    private Button SearchButton()
    {
        var button = Press(new Icon("magnifying-glass", 27), 46, "Search", () => OpenBox(BoxKind.Search, OpenSearch));
        button.MouseEnter += (_, _) => WatchSearch(button);
        button.PreviewMouseLeftButtonDown += (_, _) => _searchWasOpen = Environment.TickCount64 - _searchSeenAt < 300;
        return button;
    }

    private Button Clock()
    {
        var words = Words(out _time, out _date);
        _time.FontSize = 15;
        _time.FontWeight = FontWeights.Bold;
        _time.TextAlignment = _date.TextAlignment = TextAlignment.Center;
        var button = Press(words, double.NaN, "Calendar", OpenCalendar);
        button.Margin = new(7, 0, 6, 0);
        return _clock = button;
    }

    private static StackPanel Words(out TextBlock top, out TextBlock bottom)
    {
        top = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
        bottom = new TextBlock { FontSize = 12, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Tint(0xC4, 0xFFFFFF)) };
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { top, bottom } };
    }

    private Grid Music(TaskbarLook look)
    {
        _cover = new Border { Width = 38, Height = 38, CornerRadius = new(look switch { TaskbarLook.Trio => 19, TaskbarLook.Facet => 0, _ => 9 }) };
        if (look == TaskbarLook.Facet) _cover.Clip = Geometry.Parse("M9,0 L29,0 38,9 38,29 29,38 9,38 0,29 0,9Z");
        var song = Row(_cover);
        if (look is TaskbarLook.Trio or TaskbarLook.Notch)
        {
            var words = Words(out _song, out _artist);
            words.Margin = new(12, 0, 0, 0);
            song.Children.Add(words);
        }
        // The cover and the names open the island's music page.
        var open = Press(song, double.NaN, "Open music", () => OpenMusic?.Invoke());
        open.Height = double.NaN;
        var row = Row(open);
        row.Children.Add(Press(_pause = new Icon("pause", 18), 42, "Play or pause", () => _ = _media.PlayPause()));
        return new Grid { Children = { row } };
    }

    // ---- Keeping it up to date ----------------------------------------------

    private void ShowSong()
    {
        var track = _settings.Music && _settings.TaskbarMusic ? _media.Track : null;
        _music.Visibility = track is null ? Visibility.Collapsed : Visibility.Visible;
        if (_musicIsland is not null) _musicIsland.Visibility = _music.Visibility;
        if (_today is not null) _today.Visibility = track is null && _settings.TaskbarDate ? Visibility.Visible : Visibility.Collapsed;
        if (track is null) return;

        _pause.Kind = _media.IsPlaying ? "pause" : "play";
        if (_song is not null) _song.Text = track.Title;
        if (_artist is not null) (_artist.Text, _artist.Visibility) = (track.Artist, track.Artist == "" ? Visibility.Collapsed : Visibility.Visible);
        if (ReferenceEquals(_cover.Tag, track)) return;
        _cover.Tag = track;
        _cover.Background = track.Art is { } art ? CoverArt.Brush(art) : new SolidColorBrush(Tint(0x30, 0xFFFFFF));
        _cover.Child = track.Art is null ? new Icon("music-notes", 20) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null;
    }

    private void ShowSound()
    {
        if (!_demo) _sound.Kind = _audio.Muted ? "speaker-slash" : _audio.Volume < 0.005 ? "speaker-none" : _audio.Volume < 0.5 ? "speaker-low" : "speaker-high";
    }

    /// <summary>The battery's level, or no battery at all on a PC without one or with it switched off.</summary>
    private void ShowBattery()
    {
        if (_closing) return;
        _batteryReadAt = Environment.TickCount64;
        var battery = _demo ? _demoBattery : SystemInfo.Battery();
        bool shown = _settings.TaskbarBattery && battery is not null;
        _batteryButton.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;
        var (percent, plugged) = battery!.Value;
        bool charging = plugged && percent < 100;
        _battery.Kind = _settings.TaskbarBatteryStyle;
        _battery.Show(percent, charging);
        _batteryButton.ToolTip = $"Battery {percent}%" + (charging ? ", charging" : plugged ? ", plugged in" : "");
    }

    private void ShowNetwork()
    {
        if (_closing || _demo) return;
        try
        {
            var link = NetworkInformation.GetInternetConnectionProfile();
            _network.Kind = link is null ? "wifi-slash" : link.IsWlanConnectionProfile ? "wifi-high" : "globe";
        }
        catch (Exception) { /* Keeps the last picture. */ }
    }

    private void ShowTime()
    {
        var now = _demo ? new DateTime(2026, 12, 17, 10, 10, 0) : DateTime.Now;
        string form = (_settings.Clock24 ? "HH:mm" : "h:mm") + (_settings.TaskbarSeconds ? ":ss" : "") + (_settings.Clock24 || _settings.TaskbarLook == TaskbarLook.Notch ? "" : " tt");
        Set(_time, now.ToString(form, CultureInfo.InvariantCulture));
        Set(_date, now.ToString("d MMM"));
        Set(_weekday, now.ToString("dddd"));
        Set(_day, now.ToString("d MMMM"));

        // The time and the date can each be switched off. With neither, the clock goes away.
        bool time = _settings.TaskbarTime, date = _settings.TaskbarDate && _date is not null;
        _time.Visibility = time ? Visibility.Visible : Visibility.Collapsed;
        if (_date is not null) _date.Visibility = date ? Visibility.Visible : Visibility.Collapsed;
        if (_clock is not null) _clock.Visibility = time || date ? Visibility.Visible : Visibility.Collapsed;

        static void Set(TextBlock? words, string text)
        {
            if (words is not null && words.Text != text) words.Text = text;
        }
    }

    // ---- Apps ---------------------------------------------------------------

    private void ReadApps()
    {
        if (_closing || _demo || _dragging is not null) return;
        var pins = _settings.TaskbarPins ?? [];
        var apps = OpenApps.Read(pins, _settings.TaskbarPrograms);
        if (OpenApps.Learn(apps) is var (pin, program))
        {
            // Remembered for good, but only for what is still pinned.
            _settings.TaskbarPrograms = new((_settings.TaskbarPrograms ?? []).Where(p => p.Key != pin && pins.Contains(p.Key))) { [pin] = program };
            apps = OpenApps.Read(pins, _settings.TaskbarPrograms);
        }
        ShowApps(apps, Native.GetForegroundWindow());
    }

    private void ShowApps(List<BarApp> apps, IntPtr front)
    {
        // While a menu of the bar itself is open, the app before it still counts as the one in front.
        if (_demo || !AppWatch.OwnedByDivi(front) || apps.Any(a => a.Windows.Any(w => w.Handle == front))) _front = front;
        _calling.Remove(_front);
        var open = apps.SelectMany(a => a.Windows, (_, w) => w.Handle).ToHashSet();
        _seen.RemoveAll(w => !open.Contains(w));
        _seen.AddRange(open.Where(w => !_seen.Contains(w)).Reverse()); // Windows names the one used last first.

        bool first = _buttons.Count == 0;
        foreach (var gone in _buttons.Where(b => apps.All(a => a.Key != b.Button.Entry.Key)).ToList())
        {
            _buttons.Remove(gone);
            var from = _apps;
            gone.Room.Leave(() => from.Children.Remove(gone.Room));
        }
        for (int i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            int at = _buttons.FindIndex(b => b.Button.Entry.Key == app.Key);
            if (at < 0)
            {
                // Pinned apps in their order, then open ones in the order they came.
                at = app.Pin is null ? _buttons.Count : Math.Min(i, _buttons.Count);
                var before = at < _buttons.Count ? _buttons[at].Room : null;
                var button = new AppButton(app, _settings.TaskbarLook, Body);
                button.Clicked += b => { _previews?.Leave(); Use(b); };
                button.MiddleClicked += b => { _previews?.Leave(); PastPanel(IntPtr.Zero, _ => OpenApps.Launch(b.Entry)); };
                button.MenuWanted += b => { _previews?.Leave(now: true); AppMenu(b); };
                button.DragStarted += b => { _previews?.Leave(now: true); StartDrag(b); };
                button.MouseEnter += (_, _) => { if (CanPreview) Previews.Point(button); };
                button.MouseLeave += (_, _) => _previews?.Away(button);
                button.ShowTip(!_settings.TaskbarPreviews);
                button.Dragged += Drag;
                button.Dropped += EndDrag;
                var room = new Smooth(grow: !first) { Child = button };
                _buttons.Insert(at, (room, button));
                _apps.Children.Insert(before is null ? _apps.Children.Count : _apps.Children.IndexOf(before), room);
            }
            _buttons[at].Button.Show(app, app.Windows.Any(w => w.Handle == _front), _settings.TaskbarFlash && app.Windows.Any(w => _calling.Contains(w.Handle)));
        }

        // Names get another chance whenever the number of open apps changes.
        int count = apps.Count(a => a.Windows.Count > 0);
        if (count != _openCount) (_openCount, _namesFit) = (count, true);
        ShowNames();
        _previews?.Refresh(_buttons.Select(b => b.Button));
    }

    private void ShowNames()
    {
        foreach (var (_, button) in _buttons) button.ShowName(_settings.TaskbarNames && _namesFit);
    }

    /// <summary>A thin strip in the far right corner of the screen that shows the desktop.</summary>
    private Border Corner()
    {
        var line = new Border { Width = 1.5, Height = 26, Background = new SolidColorBrush(Tint(0x90, 0xFFFFFF)), Opacity = 0, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        var corner = new Border
        {
            Width = 12, Height = Body, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Tint(0x01, 0xFFFFFF)), Child = line, ToolTip = "Show desktop",
            Visibility = _settings.TaskbarShowDesktop ? Visibility.Visible : Visibility.Collapsed,
        };
        AutomationProperties.SetName(corner, "Show desktop");
        ToolTipService.SetPlacement(corner, PlacementMode.Top);
        corner.MouseEnter += (_, _) => line.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        corner.MouseLeave += (_, _) => line.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        corner.MouseLeftButtonUp += (_, _) => Keys(WinKey, D);
        return corner;
    }

    // ---- Moving apps by dragging ---------------------------------------------

    private AppButton? _dragging;
    private double _grab;

    private Smooth RoomOf(AppButton button) => _buttons.First(b => b.Button == button).Room;

    private void StartDrag(AppButton button)
    {
        var room = RoomOf(button);
        _dragging = button;
        _grab = Mouse.GetPosition(_apps).X - LayoutInformation.GetLayoutSlot(room).X;
        room.RenderTransform = new TranslateTransform();
        Panel.SetZIndex(room, 10);
    }

    private void Drag(AppButton button)
    {
        if (_dragging != button) return;
        var room = RoomOf(button);
        double pointer = Mouse.GetPosition(_apps).X, left = pointer - _grab;
        double first = LayoutInformation.GetLayoutSlot(_buttons[0].Room).X;
        double last = LayoutInformation.GetLayoutSlot(_buttons[^1].Room).X;
        left = Math.Clamp(left, first, last);

        // The place whose middle the mouse has passed.
        int from = _buttons.FindIndex(b => b.Button == button), to = 0;
        double middle = pointer;
        for (int i = 0; i < _buttons.Count; i++)
        {
            if (i == from) continue;
            var slot = LayoutInformation.GetLayoutSlot(_buttons[i].Room);
            if (slot.X + slot.Width / 2 < middle) to++;
        }
        if (to != from) MoveRoom(from, to);
        ((TranslateTransform)room.RenderTransform).X = left - LayoutInformation.GetLayoutSlot(room).X;
    }

    /// <summary>Moves one app to another place. The others glide over to make room.</summary>
    private void MoveRoom(int from, int to)
    {
        var before = _buttons.ToDictionary(b => b.Room, b => LayoutInformation.GetLayoutSlot(b.Room).X + ((b.Room.RenderTransform as TranslateTransform)?.X ?? 0));
        var moving = _buttons[from];
        _buttons.RemoveAt(from);
        _buttons.Insert(to, moving);
        _apps.Children.Remove(moving.Room);
        int at = to + 1 < _buttons.Count ? _apps.Children.IndexOf(_buttons[to + 1].Room) : _apps.Children.Count;
        _apps.Children.Insert(at, moving.Room);
        _apps.UpdateLayout();
        foreach (var (room, button) in _buttons)
        {
            if (button == moving.Button) continue;
            double shift = before[room] - LayoutInformation.GetLayoutSlot(room).X;
            var glide = new TranslateTransform(shift, 0);
            room.RenderTransform = glide;
            glide.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        }
    }

    /// <summary>Lets go: the app settles in its new place, which is kept. An app that was only open gets pinned there.</summary>
    private void EndDrag(AppButton button)
    {
        if (_dragging != button) return;
        _dragging = null;
        var room = RoomOf(button);
        Panel.SetZIndex(room, 0);
        if (room.RenderTransform is TranslateTransform shift)
            shift.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });

        var pins = new List<string>();
        foreach (var (_, each) in _buttons)
        {
            if (each.Entry.Pin is { } pin) pins.Add(pin);
            else if (each == button && each.Entry.Windows.Count > 0)
            {
                string newPin = OpenApps.PinFor(each.Entry);
                if (pins.Contains(newPin) || (_settings.TaskbarPins ?? []).Contains(newPin)) continue;
                each.Pinned(newPin);
                pins.Add(newPin);
            }
        }
        // Pins that are not on the bar, such as an app that is not installed now, stay where they were.
        var old = _settings.TaskbarPins ?? [];
        pins.AddRange(old.Where(p => !pins.Contains(p) && _buttons.All(b => b.Button.Entry.Pin != p)));
        if (old.SequenceEqual(pins)) return;
        _settings.TaskbarPins = pins;
    }

    // ---- Pictures of the windows ---------------------------------------------

    private WindowPreviews? _previews;
    private WindowPreviews Previews => _previews ??= new(
        () => ((FrameworkElement)_bar.Children[^1]).PointToScreen(new(0, 0)).Y / VisualTreeHelper.GetDpi(this).DpiScaleY,
        _seen.IndexOf, UseWindow);
    private readonly List<IntPtr> _seen = []; // Open windows in the order they came.
    /// <summary>Not while Start or Search is open: they lie over the pictures, seen or not, and would get the click.</summary>
    private bool CanPreview => _settings.TaskbarPreviews && !_closing && _dragging is null && _menu?.IsOpen != true && _slide.Target == 0 && !WindowsSearch.PanelInFront;

    /// <summary>A click on the picture of one window goes to that window.</summary>
    private void UseWindow(AppButton button, IntPtr window) => PastPanel(window, _ =>
    {
        if (!OpenApps.IsAway(window) || _settings.WindowAnimation == WindowAnimation.Off || !LightMode.Moves || !MoveWindow(button, window, opening: true)) OpenApps.Activate(window);
        _soon.Start();
    });

    private void Use(AppButton button) => PastPanel(button.Entry.Windows.Count > 0 ? button.Entry.Windows[0].Handle : IntPtr.Zero, front =>
    {
        if (!Animate(button, front)) OpenApps.Switch(button.Entry, front);
        _soon.Start();
    });

    private (IntPtr Window, Action<IntPtr> Work)? _afterPanel;
    private int _holding;

    /// <summary>
    /// While Start, Search or another panel is in front, Windows doesn't let an app come forward. The panel closes first,
    /// then the click does its work. Clicked again meanwhile, the last click counts.
    /// </summary>
    /// <param name="window">The window the click leads to, none for an app that isn't open.</param>
    /// <param name="work">Gets the window in front. After a panel that is none, so the app used before it comes back and isn't put away.</param>
    private async void PastPanel(IntPtr window, Action<IntPtr> work)
    {
        _holding++;
        if (_afterPanel is not null) { _afterPanel = (window, work); return; }
        if (!WindowsSearch.PanelInFront) { work(Native.GetForegroundWindow()); return; }
        _afterPanel = (window, work);
        var before = _lastApp;
        try
        {
            await Task.Run(() => WindowsSearch.Close(window != IntPtr.Zero && !OpenApps.IsAway(window) ? window : _handle));
            // Windows is between two windows for a moment, before it goes back to the app used last.
            for (int i = 0; i < 15 && (Native.GetForegroundWindow() == IntPtr.Zero || WindowsSearch.PanelInFront); i++) await Task.Delay(20);
        }
        finally { ((window, work), _afterPanel) = (_afterPanel.Value, null); }
        if (_closing) return;
        work(IntPtr.Zero);
        if (window != IntPtr.Zero) await Hold(window, before);
    }

    /// <summary>
    /// The end of a panel brings the app used before it back to the front, sometimes only after the click has done its work.
    /// The chosen window then comes forward again. Anything else that comes to the front was the user's wish and stays.
    /// </summary>
    private async Task Hold(IntPtr window, IntPtr before)
    {
        int mine = _holding;
        for (long end = Environment.TickCount64 + 1000; Environment.TickCount64 < end && mine == _holding && !_closing;)
        {
            await Task.Delay(30);
            var front = Native.GetForegroundWindow();
            if (front == window || OpenApps.IsAway(window)) continue; // There, or still on its way out of its icon.
            if (front != IntPtr.Zero && front != before && front != _handle && !WindowsSearch.PanelInFront) return;
            OpenApps.Activate(window);
        }
    }

    private WindowAnimator? _animator;
#if DEBUG
    internal bool DemoAnimates;
    internal WindowAnimator? AnimatorNow => _animator;
    internal void ClickFirst() => Use(_buttons[0].Button);
    /// <summary>Moves a made-up window with a button that is no longer on the bar.</summary>
    internal async Task<string> ClickStale(Action rebuild)
    {
        var old = _buttons.Count > 0 ? _buttons[0].Button : new AppButton(new("example", null, "Example", "", []), _settings.TaskbarLook, 56);
        rebuild();
        await Task.Delay(400);
        if (PresentationSource.FromVisual(old) is not null) return "still there";
        return MoveWindow(old, new IntPtr(1), opening: true) ? "moved" : "ok";
    }
#else
    private const bool DemoAnimates = false;
#endif

    private void PrepareAnimator()
    {
        if (LightMode.Now) { _animator?.Dispose(); _animator = null; return; } // Windows' own way takes less.
        if (_animator is not null || _demo && !DemoAnimates || _closing || _settings.WindowAnimation == WindowAnimation.Off) return;
        _animator = new();
        _animator.Landed += (window, style) => Dispatcher.BeginInvoke(() =>
        {
            if (_buttons.Find(b => b.Button.Entry.Windows.Any(w => w.Handle == window)).Button is { } button) button.Catch(style);
        });
    }

    /// <summary>Does the same as <see cref="OpenApps.Switch"/>, for a click that puts a window away or brings one back.</summary>
    /// <returns>False when there is nothing to animate.</returns>
    private bool Animate(AppButton button, IntPtr front)
    {
        var windows = button.Entry.Windows;
        if (windows.Count == 0 || _settings.WindowAnimation == WindowAnimation.Off || !LightMode.Moves) return false;
        PrepareAnimator();
        if (_animator is null) return false;
        if (windows.FirstOrDefault(w => _animator.IsMoving(w.Handle)) is { } moving) { _animator.Turn(moving.Handle); return true; }

        bool isFront = windows.Any(w => w.Handle == front);
        var window = !isFront ? windows[0].Handle : windows.Count == 1 ? front : windows[^1].Handle;
        bool opening = window != front;
        if (opening && !OpenApps.IsAway(window)) return false; // Only behind other windows.
        return MoveWindow(button, window, opening);
    }

    /// <summary>Into its icon or out of it, with the chosen animation.</summary>
    private bool MoveWindow(AppButton button, IntPtr window, bool opening)
    {
        PrepareAnimator();
        if (_animator is null) return false;
        if (_animator.IsMoving(window)) { _animator.Turn(window); return true; }
        if (PresentationSource.FromVisual(button) is null)
        {
            // The bar was built anew since the click: the app has another button now, or none at all.
            if (_buttons.Find(b => b.Button.Entry.Windows.Any(w => w.Handle == window)).Button is not { } now || PresentationSource.FromVisual(now) is null) return false;
            button = now;
        }
        var (icon, label) = button.ForAnimation();
        var (pixels, width) = WindowAnimator.Label(label, button.Entry.Name);
        double top = ((FrameworkElement)_bar.Children[0]).PointToScreen(new(0, 0)).Y;
        _animator.Start(new(window, _settings.WindowAnimation, icon, pixels, width, (int)top), opening);
        return true;
    }

    // ---- Menus --------------------------------------------------------------

    private void AppMenu(AppButton button)
    {
        var app = button.Entry;
        var pins = _settings.TaskbarPins ?? [];
        var menu = NewMenu();
        foreach (var window in app.Windows.Take(12))
            Item(menu, window.Title.Length > 48 ? window.Title[..47] + "…" : window.Title, () => OpenApps.Activate(window.Handle));
        if (app.Windows.Count > 0) menu.Items.Add(new Separator());

        Item(menu, app.Windows.Count > 0 ? "Open another" : "Open", () => OpenApps.Launch(app));
        if (app.Pin is { } pin)
        {
            int at = pins.IndexOf(pin);
            if (at > 0) Item(menu, "Move left", () => Move(pin, -1));
            if (at < pins.Count - 1) Item(menu, "Move right", () => Move(pin, 1));
            Item(menu, "Unpin", () => _settings.TaskbarPins = pins.Where(p => p != pin).ToList());
        }
        else Item(menu, "Pin to the bar", () => _settings.TaskbarPins = [.. pins, OpenApps.PinFor(app)]);
        if (app.Windows.Count > 0) Item(menu, app.Windows.Count == 1 ? "Close" : "Close all windows", () => OpenApps.Close(app));
        if (OpenApps.CanEnd(app)) Item(menu, "End task", async () =>
        {
            if (await OpenApps.End(app) || _closing) return;
            var told = NewMenu();
            told.Items.Add(new MenuItem { Header = new TextBlock { Text = $"Windows doesn't let Divi end {app.Name}" }, IsEnabled = false });
            Open(told);
        });
        Open(menu);
    }

    private void Move(string pin, int by)
    {
        var pins = _settings.TaskbarPins!.ToList();
        int at = pins.IndexOf(pin), to = at + by;
        if (at < 0 || to < 0 || to >= pins.Count) return;
        (pins[at], pins[to]) = (pins[to], pins[at]);
        _buttons.Clear(); // Laid out anew, because their places changed.
        _apps.Children.Clear();
        _settings.TaskbarPins = pins;
    }

    private void BarMenu()
    {
        if (_demo) return;
        var menu = NewMenu();
        Item(menu, "Task Manager", () => OpenApps.Start("taskmgr.exe"));
        Item(menu, "Divi settings", _openSettings);
        menu.Items.Add(new Separator());
        Item(menu, _settings.DiviBoxes ? "Use Windows' own boxes" : "Use Divi's boxes", () => _settings.DiviBoxes = !_settings.DiviBoxes);
        menu.Items.Add(new Separator());
        Item(menu, "Use the Windows taskbar", () => _settings.Taskbar = false);
        Open(menu);
    }

    private ContextMenu NewMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = _stage };
        MenuLook.Dress(menu, _settings);
        _menu = menu;
        return menu;
    }

    /// <summary>
    /// The bar takes focus first, so the menu can close when you click elsewhere. Giving the
    /// menu's own window focus after it opened took focus out of the menu, which closed it at once.
    /// </summary>
    private void Open(ContextMenu menu)
    {
        Native.SetForegroundWindow(_handle);
        menu.IsOpen = true;
    }

    private static void Item(ContextMenu menu, string text, Action click)
    {
        var item = new MenuItem { Header = new TextBlock { Text = text } }; // As it is: an underscore is no shortcut here.
        item.Click += (_, _) => click();
        menu.Items.Add(item);
    }

#if DEBUG
    internal WindowPreviews? PreviewsNow => _previews;
    internal List<AppButton> ButtonsNow => [.. _buttons.Select(b => b.Button)];

    /// <summary>For test pictures: made-up apps with given pictures.</summary>
    internal void Demo(List<(BarApp App, ImageSource Picture)> apps, IntPtr front)
    {
        ShowApps(apps.Select(a => a.App).ToList(), front);
        foreach (var (_, button) in _buttons) button.ShowPicture(apps.First(a => a.App.Key == button.Entry.Key).Picture);
    }

    internal bool MenuOpen => _menu?.IsOpen == true;

    /// <summary>The whole bar and its parts from left to right as they are on the screen now, hidden parts left out.</summary>
    internal List<(string Name, double Left, double Right)> PartsNow
    {
        get
        {
            (string, FrameworkElement?)[] parts = [("bar", _bar), ("apps", _apps), ("music", _music), ("clock", _clock), ("date", _today), ("status", _caret?.Parent as FrameworkElement)];
            return [.. parts.Where(p => p.Item2 is { IsVisible: true, ActualWidth: > 0 }).Select(p =>
            {
                var box = p.Item2!.TransformToAncestor(this).TransformBounds(new(0, 0, p.Item2.ActualWidth, p.Item2.ActualHeight));
                return (p.Item1, box.Left, box.Right);
            })];
        }
    }

    internal IEnumerable<BarApp> AppsNow => _buttons.Select(b => b.Button.Entry);
#endif
}
