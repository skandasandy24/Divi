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

    private static readonly string[] WhatsNew =
    [
        "Lyrics in English letters that move with the song. Click the microphone on the music page.",
        "Game launchers no longer make the island leave, and an island that got stuck puts itself back",
        "New music page: a big cover, with its colours moving softly behind it",
        "Claude, Codex, VS Code and Discord messages glow in the app's colour",
        "System and usage are dials now",
        "New controls page: your Wi-Fi network and Bluetooth device by name, with signal and battery",
        "New calendar: scroll through the days, with today in the middle",
        "One page icon with an arrow on each side. After the last page comes the first again.",
        "A usage page for Claude and Codex: tokens, limits and when they reset",
        "Integrations are short and never show what was written: WhatsApp, Discord calls, Claude Code, Codex, VS Code and Antigravity",
        "USB alerts. Click one to open a drive.",
        "The time stays in the middle, also when the island is open",
        "The island pops off the roof to say something when a game or fullscreen app opens",
        "An icon next to the Windows clock",
        "12 or 24 hour clock",
        "With the Thread design, the side sliders are threads too",
        "Type a timer: click 00:00 and the digits roll in from the right",
        "Auto-hide can leave a thin edge of the island in view",
        "Side sliders take the island's design. They drop in from the top, or stand at the screen edges.",
        "Songs slide in and out when they change",
        "New icons, a soft glow on hover, and the island opens with a click",
        "Four island designs, transparency and a thin outline",
        "Brightness on the left and volume on the right",
        "Calendar, timer, control center and system pages. Scroll on the island to switch.",
        "Bars that follow the sound, and colours from the album art",
        "Charger, low battery and headphone alerts",
        "Auto-hide, hide during games, and start with Windows",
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
        BesideChoice.IsChecked = !settings.SlidersAtEdges;
        Clock12Choice.IsChecked = !settings.Clock24;
        GoneChoice.IsChecked = !settings.HidePeek;
        settings.PropertyChanged += OnSetting;
        StartupBox.IsChecked = QuickControls.StartWithWindows;
        ShowLinks();
        VersionText.Text = $"Divi {typeof(App).Assembly.GetName().Version!.ToString(3)}";
        News.ItemsSource = WhatsNew;
        ShowNotes();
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

    // ---- Integrations -------------------------------------------------------

    private static readonly Dictionary<string, string> LinkNotes = new()
    {
        ["claude"] = "When Claude has answered, or its usage limit is reached",
        ["codex"] = "When Codex has answered, and when its usage limit is close or reached",
        ["vscode"] = "When a task ends or fails, or a command took over 30 seconds",
        ["antigravity"] = "When a task ends or fails, or a command took over 30 seconds",
    };

    private void ShowLinks()
    {
        WhatsAppBox.IsChecked = _settings.WhatsApp;
        DiscordBox.IsChecked = _settings.Discord;
        WhatsAppBox.Tag = "Who sent a message, photo, video and so on. Click to open WhatsApp.";
        RedirectBox.Text = DiscordVoice.Redirect;
        DiscordIdBox.Text = _settings.DiscordAppId;
        ShowDiscord();
        _island.Discord.StateChanged += ShowDiscord;
        Closed += (_, _) => _island.Discord.StateChanged -= ShowDiscord;
        foreach (var box in new[] { ClaudeBox, CodexBox, VsCodeBox, AntigravityBox }) ShowLink(box, null);
    }

    private void ShowDiscord()
    {
        var state = _island.Discord.State;
        DiscordBox.Tag = state switch
        {
            DiscordLink.NeedsId => "Needs a short setup, see below",
            DiscordLink.NoDiscord => "Waiting for Discord to open",
            DiscordLink.Connecting => "Connecting…",
            DiscordLink.Asking => "Discord is asking if this is OK. Say yes there.",
            DiscordLink.On => "Connected. Says who joins and leaves the call you are in.",
            DiscordLink.Refused => "Discord said no. Check the steps below, then connect again.",
            _ => "Who joins and leaves the call you are in",
        };
        DiscordSetup.Visibility = state is DiscordLink.NeedsId or DiscordLink.Refused or DiscordLink.Asking ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Discord_Click(object sender, RoutedEventArgs e) => _settings.Discord = DiscordBox.IsChecked == true;

    private void DiscordConnect_Click(object sender, RoutedEventArgs e)
    {
        _settings.DiscordAppId = DiscordIdBox.Text;
        DiscordIdBox.Text = _settings.DiscordAppId;
        _island.Discord.Restart(ask: true);
    }

    private void Page_Click(object sender, RoutedEventArgs e) => QuickControls.Open((string)((Button)sender).Tag);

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
        Scroller.ScrollToTop();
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
