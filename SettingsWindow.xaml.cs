using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Divi;

/// <summary>The Divi app window. Switches and sliders are bound straight to <see cref="Settings"/>.</summary>
public partial class SettingsWindow : Window
{
    private static readonly (string Name, string Note)[] DesignInfo =
    [
        ("Floating", "A separate pill, just below the top of the screen."),
        ("Notch", "Attached to the roof of the screen, with curved shoulders."),
        ("Facet", "Attached to the roof, with clean angled edges."),
        ("Thread", "A fine line along the roof that opens when you click it. It also shows song and timer progress."),
    ];

    private static readonly (string Name, string Note)[] LookInfo =
    [
        ("Glass", "One floating bar of frosted glass, with the wallpaper showing through."),
        ("Trio", "Three black islands: apps, music, and the time."),
        ("Facet", "Rises from the bottom edge with cut corners, like the Facet island."),
        ("Notch", "Curved shoulders flow out of the bottom edge, with the time big in the middle."),
    ];

    /// <summary>What each version brought, newest first. Close versions share a card where the notes don't tell them apart.</summary>
    internal sealed record Release(string Version, string Date, string[] Changes)
    {
        public bool Current { get; init; }
    }

    private static readonly Release[] WhatsNew =
    [
        new("0.16.0", "23 Dec 2026",
        [
            "Divi tells you when a new version is out, and waits until your game is over",
            "Updates: look for a new version and install it with one click",
            "Reinstall the version you have, for when it was improved without a new number",
            "Go back to an older version",
        ]),
        new("0.15.7", "22 Dec 2026",
        [
            "Sharper song covers, most of all in the full-screen lyrics",
            "HD covers under Features: covers in high resolution when the player's own is small",
            "Full-screen lyrics: the cover's colours drift softly behind the words",
            "What's new is sorted by version",
        ]),
        new("0.15.6", "22 Dec 2026",
        [
            "The taskbar no longer gets stuck behind a game left open in the background",
            "A crash log to send along when something goes wrong",
        ]),
        new("0.15.5", "21 Dec 2026",
        [
            "Full-screen lyrics: the button under the lyrics buttons on the music page fills the screen",
            "The Windows key and search bring Divi's taskbar up over fullscreen apps and games",
            "The song time no longer jumps ahead after you resume a paused song",
            "Lighter: the mouse is checked less often while it rests",
        ]),
        new("0.15.4", "21 Dec 2026",
        [
            "Island: opens on hover if you like (quick, normal or slow), and can be always present",
            "Click the song cover on the taskbar for the music page",
            "Use only the taskbar by switching the island off, and choose whether the media player, time and date show",
            "The hidden icons open right above the arrow, with no flash",
        ]),
        new("0.15.2 – 0.15.3", "18 Dec 2026",
        [
            "Taskbar: a full width bar from edge to edge, opaque, translucent or transparent",
            "Softer glow, and Wi-Fi and sound light up on their own",
            "The battery right of the sound, in five styles to choose from under Taskbar",
        ]),
        new("0.15.1", "18 Dec 2026",
        [
            "The arrow opens hidden icons without the Windows taskbar, and right-click menus stay open",
            "Apps rise under the mouse and can be dragged to a new place",
            "Auto-hide, show desktop corner, names, size, seconds and more",
        ]),
        new("0.15.0", "18 Dec 2026",
        [
            "Divi's own taskbar, in four looks: Glass, Trio, Facet and Notch. Switch it on under Taskbar.",
        ]),
        new("0.14.1 – 0.14.2", "16 Dec 2026",
        [
            "The glow of a message reaches the edges of every island design",
            "Antigravity IDE and editors in other folders are found, and Codex limits come straight from Codex",
        ]),
        new("0.13 – 0.14", "16 Dec 2026",
        [
            "Click the big day in the calendar to see the whole month",
            "A step by step guide to connect Discord, under Integrations. Your Application ID stays hidden.",
            "Claude's 5-hour and weekly limits in percent on the usage page, next to Codex",
            "Claude's limits are asked for when you open the usage page, so they are up to date",
            "Switching Claude Code or Codex off under Integrations also takes it off the usage page",
            "In this window only the switch itself reacts to a click, not the whole row",
        ]),
        new("0.12", "16 Dec 2026",
        [
            "Japanese, Chinese, Thai, Greek and more lyrics in English letters too. The language button shows the original.",
            "Start with Windows opens Divi right after you sign in, without waiting for other apps",
        ]),
        new("0.11", "16 Dec 2026",
        [
            "Lyrics in English letters that move with the song. Click the quote marks on the music page.",
        ]),
        new("0.10", "16 Dec 2026",
        [
            "New music page: a big cover, with its colours moving softly behind it",
            "Claude, Codex, VS Code and Discord messages glow in the app's colour",
            "System and usage are dials now",
            "New controls page: your Wi-Fi network and Bluetooth device by name, with signal and battery",
            "New calendar: scroll through the days, with today in the middle",
            "Game launchers no longer make the island leave, and an island that got stuck puts itself back",
        ]),
        new("0.9", "15 Dec 2026",
        [
            "A usage page for Claude and Codex: tokens, limits and when they reset",
            "One page icon with an arrow on each side. After the last page comes the first again.",
        ]),
        new("0.8", "15 Dec 2026",
        [
            "Integrations are short and never show what was written: WhatsApp, Discord calls, Claude Code, Codex, VS Code and Antigravity",
            "USB alerts. Click one to open a drive.",
            "The time stays in the middle, also when the island is open",
        ]),
        new("0.7", "15 Dec 2026",
        [
            "The island pops off the roof to say something when a game or fullscreen app opens",
        ]),
        new("0.6", "15 Dec 2026",
        [
            "An icon next to the Windows clock",
        ]),
        new("0.5", "15 Dec 2026",
        [
            "Type a timer: click 00:00 and the digits roll in from the right",
            "12 or 24 hour clock",
            "With the Thread design, the side sliders are threads too",
        ]),
        new("0.4", "15 Dec 2026",
        [
            "Auto-hide can leave a thin edge of the island in view",
            "Side sliders take the island's design. They drop in from the top, or stand at the screen edges.",
        ]),
        new("0.3", "15 Dec 2026",
        [
            "Songs slide in and out when they change",
            "New icons, a soft glow on hover, and the island opens with a click",
        ]),
        new("First versions", "15 Dec 2026",
        [
            "Four island designs, transparency and a thin outline",
            "Brightness on the left and volume on the right",
            "Calendar, timer, control center and system pages. Scroll on the island to switch.",
            "Bars that follow the sound, and colours from the album art",
            "Charger, low battery and headphone alerts",
            "Auto-hide, hide during games, and start with Windows",
        ]),
    ];

    private readonly MainWindow _island;
    private readonly Settings _settings;
    private readonly bool _ready;

    public SettingsWindow(MainWindow island, Settings settings)
    {
        _island = island;
        _settings = settings;
        InitializeComponent();

        (PillSlider.Minimum, PillSlider.Maximum) = (Settings.MinPill, Settings.MaxPill);
        (TextSlider.Minimum, TextSlider.Maximum) = (Settings.MinText, Settings.MaxText);
        (ClearSlider.Minimum, ClearSlider.Maximum) = (0, Settings.MaxTransparency);
        DataContext = settings; // After the limits, so they can't cut a saved value short.

        foreach (var design in Enum.GetValues<IslandDesign>()) Designs.Items.Add(DesignCard(design));
        Designs.SelectedIndex = (int)settings.Design;
        foreach (var look in Enum.GetValues<TaskbarLook>()) Looks.Items.Add(LookCard(look));
        Looks.SelectedIndex = (int)settings.TaskbarLook;
        BesideChoice.IsChecked = !settings.SlidersAtEdges;
        Clock12Choice.IsChecked = !settings.Clock24;
        GoneChoice.IsChecked = !settings.HidePeek;
        MiddleChoice.IsChecked = !settings.TaskbarLeft;
        NoNamesChoice.IsChecked = !settings.TaskbarNames;
        (settings.TaskbarSize switch { TaskbarSize.Small => SmallChoice, TaskbarSize.Large => LargeChoice, _ => NormalChoice }).IsChecked = true;
        (settings.HoverWait switch { HoverWait.Quick => QuickChoice, HoverWait.Slow => SlowChoice, _ => NormalHoverChoice }).IsChecked = true;
        (settings.TaskbarBackground switch { TaskbarBackground.Opaque => OpaqueChoice, TaskbarBackground.Transparent => TransparentChoice, _ => TranslucentChoice }).IsChecked = true;
        AddBatteryChoices(settings.TaskbarBatteryStyle);
        settings.PropertyChanged += OnSetting;
        StartupBox.IsChecked = QuickControls.StartWithWindows;
        ShowLinks();
        VersionText.Text = $"Divi {typeof(App).Assembly.GetName().Version!.ToString(3)}";
        string running = typeof(App).Assembly.GetName().Version!.ToString(3);
        News.ItemsSource = WhatsNew.Select(r => r with { Current = r.Version == running }).ToArray();
        ShowNotes();
        StartUpdates();
        _ready = true;

        Closed += (_, _) =>
        {
            settings.PropertyChanged -= OnSetting;
            _island.KeepOpen(false);
        };
    }

    /// <summary>A little screen with the design drawn at its top edge.</summary>
    private static UIElement DesignCard(IslandDesign design)
    {
        const double width = 122, height = 62;
        double h = design == IslandDesign.Thread ? 6 : 17, w = design == IslandDesign.Thread ? 56 : 58;
        var box = new Rect((width - w) / 2, design == IslandDesign.Floating ? 7 : 0, w, h);
        var screen = new Grid
        {
            Width = width, Height = height, ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x6F, 0xA8, 0xCF), Color.FromRgb(0x3F, 0x66, 0x8F), 90),
            Clip = new RectangleGeometry(new Rect(0, 0, width, height), 7, 7),
            Children = { new System.Windows.Shapes.Path { Data = IslandShape.Build(design, box, h / 2), Fill = Brushes.Black } },
        };
        return new StackPanel
        {
            Margin = new Thickness(8, 10, 8, 9),
            Children = { screen, new TextBlock { Text = DesignInfo[(int)design].Name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) } },
        };
    }

    /// <summary>A little screen with the taskbar drawn at its bottom edge.</summary>
    private static UIElement LookCard(TaskbarLook look)
    {
        const double width = 122, height = 62, tall = 13;
        double top = (look is TaskbarLook.Facet or TaskbarLook.Notch ? height : height - 5) - tall;
        Rect[] boxes = look == TaskbarLook.Trio ? [new(12, top, 48, tall), new(63, top, 21, tall), new(87, top, 23, tall)] : [new(18, top, 86, tall)];
        var bar = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var box in boxes) bar.Children.Add(Segment.Outline(Segment.DesignOf(look), box));
        var dots = new GeometryGroup();
        for (int i = 0; i < 4; i++) dots.Children.Add(new EllipseGeometry(new Point(boxes[0].X + 10 + i * 9, top + tall / 2), 2.4, 2.4));

        bool glass = look == TaskbarLook.Glass;
        var screen = new Grid
        {
            Width = width, Height = height, ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x6F, 0xA8, 0xCF), Color.FromRgb(0x3F, 0x66, 0x8F), 90),
            Clip = new RectangleGeometry(new Rect(0, 0, width, height), 7, 7),
            Children =
            {
                new System.Windows.Shapes.Path
                {
                    Data = bar, StrokeThickness = 0.8,
                    Fill = glass ? new SolidColorBrush(Color.FromArgb(0x50, 0, 0x10, 0x18)) : Brushes.Black,
                    Stroke = glass ? new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)) : null,
                },
                new System.Windows.Shapes.Path { Data = dots, Fill = Brushes.White },
            },
        };
        return new StackPanel
        {
            Margin = new Thickness(8, 10, 8, 9),
            Children = { screen, new TextBlock { Text = LookInfo[(int)look].Name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) } },
        };
    }

    private void Hover_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready) _settings.HoverWait = sender == QuickChoice ? HoverWait.Quick : sender == SlowChoice ? HoverWait.Slow : HoverWait.Normal;
    }

    private void Size_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready) _settings.TaskbarSize = sender == SmallChoice ? TaskbarSize.Small : sender == LargeChoice ? TaskbarSize.Large : TaskbarSize.Normal;
    }

    private static readonly (BatteryStyle Style, string Name)[] BatteryNames =
    [
        (BatteryStyle.Outside, "Number outside"),
        (BatteryStyle.Inside, "Number inside"),
        (BatteryStyle.Ring, "Colour ring"),
        (BatteryStyle.RingNumber, "Ring with number"),
        (BatteryStyle.Pill, "Pill"),
    ];

    /// <summary>One choice per style, each with the style itself drawn at 76%.</summary>
    private void AddBatteryChoices(BatteryStyle chosen)
    {
        foreach (var (style, name) in BatteryNames)
        {
            var preview = new BarBattery(style);
            preview.Show(76, false);
            var face = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Border { Width = 70, Child = preview, Height = 30 }, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center } } };
            var choice = new RadioButton { Content = face, GroupName = "BatteryStyle", IsChecked = style == chosen, Tag = style, VerticalContentAlignment = VerticalAlignment.Center };
            choice.Checked += (_, _) => { if (_ready) _settings.TaskbarBatteryStyle = style; };
            BatteryChoices.Children.Add(choice);
        }
    }

    private void Background_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready) _settings.TaskbarBackground = sender == OpaqueChoice ? TaskbarBackground.Opaque : sender == TransparentChoice ? TaskbarBackground.Transparent : TaskbarBackground.Translucent;
    }

    private void Look_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && Looks.SelectedIndex >= 0) _settings.TaskbarLook = (TaskbarLook)Looks.SelectedIndex;
    }

    // ---- Integrations -------------------------------------------------------

    private static readonly Dictionary<string, string> LinkNotes = new()
    {
        ["claude"] = "When Claude has answered or its limit is reached, and its limits on the usage page",
        ["codex"] = "When Codex has answered or its limit is close, and its limits on the usage page",
        ["vscode"] = "When a task ends or fails, or a command took over 30 seconds",
        ["antigravity"] = "When a task ends or fails, or a command took over 30 seconds",
    };

    private void ShowLinks()
    {
        WhatsAppBox.IsChecked = _settings.WhatsApp;
        DiscordBox.IsChecked = _settings.Discord;
        WhatsAppBox.Tag = "Who sent a message, photo, video and so on. Click to open WhatsApp.";
        BuildDiscordGuide();
        _island.Discord.StateChanged += ShowDiscord;
        Closed += (_, _) => _island.Discord.StateChanged -= ShowDiscord;
        foreach (var box in new[] { ClaudeBox, CodexBox, VsCodeBox, AntigravityBox }) ShowLink(box, null);
    }

    private static void ShowLink(CheckBox box, string? problem)
    {
        var state = Connections.State(box.Uid);
        box.IsChecked = state == Link.On;
        box.IsEnabled = state is Link.On or Link.Off;
        box.Tag = problem ?? state switch
        {
            Link.NotInstalled => "Not found on this PC",
            Link.Taken => "Codex already tells another program when it finishes, so Divi leaves that alone",
            _ => LinkNotes[box.Uid],
        };
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        bool on = box.IsChecked == true;
        box.IsEnabled = false;
        box.Tag = on ? "Connecting…" : "Disconnecting…";
        ShowLink(box, await Connections.Set(box.Uid, on));
    }

    private async void WhatsApp_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        bool on = box.IsChecked == true;
        if (on && !await MessageWatch.Allowed())
        {
            box.IsChecked = on = false;
            box.Tag = "Windows doesn't let Divi see notifications. Allow it on the page that just opened, then try again.";
            QuickControls.Open("ms-settings:privacy-notifications");
        }
        _settings.WhatsApp = on;
    }

    private void OnSetting(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowNotes();

    private void ShowNotes()
    {
        LookNote.Text = LookInfo[(int)_settings.TaskbarLook].Note;
        DesignNote.Text = DesignInfo[(int)_settings.Design].Note;
        RestNote.Text = _settings.SlidersAtEdges
            ? "When the mouse rests against the middle of the left or right screen edge."
            : "When the mouse rests at the very top of the screen, just left or right of the island.";
    }

    internal void Nav_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Pages is null) return; // Still loading.
        for (int i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        HideId();
        Scroller.ScrollToTop();
        if (Nav.SelectedIndex == UpdatesPage) UpdatesOpened();
    }

    private void Design_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Designs.SelectedIndex < 0) return;
        _settings.Design = (IslandDesign)Designs.SelectedIndex;
        ShowNotes();
    }

    private void Startup_Click(object sender, RoutedEventArgs e) => QuickControls.StartWithWindows = StartupBox.IsChecked == true;

    private void Preview_Click(object sender, RoutedEventArgs e) => _island.KeepOpen(PreviewBox.IsChecked == true);

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var normal = new Settings();
        Designs.SelectedIndex = (int)normal.Design;
        _settings.PillSize = normal.PillSize;
        _settings.TextSize = normal.TextSize;
        _settings.Transparency = normal.Transparency;
        _settings.Outline = normal.Outline;
        _settings.OutlineWidth = normal.OutlineWidth;
        _settings.OutlineFromAlbum = normal.OutlineFromAlbum;
        _settings.AlbumTint = normal.AlbumTint;
    }
}
