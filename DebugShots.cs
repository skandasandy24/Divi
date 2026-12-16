#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>
/// Test helper, debug builds only. Divi.exe --shots folder draws every state to PNG files with
/// example data and default settings. It never captures the desktop, reads real songs or networks,
/// or saves settings.
/// </summary>
internal static class DebugShots
{
    public static bool Run(Application app, string[] args)
    {
        if (args is not [("--shots" or "--probe" or "--links" or "--scenes" or "--devices" or "--lyrics") and var task, var folder]) return false;
        Directory.CreateDirectory(folder);
        app.DispatcherUnhandledException += (_, e) =>
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), e.Exception.ToString());
            Environment.Exit(1);
        };
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Start();
        return true;

        // async void, so a failure reaches the handler above instead of vanishing.
        async void Start() => await (task == "--shots" ? Draw(app, folder) : task == "--scenes" ? Scenes(app, folder) : task == "--lyrics" ? LyricsTest(app, folder) : task == "--devices" ? Devices(app, folder) : task == "--links" ? Links(app, folder) : Probe(app, folder));
    }

    private static async Task Draw(Application app, string folder)
    {
        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        island.Show();

        island.ShowLevels(0.62, false, 0.8);
        island.CheckBattery((76, false));
        island.ShowStats(new(0.23, 7.4, 16, 182, 476, 2_400_000, 180_000));
        island.ShowWifi(true, new("Example network", 5, true));
        island.ShowBluetooth(true, [new("Example buds", 80)]);
        MainWindow.SetTile(island.ProjectTile, "monitor", "Second screen", "", false, true);
        MainWindow.SetTile(island.MicTile, "microphone-slash", "Microphone", "Muted", false, true);
        MainWindow.SetTile(island.DarkButton, "circle-half", "Dark mode", "On", true, true);

        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            settings.Design = design;
            int n = (int)design;
            island.Media.ClearDemo();
            await Shot(island, folder, $"{n}a-idle");
            island.Media.LoadDemo(Cover());
            await Shot(island, folder, $"{n}b-music");
            island.SetOpen(true);
            island.GoTo(MainWindow.Page.Now);
            await Shot(island, folder, $"{n}c-player");
            island.GoTo(MainWindow.Page.Controls);
            await Shot(island, folder, $"{n}d-controls");
            island.SetOpen(false);
            island.ShowAlert(new Icon("headphones", 30), "Headphones (Example headset)", "Connected", Colors.White, 0.9);
            await Shot(island, folder, $"{n}e-alert");
            await Task.Delay(400);
        }

        // Once around all pages with the arrows, and one step back.
        settings.Design = IslandDesign.Notch;
        island.SetOpen(true);
        island.GoTo(MainWindow.Page.Now);
        for (int i = 1; i <= 5; i++)
        {
            island.Turn(1);
            if (i == 1) await Shot(island, folder, "T0-sliding", 60);
            await Shot(island, folder, $"T{i}");
        }
        island.Turn(-1);
        await Shot(island, folder, "T6-back");

        // Usage, with made-up numbers.
        island.GoTo(MainWindow.Page.Usage);
        var soon = DateTime.Today.AddHours(23.99);
        island.ShowUsage(new(2_170_000, 12_600_000, null, null, []));
        await Shot(island, folder, "U1-no-codex");
        island.ShowUsage(new(840_000, 12_600_000, soon, null, [new(63, 300, soon), new(100, 10080, soon.AddDays(3))]));
        await Shot(island, folder, "U2-limits");
        settings.Clock24 = !settings.Clock24;
        settings.TextSize = Settings.MaxText;
        island.ShowUsage(new(840_000, 12_600_000, soon.AddDays(1), null, [new(63, 300, soon), new(100, 10080, soon.AddDays(3))]));
        await Shot(island, folder, "U3-big");
        settings.TextSize = 1;
        settings.Clock24 = !settings.Clock24;
        island.SetOpen(false);

        // Alerts from USB devices and connected apps.
        settings.Design = IslandDesign.Notch;
        var alerts = new Action[]
        {
            () => island.UsbAlert(["Example USB Mouse"], true), () => island.UsbAlert(["A", "B", "C"], false), () => island.DriveAlert("E:\\"),
            () => island.EventAlert(new("claude", "answered", "")), () => island.CallAlert("Example User", true),
            () => island.EventAlert(new("codex", "answered", "")), () => island.EventAlert(new("vscode", "ok", "build")),
            () => island.EventAlert(new("vscode", "failed", "")), () => island.EventAlert(new("antigravity", "ok", "")),
            () => island.WhatsAppAlert(new("Example Friend", MessageWatch.Describe("\U0001F4F7 Photo"), "")),
            () => island.CallAlert("Example User", false),
            () => island.EventAlert(new("claude", "limit", "Weekly limit, resets 2:40pm")), () => island.EventAlert(new("claude", "limit", "Resets 2:40pm")), () => island.EventAlert(new("codex", "answered", "92% of the 5-hour limit used")),
        };
        for (int i = 0; i < alerts.Length; i++)
        {
            alerts[i]();
            await Shot(island, folder, $"A{i:00}");
        }
        await Task.Delay(5500);

        settings.Clock24 = !settings.Clock24;
        settings.Design = IslandDesign.Floating;
        island.Media.ClearDemo();
        await Shot(island, folder, "3x-clock-idle");
        island.Media.LoadDemo(Cover());
        await Shot(island, folder, "3x-clock-music");
        island.SetOpen(true);
        island.GoTo(MainWindow.Page.Now);
        await Shot(island, folder, "3x-clock-player");
        island.SetOpen(false);

        // Leaving for a game and coming back, as a strip of frames.
        foreach (var design in new[] { IslandDesign.Notch, IslandDesign.Thread })
        {
            settings.Design = design;
            await Task.Delay(500);
            _ = island.Leave(new(0, AppKind.Game, "Example Game"));
            for (int i = 0; i < 12; i++) await Shot(island, folder, $"L{(int)design}-a{i:00}", 12);
            await Task.Delay(3400);
            await Shot(island, folder, $"L{(int)design}-b-rest", 10);
            for (int i = 0; island.IsVisible && i < 90; i++) await Shot(island, folder, $"L{(int)design}-c{i:00}", 12);
            island.PretendAway(TimeSpan.FromMinutes(42));
            _ = island.ComeBack();
            for (int i = 0; i < 14; i++) await Shot(island, folder, $"L{(int)design}-d{i:00}", 12);
            await Task.Delay(1000);
            await Shot(island, folder, $"L{(int)design}-e-rest", 10);
            await Task.Delay(3000);
            for (int i = 0; i < 22; i++) await Shot(island, folder, $"L{(int)design}-f{i:00}", 12);
            await Task.Delay(800);
            await Shot(island, folder, $"L{(int)design}-g-end", 10);
        }

        settings.Design = IslandDesign.Facet;
        foreach (var kind in new[] { AppKind.Video, AppKind.Show, AppKind.Code, AppKind.Browser, AppKind.Other })
        {
            _ = island.Comment(new(0, kind, $"Example {kind}"));
            await Shot(island, folder, $"M-{kind}", 1500);
            if (kind != AppKind.Other) continue;
            await Task.Delay(3000);
            for (int i = 0; i < 24; i++) await Shot(island, folder, $"M-z{i:00}", 12);
            await Shot(island, folder, "M-zz-end");
        }

        // Song changes: frames of the slide on the open page, then the small island.
        settings.Design = IslandDesign.Floating;
        island.Media.LoadDemo(Cover());
        island.SetOpen(true);
        island.GoTo(MainWindow.Page.Now);
        await Shot(island, folder, "4a-before");
        for (int i = 1; i <= 4; i++) await Shot(island, folder, $"W-moving-{i}", 1200);
        var self = System.Diagnostics.Process.GetCurrentProcess();
        var worked = self.TotalProcessorTime;
        await Task.Delay(5000);
        self.Refresh();
        File.WriteAllText(Path.Combine(folder, "moving-cpu.txt"), $"{(self.TotalProcessorTime - worked).TotalSeconds / 5:P1} of one core while the music background moves");
        island.Media.LoadDemo(Wide(), "Example Video With A Much Longer Title Than Fits", "Example Channel");
        for (int i = 1; i <= 4; i++) await Shot(island, folder, $"4b-slide-{i}", 70);
        await Shot(island, folder, "4c-after");
        island.SetOpen(false);
        await Shot(island, folder, "4d-small");
        island.Media.LoadDemo(Cover());
        await Shot(island, folder, "4e-peek");
        await Task.Delay(2600);
        await Shot(island, folder, "4f-peek-over");
        island.Media.LoadDemo(Bright(), "Nearly White Cover", "Example Artist");
        island.SetOpen(true);
        await Shot(island, folder, "4g-bright");
        island.Media.LoadDemo(null, "No Picture Shared", "Example App");
        await Shot(island, folder, "4h-no-art");

        // Lyrics, with made-up lines.
        LyricLine Sung(double at, string text) => new(TimeSpan.FromSeconds(at), text);
        SongLyrics Example() => new(true, [Sung(0, ""), Sung(60, "The first line of an example"), Sung(70, "Here is the line before"), Sung(78, "This is the line you hear now"),
            Sung(84, "Then comes a much longer line that does not fit and has to go on below"), Sung(90, "And a short one"), Sung(96, "One more line to read ahead"), Sung(102, "")]);
        island.Media.LoadDemo(Cover());
        island.DemoLyrics(null, ask: true);
        await Shot(island, folder, "Y0-ask");
        island.DemoLyrics(null);
        await Shot(island, folder, "Y1-none");
        island.Media.LoadDemo(Cover());
        island.DemoLyrics(Example());
        await Shot(island, folder, "Y2-now");
        for (int i = 1; i <= 8; i++) await Shot(island, folder, $"Y3-glide-{i}", i == 1 ? 4300 : 70);
        await Shot(island, folder, "Y4-long");
        island.DemoLyrics(new(false, [.. Enumerable.Range(1, 12).Select(i => Sung(0, $"Example line {i} without a time"))]));
        await Shot(island, folder, "Y5-plain");
        settings.TextSize = Settings.MaxText;
        island.Media.LoadDemo(Cover());
        island.DemoLyrics(Example());
        await Shot(island, folder, "Y6-big");
        island.DemoLyrics(null, ask: true);
        await Shot(island, folder, "Y6-big-ask");
        settings.TextSize = 1;
        island.DemoLyrics(null);
        (settings.Lyrics, settings.LyricsShown) = (false, false);
        island.Media.LoadDemo(Wide(), "Example Video With A Much Longer Title Than Fits", "Example Channel");
        await Shot(island, folder, "Y7-off-wide");
        island.SetOpen(false);

        settings.Design = IslandDesign.Notch;
        island.SetOpen(true);
        island.GoTo(MainWindow.Page.Calendar);
        await Shot(island, folder, "5a-calendar");
        island.Ribbon.GoTo(DateTime.Today.AddDays(5));
        for (int i = 1; i <= 3; i++) await Shot(island, folder, $"5a-day-moving-{i}", 60);
        await Shot(island, folder, "5a-day-in5");
        island.Ribbon.GoTo(DateTime.Today.AddDays(40));
        await Shot(island, folder, "5a-day-in40");
        island.Ribbon.GoTo(DateTime.Today);
        await Shot(island, folder, "5a-day-back");
        settings.Timer = false;
        await Shot(island, folder, "5a-only-days");
        settings.Timer = true;
        settings.Calendar = false;
        await Shot(island, folder, "5a-only-timer");
        settings.Calendar = true;
        island.TimerWheel.StartTyping();
        foreach (int digit in new[] { 1, 2, 3, 4 })
        {
            island.TimerWheel.Type(digit);
            await Shot(island, folder, $"5a-type-{digit}-rolling", 60);
            await Shot(island, folder, $"5a-type-{digit}");
        }
        File.WriteAllText(Path.Combine(folder, "wheel.txt"), island.TimerWheel.Time.ToString());
        island.TimerWheel.StopTyping();
        island.StartTimer(TimeSpan.FromMinutes(25));
        await Shot(island, folder, "5b-timer");
        island.GoTo(MainWindow.Page.System);
        await Shot(island, folder, "5c-system");
        island.GoTo(MainWindow.Page.Controls);
        island.ShowProjectRow(true);
        await Shot(island, folder, "5d-project");
        island.ShowProjectRow(false);
        island.ShowWifi(false, null);
        island.ShowBluetooth(true, []);
        await Shot(island, folder, "5d-off");
        island.ShowWifi(true, new("Example network with a really long name", 2, true));
        island.ShowBluetooth(true, [new("Example headphones with a long name", 45), new("Example mouse", null)]);
        await Shot(island, folder, "5d-long");
        island.SetOpen(false);
        await Shot(island, folder, "5e-music-timer");
        island.Media.ClearDemo();
        await Shot(island, folder, "5f-timer-small");

        settings.Transparency = Settings.MaxTransparency;
        settings.TextSize = Settings.MaxText;
        settings.PillSize = Settings.MaxPill;
        island.SetOpen(true);
        foreach (var page in Enum.GetValues<MainWindow.Page>())
        {
            island.GoTo(page);
            await Shot(island, folder, $"6-big-{page}");
        }
        island.Media.LoadDemo(Cover());
        island.GoTo(MainWindow.Page.Now);
        await Shot(island, folder, "6-big-Player");
        island.SetOpen(false);

        // Auto-hide, including an alert that brings the island back.
        settings.AutoHide = true;
        island.UpdateAway();
        await Shot(island, folder, "7a-hidden");
        settings.HidePeek = true;
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            settings.Design = design;
            await Shot(island, folder, $"7a-peek-{design}");
        }
        settings.Design = IslandDesign.Notch;
        island.CheckBattery((76, true));
        await Shot(island, folder, "7b-hidden-alert");

        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), 1);
        var level = new LevelWindow(left: false);
        level.SetLevel(0.62, "speaker-high");
        level.Left = level.Top = 0;
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            foreach (bool atEdge in new[] { false, true })
            {
                level.SetLook(Brushes.Black, pen, 1, atEdge, design);
                level.Appear();
                if (design == IslandDesign.Facet) await Shot(level, folder, $"8-moving-{atEdge}", 90);
                await Shot(level, folder, $"8-{design}-{(atEdge ? "right" : "top")}");
                if (design == IslandDesign.Thread)
                {
                    level.Follow(true);
                    for (int i = 1; i <= 3; i++) await Shot(level, folder, $"8-Thread-opening-{atEdge}-{i}", 25);
                    await Shot(level, folder, $"8-Thread-open-{atEdge}");
                }
                level.Leave();
                await Task.Delay(300);
            }
        }
        var other = new LevelWindow(left: true) { Left = 0, Top = 0 };
        other.SetLevel(1);
        other.SetLook(Brushes.Black, pen, 1, true, IslandDesign.Facet);
        other.Appear();
        await Shot(other, folder, "8-Facet-left");
        other.Close();
        level.Close();

        var fresh = new Settings();
        var app2 = new SettingsWindow(island, fresh);
        app2.Show();
        for (int i = 0; i < app2.Pages.Children.Count; i++)
        {
            app2.Nav.SelectedIndex = i;
            await Shot(app2, folder, $"9-app-{i}");
        }
        app2.Nav.SelectedIndex = 2;
        app2.DiscordSetup.Visibility = Visibility.Visible;
        await Shot(app2, folder, "9-discord");
        app2.PillSlider.Value = 9;
        app2.TextSlider.Value = 0;
        File.WriteAllText(Path.Combine(folder, "limits.txt"), $"pill asked 900% got {fresh.PillSize:P0}, text asked 0% got {fresh.TextSize:P0}");
        app2.Close();

        File.WriteAllText(Path.Combine(folder, "done.txt"), "ok");
        island.Close();
        app.Shutdown();
    }

    /// <summary>Spelling of some words, and whether songs from a list (title, artist, seconds) are found. Never writes lyrics down.</summary>
    private static async Task LyricsTest(Application app, string folder)
    {
        var log = new List<string>();
        int wrong = 0;
        foreach (var pair in File.ReadAllLines(Path.Combine(folder, "words.txt")).Where(l => l.Contains('=')).Select(l => l.Split('=')))
        {
            string got = Romanize.Line(pair[0].Trim()).ToLowerInvariant();
            if (got == pair[1].Trim()) continue;
            wrong++;
            log.Add($"{pair[0].Trim()} gives {got}, not {pair[1].Trim()}");
        }
        log.Add($"words that differ: {wrong}");
        var finder = new LyricsFinder();
        foreach (var song in File.ReadAllLines(Path.Combine(folder, "songs.txt")).Where(l => l.Contains('|')).Select(l => l.Split('|')))
        {
            try
            {
                var began = System.Diagnostics.Stopwatch.StartNew();
                var found = await finder.Find(song[0], song[1], TimeSpan.FromSeconds(double.Parse(song[2], System.Globalization.CultureInfo.InvariantCulture)));
                string what = "none";
                if (found is not null)
                {
                    string all = string.Join(' ', found.Lines.Select(l => l.Text));
                    bool ordered = found.Lines.Zip(found.Lines.Skip(1)).All(p => p.First.At <= p.Second.At);
                    what = $"{(found.Timed ? "timed" : "plain")}, {found.Lines.Count} lines, English letters {Romanize.EnglishPart(all):P0}, longest {found.Lines.Max(l => l.Text.Length)}, last at {found.Lines[^1].At.TotalSeconds:F0} s, in order {ordered}";
                }
                log.Add($"{song[0]}: {what}, {began.ElapsedMilliseconds} ms");
            }
            catch (Exception e) { log.Add($"{song[0]}: ERROR {e.GetType().Name}"); }
        }
        await LyricsClicks(app, log);
        File.WriteAllLines(Path.Combine(folder, "lyrics.txt"), log);
        app.Shutdown();
    }

    /// <summary>The way a user goes: the question, turning it on, a line, back, the next song. Each click has to land on what is really on top there.</summary>
    private static async Task LyricsClicks(Application app, List<string> log)
    {
        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true, DemoOnline = true };
        app.MainWindow = island;
        island.Show();
        island.Media.LoadDemo(Cover(), "Kesariya", "Arijit Singh", 268);
        island.SetOpen(true);
        island.GoTo(MainWindow.Page.Now);
        await Step("opened", 900);
        TimeSpan? picked = null;
        island.Words.Picked += at => picked = at;

        Click(island.LyricsButton);
        await Step("microphone", 500);
        Click(Button("Not now"));
        await Step("not now", 500);
        Click(island.LyricsButton);
        await Task.Delay(500);
        Click(Button("Turn on"));
        await Step("turned on", 4000);
        log.Add($"  setting {settings.Lyrics}");
        Click(island.Words);
        await Step($"line clicked, at {picked?.TotalSeconds:F0} s (song at {island.Media.Position.TotalSeconds:F0} s)", 400);
        Click(island.LyricsButton);
        await Step("back to buttons", 500);
        Click(island.PlayButton);
        Click(island.LyricsButton);
        await Step("lyrics again", 500);
        island.Media.LoadDemo(Cover(), "Hukum", "Anirudh Ravichander", 208);
        await Step("next song, at once", 300);
        await Step("next song, later", 4000);
        island.Media.LoadDemo(Cover(), "Example That Does Not Exist Zzq", "Nobody Zzq", 200);
        await Step("unknown song", 5000);
        island.GoTo(MainWindow.Page.Controls);
        island.Media.LoadDemo(Cover(), "Kesariya", "Arijit Singh", 268);
        await Step("other page", 500);
        island.GoTo(MainWindow.Page.Now);
        await Step("back on music", 2500);
        settings.Lyrics = false;
        await Step("turned off in settings", 1200);

        async Task Step(string what, int wait) { await Task.Delay(wait); log.Add($"{what}: {island.LyricsNow}"); }

        System.Windows.Controls.Button Button(string text) => ((System.Windows.Controls.StackPanel)island.LyricsAsk.Children[2]).Children.OfType<System.Windows.Controls.Button>().First(b => (string)b.Content == text);

        void Click(FrameworkElement element)
        {
            var middle = element.TranslatePoint(new(element.ActualWidth / 2, element.ActualHeight / 2), island);
            var hit = island.InputHitTest(middle) as DependencyObject;
            while (hit is not null && hit != element) hit = VisualTreeHelper.GetParent(hit);
            if (hit is null || !element.IsEnabled) { log.Add($"  ERROR: {element.Name} cannot be clicked"); return; }
            if (element is ButtonBase) element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            else if (element is LyricsView words) words.ClickAt(new(element.ActualWidth / 3, element.ActualHeight / 2));
        }
    }

    /// <summary>What Windows says about Wi-Fi and Bluetooth here. Writes no names.</summary>
    private static async Task Devices(Application app, string folder)
    {
        var wifi = QuickControls.Wifi();
        var began = System.Diagnostics.Stopwatch.StartNew();
        var devices = await NearbyDevices.Connected();
        File.WriteAllLines(Path.Combine(folder, "devices.txt"),
        [
            wifi is null ? "no Wi-Fi network" : $"Wi-Fi: name of {wifi.Name.Length} letters, {wifi.Bars} bars, internet {wifi.Internet}",
            $"Bluetooth: {devices.Count} connected, found in {began.ElapsedMilliseconds} ms",
            .. devices.Select(d => $"  name of {d.Name.Length} letters, battery {(d.Battery is { } b ? b + "%" : "not told")}"),
            await NearbyDevices.Check(),
        ]);
        app.Shutdown();
    }

    /// <summary>Games starting and closing at any moment. Afterwards a message must always bring the island out.</summary>
    private static async Task Scenes(Application app, string folder)
    {
        var settings = new Settings { Design = IslandDesign.Floating, AutoHide = true, OutlineFromAlbum = true, PillSize = 1.05, TextSize = 0.9 };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        island.Show();
        island.Media.LoadDemo(Cover());
        var random = new Random(5);
        var log = new List<string>();
        int stuck = 0;
        TaskScheduler.UnobservedTaskException += (_, e) => log.Add("LOST ERROR " + e.Exception);
        for (int round = 1; round <= 4; round++)
        {
            var steps = new List<string>();
            settings.Design = (IslandDesign)(round % 4);
            bool gone = false;
            for (int i = random.Next(1, 6); i > 0 || gone; i--)
            {
                int pick = random.Next(gone ? 2 : 5);
                Task? task = null;
                if (gone) { if (pick == 0 || i <= 0) { if (random.Next(2) == 0) { island.PretendAway(TimeSpan.FromMinutes(3)); steps.Add("long"); } task = island.ComeBack(); gone = false; steps.Add("back"); } }
                else if (pick <= 1) { task = island.Leave(new(0, AppKind.Game, "Example Game " + random.Next(2))); gone = true; steps.Add("leave"); }
                else if (pick == 2) { task = island.Comment(new(0, AppKind.Code, "Example " + random.Next(1000))); steps.Add("comment"); }
                else if (pick == 3) { island.Media.LoadDemo(Cover(), "Song " + random.Next(99), "Example Artist"); steps.Add("song"); }
                else { island.SetOpen(true); await Task.Delay(150); island.SetOpen(false); steps.Add("open"); }
                _ = task?.ContinueWith(t => log.Add($"ERROR in round {round}: {t.Exception!.InnerException}"), TaskContinuationOptions.OnlyOnFaulted);
                int wait = random.Next(4) switch { 0 => random.Next(60), 1 => random.Next(400), 2 => random.Next(1500), _ => random.Next(6500) };
                await Task.Delay(wait);
                steps.Add(wait + " ms");
            }
            await Task.Delay(7500);
            string before = island.StateNow;
            island.ShowAlert(new Icon("usb", 30), "Example", "Connected", Colors.White, 1.2);
            await Task.Delay(900);
            // Numbers can be right while nothing is on the screen, so ask Windows what is there.
            var dpi = VisualTreeHelper.GetDpi(island);
            bool seen = Native.WindowAt((int)((island.Left + island.Width / 2) * dpi.DpiScaleX), (int)(25 * dpi.DpiScaleY)) == new System.Windows.Interop.WindowInteropHelper(island).Handle;
            if (!seen) steps.Add("NOT ON SCREEN");
            if (!island.InPlace || !seen)
            {
                stuck++;
                log.Add($"STUCK {settings.Design} round {round}: {string.Join(", ", steps)} | before: {before} | now: {island.StateNow}");
            }
            await Task.Delay(1200);
        }
        log.Add(island.RepairedAt == 0 ? "no needless repairs" : "NEEDLESS REPAIR");
        for (int way = 0; way < 4; way++)
        {
            // Not being drawn only matters while the island is called for.
            if (way == 3)
            {
                island.ShowAlert(new Icon("usb", 30), "Example", "Connected", Colors.White, 9);
                await Task.Delay(1200);
            }
            island.Break(way);
            long began = Environment.TickCount64;
            while (Environment.TickCount64 - began < 15_000 && island.RepairedAt < began)
            {
                if (way == 1) island.ShowAlert(new Icon("usb", 30), "Example", "Connected", Colors.White, 3);
                await Task.Delay(250);
            }
            log.Add($"broken in way {way}: repaired after {(island.RepairedAt < began ? "NEVER" : $"{island.RepairedAt - began} ms")}");
            island.ShowAlert(new Icon("usb", 30), "Example", "Connected", Colors.White, 1.2);
            await Task.Delay(900);
            log.Add($"  now in place: {island.InPlace}");
            await Task.Delay(6000);
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        log.Add($"4 rounds, stuck {stuck}, repairs at {island.RepairedAt}");
        File.WriteAllLines(Path.Combine(folder, "scenes.txt"), log);
        island.Close();
        app.Shutdown();
    }

    /// <summary>Connects and disconnects apps in a copied home folder, never the real one. Only counts usage there.</summary>
    private static async Task Links(Application app, string folder)
    {
        var log = new List<string>();
        var usage = new Usage();
        foreach (string turn in new[] { "first", "second" })
        {
            var began = DateTime.Now;
            var found = await Task.Run(usage.Read);
            log.Add($"usage, {turn} time {(DateTime.Now - began).TotalMilliseconds:F0} ms: 5 hours {found.FiveHours}, 7 days {found.SevenDays}, limits {found.ShortLimit} {found.LongLimit}, codex {found.Codex.Count}");
        }
        Connections.Home = folder;
        foreach (string name in new[] { "claude", "codex" })
        {
            string file = Path.Combine(folder, name == "claude" ? ".claude/settings.json" : ".codex/config.toml");
            string before = File.Exists(file) ? File.ReadAllText(file) : "";
            log.Add($"{name}: {Connections.State(name)}");
            log.Add($"{name} on: {await Connections.Set(name, true) ?? "ok"}, twice: {await Connections.Set(name, true) ?? "ok"}, {Connections.State(name)}");
            if (File.Exists(file)) File.Copy(file, file + ".on", true);
            log.Add($"{name} off: {await Connections.Set(name, false) ?? "ok"}, {Connections.State(name)}, same as before: {(File.Exists(file) ? File.ReadAllText(file) : "") == before}");
        }
        // VS Code reads this, so its extension goes into the copy too.
        Environment.SetEnvironmentVariable("VSCODE_EXTENSIONS", Path.Combine(folder, ".vscode", "extensions"));
        log.Add($"vscode: {Connections.State("vscode")}, antigravity: {Connections.State("antigravity")}");
        log.Add($"vscode on: {await Connections.Set("vscode", true) ?? "ok"}, {Connections.State("vscode")}");
        log.Add($"vscode off: {await Connections.Set("vscode", false) ?? "ok"}, {Connections.State("vscode")}");
        string vsix = Path.Combine(folder, "divi.vsix");
        File.Delete(vsix);
        Connections.PackExtension(vsix);
        using (var usb = new UsbWatch(app.Dispatcher))
        {
            usb.Changed += (_, _) => log.Add("usb: wrongly reported devices that were already there");
            usb.Start();
            await Task.Delay(2500);
            log.Add($"usb devices found: {usb.Count}");
        }
        foreach (string json in new[] { "\"Stop\"", "\"StopFailure\",\"error\":\"server_error\"", "\"StopFailure\",\"error\":\"rate_limit\",\"last_assistant_message\":\"You've hit your 5-hour limit \u00B7 resets 2:40pm (Example/Zone)\"", "\"StopFailure\",\"error\":\"rate_limit\"" })
            log.Add($"claude: {AppEvents.Read("claude", "{\"hook_event_name\":" + json + "}")?.ToString() ?? "quiet"}");
        string sessions = Path.Combine(folder, ".codex", "sessions", "2026");
        Directory.CreateDirectory(sessions);
        foreach (int percent in new[] { 40, 92, 100 })
        {
            File.WriteAllText(Path.Combine(sessions, "rollout-example.jsonl"), "{\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{\"primary\":{\"used_percent\":" + percent + ".0,\"window_minutes\":300,\"resets_at\":1797400000},\"secondary\":{\"used_percent\":10.0,\"window_minutes\":10080}}}}\n{}\n");
            log.Add($"codex at {percent}%: {AppEvents.Read("codex", "{\"type\":\"agent-turn-complete\"}")}");
        }
        foreach (string text in new[] { "hello there", "\U0001F4F7 Photo", "Example Friend: \U0001F3A5 Video", "\U0001F3A4 Voice message (0:05)", "Missed voice call", "Example Friend: Sticker", "note: buy milk" })
            log.Add($"whatsapp: {text} -> {MessageWatch.Describe(text)}");

        // A stand-in for Discord, started by the test.
        var chosen = new Settings { Discord = true, DiscordAppId = " 1234-5678 " };
        var voice = new DiscordVoice(chosen, app.Dispatcher, "Divi.FakeDiscord", (_, code, proof) => Task.FromResult($"access for {code}, proof {proof.Length >= 43}"));
        voice.StateChanged += () => log.Add($"discord: {voice.State}");
        voice.Moved += (who, joined) => log.Add($"discord: {who} {(joined ? "joined" : "left")}");
        voice.Restart(ask: true);
        using (var stop = new CancellationTokenSource())
        {
            _ = AppEvents.Listen(app.Dispatcher, e => log.Add($"heard: {e}"), stop.Token);
            File.WriteAllText(Path.Combine(folder, "listening.txt"), "");
            await Task.Delay(9000);
            stop.Cancel();
            voice.Stop();
        }
        File.WriteAllLines(Path.Combine(folder, "links.txt"), log);
        app.Shutdown();
    }

    /// <summary>Checks the real Windows connections. Nudges volume and brightness and puts them back. Logs no names.</summary>
    private static async Task Probe(Application app, string folder)
    {
        var log = new List<string>();
        using var audio = new AudioService(app.Dispatcher);
        int volumeEvents = 0, brightnessEvents = 0;
        audio.VolumeChanged += () => volumeEvents++;
        audio.Start();
        double volume = audio.Volume;
        bool muted = audio.Muted;
        if (!muted)
        {
            double other = volume > 0.5 ? volume - 0.02 : volume + 0.02;
            audio.SetVolume(other);
            await Task.Delay(500);
            log.Add($"volume {volume:P0} -> {audio.Volume:P0}, events {volumeEvents}");
            audio.SetVolume(volume);
            await Task.Delay(500);
            log.Add($"volume back to {audio.Volume:P0}");
        }
        else log.Add("volume is muted, left alone");

        audio.Listening = true;
        await Task.Delay(1500);
        double low = 0, high = 0;
        for (int i = 0; i < 40; i++)
        {
            low = Math.Max(low, audio.Level(1));
            high = Math.Max(high, audio.Level(3));
            await Task.Delay(50);
        }
        log.Add($"sound bars: 300 Hz bar {low:F2}, 2 kHz bar {high:F2}");
        audio.Listening = false;

        using var brightness = new BrightnessService(app.Dispatcher);
        brightness.Changed += () => brightnessEvents++;
        await brightness.StartAsync();
        double level = brightness.Level;
        log.Add($"brightness available {brightness.Available}, level {level:P0}");
        if (brightness.Available)
        {
            brightness.Set(level > 0.5 ? level - 0.02 : level + 0.02);
            await Task.Delay(1500);
            using (var check = new BrightnessService(app.Dispatcher))
            {
                await check.StartAsync();
                log.Add($"brightness read back {check.Level:P0}");
                // The second one changes it back; the first should notice, like a keyboard key press.
                brightnessEvents = 0;
                check.Set(level);
                await Task.Delay(2000);
            }
            log.Add($"brightness back to {brightness.Level:P0}, outside change noticed {brightnessEvents > 0}");
        }

        log.Add($"microphone found {audio.MicMuted is not null}");
        foreach (var kind in new[] { Windows.Devices.Radios.RadioKind.WiFi, Windows.Devices.Radios.RadioKind.Bluetooth })
            log.Add($"{kind}: {(await QuickControls.FindRadio(kind))?.State.ToString() ?? "not found"}");
        foreach (var layout in Enum.GetValues<QuickControls.Project>()) log.Add($"project {layout} possible: {QuickControls.CanProject(layout)}");
        log.Add($"battery {SystemInfo.Battery()}");
        log.Add($"fullscreen app kind {AppWatch.Find(null, false)?.Kind.ToString() ?? "none"}");
        var system = new SystemInfo();
        system.Read();
        await Task.Delay(1000);
        log.Add(system.Read().ToString());

        var timer = new Countdown();
        timer.Start(TimeSpan.FromSeconds(2));
        string start = timer.Text;
        timer.TogglePause();
        await Task.Delay(1000);
        string paused = timer.Text;
        timer.TogglePause();
        await Task.Delay(2100);
        log.Add($"timer {start} paused {paused} finished {timer.TakeFinished()} only once {!timer.TakeFinished()}");

        File.WriteAllLines(Path.Combine(folder, "probe.txt"), log);
        app.Shutdown();
    }

    private static async Task Shot(Window window, string folder, string name, int wait = 700)
    {
        await Task.Delay(wait);
        var root = (FrameworkElement)window.Content;
        // The brush draws the root with its own scale already applied.
        var scale = root.LayoutTransform.Value.M11;
        var size = new Size(root.ActualWidth * scale, root.ActualHeight * scale);
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
        {
            var back = window is SettingsWindow ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0x7F, 0xAE, 0xD2);
            dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }
        double dots = window is SettingsWindow ? 96 : 144;
        var bitmap = new RenderTargetBitmap((int)(size.Width * dots / 96), (int)(size.Height * dots / 96), dots, dots, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    private static BitmapSource Cover() => Paint(192, 192, dc =>
    {
            dc.DrawRectangle(new LinearGradientBrush(Colors.OrangeRed, Colors.DeepPink, 60), null, new Rect(0, 0, 192, 192));
            dc.DrawEllipse(Brushes.Gold, null, new Point(120, 80), 44, 44);
    });

    private static BitmapSource Wide() => Paint(341, 192, dc =>
    {
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x0B, 0x3D, 0x91), Color.FromRgb(0x1F, 0xC8, 0xB4), 20), null, new Rect(0, 0, 341, 192));
        dc.DrawEllipse(Brushes.White, null, new Point(250, 70), 30, 30);
        dc.DrawRectangle(Brushes.DarkGreen, null, new Rect(0, 140, 341, 52));
    });

    private static BitmapSource Bright() => Paint(192, 192, dc =>
    {
        dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, 192, 192));
        dc.DrawEllipse(Brushes.LightSkyBlue, null, new Point(60, 110), 40, 40);
    });

    private static BitmapSource Paint(int width, int height, Action<DrawingContext> draw)
    {
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        bitmap.Freeze();
        return bitmap;
    }
}
#endif
