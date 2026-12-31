#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Divi;

/// <summary>
/// Divi.exe --taskbar-start folder ["Windows key,Start button"]: clicks on app icons with the real mouse while Start or Search is open. One click has to
/// close the panel and lead into the app. Only with made-up apps, built here.
/// </summary>
internal static class DebugStartMenu
{
    public static async Task Run(Application app, string folder, string? only, string? kind)
    {
        folder = Path.GetFullPath(folder);
        var log = new List<string>();
        int wrong = 0;
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, "start.txt"), log); }
        void Check(bool good, string text) { if (!good) wrong++; Note($"{(good ? "ok   " : "WRONG")} {text}"); }

        string root = Path.Combine(folder, "apps");
        Directory.CreateDirectory(root);
        string Program(string name, int left)
        {
            string file = Path.Combine(root, name + ".exe"), source = Path.Combine(root, name + ".cs");
            File.WriteAllText(source, "using System;using System.Drawing;using System.Windows.Forms;static class P{[STAThread]static void Main(){var f=new Form{Text=\"Example " + name
                + "\",Width=420,Height=260,StartPosition=FormStartPosition.Manual,Location=new Point(" + left + ",200)};Application.Run(f);}}");
            using var build = Process.Start(new ProcessStartInfo(@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", ["/nologo", "/target:winexe", "/out:" + file, source]) { CreateNoWindow = true })!;
            build.WaitForExit();
            return file;
        }
        string used = Program("Used", 100), behind = Program("Behind", 300), away = Program("Away", 500), closed = Program("Closed", 700);
        void Kill(string path)
        {
            foreach (var process in Process.GetProcesses())
                if (AppWatch.PathOf((uint)process.Id).Equals(path, StringComparison.OrdinalIgnoreCase)) { process.Kill(); process.WaitForExit(2000); }
        }

        var settings = new Settings { TaskbarPins = [used, behind, away, closed], TaskbarLook = TaskbarLook.Trio, TaskbarSize = TaskbarSize.Large, WindowAnimation = WindowAnimation.TvOff, TaskbarPreviews = true };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        Native.GetCursorPos(out var home);
        try
        {
            foreach (string each in (string[])[behind, away, used]) { Process.Start(each); await Task.Delay(900); }
            bar.Show();
            await Task.Delay(2500);
            var handle = new System.Windows.Interop.WindowInteropHelper(bar).Handle;

            AppButton Icon(string path) => DebugTaskbar.Find<AppButton>(bar, b => b.Entry.Pin == path)!;
            IntPtr WindowOf(string path) => Icon(path).Entry.Windows.FirstOrDefault()?.Handle ?? IntPtr.Zero;
            bool InFront(string path)
            {
                GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
                return AppWatch.PathOf(pid).Equals(path, StringComparison.OrdinalIgnoreCase);
            }
            static bool Panel() => AppWatch.ClassOf(Native.GetForegroundWindow()) == "Windows.UI.Core.CoreWindow";
            string Front() { var w = Native.GetForegroundWindow(); DwmGetWindowAttribute(w, 14, out int unseen, 4); return $"{AppWatch.ClassOf(w)} \"{AppWatch.TitleOf(w)}\"{(unseen != 0 ? " unseen" : "")}"; }
            async Task<long> Until(Func<bool> done, int most)
            {
                var clock = Stopwatch.StartNew();
                while (!done() && clock.ElapsedMilliseconds < most) await Task.Delay(15);
                return clock.ElapsedMilliseconds;
            }

            bool Ready(FrameworkElement target, out string at)
            {
                var middle = target.PointToScreen(new(target.ActualWidth / 2, target.ActualHeight / 2));
                var there = Native.RootAt((int)middle.X, (int)middle.Y);
                at = there == handle ? "bar" : AppWatch.ClassOf(there);
                return there == handle;
            }

            // Everything as it was: the one used last in front, one behind it, one put away, one not running.
            async Task Reset()
            {
                if (Panel()) { DebugTaskbar.Keys(0x1B); await Task.Delay(700); }
                Kill(closed);
                if (WindowOf(away) is var gone && !OpenApps.IsAway(gone)) ShowWindowAsync(gone, 6);
                await Task.Delay(700);
                if (InFront(used)) return;
                await DebugTaskbar.Press(Icon(used), right: false);
                await Until(() => InFront(used), 2500);
                await Task.Delay(700);
            }

            foreach (string opener in ((string[])["no panel", "Windows key", "Start button", "Search button"]).Where(o => only is null || only.Split(',').Contains(o)))
                foreach (var (path, what) in new[] { (behind, "behind"), (used, "just used"), (away, "put away"), (closed, "not running"), (behind, "picture"), (behind, "at once"), (behind, "after another") })
                {
                    if (kind is not null && kind != what || opener == "no panel" && what is ("just used" or "at once" or "after another")) continue; // A normal click puts that one away.
                    await Reset();
                    if (!InFront(used)) Note($"      not in front before: {Front()}");
                    if (opener == "Windows key") DebugTaskbar.Keys(0x5B);
                    else if (opener != "no panel")
                        await DebugTaskbar.Press(DebugTaskbar.Find<ButtonBase>(bar, b => AutomationProperties.GetName(b) == opener.Split(' ')[0])!, right: false);
                    if (opener != "no panel")
                    {
                        await Until(Panel, 3000);
                        if (!Panel()) { Check(false, $"{opener}: did not open, {Front()}"); continue; }
                        if (what != "at once") await Task.Delay(900);
                    }
                    var icon = Icon(path);
                    int clicks = 0;
                    void Seen(object sender, MouseButtonEventArgs e) => clicks++;
                    icon.PreviewMouseLeftButtonDown += Seen;
                    bool ready = Ready(icon, out string at);
                    string before = Front();
                    if (what == "picture")
                    {
                        await DebugTaskbar.Hover(icon);
                        await Task.Delay(900);
                        var card = app.Windows.OfType<Window>().Where(w => w.Title == "Divi previews" && w.IsVisible)
                            .Select(w => DebugTaskbar.Find<Border>(w, b => AutomationProperties.GetName(b) == "Example Behind")).FirstOrDefault(b => b is not null);
                        if (opener != "no panel")
                        {
                            Check(card is null, $"{opener}, {what}: none shown under the panel");
                            icon.PreviewMouseLeftButtonDown -= Seen;
                            continue;
                        }
                        if (card is null) { Check(false, $"{opener}, {what}: no picture shown"); icon.PreviewMouseLeftButtonDown -= Seen; continue; }
                        clicks = 1;
                        var spot = card.PointToScreen(new(card.ActualWidth / 2, card.ActualHeight / 2));
                        var over = Native.RootAt((int)spot.X, (int)spot.Y);
                        if (AppWatch.TitleOf(over) != "Divi previews") { Check(false, $"{opener}, {what}: covered"); icon.PreviewMouseLeftButtonDown -= Seen; continue; }
                        at = $"picture {spot}, there: {AppWatch.ClassOf(over)} \"{AppWatch.TitleOf(over)}\"";
                        await DebugTaskbar.Press(card, right: false);
                    }
                    else if (!ready) { Check(false, $"{opener}, {what}: the icon is covered by {at}"); icon.PreviewMouseLeftButtonDown -= Seen; continue; }
                    else
                    {
                        if (what == "after another") await DebugTaskbar.Press(Icon(used), right: false); // The second click is the one that counts.
                        await DebugTaskbar.Press(icon, right: false);
                    }
                    long took = await Until(() => InFront(path), 4000);
                    bool came = InFront(path);
                    await Task.Delay(1300);
                    bool stayed = InFront(path) && !OpenApps.IsAway(Native.GetForegroundWindow());
                    icon.PreviewMouseLeftButtonDown -= Seen;
                    Check(came && stayed && clicks == 1, $"{opener}, {what}: clicks seen {clicks}, came {came} after {took} ms, stayed {stayed}; at the icon {at}, before {before}, after {Front()}");
                }
        }
        catch (Exception e) { Check(false, e.ToString()); }
        foreach (string each in (string[])[used, behind, away, closed]) Kill(each);
        SetCursorPos(home.X, home.Y);
        bar.Close();
        await Task.Delay(1500);
        Check(RealTaskbar.Visible && !RealTaskbar.Changed, "Windows taskbar back");
        Note($"{wrong} wrong");
        Environment.Exit(0);
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int which, out int value, int size);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
}
#endif
