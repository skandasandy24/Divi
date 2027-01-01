#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        if (args is ["--example-window", _, ..]) { DebugWindows.Example(app, args[2..]); return true; }
        if (args is not [("--shots" or "--probe" or "--links" or "--scenes" or "--devices" or "--lyrics" or "--taskbar" or "--taskbar-live" or "--taskbar-crash" or "--taskbar-click" or "--taskbar-caret" or "--taskbar-search" or "--icons" or "--taskbar-close" or "--taskbar-notch" or "--lyrics-screen" or "--covers" or "--system" or "--settings" or "--trio" or "--windows-art" or "--windows-live" or "--windows-seam" or "--windows-bar" or "--pins" or "--windows10" or "--taskbar-clear" or "--arrow" or "--previews" or "--taskbar-start" or "--song-bar" or "--boxes" or "--boxes-live" or "--lyrics-full" or "--usage" or "--opening" or "--features") and var task, var folder, ..]) return false;
        Directory.CreateDirectory(folder);
        Reminders.UseFile(null); // Never the user's own.
        app.DispatcherUnhandledException += (_, e) =>
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), e.Exception.ToString());
            Environment.Exit(1);
        };
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Start();
        return true;

        // async void, so a failure reaches the handler above instead of vanishing.
        async void Start() => await (task == "--features" ? DebugFeatures.Run(app, folder, args.ElementAtOrDefault(2), (w, name, wait) => Shot(w, folder, name, wait), Cover()) : task == "--opening" ? DebugOpening.Run(app, folder) : task == "--usage" ? DebugUsage.Run(folder) : task == "--lyrics-full" ? DebugLyricsFull.Run(app, folder, Cover(), args.ElementAtOrDefault(2)) : task == "--boxes-live" ? DebugBoxes.Live(app, folder, Cover(), args.ElementAtOrDefault(2)) : task == "--boxes" ? DebugBoxes.Run(app, folder, Cover()) : task == "--song-bar" ? DebugSongBar.Run(app, folder, Cover(), args.ElementAtOrDefault(2) == "tap") : task == "--taskbar-start" ? DebugStartMenu.Run(app, folder, args.ElementAtOrDefault(2), args.ElementAtOrDefault(3)) : task == "--icons" ? DebugIcons.Run(folder) : task == "--arrow" ? DebugPreviews.Arrow(app, folder) : task == "--previews" ? DebugPreviews.Show(app, folder) : task == "--taskbar-clear" ? DebugTaskbar.Clear(app, folder, Cover()) : task == "--pins" ? DebugPins.Run(app, folder) : task == "--windows10" ? DebugPins.Ten(app, folder, (w, name, wait) => Shot(w, folder, name, wait), Cover()) : task == "--windows-bar" ? DebugWindows.Bar(app, folder) : task == "--windows-seam" ? DebugWindows.Seam(app, folder) : task == "--windows-art" ? DebugWindows.Art(app, folder) : task == "--windows-live" ? DebugWindows.Live(app, folder) : task == "--trio" ? TrioTest(app, folder) : task == "--settings" ? SettingsPages(app, folder) : task == "--system" ? SystemTest(app, folder) : task == "--taskbar" ? DebugTaskbar.Draw(app, folder, (w, name, wait) => Shot(w, folder, name, wait), Cover()) : task == "--taskbar-crash" ? DebugTaskbar.Crash(app, folder) : task == "--taskbar-click" ? DebugTaskbar.Click(app, folder, args.ElementAtOrDefault(2)) : task == "--taskbar-search" ? DebugTaskbar.Search(app, folder, args.ElementAtOrDefault(2)) : task == "--taskbar-caret" ? DebugTaskbar.Caret(app, folder) : task == "--taskbar-notch" ? DebugTaskbar.Notch(app, folder, (w, name, wait) => Shot(w, folder, name, wait), Cover()) : task == "--taskbar-close" ? DebugTaskbar.Closing(app, folder) : task == "--taskbar-live" ? DebugTaskbar.Live(app, folder) : task == "--shots" ? Draw(app, folder) : task == "--scenes" ? Scenes(app, folder) : task == "--lyrics" ? LyricsTest(app, folder) : task == "--lyrics-screen" ? LyricsScreenTest(app, folder) : task == "--covers" ? CoversTest(app, folder) : task == "--devices" ? Devices(app, folder) : task == "--links" ? Links(app, folder) : Probe(app, folder));
    }

    /// <summary>The Trio design: every dot, sizes, opening frame by frame, clicks, and old settings files.</summary>
    private static async Task TrioTest(Application app, string folder)
    {
        var log = new List<string>();
        void Check(string what, bool good) => log.Add($"{(good ? "ok" : "WRONG")}: {what}");

        Check("a Thread user gets Floating and keeps the rest", Settings.Read("{\"Design\":\"Thread\",\"PillSize\":1.15,\"AutoHide\":true}") is { Design: IslandDesign.Floating, PillSize: 1.15, AutoHide: true });
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            string json = new Settings { Design = design, LeftDot = DotKind.Memory, RightDot = DotKind.None, TextSize = 1.1 }.Written();
            Check($"{design} is saved and read", Settings.Read(json) is { LeftDot: DotKind.Memory, RightDot: DotKind.None, TextSize: 1.1 } back && back.Design == design);
            if (design == IslandDesign.Trio) Check("older versions read it as Floating", json.Contains("\"Design\": \"Floating\""));
        }

        var settings = new Settings { Design = IslandDesign.Trio, BatteryAlerts = false };
        var island = new MainWindow(settings) { IsDemo = true };
        island.Show();
        island.CheckBattery((76, false));
        island.PretendLoad(0.23, 7.4, 16);
        island.ShowUsageApps(true, true);
        island.ShowUsage(new(1000, 2000, [new(62, 300, DateTime.Now.AddHours(2))], DateTime.Now, [new(94, 300, DateTime.Now.AddHours(1))], DateTime.Now));
        await Shot(island, folder, "1-nothing-playing");
        island.Media.LoadDemo(Cover());
        await Shot(island, folder, "2-media-calendar", 3600);
        Check("the middle keeps the time while media is a dot", island.IdleView.IsVisible && !island.CompactView.IsVisible);
        (DotKind, DotKind)[] pairs = [(DotKind.Battery, DotKind.Timer), (DotKind.Processor, DotKind.Memory), (DotKind.Claude, DotKind.Codex), (DotKind.None, DotKind.Media), (DotKind.Calendar, DotKind.None), (DotKind.None, DotKind.None)];
        foreach (var (left, right) in pairs)
        {
            (settings.LeftDot, settings.RightDot) = (left, right);
            await Shot(island, folder, $"3-{left}-{right}", 500);
            Check($"{left} and {right} shown", island.DotLeft.IsVisible == (left != DotKind.None) && island.DotRight.IsVisible == (right != DotKind.None));
        }
        bool Coloured(IslandDot dot) => dot.Now.Ink is SolidColorBrush { Color: { A: 255 } c } && !(c.R == c.G && c.G == c.B);
        (settings.LeftDot, settings.RightDot) = (DotKind.Timer, DotKind.Codex);
        island.PretendTimer(TimeSpan.FromMinutes(5));
        await Shot(island, folder, "3b-timer-running", 1300);
        Check($"timer dot counts: {island.DotLeft.Now.Text}, middle keeps the time", island.DotLeft.Now.Text.StartsWith("4:5") && !island.CompactTimer.IsVisible);
        Check("timer and a nearly used limit have a coloured ring", Coloured(island.DotLeft) && Coloured(island.DotRight));
        island.PretendTimer(TimeSpan.FromHours(3));
        await Shot(island, folder, "3b-timer-long", 400);
        island.StopTimer();
        settings.RightDot = DotKind.Battery;
        island.CheckBattery((12, false));
        await Shot(island, folder, "3b-battery-low", 400);
        Check("low battery is coloured", Coloured(island.DotRight));
        island.CheckBattery((100, true));
        await Shot(island, folder, "3b-battery-charging", 400);
        Check("charging is coloured", Coloured(island.DotRight));
        var ends = island.PretendLevels();
        double Edge(IslandDot dot, bool right) => island.Left + dot.TransformToAncestor(island).TransformBounds(new Rect(dot.RenderSize)) switch { var r => right ? r.Right : r.Left };
        Check($"side sliders stand clear of the dots", ends.Brightness - LevelWindow.Shoulder < Edge(island.DotLeft, false) - 8 && ends.Volume + LevelWindow.Shoulder > Edge(island.DotRight, true) + 8);
        (settings.LeftDot, settings.RightDot) = (DotKind.None, DotKind.None);
        await Task.Delay(400);
        Check("without a media dot the music is in the middle", island.CompactView.IsVisible);
        (settings.LeftDot, settings.RightDot) = (DotKind.Media, DotKind.Battery);
        island.CheckBattery((100, true));
        foreach (var (pill, text) in new[] { (Settings.MinPill, Settings.MinText), (Settings.MaxPill, Settings.MaxText) })
        {
            (settings.PillSize, settings.TextSize) = (pill, text);
            await Shot(island, folder, $"4-size-{pill}");
            var spot = island.DotRight.TransformToAncestor(island.Stage).TransformBounds(new Rect(island.DotRight.RenderSize));
            Check($"size {pill}: dots inside the window", spot.Left > 0 && spot.Right < island.Stage.Width);
        }
        (settings.PillSize, settings.TextSize) = (1, 1);
        var white = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.White, Left = island.Left, Top = island.Top, Width = island.Width, Height = island.Height };
        white.Show();
        island.Topmost = false; island.Topmost = true;
        foreach (double clear in new[] { 0, 0.25, 0.5 })
        {
            settings.Transparency = clear;
            foreach (bool open in new[] { false, true })
            {
                island.SetOpen(open);
                await Task.Delay(700);
                var dpi = VisualTreeHelper.GetDpi(island);
                using var picture = new System.Drawing.Bitmap((int)(island.Width * dpi.DpiScaleX), (int)(island.Height * dpi.DpiScaleY));
                using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen((int)(island.Left * dpi.DpiScaleX), (int)(island.Top * dpi.DpiScaleY), 0, 0, picture.Size);
                picture.Save(Path.Combine(folder, $"4-white-{clear * 100:000}-{(open ? "open" : "small")}.png"));
            }
            island.SetOpen(false);
            await Task.Delay(600);
        }
        white.Close();
        settings.Transparency = 0.5;
        await Shot(island, folder, "4-transparent");

        // Opening and closing, as a strip of frames.
        foreach (bool open in new[] { true, false })
        {
            island.SetOpen(open);
            for (int i = 0; i < 6; i++) await Shot(island, folder, $"5-{(open ? "open" : "close")}-{i}", 45);
            await Task.Delay(700);
            Check(open ? "the dots are inside while open" : "the dots are back", open ? island.DotsNow == 0 && !island.DotLeft.IsVisible : island.DotsNow == 1 && island.DotLeft.IsVisible);
        }
        settings.Transparency = 0;
        island.UsbAlert(["Example USB Mouse"], true);
        await Shot(island, folder, "6-message");
        Check("the dots are inside during a message", !island.DotLeft.IsVisible);
        await Task.Delay(5500);
        Check("and back after it", island.DotLeft.IsVisible);

        foreach (var (kind, view) in new (DotKind, FrameworkElement)[] { (DotKind.Media, island.PlayerView), (DotKind.Calendar, island.CalendarView), (DotKind.Timer, island.TimerView), (DotKind.Battery, island.ControlsView), (DotKind.Processor, island.SystemView), (DotKind.Memory, island.SystemView), (DotKind.Claude, island.UsageView), (DotKind.Codex, island.UsageView) })
        {
            settings.LeftDot = kind;
            await Task.Delay(60);
            var middle = island.DotLeft.TranslatePoint(new(island.DotLeft.ActualWidth / 2, island.DotLeft.ActualHeight / 2), island);
            Check($"a click reaches the {kind} dot", island.InputHitTest(middle) is IslandDot);
            island.DotLeft.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            await Task.Delay(350);
            Check($"{kind} opens its page", view.IsVisible && view.IsHitTestVisible);
            island.SetOpen(false);
            await Task.Delay(700);
        }
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            settings.Design = design;
            await Task.Delay(500);
            Check($"{design}: dots {(design == IslandDesign.Trio ? "shown" : "gone")}", island.DotRight.IsVisible == (design == IslandDesign.Trio));
        }
        settings.LeftDot = DotKind.Media;
        await island.Comment(new(0, AppKind.Video, "Example App"));
        await Task.Delay(900);
        Check($"back after a greeting: {island.StateNow}", island.InPlace && island.DotLeft.IsVisible);

        // Choosing in the settings.
        var window = new SettingsWindow(island, settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        window.GoTo("Appearance", "Dynamic Island");
        (settings.LeftDot, settings.RightDot) = (DotKind.Media, DotKind.Calendar);
        await Shot(window, folder, "7-settings");
        window.LeftDotBox.SelectedIndex = (int)DotKind.Calendar;
        Check($"picking the other side's dot swaps them: {settings.LeftDot}, {settings.RightDot}", (settings.LeftDot, settings.RightDot) == (DotKind.Calendar, DotKind.Media) && window.RightDotBox.SelectedIndex == (int)DotKind.Media);
        window.RightDotBox.SelectedIndex = (int)DotKind.Memory;
        Check("picking another", (settings.LeftDot, settings.RightDot) == (DotKind.Calendar, DotKind.Memory));
        window.Designs.SelectedIndex = 0;
        Check("the choices show only for Trio", window.DotsCard.Visibility == Visibility.Collapsed);
        File.WriteAllLines(Path.Combine(folder, "trio.txt"), log);
        app.Shutdown();
    }

    /// <summary>The settings outside the screen: a picture of every tab, and every switch and choice tried on example settings.</summary>
    private static async Task SettingsPages(Application app, string folder)
    {
        var log = new List<string>();
        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        var window = new SettingsWindow(island, settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        log.Add($"{(window.Tabs.Items.Count == 2 && window.StartupBox.IsVisible ? "ok" : "WRONG")}: opens with its tabs");
        for (int i = 0; i < window.Pages.Children.Count; i++)
        {
            Open(window, i);
            var page = (FrameworkElement)window.Pages.Children[i];
            await Shot(window, folder, $"{i:00}", 350);
            bool one = window.Pages.Children.OfType<FrameworkElement>().Count(p => p.Visibility == Visibility.Visible) == 1 && page.IsVisible;
            log.Add($"{(one ? "ok" : "WRONG")}: {page.Uid} / {page.Tag}, {page.ActualHeight:F0} high of {window.Scroller.ViewportHeight:F0}");
            if (page.ActualHeight > window.Scroller.ViewportHeight) { window.Scroller.ScrollToBottom(); await Shot(window, folder, $"{i:00}-end", 200); }
        }

        // Staying with the taskbar from page to page, and the button on its tabs.
        window.GoTo("Appearance", "Taskbar");
        window.Nav.SelectedIndex = 3;
        log.Add($"{((string)window.Tabs.SelectedItem == "Taskbar" ? "ok" : "WRONG")}: Behaviour opens at the taskbar too");
        window.ShowUpdates();
        log.Add($"{(window.VersionText.IsVisible ? "ok" : "WRONG")}: the update message opens Updates");
        await Task.Delay(200);
        var news = Below(window.News).OfType<ToggleButton>().ToList();
        double Listed() => window.News.ActualHeight;
        double before0 = Listed();
        log.Add($"{(news.Count == 5 && news[0].IsChecked == true && news.Skip(1).All(n => n.IsChecked == false) ? "ok" : "WRONG")}: What's new lists {news.Count}, only the newest open, {before0:F0} high");
        ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(news[1])).Toggle();
        await Task.Delay(200);
        double opened = Listed();
        window.Scroller.ScrollToBottom();
        await Shot(window, folder, "news-second", 200);
        ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(news[1])).Toggle();
        await Task.Delay(200);
        log.Add($"{(opened > before0 + 20 && Math.Abs(Listed() - before0) < 1 ? "ok" : "WRONG")}: a click opens an older one and closes it: {before0:F0}, {opened:F0}, {Listed():F0}");
        window.GoTo("Behaviour", "Taskbar");
        await Task.Delay(100);
        var on = Below(window.Pages).OfType<Button>().First(b => b.IsVisible && b.Content as string == "Turn on");
        on.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(100);
        log.Add($"{(settings.Taskbar && !on.IsVisible ? "ok" : "WRONG")}: Turn on switches the taskbar on and goes away");

        settings.TaskbarTransparency = settings.Transparency; // Equal, so the switch that joins them changes nothing else.
        // Everything bound to a setting changes that setting, and only that one.
        var all = typeof(Settings).GetProperties();
        int tried = 0;
        foreach (var box in Below(window.Pages).OfType<ToggleButton>().Concat(Hidden(window)).Distinct())
        {
            if (box.GetBindingExpression(ToggleButton.IsCheckedProperty)is not { ResolvedSource: Settings, ResolvedSourcePropertyName: { } name }) continue;
            var before = all.ToDictionary(p => p.Name, p => p.GetValue(settings));
            box.IsChecked = box.IsChecked != true;
            var changed = all.Where(p => !Equals(p.GetValue(settings), before[p.Name])).Select(p => p.Name).ToArray();
            log.Add($"{(changed is [var only] && only == name ? "ok" : "WRONG")}: {name} -> {string.Join(", ", changed)}");
            tried++;
            box.SetCurrentValue(ToggleButton.IsCheckedProperty, (bool)before[name]!);
        }
        log.Add($"tried {tried}");
        foreach (var (choice, read, want) in new (RadioButton, Func<object>, object)[]
        {
            (window.LargeChoice, () => settings.TaskbarSize, TaskbarSize.Large), (window.SmallChoice, () => settings.TaskbarSize, TaskbarSize.Small),
            (window.OpaqueChoice, () => settings.TaskbarBackground, TaskbarBackground.Opaque), (window.TransparentChoice, () => settings.TaskbarBackground, TaskbarBackground.Transparent),
            (window.QuickChoice, () => settings.HoverWait, HoverWait.Quick), (window.SlowChoice, () => settings.HoverWait, HoverWait.Slow),
            ((RadioButton)window.BatteryChoices.Children[5], () => settings.TaskbarBatteryStyle, BatteryStyle.Pill),
        })
        {
            choice.IsChecked = true;
            log.Add($"{(Equals(read(), want) ? "ok" : "WRONG")}: choice {want}");
        }
        // The taskbar's transparency: shown as it is, chosen by hand, and gone when there is nothing to choose.
        settings.TaskbarTransparency = null;
        settings.TaskbarFull = false;
        settings.TaskbarLook = TaskbarLook.Glass;
        void Clear(string what, bool good) => log.Add($"{(good ? "ok" : "WRONG")}: taskbar transparency {what}");
        Clear("stands at the look's own and chooses nothing by itself", Math.Abs(window.TaskbarClearSlider.Value - TaskbarWindow.SeeThrough(settings)) < 0.001 && settings.TaskbarTransparency is null);
        double island2 = settings.Transparency;
        window.TaskbarClearSlider.Value = 0.35;
        Clear("is set by the slider, not the island's", settings.TaskbarTransparency == 0.35 && settings.Transparency == island2 && window.TaskbarClearText.Text.StartsWith("35"));
        Clear("both sliders go from 0 to 50%", (window.ClearSlider.Minimum, window.ClearSlider.Maximum, window.TaskbarClearSlider.Minimum, window.TaskbarClearSlider.Maximum) == (0, 0.5, 0, 0.5));
        window.GoTo("Appearance", "Dynamic Island");
        window.ClearSlider.Value = 0.4;
        Clear("stays when the island's moves", settings is { Transparency: 0.4, TaskbarTransparency: 0.35 });
        settings.SameTransparency = true;
        Clear("takes the island's when joined there", settings is { Transparency: 0.4, TaskbarTransparency: 0.4 } && window.TaskbarClearSlider.Value == 0.4);
        window.ClearSlider.BringIntoView();
        await Shot(window, folder, "island-transparency", 500);
        window.ClearSlider.Value = 0.5;
        Clear("follows the island's slider", settings.TaskbarTransparency == 0.5 && window.TaskbarClearText.Text.StartsWith("50"));
        window.TaskbarClearSlider.Value = 0.25;
        Clear("moves the island's", settings.Transparency == 0.25 && window.ClearSlider.Value == 0.25);
        var joined = Settings.Read(settings.Written());
        Clear("is still joined after a restart", joined is { SameTransparency: true, Transparency: 0.25, TaskbarTransparency: 0.25 });
        settings.SameTransparency = false;
        window.TaskbarClearSlider.Value = 0.45;
        Clear("goes its own way when parted", settings is { Transparency: 0.25, TaskbarTransparency: 0.45 });
        window.GoTo("Appearance", "Taskbar");
        settings.SameTransparency = true;
        Clear("gives the island its own when joined on its page", settings is { Transparency: 0.45, TaskbarTransparency: 0.45 });
        settings.SameTransparency = false;
        Clear("of an older Divi keeps what it looked like", Settings.Read("{\"Transparency\":0.5,\"TaskbarLook\":\"Notch\",\"TaskbarTransparency\":null}").TaskbarTransparency == 0.5
            && Settings.Read("{\"Transparency\":0.5,\"SameTransparency\":false,\"TaskbarLook\":\"Notch\",\"TaskbarTransparency\":null}").TaskbarTransparency is null);
        settings.TaskbarFull = true;
        settings.TaskbarBackground = TaskbarBackground.Opaque;
        Clear("goes away for opaque", window.TaskbarClearCard.Visibility == Visibility.Collapsed);
        settings.TaskbarBackground = TaskbarBackground.Translucent;
        Clear("comes back for translucent", window.TaskbarClearCard.Visibility == Visibility.Visible);
        settings.TaskbarFull = false;
        window.GoTo("Appearance", "Taskbar");
        window.TaskbarClearCard.BringIntoView();
        await Shot(window, folder, "taskbar-transparency", 500);

        window.Designs.SelectedIndex = 2;
        string looks = "";
        for (int i = 0; i < 4; i++) { window.Looks.SelectedIndex = i; looks += $"{settings.TaskbarLook}: {window.LookNote.Text[..5]}; "; }
        log.Add($"{(looks == "Glass: One f; Notch: Curve; Facet: Rises; Trio: Three; " ? "ok" : "WRONG")}: taskbar cards {looks}");
        log.Add($"{(settings is { Design: IslandDesign.Facet, TaskbarLook: TaskbarLook.Trio } ? "ok" : "WRONG")}: design and look");
        window.GoTo("Appearance", "Taskbar");
        await Task.Delay(100);
        // From every tab to every other page: what shows belongs to the page and the tab picked.
        int moves = 0, mixed = 0;
        for (int from = 0; from < window.Pages.Children.Count; from++)
            for (int page = 0; page < window.Nav.Items.Count; page++)
            {
                Open(window, from);
                window.Nav.SelectedIndex = page;
                moves++;
                var shown = window.Pages.Children.OfType<FrameworkElement>().Where(p => p.Visibility == Visibility.Visible).ToArray();
                if (shown is not [var one] || one.Uid != window.PageTitle.Text || (string)one.Tag != (string)window.Tabs.SelectedItem) mixed++;
            }
        log.Add($"{(mixed == 0 ? "ok" : "WRONG")}: {moves} ways from tab to page, {mixed} showed something else");
        window.GoTo("Appearance", "Taskbar");
        window.AnimationNote.BringIntoView();
        await Shot(window, folder, "animations", 900);
        foreach (var style in Enum.GetValues<WindowAnimation>())
        {
            window.Animations.SelectedIndex = (int)style;
            await Task.Delay(120);
            string name = ((TextBlock)((StackPanel)((ListBoxItem)window.Animations.SelectedItem).Content).Children[1]).Text;
            bool saved = Settings.Read(settings.Written()).WindowAnimation == style;
            log.Add($"{(settings.WindowAnimation == style && saved && name.Replace(" ", "").Equals(style.ToString(), StringComparison.OrdinalIgnoreCase) ? "ok" : "WRONG")}: animation {name}: {window.AnimationNote.Text}");
        }
        log.Add($"{(Settings.Read("{}").WindowAnimation == WindowAnimation.Glide ? "ok" : "WRONG")}: settings from before get Glide");
        window.Animations.SelectedIndex = (int)WindowAnimation.BlackHole;
        await Shot(window, folder, "animations-playing", 650);
        await Task.Delay(2500);
        await Shot(window, folder, "animations-after", 100);

        await SwitchTest(window, log);
        await GuideTest(window, island, settings, folder, log);
        File.WriteAllLines(Path.Combine(folder, "settings.txt"), log);
        app.Shutdown();

        // Tabs that were never open have no visuals yet, so these are found by their place in the page.
        static IEnumerable<ToggleButton> Hidden(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is ToggleButton box) yield return box;
                foreach (var inner in Hidden(child)) yield return inner;
            }
        }
    }

    /// <summary>The System page in every design and text size, with small and large numbers. No name may be cut off.</summary>
    private static async Task SystemTest(Application app, string folder)
    {
        var log = new List<string>();
        foreach (var design in Enum.GetValues<IslandDesign>())
            foreach (double text in new[] { Settings.MinText, 1, Settings.MaxText })
            {
                var island = new MainWindow(new Settings { Design = design, TextSize = text }) { IsDemo = true };
                island.Show();
                island.SetOpen(true);
                island.GoTo(MainWindow.Page.System);
                foreach (bool large in new[] { false, true })
                {
                    island.ShowStats(large ? new(1, 127.6, 128, 3726, 3726, 88_800_000, 9_000_000) : new(0.11, 8.3, 15.8, 72, 237, 32_000, 4_000));
                    await Shot(island, folder, $"{design}-{text:F1}-{(large ? "large" : "small")}", 450);
                    foreach (var name in new[] { island.CpuName, island.MemoryName, island.DiskName, island.NetName })
                    {
                        var words = new FormattedText(name.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                            new Typeface(name.FontFamily, name.FontStyle, name.FontWeight, name.FontStretch), name.FontSize, Brushes.White, 1);
                        log.Add($"{(words.Width <= name.ActualWidth + 1 ? "ok" : "CUT OFF")}: {design} {text:F1} '{name.Text}' {words.Width:F0} in {name.ActualWidth:F0}");
                    }
                    log.Add($"  dials: {island.MemoryGauge.Text} | {island.DiskGauge.Text} | {island.MemoryGauge.ToolTip} | {island.DiskGauge.ToolTip}");
                }
                island.Close();
            }
        var real = new SystemInfo().Read();
        log.Add($"this PC: RAM {real.MemoryUsedGb:F1} of {real.MemoryTotalGb:F1}, {SystemInfo.Drive} {real.DiskFreeGb:F0} of {real.DiskTotalGb:F0} free");
        File.WriteAllLines(Path.Combine(folder, "system.txt"), log);
        app.Shutdown();
    }

    /// <summary>Counts what goes online, and can answer as if any song were found.</summary>
    private sealed class CoverWeb(byte[] picture) : System.Net.Http.HttpMessageHandler
    {
        public int Searches, Pictures;
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage ask, CancellationToken stop)
        {
            await Task.Delay(60, stop);
            string address = ask.RequestUri!.ToString();
            bool search = address.Contains("/search?");
            if (search) Interlocked.Increment(ref Searches); else Interlocked.Increment(ref Pictures);
            string term = search ? Uri.UnescapeDataString(address.Split("term=")[1].Split('&')[0]) : "";
            int cut = term.IndexOf(" by ", StringComparison.Ordinal);
            string json = cut < 0 ? "{\"results\":[]}" : $"{{\"results\":[{{\"trackName\":\"{term[..(cut + 3)]}\",\"artistName\":\"{term[(cut + 4)..]}\",\"artworkUrl100\":\"https://example.invalid/100x100bb.jpg\"}}]}}";
            return new() { Content = search ? new System.Net.Http.StringContent(json) : new System.Net.Http.ByteArrayContent(picture) };
        }
    }

    /// <summary>HD covers stay in memory only: repeats, going back, no internet, and the old saved ones.</summary>
    private static async Task CoversKept(List<string> log, string folder)
    {
        void Check(bool good, string what) => log.Add($"{(good ? "ok   " : "WRONG")} {what}");
        var real = HdCovers.Web;
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new RenderTargetBitmap(1000, 1000, 96, 96, PixelFormats.Pbgra32)));
        using var picture = new MemoryStream();
        encoder.Save(picture);
        var web = new CoverWeb(picture.ToArray());
        HdCovers.Web = new(web);
        Task<BitmapSource?> Play(int n) => HdCovers.Find($"Example {n} by", "Someone");

        var same = await Task.WhenAll(Play(1), Play(1), Play(1));
        Check(same.All(s => s is { PixelWidth: 1000 }) && web.Pictures == 1, $"one song told three times at once: {web.Pictures} download");
        await Play(1);
        Check(web.Pictures == 1, $"the song on repeat: still {web.Pictures} download");
        for (int n = 2; n <= HdCovers.Kept; n++) await Play(n);
        await Play(1);
        Check(web.Pictures == HdCovers.Kept, $"back to the first of {HdCovers.Kept} songs: {web.Pictures} downloads");
        await Play(HdCovers.Kept + 1);
        await Play(1);
        Check(web.Pictures == HdCovers.Kept + 1, $"one more song, the last played one stays: {web.Pictures} downloads");
        await Play(2);
        Check(web.Pictures == HdCovers.Kept + 2, $"the longest unplayed one had gone and loads again: {web.Pictures} downloads");
        int searches = web.Searches;
        bool none = await HdCovers.Find("Unknown", "Nobody") is null;
        int asked = web.Searches - searches;
        none &= await HdCovers.Find("Unknown", "Nobody") is null;
        Check(none && web.Searches - searches == asked, "a song without a match gives no cover and isn't asked twice");

        // A real dead connection, then the web comes back.
        HdCovers.Web = new(new System.Net.Http.HttpClientHandler { Proxy = new System.Net.WebProxy("http://127.0.0.1:9"), UseProxy = true }) { Timeout = TimeSpan.FromSeconds(10) };
        Check(await Play(50) is null, "no internet: no sharp cover, the player's stays");
        Check(await Play(1) is not null, "no internet: a cover still in memory shows");
        HdCovers.Web = new(web);
        Check(await Play(50) is not null, "internet back: the same song gets its cover");
        HdCovers.Web = real;

        string old = Directory.CreateDirectory(Path.Combine(folder, "old covers")).FullName, saved = Path.Combine(old, "0123456789ABCDEF0123.jpg"), other = Path.Combine(old, "holiday.jpg");
        File.WriteAllText(saved, ""); File.WriteAllText(other, "");
        HdCovers.RemoveSaved(old);
        Check(!File.Exists(saved) && File.Exists(other), "old saved covers go, a file that isn't Divi's stays");
        File.Delete(other);
        HdCovers.RemoveSaved(old);
        Check(!Directory.Exists(old), "the empty folder goes too");
    }

    /// <summary>HD covers: which matches are taken and which are refused, then real look-ups of example songs.</summary>
    private static async Task CoversTest(Application app, string folder)
    {
        var log = new List<string>();
        const string A = "https://x/100x100bb.jpg";
        (string Title, string Artist, (string, string, string)[] Found, bool Take)[] cases =
        [
            ("Kesariya (From \"Brahmastra\")", "Pritam, Arijit Singh, Amitabh Bhattacharya", [("Kesariya (From \"Brahmastra\")", "Pritam, Arijit Singh & Amitabh Bhattacharya", A)], true),
            ("Kesariya", "Arijit Singh", [("Kesariya (Dance Mix)", "Pritam & Arijit Singh", A)], false),
            ("Blinding Lights", "The Weeknd", [("Blinding Lights (Live)", "The Weeknd", A)], false),
            ("Blinding Lights - Live", "The Weeknd", [("Blinding Lights (Live)", "The Weeknd", A)], true),
            ("Blinding Lights", "The Weeknd", [("Blinding Lights", "Someone Else", A)], false),
            ("Blinding Lights", "The Weeknd", [("Save Your Tears", "The Weeknd", A)], false),
            ("Hukum - Thalaivar Alappara (From \"Jailer\")", "Anirudh Ravichander", [("Hukum - Thalaivar Alappara", "Anirudh Ravichander & Super Subu", A)], true),
            ("Song feat. Guest", "Main Artist", [("Song (feat. Guest)", "Main Artist", A)], true),
            ("Café del Mar", "Energy 52", [("Cafe Del Mar", "Energy 52", A)], true),
            ("Official Video | Some Song", "Some Channel", [("Some Song", "Some Singer", A)], false),
        ];
        int wrong = 0;
        foreach (var c in cases)
        {
            bool took = HdCovers.Best(c.Title, c.Artist, c.Found) is not null;
            if (took != c.Take) wrong++;
            log.Add($"{(took == c.Take ? "ok   " : "WRONG")} {(took ? "took   " : "refused")} '{c.Title}' / '{c.Artist}' -> '{c.Found[0].Item1}' / '{c.Found[0].Item2}'");
        }
        log.Add($"matching: {cases.Length - wrong} of {cases.Length} as expected");

        // A small picture stays its own size; a huge one is brought down to the HD size.
        foreach (int size in new[] { 300, 1600 })
        {
            var big = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(big));
            using var bytes = new MemoryStream();
            encoder.Save(bytes);
            var picture = HdCovers.Picture(bytes.ToArray());
            log.Add($"picture {size} px -> {picture?.PixelWidth}x{picture?.PixelHeight}");
        }

        (string, string)[] songs =
        [
            ("Kesariya (From \"Brahmastra\")", "Pritam, Arijit Singh, Amitabh Bhattacharya"),
            ("Blinding Lights", "The Weeknd"),
            ("Hukum - Thalaivar Alappara (From \"Jailer\")", "Anirudh Ravichander"),
            ("\u591C\u306B\u99C6\u3051\u308B", "YOASOBI"),
            ("Example That Does Not Exist Zzq", "Nobody Zzq"),
        ];
        foreach (var (title, artist) in songs)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var art = await HdCovers.Find(title, artist);
            log.Add($"online '{title}' / '{artist}': {(art is null ? "none" : $"{art.PixelWidth}x{art.PixelHeight}")} in {watch.ElapsedMilliseconds} ms");
            if (art is null) continue;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(art));
            using var file = File.Create(Path.Combine(folder, $"cover-{songs.ToList().IndexOf((title, artist))}.png"));
            encoder.Save(file);
        }
        var again = System.Diagnostics.Stopwatch.StartNew();
        await HdCovers.Find(songs[1].Item1, songs[1].Item2);
        log.Add($"second look-up from memory: {again.ElapsedMilliseconds} ms");
        await CoversKept(log, folder);

        // The size of the cover the current player gives Windows. Only the size: no song or name is written.
        var media = new MediaService(app.Dispatcher);
        await media.StartAsync();
        await Task.Delay(2500);
        log.Add(media.Track is { } now
            ? $"player's cover now: {(now.Art is { } given ? $"{given.PixelWidth}x{given.PixelHeight}, HD wanted {HdCovers.Wanted(given)}" : "none")}"
            : "player's cover now: nothing playing");

        // The full-screen lyrics cover (520 points, 650 pixels at 125%) from a 192 (before), 300 (Spotify) and 1000 pixel (HD) example.
        var sheet = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Background = Brushes.Black };
        foreach (int size in new[] { 192, 300, 1000 })
        {
            var example = Paint(size, size, dc =>
            {
                dc.PushTransform(new ScaleTransform(size / 1000.0, size / 1000.0));
                dc.DrawRectangle(new LinearGradientBrush(Colors.OrangeRed, Colors.DeepPink, 60), null, new Rect(0, 0, 1000, 1000));
                dc.DrawEllipse(Brushes.Gold, null, new Point(640, 380), 220, 220);
                for (int i = 0; i < 12; i++) dc.DrawLine(new Pen(Brushes.White, 3), new Point(80, 700 + i * 22), new Point(920, 700 + i * 22));
                dc.DrawText(new FormattedText("EXAMPLE", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Black"), 150, Brushes.White, 1), new Point(90, 90));
                dc.Pop();
            });
            sheet.Children.Add(new System.Windows.Controls.Border { Width = 520, Height = 520, Margin = new(20), CornerRadius = new(20), Background = CoverArt.Brush(example) });
        }
        sheet.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        sheet.Arrange(new Rect(sheet.DesiredSize));
        var shot = new RenderTargetBitmap((int)(sheet.DesiredSize.Width * 1.25), (int)(sheet.DesiredSize.Height * 1.25), 120, 120, PixelFormats.Pbgra32);
        shot.Render(sheet);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shot));
        using (var file = File.Create(Path.Combine(folder, "compare.png"))) png.Save(file);

        File.WriteAllLines(Path.Combine(folder, "covers.txt"), log);
        app.Shutdown();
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
        island.ShowUsage(new(2_170_000, 12_600_000, [], null, []));
        await Shot(island, folder, "U1-no-codex");
        island.ShowUsage(new(840_000, 12_600_000, [new(47, 300, soon), new(7, 10080, soon.AddDays(6))], DateTime.Now.AddMinutes(-72), [new(63, 300, soon), new(100, 10080, soon.AddDays(3))]));
        await Shot(island, folder, "U2-limits");
        settings.Clock24 = !settings.Clock24;
        settings.TextSize = Settings.MaxText;
        island.ShowUsage(new(840_000, 12_600_000, [new(47, 300, DateTime.Now.AddMinutes(-5)), new(93, 10080, soon.AddDays(1))], DateTime.Now.AddMinutes(-72), [new(63, 300, soon), new(100, 10080, soon.AddDays(3))]));
        await Shot(island, folder, "U3-big");
        island.ShowUsageApps(true, false);
        await Shot(island, folder, "U4-big-claude");
        settings.TextSize = 1;
        await Shot(island, folder, "U5-claude");
        island.ShowUsageApps(false, true);
        await Shot(island, folder, "U6-codex");
        island.ShowUsageApps(false, false);
        await Shot(island, folder, "U7-none");
        island.ShowUsageApps(true, true);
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
        foreach (var design in new[] { IslandDesign.Notch, IslandDesign.Trio })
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

        await CoverTest(folder);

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
        List<LyricLine> own = [Sung(0, ""), Sung(60, "\u3053\u308C\u306F\u4F8B\u3067\u3059"), Sung(70, "\u4ECA\u65E5\u306F\u3044\u3044\u5929\u6C17\u3067\u3059\u306D"), Sung(78, "\u3053\u306E\u884C\u3092\u8AAD\u3093\u3067\u304F\u3060\u3055\u3044"), Sung(84, "\u6B21\u306E\u4F8B\u306F\u3082\u3063\u3068\u9577\u3044\u884C\u306B\u306A\u308A\u307E\u3059"), Sung(90, "\u77ED\u3044\u884C")];
        var letters = Romanize.Song([.. own.Select(l => l.Text)]);
        SongLyrics foreign = new(true, [.. own.Select((l, i) => l with { Text = letters[i] })], own);
        settings.LyricsOriginal = false;
        island.Media.LoadDemo(Cover());
        island.DemoLyrics(foreign);
        await Shot(island, folder, "Z1-letters");
        settings.LyricsOriginal = true;
        island.DemoLyrics(foreign);
        await Shot(island, folder, "Z2-original");
        settings.LyricsOriginal = false;
        settings.TextSize = Settings.MaxText;
        island.Media.LoadDemo(Cover());
        island.DemoLyrics(foreign);
        await Shot(island, folder, "Z3-big");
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

        // The month: the big day opens it, a day closes it.
        var log = new List<string>();
        string View() => island.MonthView.IsHitTestVisible ? "month" : island.CalendarView.IsHitTestVisible ? "ribbon" : "other";
        void Click(MonthGrid element, Point at)
        {
            var hit = island.InputHitTest(element.TranslatePoint(at, island)) as DependencyObject;
            while (hit is not null && hit != element) hit = VisualTreeHelper.GetParent(hit);
            log.Add(hit is null ? "ERROR: not on top there" : "clicked");
            island.MonthDays.ClickAt(at);
        }
        island.ShowMonth(true);
        for (int i = 1; i <= 4; i++) await Shot(island, folder, $"W0-opening-{i}", 60);
        await Shot(island, folder, "W1-month");
        log.Add($"opened: {View()}, {island.MonthDays.Month:yyyy-MM}, rows {island.MonthDays.Rows}");
        var picked = DateTime.Today.AddDays(8);
        Click(island.MonthDays, island.MonthDays.PlaceOf(picked));
        await Shot(island, folder, "W2-picked");
        log.Add($"after a day: {View()}, ribbon on the day {island.Ribbon.Day == picked}");
        island.ShowMonth(true);
        await Shot(island, folder, "W3-two-days");
        Click(island.MonthDays, island.MonthDays.PlaceOf(picked));
        await Task.Delay(300);
        log.Add($"same day again: {View()}, still on it {island.Ribbon.Day == picked}");
        island.ShowMonth(true);
        foreach (var (year, month) in new[] { (2027, 1), (2027, 5), (2026, 2), (2028, 2) })
        {
            island.MonthDays.GoTo(new(year, month, 1));
            await Shot(island, folder, $"W4-{year}-{month:00}");
            // Every day has to be where it is drawn.
            var first = new DateTime(year, month, 1);
            int wrong = 0;
            for (int day = 0; day < DateTime.DaysInMonth(year, month); day++)
                if ((int)(island.MonthDays.PlaceOf(first.AddDays(day)).X / (island.MonthDays.ActualWidth / 7)) != (int)first.AddDays(day).DayOfWeek || island.MonthDays.PlaceOf(first.AddDays(day)).Y > island.MonthDays.ActualHeight) wrong++;
            log.Add($"{first:yyyy-MM}: rows {island.MonthDays.Rows}, days in the wrong column or outside: {wrong}");
        }
        settings.TextSize = Settings.MaxText;
        island.MonthDays.GoTo(new(2027, 5, 1));
        await Shot(island, folder, "W5-big");
        settings.TextSize = 1;
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            settings.Design = design;
            island.MonthDays.Open(picked, DateTime.Today);
            await Shot(island, folder, $"W6-{design}");
        }
        settings.Design = IslandDesign.Notch;
        island.SetOpen(false);
        await Task.Delay(400);
        island.SetOpen(true);
        await Task.Delay(400);
        log.Add($"closed and opened again: {View()}");
        island.ShowMonth(true);
        island.Turn(1);
        island.Turn(-1);
        await Task.Delay(400);
        log.Add($"another page and back: {View()}");
        island.Ribbon.GoTo(DateTime.Today);
        File.WriteAllLines(Path.Combine(folder, "month.txt"), log);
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
            Open(app2, i);
            await Shot(app2, folder, $"9-app-{i}");
            if (app2.Pages.Children[i] is FrameworkElement page && page.ActualHeight > app2.Scroller.ViewportHeight)
            {
                app2.Scroller.ScrollToBottom();
                await Shot(app2, folder, $"9-app-{i}-end");
            }
        }
        // The size choice is a group of three, kept in code.
        app2.GoTo("Appearance", "Taskbar");
        app2.LargeChoice.IsChecked = true;
        string sizes = $"large {fresh.TaskbarSize}";
        app2.SmallChoice.IsChecked = true;
        sizes += $", small {fresh.TaskbarSize}";
        app2.NormalChoice.IsChecked = true;
        File.WriteAllText(Path.Combine(folder, "sizes.txt"), sizes + $", normal {fresh.TaskbarSize}");
        app2.BatteryChoices.BringIntoView();
        await Shot(app2, folder, "9-battery");
        ((RadioButton)app2.BatteryChoices.Children[4]).IsChecked = true;
        File.WriteAllText(Path.Combine(folder, "battery.txt"), $"picked pill: {fresh.TaskbarBatteryStyle}");
        ((RadioButton)app2.BatteryChoices.Children[1]).IsChecked = true;
        await SettingsTest(app2, island, fresh, folder);
        app2.PillSlider.Value = 9;
        app2.TextSlider.Value = 0;
        File.WriteAllText(Path.Combine(folder, "limits.txt"), $"pill asked 900% got {fresh.PillSize:P0}, text asked 0% got {fresh.TextSize:P0}");
        app2.Close();

        File.WriteAllText(Path.Combine(folder, "done.txt"), "ok");
        island.Close();
        app.Shutdown();
    }

    /// <summary>
    /// Whether the light behind the content reaches every edge of every design, also of ones that are added later.
    /// The last line shows that a light with a size of its own, as before 0.14.1, does not pass.
    /// </summary>
    private static async Task CoverTest(string folder)
    {
        var log = new List<string>();
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            foreach (double pill in new[] { Settings.MinPill, 1, Settings.MaxPill })
            {
                var settings = new Settings { Design = design, PillSize = pill, TextSize = pill == 1 ? 1 : Settings.MaxText, Outline = true };
                var island = new MainWindow(settings) { IsDemo = true };
                island.Show();
                foreach (bool music in new[] { false, true })
                {
                    string name = $"{design} {pill:P0} {(music ? "music" : "message")}";
                    if (music) { island.Media.LoadDemo(Cover()); island.SetOpen(true); island.GoTo(MainWindow.Page.Now); }
                    else island.ShowAlert(new Icon("claude", 32) { Foreground = Brushes.White }, "Claude", "Example has answered", Color.FromRgb(0xD9, 0x77, 0x57), 60, glow: true);
                    int most = 0;
                    for (int frame = 0; frame < 12; frame++)
                    {
                        await Task.Delay(frame < 9 ? 25 : 400); // Also while it springs open.
                        most = Math.Max(most, Bare(island, music));
                    }
                    log.Add($"{(most == 0 ? "ok" : "WRONG")}: {name}, bare points {most}");
                    if (pill == 1) await Shot(island, folder, $"G-{design}-{(music ? "music" : "message")}");
                    if (music || design != IslandDesign.Facet || pill != 1) continue;
                    double side = (island.Stage.Width - island.AlertView.Width) / 2 - 12;
                    island.AlertGlow.Margin = new Thickness(side, -12, side, island.Stage.Height - island.AlertView.Height - 12);
                    await Task.Delay(100);
                    log.Add($"(the old way: bare points {Bare(island, false)})");
                    island.AlertGlow.Margin = new Thickness(0);
                }
                island.Close();
            }
        }
        File.WriteAllLines(Path.Combine(folder, "cover.txt"), log);

        // Points inside the island's outline where the light has not been drawn.
        static int Bare(MainWindow island, bool music)
        {
            FrameworkElement light = music ? island.Backdrop : island.AlertGlow;
            var shape = island.Pill.Clip;
            var spot = light.TransformToVisual(island.Pill).TransformBounds(new Rect(light.RenderSize));
            int bare = 0;
            for (double y = 0.5; y < island.Pill.ActualHeight; y++)
                for (double x = 0.5; x < island.Pill.ActualWidth; x++)
                    if (!spot.Contains(x, y) && shape.FillContains(new Point(x, y))) bare++;
            return bare;
        }
    }

    /// <summary>Where a click lands on every switch, the Discord guide from start to end, and Claude's limits asked for live.</summary>
    private static async Task SettingsTest(SettingsWindow window, MainWindow island, Settings settings, string folder)
    {
        var log = new List<string>();
        await SwitchTest(window, log);
        await GuideTest(window, island, settings, folder, log);
        await LimitsTest(folder, log);
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject top)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(top); i++)
        {
            var child = VisualTreeHelper.GetChild(top, i);
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }

    private static void Open(SettingsWindow window, int panel)
    {
        var page = (FrameworkElement)window.Pages.Children[panel];
        window.GoTo(page.Uid, (string)page.Tag);
    }

    private static async Task SwitchTest(SettingsWindow window, List<string> log)
    {
        int switches = 0, wrong = 0;
        for (int i = 0; i < window.Pages.Children.Count; i++)
        {
            Open(window, i);
            await Task.Delay(200);
            foreach (var box in Below(window.Pages.Children[i]).OfType<CheckBox>().Where(b => b.Style == window.FindResource("Switch")))
            {
                box.BringIntoView();
                await Task.Delay(30);
                switches++;
                bool Lands(double x, double y)
                {
                    var hit = window.InputHitTest(box.TranslatePoint(new Point(x, y), window)) as DependencyObject;
                    while (hit is not null and not Window) { if (hit == box) return true; hit = VisualTreeHelper.GetParent(hit); }
                    return false;
                }
                double middle = (box.ActualHeight - 4) / 2, right = box.ActualWidth - 37;
                bool enabled = box.IsEnabled;
                if (Lands(right, middle) != enabled || Lands(right - 15, middle) != enabled || Lands(30, 20) || Lands(60, middle) || Lands(box.ActualWidth / 2, middle) || Lands(right, 4)) { wrong++; log.Add($"WRONG page {i}: {box.Content} {box.Uid}"); }
            }
        }
        log.Add($"switches {switches}, wrong {wrong}");

    }

    private static async Task GuideTest(SettingsWindow window, MainWindow island, Settings settings, string folder, List<string> log)
    {
        window.GoTo("Alerts & apps", "Apps");
        void Click(System.Windows.Controls.Primitives.ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Button Named(Panel body, string text) => Below(body).OfType<Button>().First(b => b.Content as string == text);
        void Check(string what, bool good) => log.Add($"{(good ? "ok" : "WRONG")}: {what}");
        Check("guide starts closed", window.DiscordGuide.Visibility != Visibility.Visible);
        window.DiscordBox.IsChecked = true;
        Click(window.DiscordBox);
        Check("switching on opens the guide at step 1", window.DiscordGuide.Visibility == Visibility.Visible && window.Body1.Visibility == Visibility.Visible);
        await Shot(window, folder, "D1");
        Click(Named(window.Body1, "Next"));
        Check("the eye is off without an ID", !window.EyeButton.IsEnabled || window.DiscordIdBox.Password != "");
        Click(Named(window.Body2, "Next"));
        Check("no ID, no next step", window.Body2.Visibility == Visibility.Visible && window.DiscordIdNote.Visibility == Visibility.Visible);
        await Shot(window, folder, "D2-empty");
        window.DiscordIdBox.Password = "123456789012345678";
        Check("hidden after it is filled in", window.DiscordIdShown.Text == "" && window.DiscordIdShown.Visibility != Visibility.Visible);
        await Shot(window, folder, "D2-hidden");
        Click(window.EyeButton);
        Check("the eye asks first", window.ShowIdAlert.Visibility == Visibility.Visible && window.DiscordIdShown.Text == "");
        await Shot(window, folder, "D3-alert");
        Click(window.ShowIdCancel);
        Check("cancel keeps it hidden", window.ShowIdAlert.Visibility != Visibility.Visible && window.DiscordIdShown.Text == "");
        Click(window.EyeButton);
        Click(window.ShowIdYes);
        Check("show shows it", window.DiscordIdShown is { IsVisible: true, Text: "123456789012345678" });
        await Shot(window, folder, "D4-shown", 2500);
        await Task.Delay(8500);
        Check("hidden again after 10 seconds", window.DiscordIdShown.Text == "" && window.DiscordIdBox.IsVisible);
        Click(window.EyeButton);
        Click(window.ShowIdYes);
        Click(window.GuideButton);
        Click(window.GuideButton);
        Check("closing the guide hides it, and it opens at the same step", window.DiscordIdShown.Text == "" && window.Body2.Visibility == Visibility.Visible);
        Click(window.EyeButton);
        Click(window.ShowIdYes);
        window.GoTo("Features", "Dynamic Island");
        window.GoTo("Alerts & apps", "Apps");
        Check("another page hides it", window.DiscordIdShown.Text == "");
        Click(Named(window.Body2, "Next"));
        await Shot(window, folder, "D5");
        Click(Named(window.Body3, "Next"));
        Check("nothing saved before Connect", settings.DiscordAppId == "");
        await Shot(window, folder, "D6");
        Click(Named(window.Body4, "Back"));
        Check("back", window.Body3.Visibility == Visibility.Visible);
        Click(Named(window.Body3, "Next"));
        Click(window.ConnectButton);
        island.Discord.Stop(); // The real Discord, if it is open, would refuse the example ID.
        Check("connect saves the ID", settings is { DiscordAppId: "123456789012345678", Discord: true });
        void Discord(DiscordLink state) => typeof(DiscordVoice).GetMethod("Set", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(island.Discord, [state]);
        Discord(DiscordLink.Asking);
        await Shot(window, folder, "D7-asking");
        Discord(DiscordLink.On);
        Check("the guide closes when connected", window.DiscordGuide.Visibility != Visibility.Visible);
        await Shot(window, folder, "D8-connected");
        Click(window.GuideButton);
        await Shot(window, folder, "D9-connected-open");
        Discord(DiscordLink.Refused);
        Check("stays open when refused", window.DiscordGuide.Visibility == Visibility.Visible);
        await Shot(window, folder, "D10-refused");

    }

    private static async Task LimitsTest(string folder, List<string> log)
    {
        var before = await Task.Run(new Usage().Read);
        var began = DateTime.Now;
        await ClaudeLimits.Ask();
        var after = await Task.Run(new Usage().Read);
        log.Add($"claude: found {AgentPrograms.Claude() is not null}, took {(DateTime.Now - began).TotalSeconds:F1} s, newer {after.ClaudeAt > began}, {string.Join(" | ", before.Claude.Select(c => $"{c.Period} {c.Used}%"))} -> {string.Join(" | ", after.Claude.Select(c => $"{c.Period} {c.Used}% until {c.Resets}"))}, asks again now {ClaudeLimits.ShouldAsk(after.ClaudeAt)}");
        began = DateTime.Now;
        await CodexLimits.Ask();
        after = await Task.Run(new Usage().Read);
        log.Add($"codex: found {AgentPrograms.Codex() is not null}, took {(DateTime.Now - began).TotalSeconds:F1} s, newer {after.CodexAt > began}, {string.Join(" | ", after.Codex.Select(c => $"{c.Period} {c.Used}% until {c.Resets}"))}, asks again now {CodexLimits.ShouldAsk}");
        // The page itself, from opening it to Codex's real numbers.
        string usagePage = "nothing came";
        var real = new MainWindow(new Settings()) { IsDemo = true, DemoOnline = true };
        real.Show();
        await Task.Delay(800);
        typeof(CodexLimits).GetField("_notBefore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, DateTime.MinValue);
        real.KeepOpen(true);
        real.GoTo(MainWindow.Page.Usage);
        real.ShowUsageApps(true, true);
        began = DateTime.Now;
        bool asked = false;
        while (DateTime.Now - began < TimeSpan.FromSeconds(40))
        {
            await Task.Delay(100);
            if (real.CodexNote.Text == "updating…") asked = true;
            else if (asked) { usagePage = $"asked, then {real.CodexShortName.Text} {real.CodexShortNote.Text}, {real.CodexLongName.Text} {real.CodexLongNote.Text} after {(DateTime.Now - began).TotalSeconds:F1} s"; break; }
        }
        log.Add($"usage page: {usagePage}");
        real.Close();
        log.Add($"editors: vscode {Connections.State("vscode")}, antigravity {Connections.State("antigravity")}");
        log.Add($"integrations: claude {Connections.State("claude")}, codex {Connections.State("codex")}");
        File.WriteAllLines(Path.Combine(folder, "settings.txt"), log);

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
                    what = $"{(found.Timed ? "timed" : "plain")}, {found.Lines.Count} lines, English letters {Romanize.EnglishPart(all):P0}, longest {found.Lines.Max(l => l.Text.Length)}, last at {found.Lines[^1].At.TotalSeconds:F0} s, in order {ordered}, original {(found.Original is { } own ? $"{own.Count} lines" : "none")}, alike {(found.Original is null ? 1 : LyricsFinder.Alike(all, string.Join(' ', Romanize.Song([.. found.Original.Select(l => l.Text)])))):F2}";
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
        island.Media.LoadDemo(Cover(), "\u591C\u306B\u99C6\u3051\u308B", "YOASOBI", 261);
        await Step("Japanese song", 6000);
        Click(island.LettersButton);
        await Step("original letters", 500);
        Click(island.LettersButton);
        await Step("English letters again", 500);
        Click(island.LyricsButton);
        await Step("back to buttons, no Aa there", 500);
        Click(island.LyricsButton);
        await Task.Delay(400);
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
            log.Add($"usage, {turn} time {(DateTime.Now - began).TotalMilliseconds:F0} ms: 5 hours {found.FiveHours}, 7 days {found.SevenDays}, limits {string.Join(", ", found.Claude.Select(c => $"{c.Period} {c.Used}% until {c.Resets}"))} noted {found.ClaudeAt}, codex {found.Codex.Count}");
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
        log.AddRange(await Task.Run(() => FindEditors(folder)));
        bool live = AgentPrograms.Codex() is not null;
        await CodexLimits.Ask();
        log.Add($"codex found in the copy: {live}; without it: {CodexLimits.Latest?.Limits.Count ?? 0} limits");
        log.Add($"codex answer read: {string.Join(", ", CodexLimits.Read(System.Text.Json.Nodes.JsonNode.Parse("""{"primary":{"usedPercent":41,"windowDurationMins":300,"resetsAt":1797456712},"secondary":null}""")))}");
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
            File.WriteAllText(Path.Combine(sessions, "rollout-example.jsonl"), "{\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{\"primary\":{\"used_percent\":" + percent + ".0,\"window_minutes\":300,\"resets_at\":" + DateTimeOffset.Now.AddHours(3).ToUnixTimeSeconds() + "},\"secondary\":{\"used_percent\":10.0,\"window_minutes\":10080}}}}\n{}\n");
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

    /// <summary>Looks for editors in made-up folders that are laid out like the real ones.</summary>
    private static List<string> FindEditors(string folder)
    {
        var log = new List<string>();
        var (folders, installed) = (Connections.ProgramFolders, Connections.Installed);
        string programs = Path.Combine(folder, "Programs"), other = Path.Combine(folder, "Other drive");
        try
        {
            foreach (string old in new[] { programs, other }) if (Directory.Exists(old)) Directory.Delete(old, true);
            Connections.ProgramFolders = [programs];
            void Check(string what, string app, string? wanted, params (string Name, string Folder)[] listed)
            {
                Connections.Installed = () => listed;
                string? data = Connections.Editor(app) is { } e ? $"{Path.GetFileName(e.Command)} {Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(e.List)))}" : null;
                log.Add($"{(data == wanted ? "ok" : "WRONG")}: {what}: {data ?? "not found"}");
            }
            void Make(string root, string version, string? command, string data)
            {
                string app = Path.Combine(root, version, "resources", "app");
                Directory.CreateDirectory(app);
                File.WriteAllText(Path.Combine(app, "product.json"), $$"""{"applicationName":"{{command ?? "none"}}","dataFolderName":"{{data}}"}""");
                if (command is null) return;
                Directory.CreateDirectory(Path.Combine(root, "bin"));
                File.WriteAllText(Path.Combine(root, "bin", command + ".cmd"), "");
            }
            Check("nothing there", "antigravity", null);
            Make(Path.Combine(programs, "Antigravity"), "", null, ".antigravity");
            Check("only the agent app", "antigravity", null);
            Make(Path.Combine(other, "AG"), "", "antigravity-ide", ".antigravity-ide");
            Check("the IDE on another drive", "antigravity", "antigravity-ide.cmd .antigravity-ide", ("Antigravity", Path.Combine(programs, "Antigravity")), ("Antigravity IDE (User)", Path.Combine(other, "AG")));
            Make(Path.Combine(programs, "Antigravity"), "", "antigravity", ".antigravity");
            Check("the old editor", "antigravity", "antigravity.cmd .antigravity");
            Make(Path.Combine(programs, "Antigravity IDE"), "", "antigravity-ide", ".antigravity-ide");
            Check("the IDE next to the old editor", "antigravity", "antigravity-ide.cmd .antigravity-ide");
            Check("no VS Code", "vscode", null, ("Antigravity IDE", Path.Combine(other, "AG")));
            Make(Path.Combine(other, "Code"), "0123abcdef", "code", ".vscode");
            Check("VS Code on another drive", "vscode", "code.cmd .vscode", ("Microsoft Visual Studio Code (User)", Path.Combine(other, "Code") + "\\"));
            Check("VS Code with a version in its name", "vscode", "code.cmd .vscode", ("Microsoft Visual Studio Code 1.109.2", Path.Combine(other, "Code")));
        }
        finally { (Connections.ProgramFolders, Connections.Installed) = (folders, installed); }
        return log;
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

    internal static async Task Shot(Window window, string folder, string name, int wait = 700)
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

    /// <summary>The full-screen lyrics, opened with the island's button, through songs with and without lyrics and covers.</summary>
    private static async Task LyricsScreenTest(Application app, string folder)
    {
        var log = new List<string>();
        var settings = new Settings { Lyrics = true, LyricsShown = true };
        var island = new MainWindow(settings) { IsDemo = true, DemoOnline = true };
        app.MainWindow = island;
        island.Show();
        island.Media.LoadDemo(Cover(), "Kesariya", "Arijit Singh", 268);
        island.SetOpen(true);
        island.GoTo(MainWindow.Page.Now);
        await Task.Delay(5000);
        log.Add($"island: {island.LyricsNow}, full button {(island.FullButton.IsHitTestVisible ? "shown" : "hidden")} at {island.FullButton.Margin.Top}");
        await Shot(island, folder, "1-island-button");

        var middle = island.FullButton.TranslatePoint(new(island.FullButton.ActualWidth / 2, island.FullButton.ActualHeight / 2), island);
        var hit = island.InputHitTest(middle) as DependencyObject;
        while (hit is not null && hit != island.FullButton) hit = VisualTreeHelper.GetParent(hit);
        log.Add($"button on top: {hit is not null}");
        island.FullButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(1500);
        var screen = island.Screen;
        log.Add($"screen open: {screen is not null}");
        if (screen is null) { File.WriteAllLines(Path.Combine(folder, "screen.txt"), log); app.Shutdown(); return; }
        log.Add($"screen box {screen.Left},{screen.Top} {screen.ActualWidth}x{screen.ActualHeight}, in front {LyricsScreen.InFront}, {screen.Now}");
        await Picture(screen, "2-full-screen");
        log.Add($"background moving: {screen.MoodMoving}");
        await Task.Delay(2100);
        await Picture(screen, "2b-full-screen-3s-later");
        island.Media.DemoPlaying(false);
        await Picture(screen, "2c-paused");
        island.Media.DemoPlaying(true);

        island.Media.LoadDemo(Wide(), "Hukum", "Anirudh Ravichander", 208);
        await Task.Delay(300);
        log.Add($"next song at once: {screen.Now}");
        await Task.Delay(4500);
        log.Add($"next song later: {screen.Now}");
        await Picture(screen, "3-next-song");

        island.Media.LoadDemo(Bright(), "Example That Does Not Exist Zzq", "Nobody Zzq", 200);
        await Task.Delay(5000);
        log.Add($"unknown song: {screen.Now}");
        await Picture(screen, "4-no-lyrics");

        island.Media.LoadDemo(null, "\u591C\u306B\u99C6\u3051\u308B", "YOASOBI", 261);
        await Task.Delay(6000);
        log.Add($"no cover, Japanese: {screen.Now}");
        await Picture(screen, "5-no-cover");

        await Task.Delay(3500);
        log.Add($"after resting: {screen.Now}");

        screen.Activate();
        var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(screen)!, 0, System.Windows.Input.Key.Escape)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent };
        screen.RaiseEvent(key);
        await Task.Delay(800);
        log.Add($"after Esc: screen {(island.Screen is null ? "closed" : "still open")}, in front {LyricsScreen.InFront}, background moving {screen.MoodMoving}");

        File.WriteAllLines(Path.Combine(folder, "screen.txt"), log);
        app.Shutdown();

        async Task Picture(Window window, string name)
        {
            await Task.Delay(900);
            var root = (FrameworkElement)window.Content;
            double dots = VisualTreeHelper.GetDpi(window).PixelsPerInchX;
            var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * dots / 96), (int)(root.ActualHeight * dots / 96), dots, dots, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }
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
