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
            TaskbarWindow.Trace.Add($"after {clock.ElapsedMilliseconds}"); bool done = opening.IsCompleted, shown = done && opening.Result;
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
