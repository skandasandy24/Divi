#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Divi;

/// <summary>Hidden icons: Divi's menu with example programs, and the programs' own menus.</summary>
internal static class DebugTray
{
    public static async Task Menus(Application app, string folder, TaskbarWindow bar, Settings settings, IntPtr ours, Action<bool, string> check, Action<string> note, Func<Task> shut)
    {
        var boxes = bar.Boxes!;
        ContextMenu? Open() => PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().Select(r => r is Popup ? null : Find(r)).FirstOrDefault(m => m is { IsOpen: true });
        static ContextMenu? Find(DependencyObject at)
        {
            if (at is ContextMenu menu) return menu;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++) if (Find(System.Windows.Media.VisualTreeHelper.GetChild(at, i)) is { } found) return found;
            return null;
        }
        static string Words(ContextMenu? menu) => menu is null ? "none" : string.Join(", ", menu.Items.OfType<object>().Select(i => i is MenuItem { Header: TextBlock t } ? t.Text : "-"));
        static bool Theirs() => TaskbarWindow.OverflowSeen;
        foreach (var look in new[] { TaskbarLook.Glass, TaskbarLook.Trio, TaskbarLook.Notch, TaskbarLook.Facet })
        {
            settings.TaskbarLook = look;
            await Task.Delay(500);
            boxes.Toggle(BoxKind.Hidden);
            await Task.Delay(700);
            if (boxes.Now is not { } box) { check(false, $"{look}: no box"); continue; }
            check(DebugTaskbar.Find<ButtonBase>(box, b => AutomationProperties.GetName(b) == "Menus") is null, $"{look}: no way to Windows' box");
            var tile = DebugTaskbar.Find<ButtonBase>(box, b => AutomationProperties.GetName(b) == "Notepad")!;
            await DebugTaskbar.Press(tile, right: true);
            await Task.Delay(400);
            var menu = Open();
            string words = Words(menu);
            check(words.StartsWith("Open, Open file location, ") && words.EndsWith("App's own menu, -, End task") && boxes.Now == box && !Theirs(), $"{look}: right click: {words}, box still there {boxes.Now == box}, Windows' box {Theirs()}");
            Screen(Path.Combine(folder, $"tray-{look}.png"));
            DebugTaskbar.Keys(0x1B);
            await Task.Delay(300);
            check(Open() is null && boxes.Now == box, $"{look}: Esc closes only the menu");
            await shut();
        }

        // Programs of our own, ended for real: two of the same, one that Windows protects, one with a window.
        string copy = Path.Combine(folder, "DiviTestRun.exe"), window = Path.Combine(Environment.SystemDirectory, "charmap.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), copy, true);
        Process Run(string file, string how = "") => Process.Start(new ProcessStartInfo(file, how) { UseShellExecute = false, CreateNoWindow = true })!;
        using Process one = Run(copy, "-n 60 127.0.0.1"), two = Run(copy, "-n 60 127.0.0.1");
        await Task.Delay(400);
        bool ended = await OpenApps.End(new HiddenApp("Test", copy, (uint)one.Id, null));
        check(ended && one.HasExited && two.HasExited, $"End task ends both of a program: {ended}, {one.HasExited}, {two.HasExited}");
        using (var guarded = Run(copy, "-n 60 127.0.0.1"))
        {
            await Task.Delay(300);
            ConvertStringSecurityDescriptorToSecurityDescriptor("D:(D;;0x1;;;WD)(A;;GA;;;WD)", 1, out var rule, out _);
            bool set = SetKernelObjectSecurity(guarded.Handle, 4, rule);
            bool refused = !await OpenApps.End(new HiddenApp("Test", copy, (uint)guarded.Id, null));
            check(set && refused && !guarded.HasExited, $"one that Windows protects: said so {refused}, still runs {!guarded.HasExited}");
            guarded.Kill();
        }
        using var shown = Run(window);
        await Task.Delay(1500);
        BarApp? entry = OpenApps.Read([]).Find(a => a.Windows.Any(w => w.Path.Equals(window, StringComparison.OrdinalIgnoreCase)));
        check(entry is not null && OpenApps.CanEnd(entry), "End task offered for an app on the bar");
        // By hand: right click on its button, then on End task.
        var button = bar.ButtonsNow.Find(b => b.Entry.Windows.Any(w => w.Path.Equals(window, StringComparison.OrdinalIgnoreCase)));
        if (button is null) check(false, "no button on the bar for it");
        else
        {
            await DebugTaskbar.Press(button, right: true);
            await Task.Delay(500);
            var its = Open();
            Screen(Path.Combine(folder, "tray-bar.png"));
            var end = its?.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header is TextBlock { Text: "End task" });
            if (end is null) check(false, $"no End task on the bar: {Words(its)}");
            else
            {
                await DebugTaskbar.Press(end, right: false);
                for (int i = 0; i < 40 && !shown.HasExited; i++) await Task.Delay(50);
                check(shown.HasExited, $"a click on End task ends it: {shown.HasExited}");
            }
        }
        if (!shown.HasExited) shown.Kill();
        var mine = OpenApps.Read([]).Find(a => a.Windows.Any(w => w.Handle == ours));
        check(mine is null || !OpenApps.CanEnd(mine), "never offered for Divi itself");
        foreach (var each in OpenApps.Read([]).Where(a => a.Windows.Any(w => w.Path.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase)))) check(!OpenApps.CanEnd(each), "never offered for File Explorer");
        try { File.Delete(copy); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { note("      a test copy stays behind"); }
    }

    /// <summary>However a menu closes, its glass goes with it.</summary>
    public static async Task Glass(Application app, TaskbarWindow bar, Action<bool, string> check, Func<Task> shut)
    {
        var boxes = bar.Boxes!;
        await Task.Delay(300);
        int calm = GlassPane.Alive; // The bar's own.
        async Task Gone(string how) { await shut(); await Task.Delay(700); check(GlassPane.Alive == calm, $"{how}: {GlassPane.Alive - calm} left behind"); }
        ButtonBase Tile(int n) => DebugTaskbar.Find<ButtonBase>(boxes.Now!, b => AutomationProperties.GetName(b) == (n % 2 == 0 ? "Notepad" : "Task Manager"))!;
        async Task Over(FrameworkElement what) { await DebugTaskbar.Hover(what); }
        static void Right() { mouse_event(8, 0, 0, 0, 0); mouse_event(16, 0, 0, 0, 0); }

        foreach (int wait in new[] { 0, 15, 40, 90, 200 })
        {
            boxes.Toggle(BoxKind.Hidden); await Task.Delay(600);
            for (int i = 0; i < 8 && boxes.Now is not null; i++) { await Over(Tile(i)); Right(); await Task.Delay(wait); if (i % 3 == 2) Right(); }
            await Task.Delay(150);
            DebugTaskbar.Keys(0x1B); await Task.Delay(200);
            await Gone($"quick right clicks, {wait} ms apart");
            boxes.Toggle(BoxKind.Hidden); await Task.Delay(600);
            await Over(Tile(0)); Right(); await Task.Delay(wait);
            boxes.Close(now: true);
            await Gone($"the box closes {wait} ms after the right click");
        }
        foreach (string name in new[] { "Open", "Open file location", "App's own menu", "End task" })
        {
            boxes.Toggle(BoxKind.Hidden); await Task.Delay(600);
            await Over(Tile(0)); Right(); await Task.Delay(350);
            if (Item(name) is not { } item) { check(false, $"no {name}"); await shut(); continue; }
            await DebugTaskbar.Press(item, right: false); await Task.Delay(250);
            await Gone($"{name} chosen");
        }
        var stage = DebugTaskbar.Find<FrameworkElement>(bar, b => AutomationProperties.GetName(b) == "Notifications")!;
        for (int i = 0; i < 6; i++) { await Over(stage); Right(); await Task.Delay(i * 25); }
        await Task.Delay(200); DebugTaskbar.Keys(0x1B); await Task.Delay(200);
        await Gone("quick right clicks on the bar");

        static MenuItem? Item(string name) => PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => s.RootVisual).OfType<FrameworkElement>()
            .Select(r => DebugTaskbar.Find<MenuItem>(r, i => i.Header is TextBlock t && t.Text == name && i.IsVisible)).FirstOrDefault(i => i is not null);
    }

    /// <summary>The box waits below a program's own menu: Esc, a click beside it, the next icon. Nothing in the menus is chosen.</summary>
    public static async Task Stays(TaskbarWindow bar, Settings settings, string folder, IntPtr ours, Action<bool, string> check, Func<Task> shut)
    {
        var boxes = bar.Boxes!;
        BoxData.Demo = false;
        var all = (await BoxData.Hidden()).Where(a => !a.Path.EndsWith(@"\Divi.exe") && !a.Name.StartsWith("NVIDIA")).ToList();
        ButtonBase? Tile(HiddenApp app) => boxes.Now is { } box ? DebugTaskbar.Find<ButtonBase>(box, b => AutomationProperties.GetName(b) == app.Name) : null;
        async Task<bool> Menu(HiddenApp app)
        {
            if (Tile(app) is not { } tile) return false;
            await DebugTaskbar.Press(tile, right: true); await Task.Delay(300);
            var item = PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().Select(r => DebugTaskbar.Find<MenuItem>(r, i => i.Header is TextBlock t && t.Text == "App's own menu" && i.IsVisible)).FirstOrDefault(i => i is not null);
            if (item is null) return false;
            await DebugTaskbar.Press(item, right: false);
            for (int i = 0; i < 120; i++) { await Task.Delay(40); if (TaskbarWindow.MenuThere(app.Path)) { await Task.Delay(250); return true; } }
            return false;
        }
        async Task<bool> Ready() { for (int i = 0; i < 80 && boxes.Now is { Waiting: true }; i++) await Task.Delay(40); await Task.Delay(150); return boxes.Now is not null; }
        bool Front() => boxes.Now is { } box && Native.GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(box).Handle;
        int calm = GlassPane.Alive;
        boxes.Toggle(BoxKind.Hidden); await Task.Delay(700);
        int open = GlassPane.Alive;
        bool pictured = false;
        foreach (var app in all)
        {
            var box = boxes.Now;
            if (box is null) { boxes.Toggle(BoxKind.Hidden); await Task.Delay(700); box = boxes.Now; }
            TaskbarWindow.Trace.Clear();
            var clock = Stopwatch.StartNew();
            bool came = await Menu(app); long took = clock.ElapsedMilliseconds;
            bool there = boxes.Now == box && box is not null, clear = TaskbarWindow.OnTop(app.Path), passes = !TaskbarWindow.InTheWay; string over = clear ? "" : TaskbarWindow.Over(app.Path);
            if (came && app.Name.StartsWith("Vanguard")) Screen(Path.Combine(folder, "stay-other.png"));
            if (!pictured && came) { Screen(Path.Combine(folder, "stay.png")); pictured = true; }
            if (came) DebugTaskbar.Keys(0x1B);
            bool after = await Ready() && boxes.Now == box;
            check(came && there && clear && passes && after && Front() && !TaskbarWindow.OverflowThere && !TaskbarWindow.OverflowSeen && GlassPane.Alive == open, $"{app.Name}: menu {came}, tray below it {there}, menu on top {clear} {over}, Windows' unseen box lets clicks through {passes}, after Esc tray there {after} with the keyboard {Front()}, blurs too many {GlassPane.Alive - open}, {took} ms, tries {TaskbarWindow.Trace.Count(x => x.StartsWith("focus"))}{(came && after ? "" : " | now " + Environment.TickCount64 % 100000 + " went to " + boxes.LastLeft + " | " + string.Join("; ", TaskbarWindow.Trace.Reverse()))}");
        }
        // Straight from an open menu to the next icon, and a click beside everything.
        var (one, two) = (all.Find(a => a.Name.StartsWith("Spotify")) ?? all[0], all.Find(a => a.Name.StartsWith("WhatsApp")) ?? all[1]);
        bool first = await Menu(one);
        await DebugTaskbar.Hover(Tile(two)!);
        mouse_event(8, 0, 0, 0, 0); mouse_event(16, 0, 0, 0, 0);
        await Ready(); await Task.Delay(300);
        bool stayed = boxes.Now is not null, second = await Menu(two);
        check(first && stayed && second, $"a right click on the next icon while a menu is open: first {first}, tray there {stayed}, the next one's menu {second}");
        DebugTaskbar.Keys(0x1B); await Ready();
        await shut(); await Task.Delay(300);
        boxes.Toggle(BoxKind.Hidden); await Task.Delay(700);
        first = await Menu(one);
        SetCursorPos(500, 300); await Task.Delay(100);
        mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0);
        bool still = await Ready();
        check(first && still && Front(), $"a click beside both closes the menu and leaves the tray: {still}, keyboard {Front()}");
        await Task.Delay(200);
        SetCursorPos(500, 310); await Task.Delay(100);
        mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0);
        await Task.Delay(700);
        check(boxes.Now is null && GlassPane.Alive == calm, $"the next click closes the tray, blurs left {GlassPane.Alive - calm}");
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint what, int x, int y, int more, nint extra);

    /// <summary>The programs that run on this PC. Their menus open and close with Esc, nothing in them is chosen.</summary>
    public static async Task Own(TaskbarWindow bar, Action<bool, string> check, Action<string> note, string? only = null)
    {
        BoxData.Demo = false;
        foreach (var app in (await BoxData.Hidden()).OrderBy(a => a.Name.StartsWith("NVIDIA")))
        {
            if (app.Path.EndsWith(@"\Divi.exe")) continue;
            if (only is not null && !app.Name.StartsWith(only)) continue; // The installed one. Divi doesn't show itself.
            TaskbarWindow.Trace.Clear();
            // As after a click on an icon in Divi's box.
            await DebugTaskbar.Press(bar.CaretNow is ButtonBase b ? b : throw new InvalidOperationException(), right: false); await Task.Delay(350);
            bar.Boxes!.Close(now: true);
            bool seen = false, over = false;
            var watch = Task.Run(async () => { while (!Volatile.Read(ref over)) { if (TaskbarWindow.OverflowSeen) seen = true; await Task.Delay(4); } });
            var clock = Stopwatch.StartNew();
            var opening = bar.OwnMenu(app);
            long came = 0;
            while (!opening.IsCompleted && clock.ElapsedMilliseconds < 7000)
            {
                await Task.Delay(30);
                if (came == 0 && TaskbarWindow.MenuThere(app.Path)) { came = clock.ElapsedMilliseconds; await Task.Delay(350); }
                if (came == 0) continue;
                DebugTaskbar.Keys(0x1B);
                await Task.Delay(250);
            }
            TaskbarWindow.Trace.Add($"after {clock.ElapsedMilliseconds}"); bool done = opening.IsCompleted, shown = done && opening.Result.Came;
            await Task.Delay(250);
            Volatile.Write(ref over, true);
            await watch;
            if (app.Name.StartsWith("NVIDIA"))
            {
                // More rights than Divi: keys and clicks of a test don't reach its menu, so it can't be closed here.
                check(came != 0 && !seen, $"{app.Name}: own menu opens after {came} ms, Windows' box seen {seen}. Closing it needs a real hand");
                continue;
            }
            check(shown && !seen && !TaskbarWindow.OverflowThere, $"{app.Name}: own menu {shown} after {came} ms, Windows' box seen {seen}, left behind {TaskbarWindow.OverflowThere}; a click starts: {await BoxWindow.WayIn(app) switch { null => "nothing, Divi's menu", var way when way == app.Path => "the program", var way => way.Split('\\')[^1] }}{(shown && only is null ? "" : " | " + string.Join("; ", TaskbarWindow.Trace.Reverse()))}");
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, uint version, out IntPtr rule, out uint size);
    [DllImport("advapi32.dll")] private static extern bool SetKernelObjectSecurity(IntPtr what, uint part, IntPtr rule);

    private static void Screen(string file)
    {
        var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var picture = new System.Drawing.Bitmap(size.Width / 2, size.Height);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(size.Width / 2, 0, 0, 0, picture.Size);
        picture.Save(file);
    }
}
#endif
