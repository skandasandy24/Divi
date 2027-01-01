#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Divi.exe --boxes folder: draws all five boxes in every design with example data. Nothing real is read or shown.</summary>
internal static class DebugBoxes
{
    private static readonly (TaskbarLook, string)[] Looks = [(TaskbarLook.Glass, "Glass"), (TaskbarLook.Trio, "Trio"), (TaskbarLook.Notch, "Notch"), (TaskbarLook.Facet, "Facet")];

    public static async Task Run(Application app, string folder, BitmapSource cover)
    {
        BoxData.Demo = true;
        var log = new List<string>();
        var settings = new Settings { TaskbarLook = TaskbarLook.Trio, TaskbarTransparency = 0.5 };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        island.Media.LoadDemo(cover);
        double high = 785;
        var boxes = new Boxes(settings, island.Media, island.Audio, null, 0, _ => new(700, high, 40, 40), () => high, keys: false);
        foreach (var kind in Enum.GetValues<BoxKind>())
        {
            var box = new BoxWindow(boxes, kind, demo: true) { Left = -4000 };
            box.Show();
            box.Left = -4000;
            foreach (var (design, name) in Looks)
            {
                settings.TaskbarLook = design;
                box.Left = -4000;
                await Task.Delay(kind == BoxKind.Start ? 900 : 450);
                Save(box, $"{(int)design + 1}-{kind}");
                log.Add($"{name}, {kind}: {box.Body.ActualWidth:F0} x {box.Body.ActualHeight:F0}, room {box.Height}");
                if (kind != BoxKind.Search) continue;
                box.Type("no");
                await Task.Delay(400);
                Save(box, $"{(int)design + 1}-Typing");
                box.Type("");
            }
            box.Close();
        }
        File.WriteAllLines(Path.Combine(folder, "boxes.txt"), log);
        Environment.Exit(0);

        void Save(Window window, string name) => DebugBoxes.Save(window, folder, name);
    }

    internal static void Save(Window window, string folder, string name)
    {
        {
            var root = (FrameworkElement)window.Content;
            var picture = new RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x6A, 0x1C, 0x50), Color.FromRgb(0x1A, 0x20, 0x58), 60), null, new(0, 0, window.Width, window.Height));
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentY = AlignmentY.Bottom }, null, new(0, 0, window.Width, window.Height));
            }
            picture.Render(back);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }
    }

    /// <summary>
    /// Divi.exe --boxes-live folder: the real bar, the real keys and the real mouse, over a window made here, with example data.
    /// Never presses the power, lock or radio buttons.
    /// </summary>
    private static List<IntPtr> FolderWindows()
    {
        var all = new List<IntPtr>();
        for (IntPtr w = FindWindowEx(0, 0, "CabinetWClass", null); w != 0; w = FindWindowEx(0, w, "CabinetWClass", null)) all.Add(w);
        return all;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string? title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr a, IntPtr b);

    public static async Task Live(Application app, string folder, BitmapSource cover, string? part)
    {
        bool Part(string name) => part is null || part == name;
        if (part == "logos")
        {
            // Every logo on this PC as the boxes show it, at the real size and three times as large. No names.
            var rows = new List<(string What, List<(ImageSource? Old, ImageSource? New)> All)>();
            async Task<ImageSource?> Of(string of) => of == "" ? null : await OpenApps.Picture(of);
            var tray = new List<(ImageSource?, ImageSource?)>();
            foreach (var h in await BoxData.Hidden()) tray.Add((h.Picture, await Of(h.Look) ?? h.Picture));
            rows.Add(("tray", tray));
            var told = new List<(ImageSource?, ImageSource?)>();
            foreach (var n in (await BoxData.Notifications() ?? []).DistinctBy(n => n.AppId)) told.Add((n.Picture, await Of(n.AppId == "" ? "" : @"shell:AppsFolder\" + n.AppId) ?? n.Picture));
            rows.Add(("news", told));
            var pins = new List<(ImageSource?, ImageSource?)>();
            foreach (var p in await BoxData.Pinned(new Settings())) pins.Add((null, await Of(p.Open)));
            rows.Add(("pins", pins));
            var mixer = new List<(ImageSource?, ImageSource?)>();
            foreach (var m in await SoundMixer.Read()) mixer.Add((null, await Of(m.Picture)));
            rows.Add(("mixer", mixer));
            var sheet = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(sheet, BitmapScalingMode.HighQuality);
            using (var dc = sheet.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x32, 0x28, 0x4A)), null, new(0, 0, 1900, 760));
                for (int r = 0; r < rows.Count; r++)
                    for (int i = 0; i < rows[r].All.Count; i++)
                    {
                        double x = 10 + i * 104, y = 10 + r * 185;
                        if (rows[r].All[i].Old is { } old) dc.DrawImage(old, new(x, y, 84, 84));
                        if (rows[r].All[i].New is { } now) { dc.DrawImage(now, new(x, y + 90, 84, 84)); if (r > 1) dc.DrawImage(now, new(x, y + 30, 30, 30)); }
                    }
            }
            var picture = new RenderTargetBitmap(1900, 760, 96, 96, PixelFormats.Pbgra32);
            picture.Render(sheet);
            using (var file = File.Create(Path.Combine(folder, "logos.png"))) new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(file);
            File.WriteAllLines(Path.Combine(folder, "logos.txt"), rows.Select(r => $"{r.What}: {r.All.Count}, now without a picture {r.All.Count(p => p.New is null)}, smaller than 40 {r.All.Count(p => p.New is BitmapSource { PixelWidth: < 40 })}, before {r.All.Count(p => p.Old is BitmapSource { PixelWidth: < 40 })}"));
            Environment.Exit(0);
        }
        if (part == "real")
        {
            // Only how many there are of each, never what they are.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var all = await BoxData.Apps(); long first = clock.ElapsedMilliseconds;
            var pins = await BoxData.Pinned(new Settings());
            var recent = await BoxData.Recent(6);
            var hidden = await BoxData.Hidden();
            var news = await BoxData.Notifications();
            var (person, face) = await BoxData.Person();
            clock.Restart();
            var files = await BoxData.FindFiles("divi");
            File.WriteAllText(Path.Combine(folder, "real.txt"), $"apps {all.Count} in {first} ms, pins {pins.Count}, recent {recent.Count}, hidden {hidden.Count} ({hidden.Count(h => h.Picture is not null)} with their own picture), notifications {news?.Count.ToString() ?? "not allowed"}, name {(person != "" ? "yes" : "no")}, picture {(face is not null ? "yes" : "no")}, files {files.Count} in {clock.ElapsedMilliseconds} ms");
            // The mixer on a sound of our own: set, read, muted, and put back.
            using (var tone = new NAudio.Wave.WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared, 100))
            {
                tone.Init(new NAudio.Wave.SilenceProvider(NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)));
                tone.Play();
                await Task.Delay(400);
                string me = Environment.ProcessPath!;
                async Task<AppSound?> Mine() => (await SoundMixer.Read()).FirstOrDefault(a => a.Key.Equals(me, StringComparison.OrdinalIgnoreCase));
                clock.Restart();
                var list = await SoundMixer.Read();
                long took = clock.ElapsedMilliseconds;
                var others = list.Where(a => !a.Key.Equals(me, StringComparison.OrdinalIgnoreCase)).ToList();
                double was = (await Mine())?.Volume ?? -1;
                await SoundMixer.SetVolume(me, 0.3); var low = await Mine();
                await SoundMixer.SetMuted(me, true); var quiet = await Mine();
                await SoundMixer.SetVolume(me, 1); var back = await Mine();
                bool untouched = others.SequenceEqual((await SoundMixer.Read()).Where(a => !a.Key.Equals(me, StringComparison.OrdinalIgnoreCase)));
                File.AppendAllText(Path.Combine(folder, "real.txt"), $"\nmixer: {list.Count} in {took} ms, system sounds {list.Any(a => a.Key == "")}, nameless {list.Count(a => a.Name == "")}, own {was:F2} -> {low?.Volume:F2}, muted {quiet?.Muted}, back {back?.Volume:F2} muted {back?.Muted}, others untouched {untouched}");
            }
            Environment.Exit(0);
        }
        BoxData.Demo = KeyWatch.Tested = true;
        var log = new List<string>();
        int wrong = 0;
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, $"live{part}.txt"), log); }
        void Check(bool good, string text) { if (!good) wrong++; Note($"{(good ? "ok   " : "WRONG")} {text}"); }

        var settings = new Settings { TaskbarPins = [], TaskbarLook = TaskbarLook.Trio, TaskbarTransparency = 0.5, StartPins = [] };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        island.Media.LoadDemo(cover);
        var stage = new Window { Title = "Example app", WindowStyle = WindowStyle.None, WindowState = WindowState.Maximized, Background = new LinearGradientBrush(Color.FromRgb(0x8A, 0x2C, 0x60), Color.FromRgb(0x1A, 0x30, 0x88), 60) };
        // Not filling the screen to the pixel, or it would count as a fullscreen film.
        (stage.WindowState, stage.Left, stage.Top, stage.Width, stage.Height) = (WindowState.Normal, 0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight - 90);
        stage.Show();
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        Native.GetCursorPos(out var home);
        try
        {
            bar.Show();
            await Task.Delay(2500);
            var ours = new System.Windows.Interop.WindowInteropHelper(stage).Handle;
            Native.SetForegroundWindow(ours);
            await Task.Delay(500);
            if (Native.GetForegroundWindow() != ours)
            {
                // Windows doesn't always let a program come forward by itself. A click does.
                stage.Topmost = true; SetCursorPos(700, 400); await Task.Delay(150);
                if (Native.RootAt(700, 400) == ours) DebugTaskbar.Click();
                await Task.Delay(300); stage.Topmost = false; await Task.Delay(200);
            }
            Check(Native.GetForegroundWindow() == ours, "example app in front");
            var boxes = bar.Boxes!;

            BoxWindow? Only() { var all = app.Windows.OfType<BoxWindow>().Where(b => b.IsVisible).ToList(); return all.Count == 1 ? all[0] : null; }
            int Count() => app.Windows.OfType<BoxWindow>().Count(b => b.IsVisible);
            static bool WindowsPanel() => AppWatch.ClassOf(Native.GetForegroundWindow()) is "Windows.UI.Core.CoreWindow" or "ControlCenterWindow" or "TopLevelWindowForOverflowXamlIsland" or "XamlExplorerHostIslandWindow";
            async Task<long> Until(Func<bool> done, int most = 1500)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!done() && clock.ElapsedMilliseconds < most) await Task.Delay(5);
                return clock.ElapsedMilliseconds;
            }
            bool Front(BoxWindow box) => Native.GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(box).Handle;
            async Task Shut() { if (boxes.Now is not null) boxes.Close(back: true); await Until(() => Count() == 0); if (Native.GetForegroundWindow() != ours) Native.SetForegroundWindow(ours); await Task.Delay(200); }

            async Task Opens(BoxKind kind, string how, Func<Task> open, bool again = true)
            {
                await open();
                long took = await Until(() => boxes.Now?.Kind == kind && boxes.Now.IsVisible);
                await Task.Delay(450);
                bool good = Only() is { } box && box.Kind == kind;
                Check(good && Front(boxes.Now!) && !WindowsPanel(), $"{how}: {kind} alone and in front, {took} ms, {Count()} open, in front {AppWatch.ClassOf(Native.GetForegroundWindow())} \"{(Native.GetForegroundWindow() == ours ? "example" : boxes.Now is { } n && Front(n) ? "box" : "other")}\"");
                if (!again) return;
                await open();
                await Until(() => Count() == 0);
                await Task.Delay(250);
                Check(Count() == 0 && !WindowsPanel() && Native.GetForegroundWindow() == ours, $"{how} again: closed, the app has the keyboard back, {Count()} open, in front {AppWatch.ClassOf(Native.GetForegroundWindow()).Split(';')[0]} \"{(Native.GetForegroundWindow() == ours ? "example" : AppWatch.TitleOf(Native.GetForegroundWindow()) is var t && t.StartsWith("Divi") ? t : "other")}\", to go back to: {(boxes.BeforeTitle is "Example app" or "" ? $"'{boxes.BeforeTitle}'" : boxes.BeforeTitle.StartsWith("Divi") ? boxes.BeforeTitle : "other")}");
                await Shut();
            }
            Task Keys(params byte[] keys) { DebugTaskbar.Keys(keys); return Task.CompletedTask; }

            if (Part("keys"))
            {
            await Opens(BoxKind.Start, "Windows key", () => Keys(0x5B));
            await Opens(BoxKind.Start, "Right Windows key", () => Keys(0x5C));
            await Opens(BoxKind.Search, "Windows+S", () => Keys(0x5B, 0x53));
            await Opens(BoxKind.Quick, "Windows+A", () => Keys(0x5B, 0x41));
            await Opens(BoxKind.News, "Windows+N", () => Keys(0x5B, 0x4E));
            }
            if (part == "tray") await DebugTray.Menus(app, folder, bar, settings, ours, Check, Note, Shut);
            if (part == "glass") await DebugTray.Glass(app, bar, Check, Shut);
            if (part == "stay") await DebugTray.Stays(bar, settings, folder, ours, Check, Shut);
            if (part == "own") await DebugTray.Own(bar, Check, Note);
            if (part == "own2") foreach (string only in new[] { "Spotify", "WhatsApp", "Spotify", "NVIDIA" }) { TaskbarWindow.HideAtOnce = only != "NVIDIA"; await DebugTray.Own(bar, Check, Note, only); }
            if (part == "explorer")
            {
                // A folder in front: its window shares its input with others, unlike most apps.
                var before = FolderWindows();
                string place = Directory.CreateDirectory(Path.Combine(folder, "Example folder")).FullName;
                System.Diagnostics.Process.Start("explorer.exe", $"\"{place}\"");
                IntPtr window = 0;
                await Until(() => (window = FolderWindows().Except(before).FirstOrDefault()) != 0, 6000);
                await Task.Delay(900);
                if (window == 0) Check(false, "no folder window came");
                else
                {
                    foreach (string how in new[] { "click", "click", "key", "key", "call" })
                        foreach (var (name, kind) in new[] { ("Sound", BoxKind.Quick), ("Start", BoxKind.Start) })
                        {
                            Native.SetForegroundWindow(window);
                            await Task.Delay(350);
                            bool there = Native.GetForegroundWindow() == window;
                            if (how == "click") await DebugTaskbar.Press(DebugTaskbar.Find<System.Windows.Controls.Primitives.ButtonBase>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(name) && b.IsVisible)!, right: false);
                            else if (how == "key") await (kind == BoxKind.Start ? Keys(0x5B) : Keys(0x5B, 0x41));
                            else boxes.Toggle(kind);
                            await Task.Delay(700);
                            Check(there && boxes.Now?.Kind == kind && Front(boxes.Now), $"folder in front {there}, {kind} by {how}: open {boxes.Now?.Kind == kind}, went to {boxes.LastLeft}");
                            if (boxes.Now is not null) boxes.Close(back: true);
                            await Task.Delay(400);
                            Check(Native.GetForegroundWindow() == window, "   the folder has the keyboard back");
                        }
                    PostMessage(window, 0x10, 0, 0);
                }
            }
            if (part == "off")
            {
                await Opens(BoxKind.Search, "Windows+Q", () => Keys(0x5B, 0x51));
                await Opens(BoxKind.Hidden, "Windows+B", () => Keys(0x5B, 0x42));
                await Opens(BoxKind.Start, "Ctrl+Esc", () => Keys(0x11, 0x1B));
                async Task Theirs(string when)
                {
                    foreach (var (name, keys) in new (string, byte[])[] { ("Windows key", [0x5B]), ("Ctrl+Esc", [0x11, 0x1B]), ("Windows+S", [0x5B, 0x53]), ("Windows+Q", [0x5B, 0x51]), ("Windows+A", [0x5B, 0x41]), ("Windows+N", [0x5B, 0x4E]) })
                    {
                        await Keys(keys);
                        await Until(() => WindowsPanel() || Count() > 0, 2500);
                        await Task.Delay(150);
                        Check(Count() == 0 && WindowsPanel(), $"{when}, {name}: Windows' own, {Count()} of Divi's, in front {AppWatch.ClassOf(Native.GetForegroundWindow()).Split(';')[0]}");
                        await Keys(0x1B); await Task.Delay(400);
                        if (Native.GetForegroundWindow() != ours) { Native.SetForegroundWindow(ours); await Task.Delay(250); }
                    }
                }
                settings.DiviBoxes = false;
                await Task.Delay(600);
                await Theirs("Windows' boxes chosen");
                settings.DiviBoxes = true;
                await Task.Delay(600);
                await Opens(BoxKind.Quick, "chosen again, Windows+A", () => Keys(0x5B, 0x41));
                boxes.Toggle(BoxKind.Quick);
                await Task.Delay(400);
                bar.Close();
                await Task.Delay(700);
                Check(Count() == 0, "an open box goes with the taskbar");
                Native.SetForegroundWindow(ours);
                await Task.Delay(300);
                await Theirs("Divi's taskbar off");
            }
            if (Part("buttons")) foreach (var (name, kind) in new[] { ("Start", BoxKind.Start), ("Search", BoxKind.Search), ("Hidden icons", BoxKind.Hidden), ("Battery", BoxKind.Quick), ("Network", BoxKind.Quick), ("Sound", BoxKind.Quick), ("Notifications", BoxKind.News), ("Calendar", BoxKind.News) })
            {
                var button = DebugTaskbar.Find<System.Windows.Controls.Primitives.ButtonBase>(bar, b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(name) && b.IsVisible);
                if (button is null) { Note($"      no {name} button here"); continue; }
                await Opens(kind, $"{name} button", () => DebugTaskbar.Press(button, right: false));
            }

            if (Part("keys"))
            {
            // One after the other, without closing in between.
            foreach (var (key, kind) in new (byte, BoxKind)[] { (0x41, BoxKind.Quick), (0x4E, BoxKind.News), (0x53, BoxKind.Search) }) await Opens(kind, "straight after another", () => Keys(0x5B, key), again: false);
            await Shut();

            // What belongs to Windows stays there: with Shift, no box. (Nothing in Windows listens to this one.)
            await Keys(0x5B, 0x10, 0x4E);
            await Task.Delay(500);
            Check(Count() == 0, "Windows+Shift+N opens no box");
            if (WindowsPanel()) await Keys(0x1B);
            await Shut();

            }
            if (Part("closing")) foreach (var kind in Enum.GetValues<BoxKind>())
            {
                boxes.Toggle(kind);
                await Task.Delay(500);
                await Keys(0x1B);
                await Until(() => Count() == 0);
                Check(Count() == 0, $"Esc closes {kind}");
                await Shut();
                boxes.Toggle(kind);
                await Task.Delay(500);
                SetCursorPos(30, 300);
                await Task.Delay(120);
                Native.GetCursorPos(out var at);
                if (Native.RootAt(at.X, at.Y) != ours) { Check(false, $"mouse not over the example app, no click ({kind})"); await Shut(); continue; }
                DebugTaskbar.Click();
                await Until(() => Count() == 0);
                Check(Count() == 0, $"a click outside closes {kind}");
                await Shut();
            }

            if (Part("mixer"))
            {
                System.Windows.Controls.Primitives.ButtonBase On(Window window, string name) => DebugTaskbar.Find<System.Windows.Controls.Primitives.ButtonBase>(window, b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(name))!;
                foreach (var (look, _) in Looks)
                {
                    settings.TaskbarLook = look;
                    await Task.Delay(500);
                    await DebugTaskbar.Press(On(bar, "Sound"), right: false); await Task.Delay(700);
                    if (boxes.Now is not { } box) { Check(false, $"{look}: the sound button opens nothing"); continue; }
                    double low = box.Body.ActualHeight;
                    Check(!box.Mixer && Count() == 1, $"{look}: the sound button shows no mixer at first");
                    var row = On(box, "Sound mixer");
                    await DebugTaskbar.Press(row, right: false); await Task.Delay(500);
                    double high = box.Body.ActualHeight;
                    Check(box.Mixer && high > low + 120, $"{look}: the row opens it, {low:F0} -> {high:F0}");
                    var scroll = DebugTaskbar.Find<System.Windows.Controls.ScrollViewer>(box, v => v.ScrollableHeight > 20 && v.IsVisible)!;
                    await DebugTaskbar.Hover(scroll);
                    DebugTaskbar.Wheel(-120); DebugTaskbar.Wheel(-120);
                    var steps = new List<double>();
                    double was = scroll.VerticalOffset;
                    for (int i = 0; i < 60; i++) { await Task.Delay(10); if (scroll.VerticalOffset != was) { steps.Add(Math.Abs(scroll.VerticalOffset - was)); was = scroll.VerticalOffset; } }
                    Check(scroll.VerticalOffset > 60 && steps.Count > 10 && steps.Max() < 60, $"{look}: glides {scroll.VerticalOffset:F0} in {steps.Count} steps, the largest {(steps.Count > 0 ? steps.Max() : 0):F0}");
                    DebugTaskbar.Wheel(120); DebugTaskbar.Wheel(120); DebugTaskbar.Wheel(120); await Task.Delay(700);
                    Check(box.Mixer && scroll.VerticalOffset < 1, $"{look}: back at the top, still open");
                    DebugTaskbar.Wheel(120); await Task.Delay(500);
                    Check(!box.Mixer && Math.Abs(box.Body.ActualHeight - low) < 1, $"{look}: scrolling up at the top closes it");
                    await DebugTaskbar.Hover(On(box, "Sound mixer"));
                    DebugTaskbar.Wheel(-120); await Task.Delay(500);
                    Check(box.Mixer, $"{look}: scrolling down over the sound opens it");
                    await DebugTaskbar.Press(On(bar, "Sound"), right: false); await Task.Delay(500);
                    Check(Count() == 0, $"{look}: the sound button closes everything");
                    await Shut();
                }
                await Shut();
            }
            if (Part("rebuilt"))
            {
                // A click on an app whose button is gone by the time the click does its work.
                settings.WindowAnimation = WindowAnimation.TvOff;
                await Task.Delay(1500);
                var stale = new List<string>();
                try { foreach (var look in new[] { TaskbarLook.Facet, TaskbarLook.Notch, TaskbarLook.Trio }) stale.Add(await bar.ClickStale(() => settings.TaskbarLook = look)); Check(stale.All(t => t == "ok"), $"click on a button of the bar before: {string.Join(", ", stale)}"); }
                catch (Exception e) { Check(false, $"click on a button of the bar before: {e.GetType().Name}"); }
            }
            if (Part("typing")) foreach (var kind in new[] { BoxKind.Start, BoxKind.Search })
            {
                boxes.Toggle(kind);
                await Task.Delay(500);
                foreach (byte key in "NOTE"u8.ToArray()) { await Keys(key); await Task.Delay(40); }
                await Task.Delay(500);
                Check(boxes.Now?.Found is { Length: > 0 } found && found[0] == "Notepad", $"typing in {kind} finds: {string.Join(", ", boxes.Now?.Found ?? [])}");
                await Keys(0x1B);
                await Task.Delay(250);
                Check(Count() == 1 && boxes.Now?.Found.Length == 0, $"Esc empties the field of {kind} first");
                await Shut();
            }

            // How it really looks, with the glass, over the made-up window.
            if (Part("looks")) foreach (var (design, name) in Looks)
            {
                settings.TaskbarLook = design;
                foreach (var kind in Enum.GetValues<BoxKind>())
                {
                    boxes.Toggle(kind);
                    await Task.Delay(700);
                    if (kind == BoxKind.Quick) { boxes.Now?.OpenMixer(); await Task.Delay(500); }
                    if (Only() is { } box && Front(box)) Screen(Path.Combine(folder, $"live-{(int)design + 1}-{kind}.png")); else Check(false, $"{name}, {kind}: not alone in front for its picture, {Count()} open, went to: {boxes.LastLeft}");
                    await Shut();
                }
            }
            // The levels of see-through, and the mixer, against the bar.
            if (Part("looks")) foreach (double clear in new[] { 0, 0.25 })
            {
                settings.TaskbarTransparency = clear;
                settings.TaskbarLook = clear == 0 ? TaskbarLook.Trio : TaskbarLook.Facet;
                boxes.Toggle(BoxKind.Quick);
                await Task.Delay(600);
                boxes.Now?.OpenMixer();
                await Task.Delay(500);
                if (boxes.Now is null) { Check(false, $"closed, went to {boxes.LastLeft}"); continue; }
                Check(boxes.Now!.Look.Clear == clear, $"box as see-through as the bar: {clear}");
                Screen(Path.Combine(folder, $"clear-{clear * 100:F0}.png"));
                settings.TaskbarTransparency = 0.5;
                await Task.Delay(300);
                Check(boxes.Now is { } open && open.Look.Clear == 0.5 && open.Mixer, $"follows the slider while open, and the mixer stays, went to: {boxes.LastLeft}");
                await Shut();
            }
            // Filmed while they open and close: what is seen may only come, then only go. Coming, going and coming again is a flicker.
            if (part == "flicker") foreach (int round in new[] { 1, 2 }) foreach (var (design, name) in Looks)
            {
                settings.TaskbarLook = design;
                await Task.Delay(500);
                foreach (var kind in Enum.GetValues<BoxKind>())
                {
                    // Once before, or the first one is filmed while it is still being read in.
                    double dpi = VisualTreeHelper.GetDpi(stage).DpiScaleX;
                    boxes.Toggle(kind);
                    await Task.Delay(450);
                    if (boxes.Now is null) { Note($"      {name}, {kind}: closed by itself, went to: {boxes.LastLeft}"); boxes.Toggle(kind); await Task.Delay(450); }
                    int x = (int)((boxes.Now!.Left + boxes.Now.Width / 2 - 60) * dpi), high = (int)((boxes.Now.Top + boxes.Now.Height) * dpi);
                    await Shut();
                    await Task.Delay(150);
                    var opening = Film(x, 120, high, 650);
                    await Task.Delay(60);
                    boxes.Toggle(kind);
                    var (came, frames) = Shown(await opening, false);
                    var closing = Film(x, 120, high, 400);
                    await Task.Delay(60);
                    boxes.Close(back: true);
                    var (went, _) = Shown(await closing, true);
                    double back = Back(came), again = Back([.. went.Select(v => 1 - v)]);
                    Check(back < 0.06 && again < 0.06, $"{round} {name}, {kind}: {frames} pictures, goes back {back:P0} while opening, {again:P0} while closing. Opening {string.Join(' ', came.Take(34).Select(v => $"{v * 100:F0}"))} | closing {string.Join(' ', went.Take(24).Select(v => $"{v * 100:F0}"))}");
                }
            }
            // The arrows inside, while it is open.
            if (Part("looks"))
            {
            settings.TaskbarLook = TaskbarLook.Glass;
            boxes.Toggle(BoxKind.Quick);
            await Task.Delay(400);
            foreach (var (design, _) in Looks) { settings.TaskbarLook = design; if (boxes.Now is null) { Check(false, $"{design}: closed, went to {boxes.LastLeft}"); boxes.Toggle(BoxKind.Quick); await Task.Delay(400); continue; } double middle = boxes.Now!.Left + boxes.Now.Width / 2; await Task.Delay(300); Check(middle > 700, $"{design}: at its place at once, {middle:F0}"); Check(Count() == 1 && boxes.Now!.Look.Design == BoxLook.Of(settings), $"changes to {design} while open"); }
            await Shut();
            }
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Note($"{wrong} wrong");
        if (part != "off") bar.Close();
        SetCursorPos(home.X, home.Y);
        await Task.Delay(300);
        Environment.Exit(wrong == 0 ? 0 : 1);

        // How much of the way from nothing (0) to the whole box (1) each picture is.
        static (double[], int) Shown(List<byte[]> film, bool closing)
        {
            byte[] none = closing ? film[^1] : film[0], whole = closing ? film[0] : film[^1];
            static double Far(byte[] a, byte[] b) { long sum = 0; for (int i = 0; i < a.Length; i += 4) sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]); return sum; }
            double all = Math.Max(1, Far(none, whole));
            return ([.. film.Select(f => Far(f, none) / all)], film.Count);
        }
        static double Back(double[] way) { double top = 0, most = 0; foreach (double v in way) { top = Math.Max(top, Math.Min(v, 1)); most = Math.Max(most, top - v); } return most; }
        static Task<List<byte[]>> Film(int x, int width, int height, int time) => Task.Factory.StartNew(() =>
        {
            var film = new List<byte[]>();
            using var picture = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using var g = System.Drawing.Graphics.FromImage(picture);
            for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.ElapsedMilliseconds < time;)
            {
                DwmFlush();
                g.CopyFromScreen(x, 0, 0, 0, picture.Size);
                var data = picture.LockBits(new(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.ReadOnly, picture.PixelFormat);
                var bytes = new byte[width * height * 4];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                picture.UnlockBits(data);
                film.Add(bytes);
            }
            return film;
        }, TaskCreationOptions.LongRunning);

        static void Screen(string file)
        {
            var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var picture = new System.Drawing.Bitmap(size.Width, size.Height - 100);
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(0, 0, 0, 0, picture.Size);
            picture.Save(file);
        }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
}
#endif
