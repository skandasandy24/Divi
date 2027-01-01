#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>
/// Tests for the taskbar, debug builds only. Divi.exe --taskbar folder draws the looks with made-up
/// apps. Divi.exe --taskbar-live folder puts the bar in the place of the Windows taskbar for half a
/// minute and writes down what happened. Window titles are never written down.
/// </summary>
internal static class DebugTaskbar
{
    public static async Task Draw(Application app, string folder, Func<Window, string, int, Task> shot, BitmapSource cover)
    {
        var settings = new Settings { Clock24 = true };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var apps = new List<(BarApp, ImageSource)>();
        string[] files = ["explorer.exe", @"System32\notepad.exe", @"System32\mspaint.exe", "regedit.exe", @"System32\Taskmgr.exe", @"System32\cmd.exe", @"System32\control.exe"];
        foreach (string file in files)
        {
            string path = Path.Combine(windows, file);
            if (await OpenApps.Picture(path) is not { } picture) continue;
            int n = apps.Count;
            apps.Add((new(file, file, "Example " + n, path, n is 1 or 2 or 3 ? [new(n, "Example", null, path)] : []), picture));
        }

        // Something to look through: stripes and a picture, filling the bottom of the screen.
        var behind = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Left = 0, Width = SystemParameters.PrimaryScreenWidth, Height = 300, Top = SystemParameters.PrimaryScreenHeight - 300,
        };
        string wall = Path.Combine(folder, "wall.jpg");
        behind.Background = File.Exists(wall)
            ? new ImageBrush(new BitmapImage(new Uri(wall))) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom }
            : new LinearGradientBrush(Colors.Teal, Colors.Orange, 0);
        behind.Content = new TextBlock { Text = "Words behind the glass, to see the blur. Words behind the glass, to see the blur. Words behind", FontSize = 34, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 24) };
        behind.Show();

        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { }, demo: true);
        bar.Show();
        foreach (var look in Enum.GetValues<TaskbarLook>())
        {
            settings.TaskbarLook = look;
            island.Media.ClearDemo();
            bar.Demo(apps, 1);
            await shot(bar, $"B{(int)look}a-quiet", 500);
            island.Media.LoadDemo(cover);
            await shot(bar, $"B{(int)look}b-music", 900);
            if (look == TaskbarLook.Glass) bar.RealGlass();
            await Task.Delay(400);
            Screen(Path.Combine(folder, $"S{(int)look}.png"), behind);
        }

        // Full width: every look on every background, pictured over the wallpaper.
        settings.TaskbarFull = true;
        foreach (var look in Enum.GetValues<TaskbarLook>())
            foreach (var background in Enum.GetValues<TaskbarBackground>())
            {
                settings.TaskbarLook = look;
                settings.TaskbarBackground = background;
                bar.Demo(apps, 1);
                if (background == TaskbarBackground.Translucent) bar.RealGlass();
                await Task.Delay(700);
                Screen(Path.Combine(folder, $"F{(int)look}{(char)('a' + (int)background)}-{look}-{background}.png"), behind);
            }
        settings.TaskbarLeft = true;
        settings.TaskbarLook = TaskbarLook.Glass;
        settings.TaskbarBackground = TaskbarBackground.Opaque;
        bar.Demo(apps, 1);
        await Task.Delay(700);
        Screen(Path.Combine(folder, "F9-left.png"), behind);
        File.WriteAllText(Path.Combine(folder, "full.txt"), bar.StateNow);

        // Every battery style at four levels, the right end of the bar only.
        settings.TaskbarLeft = false;
        foreach (var style in Enum.GetValues<BatteryStyle>())
        {
            settings.TaskbarBatteryStyle = style;
            int i = 0;
            foreach (var (percent, plugged) in ((int, bool)[])[(85, false), (45, false), (15, false), (60, true), (100, true)])
            {
                bar.DemoBattery(percent, plugged);
                await Task.Delay(250);
                Corner(Path.Combine(folder, $"P{(int)style}{i++}-{style}-{percent}{(plugged ? "-plugged" : "")}.png"));
            }
        }
        bar.DemoBattery(76, false);
        settings.TaskbarLeft = settings.TaskbarFull = false;
        settings.TaskbarLook = TaskbarLook.Glass;

        island.Media.LoadDemo(cover, "A very long song name that can never fit on a taskbar", "And an artist with a long name as well");
        await shot(bar, "B4-long", 900);
        bar.Demo([.. Enumerable.Range(0, 34).Select(i => (new BarApp("x" + i, null, "X", "x", [new(i + 1, "X", null, "x")]), apps[i % apps.Count].Item2))], 5);
        await shot(bar, "B5-many", 1500);
        File.WriteAllText(Path.Combine(folder, "draw.txt"), bar.StateNow);
        Environment.Exit(0);
    }

    /// <summary>Every look at several levels of transparency, pictured over something bright.</summary>
    public static async Task Clear(Application app, string folder, BitmapSource cover)
    {
        var log = new List<string>();
        void Check(string what, bool good) => log.Add($"{(good ? "ok" : "WRONG")}: {what}");
        static string Alphas(Brush b) => b is LinearGradientBrush g ? string.Join("-", g.GradientStops.Select(s => s.Color.A)) : ((SolidColorBrush)b).Color.A.ToString();

        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        island.Media.LoadDemo(cover);
        var behind = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Left = 0, Width = SystemParameters.PrimaryScreenWidth, Height = 120, Top = SystemParameters.PrimaryScreenHeight - 120, Background = new LinearGradientBrush(Colors.Teal, Colors.Orange, 0),
        };
        behind.Show();
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { }, demo: true);
        bar.Show();

        // As it was before there was a slider.
        Check($"Glass by itself: {Alphas(bar.FillNow)}", Windows10.Here || Alphas(bar.FillNow) == "115-140");
        settings.TaskbarLook = TaskbarLook.Notch;
        settings.Transparency = 0.3;
        Check($"the others do not follow the island: {Alphas(bar.FillNow)}", Alphas(bar.FillNow) == "255");
        settings.TaskbarFull = true;
        Check($"translucent strip by itself: {Alphas(bar.FillNow)}", Windows10.Here || Alphas(bar.FillNow) == "128");
        settings.TaskbarFull = false;

        foreach (double clear in (double[])[0, 0.125, 0.25, 0.375, 0.5])
        {
            settings.TaskbarTransparency = clear;
            foreach (var look in Enum.GetValues<TaskbarLook>())
            {
                settings.TaskbarLook = look;
                if (look == TaskbarLook.Glass) bar.RealGlass();
                await Task.Delay(500);
                Screen(Path.Combine(folder, $"{look}-{clear * 100:00}.png"), behind);
                string alphas = Alphas(bar.FillNow);
                double left = Math.Max(1, 255 * (1 - clear));
                Check($"{look} at {clear:P0}: {alphas}", Math.Abs(alphas.Split('-').Average(int.Parse) - left) <= 1 && (look == TaskbarLook.Glass || !alphas.Contains('-')));
            }
            settings.TaskbarFull = true;
            settings.TaskbarBackground = TaskbarBackground.Translucent;
            bar.RealGlass();
            await Task.Delay(500);
            Screen(Path.Combine(folder, $"Strip-{clear * 100:00}.png"), behind);
            settings.TaskbarBackground = TaskbarBackground.Opaque;
            Check($"opaque stays opaque at {clear:P0}", Alphas(bar.FillNow) == "255");
            settings.TaskbarBackground = TaskbarBackground.Transparent;
            Check($"transparent stays transparent at {clear:P0}", Alphas(bar.FillNow) == "0");
            settings.TaskbarBackground = TaskbarBackground.Translucent;
            settings.TaskbarFull = false;
        }
        settings.TaskbarLook = TaskbarLook.Trio;
        settings.TaskbarTransparency = 0.5;
        await Task.Delay(300);
        settings.TaskbarTransparency = 0.1; // Without another look in between: repainted in place.
        await Task.Delay(300);
        Screen(Path.Combine(folder, "Trio-dragged-10.png"), behind);

        settings.TaskbarTransparency = 7;
        Check("too much is cut", settings.TaskbarTransparency == Settings.MaxTransparency);
        Check("saved and read", Settings.Read(settings.Written()).TaskbarTransparency == Settings.MaxTransparency && Settings.Read("{}").TaskbarTransparency is null);
        File.WriteAllLines(Path.Combine(folder, "log.txt"), log);
        Environment.Exit(0);
    }

    /// <summary>The bottom right of the screen, where the battery is.</summary>
    private static void Corner(string file)
    {
        var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        int width = Math.Min(700, size.Width), height = 110;
        using var picture = new System.Drawing.Bitmap(width, height);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(size.Width - width, size.Height - height, 0, 0, picture.Size);
        picture.Save(file);
    }

    /// <summary>Takes a picture of the test window and the bar in front of it, which hide everything else there.</summary>
    private static void Screen(string file, Window area)
    {
        var dpi = VisualTreeHelper.GetDpi(area);
        using var picture = new System.Drawing.Bitmap((int)(area.Width * dpi.DpiScaleX), (int)(area.Height * dpi.DpiScaleY));
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen((int)(area.Left * dpi.DpiScaleX), (int)(area.Top * dpi.DpiScaleY), 0, 0, picture.Size);
        picture.Save(file);
    }

    /// <summary>Watches the bar for nine seconds, then ends like a crash, without putting anything back itself.</summary>
    public static async Task Crash(Application app, string folder)
    {
        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        bar.Show();
        for (int i = 0; i < 18; i++)
        {
            await Task.Delay(500);
            File.AppendAllText(Path.Combine(folder, "crash.txt"), $"{i / 2.0}: Windows taskbar {RealTaskbar.Visible}, {bar.StateNow}\n");
        }
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    /// <summary>
    /// Clicks the bar with the real mouse, like a person would, and writes down what opened.
    /// Divi.exe --taskbar-click folder [look]. Takes pictures of the bottom right of the screen.
    /// </summary>
    public static async Task Click(Application app, string folder, string? look)
    {
        var log = new List<string>();
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, "click.txt"), log); }

        var settings = new Settings();
        if (Enum.TryParse<TaskbarLook>(look, out var chosen)) settings.TaskbarLook = chosen;
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        Native.GetCursorPos(out var home);
        try
        {
            bar.Show();
            await Task.Delay(2500);
            Note($"{settings.TaskbarLook}: {bar.StateNow}");
            int n = 0;
            ButtonBase? Named(string name) => Find<ButtonBase>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b) == name);

            // Hover: app icons rise, the rest light up.
            var apps = FindAll<AppButton>(bar);
            if (apps.Count > 0)
            {
                await Hover(apps[0]);
                Around(bar, apps[0], Path.Combine(folder, "H0-app-rises.png"));
            }
            foreach (string name in (string[])["Hidden icons", "Network", "Sound", "Battery", "Calendar", "Notifications"])
                if (Named(name) is { } button)
                {
                    await Hover(button);
                    Around(bar, button, Path.Combine(folder, $"H{++n}-{name.Replace(' ', '-')}.png"));
                }
            SetCursorPos(home.X, home.Y);
            await Task.Delay(400);
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "H9-nothing.png"));

            // Right-click, then a click somewhere else closes the menu again.
            if (apps.Count > 0)
            {
                await Press(apps[0], right: true);
                await Task.Delay(900);
                Note($"right-click {apps[0].Entry.Name}: menu open {bar.MenuOpen}, in front {AppWatch.ClassOf(Native.GetForegroundWindow())}");
                Bottom(Path.Combine(folder, "M0-menu.png"));
                var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                SetCursorPos(size.Width / 2, size.Height / 3);
                mouse_event(0x02, 0, 0, 0, 0);
                await Task.Delay(60);
                mouse_event(0x04, 0, 0, 0, 0);
                await Task.Delay(500);
                Note($"click elsewhere: menu open {bar.MenuOpen}");
                if (bar.MenuOpen) { Keys(0x1B); await Task.Delay(400); }
            }

            // Dragging the third app to the front, with the real mouse.
            if (apps.Count >= 3)
            {
                string before = string.Join(", ", bar.AppsNow.Select(a => a.Name));
                var moving = apps[2];
                var from = moving.PointToScreen(new(moving.ActualWidth / 2, moving.ActualHeight / 2));
                var to = apps[0].PointToScreen(new(apps[0].ActualWidth / 3, apps[0].ActualHeight / 2));
                SetCursorPos((int)from.X, (int)from.Y);
                await Task.Delay(300);
                mouse_event(0x02, 0, 0, 0, 0);
                for (int i = 1; i <= 24; i++)
                {
                    await Task.Delay(16);
                    SetCursorPos((int)(from.X + (to.X - from.X) * i / 24), (int)from.Y);
                    if (i == 12) Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "D0-dragging.png"));
                }
                await Task.Delay(120);
                mouse_event(0x04, 0, 0, 0, 0);
                await Task.Delay(700);
                Note($"drag: before {before}");
                Note($"drag: after  {string.Join(", ", bar.AppsNow.Select(a => a.Name))}");
                Note($"drag: pins   {string.Join(", ", settings.TaskbarPins!.Select(Path.GetFileNameWithoutExtension))}, in front {AppWatch.ClassOf(Native.GetForegroundWindow())}");
                Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "D1-dropped.png"));
            }

            // Behaviours.
            settings.TaskbarNames = true;
            await Task.Delay(700);
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "B0-names.png"));
            settings.TaskbarNames = false;
            settings.TaskbarLeft = true;
            settings.TaskbarSeconds = true;
            settings.TaskbarSize = TaskbarSize.Small;
            await Task.Delay(900);
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "B1-left-small-seconds.png"));
            settings.TaskbarLeft = settings.TaskbarSeconds = false;
            settings.TaskbarSize = TaskbarSize.Large;
            await Task.Delay(900);
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "B2-large.png"));
            Note($"large: {bar.StateNow}, free area {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}");
            settings.TaskbarSize = TaskbarSize.Normal;
            settings.TaskbarMusic = false;
            settings.TaskbarShowDesktop = false;
            await Task.Delay(500);
            Note($"no corner: {Find<Border>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Show desktop")?.Visibility}");
            settings.TaskbarShowDesktop = true;
            if (Find<Border>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Show desktop") is { } corner)
            {
                await Hover(corner);
                Bottom(Path.Combine(folder, "B3-corner.png"));
            }

            settings.TaskbarAutoHide = true;
            var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            SetCursorPos(screen.Width / 2, screen.Height / 3);
            await Task.Delay(1800);
            Note($"auto-hide, mouse away: {bar.StateNow}, free area {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}");
            SetCursorPos(screen.Width / 2, screen.Height - 1);
            await Task.Delay(900);
            Note($"auto-hide, mouse at the edge: {bar.StateNow}");
            if (FindAll<AppButton>(bar).FirstOrDefault() is { } app0) await Hover(app0);
            await Task.Delay(1500);
            Note($"auto-hide, mouse on the bar: {bar.StateNow}");
            SetCursorPos(screen.Width / 2, screen.Height / 3);
            await Task.Delay(1800);
            Note($"auto-hide, mouse gone again: {bar.StateNow}");
            settings.TaskbarAutoHide = false;
            await Task.Delay(900);
            Note($"auto-hide off: {bar.StateNow}, free area {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}");
            foreach (string name in (string[])["Network", "Sound", "Battery", "Notifications", "Calendar", "Hidden icons"])
            {
                if (Named(name) is not { } button) { Note("not found: " + name); continue; }
                var spots = name == "Hidden icons" ? Watch("TopLevelWindowForOverflowXamlIsland") : null;
                await Press(button, right: false);
                await Task.Delay(1300);
                if (spots is not null) { spots.Stop = true; Note($"hidden icons seen at: {string.Join("; ", spots.Seen)}, moved by Divi {bar.OverflowMoves}"); }
                Note($"{name}: in front {AppWatch.ClassOf(Native.GetForegroundWindow())}, Windows taskbar {RealTaskbar.Visible}, {bar.StateNow}");
                Bottom(Path.Combine(folder, $"C{n++}-{name.Replace(' ', '-')}.png"));
                Keys(0x1B);
                await Task.Delay(900);
            }
            Note($"battery: {Named("Battery")?.ToolTip}, shown {Named("Battery")?.IsVisible}");

            // Full width, on each background: hover lights only one button, panels still open.
            settings.TaskbarFull = true;
            foreach (var background in Enum.GetValues<TaskbarBackground>())
            {
                settings.TaskbarBackground = background;
                await Task.Delay(1000);
                Note($"full width {background}: {bar.StateNow}, free area {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}");
                if (Named("Sound") is { } sound) await Hover(sound);
                Bottom(Path.Combine(folder, $"F-{background}-sound.png"));
                if (FindAll<AppButton>(bar).FirstOrDefault() is { } first) await Hover(first);
                Bottom(Path.Combine(folder, $"F-{background}-app.png"));
            }
            if (Named("Network") is { } wifi)
            {
                await Press(wifi, right: false);
                await Task.Delay(1300);
                Note($"full width Network: in front {AppWatch.ClassOf(Native.GetForegroundWindow())}, Windows taskbar {RealTaskbar.Visible}");
                Keys(0x1B);
                await Task.Delay(900);
            }
            if (Named("Hidden icons") is { } caret)
            {
                await Press(caret, right: false);
                await Task.Delay(1500);
                Note($"full width Hidden icons: in front {AppWatch.ClassOf(Native.GetForegroundWindow())}, Windows taskbar {RealTaskbar.Visible}");
                Bottom(Path.Combine(folder, "F-hidden-icons.png"));
                Keys(0x1B);
                await Task.Delay(900);
            }
            settings.TaskbarFull = false;
            await Task.Delay(900);
            Note($"full width off: {bar.StateNow}, free area {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}");

            // Time and date switched off one by one: with neither, the clock goes away.
            string Clock() => Named("Calendar") is { } c ? $"{c.Visibility}, {c.ActualWidth:F0} wide" : "none";
            settings.TaskbarDate = false;
            await Task.Delay(600);
            Note($"no date: clock {Clock()}");
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "T0-no-date.png"));
            settings.TaskbarTime = false;
            await Task.Delay(600);
            Note($"no time, no date: clock {Clock()}");
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "T1-no-clock.png"));
            settings.TaskbarDate = true;
            await Task.Delay(600);
            Note($"only date: clock {Clock()}");
            Around(bar, (FrameworkElement)bar.Content, Path.Combine(folder, "T2-only-date.png"));
            settings.TaskbarTime = true;
            settings.TaskbarMusic = false;
            await Task.Delay(600);
            Note($"no media player: {Named("Play or pause")?.IsVisible}");
        }
        catch (Exception e) { Note(e.ToString()); }
        SetCursorPos(home.X, home.Y);
        bar.Close();
        await Task.Delay(1500);
        Note($"Windows taskbar back {RealTaskbar.Visible && !RealTaskbar.Changed}");
        Environment.Exit(0);
    }

    /// <summary>The Start and Search buttons with the real mouse, in every look: what opens, and that a second click closes it. Part "row" or "looks" does half of it.</summary>
    public static async Task Search(Application app, string folder, string? part)
    {
        var log = new List<string>();
        int wrong = 0;
        void Check(bool good, string text) { if (!good) wrong++; log.Add($"{(good ? "ok   " : "WRONG")} {text}"); File.WriteAllLines(Path.Combine(folder, "search.txt"), log); }
        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        Native.GetCursorPos(out var home);
        try
        {
            bar.Show();
            await Task.Delay(2500);
            // Only the bar, for a check from outside.
            if (part == "hold")
            {
                await Task.Delay(42000);
                return;
            }
            // One click after the other without closing anything by hand: each must do its own thing, soon, and not by Win+S.
            const string isStart = "Start On, Search Off", isSearch = "Start Off, Search On", nothing = "Start Off, Search Off";
            (string Click, string Then)[] row = [("Search", isSearch), ("Search", nothing), ("Search", isSearch), ("Search", nothing), ("Search", isSearch),
                ("Start", isStart), ("Search", isSearch), ("Start", isStart), ("Search", isSearch), ("Start", isStart), ("Search", isSearch), ("Start", isStart), ("Start", nothing), ("Search", isSearch), ("Search", nothing)];
            foreach (var (click, then) in part == "looks" ? [] : row)
            {
                var button = Find<ButtonBase>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b) == click)!;
                await Press(button, right: false);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string now = "";
                while (clock.ElapsedMilliseconds < 3000 && (now = await Task.Run(WindowsSearch.Now)) != then) await Task.Delay(30);
                long took = clock.ElapsedMilliseconds;
                await Task.Delay(700);
                string after = await Task.Run(WindowsSearch.Now);
                Check(now == then && after == then && took < 900 && (then != isSearch || WindowsSearch.How.StartsWith("press"))
                    && (then != nothing || AppWatch.ClassOf(Native.GetForegroundWindow()) != "Windows.UI.Core.CoreWindow"),
                    $"row, {click}: {now} after {took} ms, then {after}{(click == "Search" ? ", " + WindowsSearch.How : "")}, front {AppWatch.ClassOf(Native.GetForegroundWindow())}");
            }

            foreach (var look in part == "row" ? [] : Enum.GetValues<TaskbarLook>())
            {
                settings.TaskbarLook = look;
                await Task.Delay(1000);
                foreach (string name in (string[])(look == 0 ? ["Search", "Start", "Search"] : ["Search", "Start"]))
                {
                    var button = Find<ButtonBase>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b) == name)!;
                    if (name == "Search") { await Hover(button); Around(bar, button, Path.Combine(folder, $"{look}-hover.png")); }
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    await Press(button, right: false);
                    string wanted = name == "Search" ? "Start Off, Search On" : "Start On, Search Off", now = "";
                    while (clock.ElapsedMilliseconds < 3500 && (now = await Task.Run(WindowsSearch.Now)) != wanted) await Task.Delay(40);
                    Check(now == wanted, $"{look}, {name}: {now}, after {clock.ElapsedMilliseconds - 420} ms");
                    await Task.Delay(1200);
                    string front = AppWatch.ClassOf(Native.GetForegroundWindow());
                    Check(front == "Windows.UI.Core.CoreWindow" && !RealTaskbar.Visible, $"{look}, {name}: in front {front}, Windows taskbar {RealTaskbar.Visible}, {bar.StateNow}");
                    var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                    using (var picture = new System.Drawing.Bitmap(size.Width, size.Height))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(0, 0, 0, 0, picture.Size);
                        picture.Save(Path.Combine(folder, $"{look}-{name}.png"));
                    }
                    await Press(button, right: false);
                    await Task.Delay(1200);
                    now = await Task.Run(WindowsSearch.Now);
                    Check(now == "Start Off, Search Off", $"{look}, {name}, second click: {now}");
                    if (now != "Start Off, Search Off") { Keys(0x1B); await Task.Delay(900); }
                    if (name != "Search" || look != 0) continue;
                    // Closed with Esc while the mouse stays on the button: the next click opens it again.
                    await Press(button, right: false);
                    await Task.Delay(1200);
                    Keys(0x1B);
                    await Task.Delay(900);
                    string closed = await Task.Run(WindowsSearch.Now);
                    await Press(button, right: false);
                    await Task.Delay(1200);
                    now = await Task.Run(WindowsSearch.Now);
                    Check(closed == "Start Off, Search Off" && now == "Start Off, Search On", $"{look}, Esc: {closed}, then a click: {now}");
                    Keys(0x1B);
                    await Task.Delay(900);
                }
            }
        }
        catch (Exception e) { Check(false, e.ToString()); }
        SetCursorPos(home.X, home.Y);
        bar.Close();
        await Task.Delay(1500);
        Check(RealTaskbar.Visible && !RealTaskbar.Changed, "Windows taskbar back");
        log.Add($"{wrong} wrong");
        File.WriteAllLines(Path.Combine(folder, "search.txt"), log);
        Environment.Exit(0);
    }

    /// <summary>Only the hidden icons, three times: where Windows' little window is seen while it opens.</summary>
    public static async Task Caret(Application app, string folder)
    {
        var log = new List<string>();
        var settings = new Settings { DiviBoxes = false };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        Native.GetCursorPos(out var home);
        try
        {
            bar.Show();
            await Task.Delay(2500);
            var caret = Find<ButtonBase>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Hidden icons")!;
            for (int i = 0; i < 3; i++)
            {
                var spots = Watch("TopLevelWindowForOverflowXamlIsland", folder, $"flash{i}");
                await Press(caret, right: false);
                await Task.Delay(1500);
                spots.Stop = true;
                log.Add($"{i}: in front {AppWatch.ClassOf(Native.GetForegroundWindow())}, seen at {string.Join("; ", spots.Seen)}");
                Bottom(Path.Combine(folder, $"caret-{i}.png"));
                Keys(0x1B);
                await Task.Delay(1000);
            }
        }
        catch (Exception e) { log.Add(e.ToString()); }
        SetCursorPos(home.X, home.Y);
        bar.Close();
        await Task.Delay(1500);
        log.Add($"Windows taskbar back {RealTaskbar.Visible && !RealTaskbar.Changed}");
        File.WriteAllLines(Path.Combine(folder, "caret.txt"), log);
        Environment.Exit(0);
    }

    private sealed class Spots { public volatile bool Stop; public readonly List<string> Seen = []; public string? Pictures; public string Name = ""; public int Taken; }

    /// <summary>Every place a window of this kind is seen on screen, checked every millisecond on its own thread.</summary>
    private static Spots Watch(string kind, string? pictures = null, string name = "")
    {
        var spots = new Spots { Pictures = pictures, Name = name };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        new Thread(() =>
        {
            string last = "";
            while (!spots.Stop)
            {
                var window = FindWindowW(kind, null);
                bool shown = window != 0 && IsWindowVisible(window) && GetWindowRect(window, out var r);
                GetWindowRect(window, out r);
                string now = shown ? $"{r.Left},{r.Top}" : "hidden";
                if (now != last) { lock (spots.Seen) spots.Seen.Add($"{clock.ElapsedMilliseconds}ms {now}"); last = now; }
                // A picture of every early moment it is shown, to see whether anything of it is really on screen.
                if (shown && spots.Pictures is { } folder && spots.Taken < 12)
                {
                    using var picture = new System.Drawing.Bitmap(Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
                    using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(r.Left, r.Top, 0, 0, picture.Size);
                    picture.Save(Path.Combine(folder, $"{spots.Name}-{spots.Taken++:00}-{clock.ElapsedMilliseconds}ms-{r.Left}.png"));
                }
                Thread.Sleep(1);
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
        return spots;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern nint FindWindowW(string name, string? title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowRgnBox(nint window, out Rect box);
    /// <summary>An empty shape: on screen for Windows, but nothing of it to see.</summary>
    private static bool Shapeless(nint window) => GetWindowRgnBox(window, out _) == 1;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect box);
    private struct Rect { public int Left, Top, Right, Bottom; }

    internal static T? Find<T>(DependencyObject top, Func<T, bool> wanted) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(top); i++)
        {
            var child = VisualTreeHelper.GetChild(top, i);
            if (child is T found && wanted(found)) return found;
            if (Find(child, wanted) is { } deeper) return deeper;
        }
        return null;
    }

    internal static List<T> FindAll<T>(DependencyObject top) where T : DependencyObject
    {
        var found = new List<T>();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(top); i++)
        {
            var child = VisualTreeHelper.GetChild(top, i);
            if (child is T one) found.Add(one);
            else found.AddRange(FindAll<T>(child));
        }
        return found;
    }

    internal static async Task Hover(FrameworkElement target)
    {
        var middle = target.PointToScreen(new(target.ActualWidth / 2, target.ActualHeight / 2));
        SetCursorPos((int)middle.X, (int)middle.Y);
        await Task.Delay(600);
    }

    /// <summary>A close look at one thing on the bar, with room around it for its light.</summary>
    private static void Around(Window bar, FrameworkElement thing, string file)
    {
        var a = thing.PointToScreen(new(0, 0));
        var b = thing.PointToScreen(new(thing.ActualWidth, thing.ActualHeight));
        var window = bar.PointToScreen(new(0, 0));
        int left = (int)Math.Max(0, a.X - 40), top = (int)Math.Max(window.Y, a.Y - 40);
        int width = (int)Math.Min(System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width - left, b.X - a.X + 80);
        int height = (int)(System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Height - top);
        using var picture = new System.Drawing.Bitmap(Math.Max(width, 1), Math.Max(height, 1));
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(left, top, 0, 0, picture.Size);
        picture.Save(file);
    }

    /// <summary>The bottom part of the whole screen.</summary>
    private static void Bottom(string file)
    {
        var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var picture = new System.Drawing.Bitmap(size.Width, size.Height / 2);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(0, size.Height / 2, 0, 0, picture.Size);
        picture.Save(file);
    }

    internal static async Task Press(FrameworkElement target, bool right)
    {
        var middle = target.PointToScreen(new(target.ActualWidth / 2, target.ActualHeight / 2));
        SetCursorPos((int)middle.X, (int)middle.Y);
        await Task.Delay(350); // Hover first, as a hand would.
        mouse_event(right ? 0x08u : 0x02u, 0, 0, 0, 0);
        await Task.Delay(70);
        mouse_event(right ? 0x10u : 0x04u, 0, 0, 0, 0);
    }

    internal static void Wheel(int by) => mouse_event(0x800, 0, 0, by, 0);
    internal static void Click() { mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0); }

    internal static void Keys(params byte[] keys)
    {
        foreach (byte key in keys) keybd_event(key, 0, 0, 0);
        foreach (byte key in keys.Reverse()) keybd_event(key, 0, 2, 0);
    }

    /// <summary>The bottom right quarter of the screen, where the panels open.</summary>
    private static void Picture(string file)
    {
        var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var picture = new System.Drawing.Bitmap(size.Width / 2, size.Height / 2);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(size.Width / 2, size.Height / 2, 0, 0, picture.Size);
        picture.Save(file);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nuint more);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint more);

    public static async Task Live(Application app, string folder)
    {
        var log = new List<string>();
        int wrong = 0;
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, "live.txt"), log); }
        void Check(string what, bool right) { if (!right) wrong++; Note((right ? "ok     " : "WRONG  ") + what); }

        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var before = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        Check("Windows taskbar there at first", RealTaskbar.Visible && !RealTaskbar.Changed);

        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        try
        {
            bar.Show();
            await Task.Delay(2500);
            Note(bar.StateNow);
            Note("pins: " + string.Join(", ", settings.TaskbarPins!.Select(Path.GetFileName)));
            Note("apps: " + string.Join(", ", bar.AppsNow.Select(a => $"{a.Name} [{(a.Pin is null ? "" : "pinned ")}{a.Windows.Count}]")));
            foreach (var a in bar.AppsNow) Check("picture of " + a.Name, await OpenApps.Picture(a.Picture) is not null);
            Check("Windows taskbar hidden", !RealTaskbar.Visible && RealTaskbar.Changed);
            foreach (var look in Enum.GetValues<TaskbarLook>())
            {
                settings.TaskbarLook = look;
                await Task.Delay(900);
                Note($"{look}: {bar.StateNow}, free area {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}");
                Check($"{look} keeps windows clear", System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Height is > 900 and < 1030 || SystemParameters.PrimaryScreenHeight != 1080);
            }
            Check("still hidden", !RealTaskbar.Visible);

            // An app that opens, goes away, comes back and closes.
            var test = new Window { Title = "Example window", Width = 500, Height = 300, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            test.Show();
            test.Activate();
            var handle = new WindowInteropHelper(test).Handle;
            BarApp? Mine() => bar.AppsNow.FirstOrDefault(a => a.Windows.Any(w => w.Handle == handle));
            await Task.Delay(1500);
            Check("a new window gets a place", Mine() is not null);
            if (Mine() is { } mine)
            {
                OpenApps.Switch(mine, handle);
                await Task.Delay(900);
                Check("a click puts it away", test.WindowState == WindowState.Minimized);
                Check("it keeps its place", Mine() is not null);
                OpenApps.Switch(mine, IntPtr.Zero);
                await Task.Delay(900);
                Check("a click brings it back", test.WindowState == WindowState.Normal);
                test.WindowState = WindowState.Maximized;
                await Task.Delay(700);
                Check("maximized stays clear of the bar", test.ActualHeight - 16 <= System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Height);
                Note($"maximized {test.ActualWidth}x{test.ActualHeight}");
                test.WindowState = WindowState.Normal;
                OpenApps.Close(mine);
            }
            await Task.Delay(1500);
            Check("a closed window leaves", Mine() is null);

            RealTaskbar.Show();
            await Task.Delay(700);
            Check("hidden again after Windows shows it", !RealTaskbar.Visible);

            bar.HiddenIcons();
            await Task.Delay(1200);
            Check("the arrow opens the hidden icons", AppWatch.ClassOf(Native.GetForegroundWindow()) == "TopLevelWindowForOverflowXamlIsland");
            Check("without the Windows taskbar", !RealTaskbar.Visible);
            Keys(0x1B);
            await Task.Delay(600);
            Note(bar.StateNow);
        }
        catch (Exception e) { wrong++; Note(e.ToString()); }
        bar.Close();
        await Task.Delay(1500);
        Check("Windows taskbar back", RealTaskbar.Visible && !RealTaskbar.Changed);
        Check($"free area as before {System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea}", System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea == before);
        Note($"wrong: {wrong}");
        Environment.Exit(0);
    }

    /// <summary>The Notch bar with few and many apps, in every size, with and without music, time and date: order, gaps, middle.</summary>
    internal static async Task Notch(Application app, string folder, Func<Window, string, int, Task> shot, BitmapSource cover)
    {
        var log = new List<string>();
        var settings = new Settings { TaskbarLook = TaskbarLook.Notch, TaskbarSeconds = true };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var pictures = new List<(string Path, ImageSource Picture)>();
        foreach (string file in (string[])["explorer.exe", @"System32\notepad.exe", @"System32\mspaint.exe", "regedit.exe", @"System32\Taskmgr.exe", @"System32\cmd.exe", @"System32\control.exe"])
            if (await OpenApps.Picture(Path.Combine(windows, file)) is { } picture) pictures.Add((file, picture));
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { }, demo: true) { Top = -3000 };
        bar.Show();
        foreach (int count in (int[])[2, 11, 20, 34])
            foreach (var size in Enum.GetValues<TaskbarSize>())
            {
                settings.TaskbarSize = size;
                foreach (string music in (string[])["none", "song", "long"])
                {
                    if (music == "none") island.Media.ClearDemo();
                    else if (music == "song") island.Media.LoadDemo(cover);
                    else island.Media.LoadDemo(cover, "A very long song name that can never fit on a taskbar", "And an artist with a long name as well");
                    bar.Demo([.. Enumerable.Range(0, count).Select(i => (new BarApp("x" + i, null, "Example", "x", i % 3 == 1 ? [new(i + 1, "Example", null, "x")] : []), pictures[i % pictures.Count].Picture))], 2);
                    await Task.Delay(900);
                    Look($"{count} apps, {size}, {music}", music == "none" ? "apps clock date status" : "apps music clock status");
                    if (size == TaskbarSize.Large || count == 11) await shot(bar, $"{count}-{size}-{music}", 100);
                }
            }
        settings.TaskbarSize = TaskbarSize.Normal;
        island.Media.LoadDemo(cover);
        void Apps() => bar.Demo([.. pictures.Select((p, i) => (new BarApp(p.Path, null, "Example", "x", []), p.Picture))], 1);
        Apps();
        settings.TaskbarTime = false; await Task.Delay(900); Look("no time, song", "apps music status");
        island.Media.ClearDemo(); await Task.Delay(900); Look("no time", "apps date status");
        settings.TaskbarDate = false; await Task.Delay(900); Look("no time or date", "apps status");
        settings.TaskbarTime = true; await Task.Delay(900); Look("no date", "apps clock status");
        settings.TaskbarLeft = true; settings.TaskbarDate = true; Apps(); await Task.Delay(900); Look("at the left", "apps clock date status", left: true);
        File.WriteAllLines(Path.Combine(folder, "notch.txt"), log);
        Environment.Exit(0);

        void Look(string what, string order, bool left = false)
        {
            var all = bar.PartsNow;
            var (_, start, end) = all[0];
            var parts = all.Skip(1).ToList();
            double scale = settings.TaskbarSize switch { TaskbarSize.Small => 0.86, TaskbarSize.Large => 1.14, _ => 1 };
            double[] gaps = [.. parts.Zip(parts.Skip(1), (a, b) => b.Left - a.Right)];
            bool inOrder = string.Join(" ", parts.Select(p => p.Name)) == order && gaps.All(g => g > -0.5);
            bool tight = gaps.All(g => g <= 32 * scale);
            bool placed = left ? start < 40 : Math.Abs((start + end) / 2 - bar.ActualWidth / 2) < 1.5;
            bool onScreen = start >= 0 && end <= bar.ActualWidth;
            log.Add($"{(inOrder && tight && placed && onScreen ? "ok" : "WRONG")}: {what}: width {end - start:F0}, gaps {string.Join(" ", gaps.Select(g => g.ToString("F0")))}, order {inOrder}, tight {tight}, placed {placed}, on screen {onScreen}");
        }
    }

    /// <summary>Closes example apps, each a program of its own and off the screen: one that ends, some that run on.</summary>
    internal static async Task Closing(Application app, string folder)
    {
        var log = new List<string>();
        void Check(string what, bool good) => log.Add($"{(good ? "ok" : "WRONG")}: {what}");
        string script = Path.Combine(folder, "example-app.ps1");
        File.WriteAllText(script, """
            param([string]$kind)
            Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
            using System.Drawing; using System.Windows.Forms;
            public class Example : Form {
                int more; bool hides;
                public Example(string title, int more, bool hides) { Text = title; this.more = more; this.hides = hides; StartPosition = FormStartPosition.Manual; Location = new Point(-4000, 100); Size = new Size(300, 200); }
                protected override bool ShowWithoutActivation { get { return true; } }
                protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= more; return p; } }
                protected override void OnFormClosing(FormClosingEventArgs e) { if (hides) { e.Cancel = true; Hide(); } base.OnFormClosing(e); }
                protected override void OnFormClosed(FormClosedEventArgs e) { Application.Exit(); System.Environment.Exit(0); }
            }
            '@
            if ($kind -eq 'overlay') { (New-Object Example 'Example overlay', 0x080C0028, $false).Show() }
            if ($kind -eq 'widget') { (New-Object Example 'Example widget', 0x08040008, $false).Show() }
            else { (New-Object Example 'Example main', 0, ($kind -ne 'ends')).Show() }
            [System.Windows.Forms.Application]::Run()
            """);
        async Task Try(string kind, string[] listed, bool runsOn)
        {
            using var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" {kind}") { CreateNoWindow = true, UseShellExecute = false })!;
            // Only this example's windows, never another PowerShell of the user's.
            BarApp? Mine() => OpenApps.Read([]).Select(a => a with { Windows = a.Windows.Where(w => { GetWindowThreadProcessId(w.Handle, out uint pid); return pid == run.Id; }).ToList() }).FirstOrDefault(a => a.Windows.Count > 0);
            try
            {
                for (int i = 0; i < 80 && Mine() is null; i++) await Task.Delay(250);
                await Task.Delay(1000);
                var mine = Mine();
                Check($"{kind}: on the taskbar: {string.Join(", ", (mine?.Windows ?? []).Select(w => w.Title).Order())}", mine is not null && mine.Windows.Select(w => w.Title).Order().SequenceEqual(listed));
                if (mine is not null) OpenApps.Close(mine);
                await Task.Delay(2500);
                Check($"{kind}: {(run.HasExited ? "ended" : "runs on")} after Close", run.HasExited != runsOn);
                Check($"{kind}: left the taskbar", Mine() is null);
            }
            finally { if (!run.HasExited) run.Kill(); }
        }
        await Task.WhenAll(Try("overlay", ["Example main"], true), Try("background", ["Example main"], true), Try("ends", ["Example main"], false), Try("widget", ["Example widget"], false));
        File.WriteAllLines(Path.Combine(folder, "close.txt"), log);
        Environment.Exit(0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
#endif
