#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Test helper, debug builds only: which window belongs to which pin, and the taskbar's buttons on Windows 10.</summary>
internal static class DebugPins
{
    private static readonly List<string> Log = [];
    private static int _wrong;
    private static void Check(string what, bool good) { if (!good) _wrong++; Log.Add($"{(good ? "ok" : "WRONG")}: {what}"); }

    private static void End(string folder)
    {
        Log.Add($"wrong {_wrong}");
        File.WriteAllLines(Path.Combine(folder, "log.txt"), Log);
        Environment.Exit(_wrong == 0 ? 0 : 1);
    }

    public static async Task Run(Application app, string folder)
    {
        Check("version folder left out", OpenApps.Stable(@"C:\A\Discord\app-1.0.9275\Discord.exe") == @"C:\A\Discord\Discord.exe");
        Check("beta version too", OpenApps.Stable(@"C:\A\X\app-3.4.1-beta2\X.exe") == @"C:\A\X\X.exe");
        Check("other folders stay", OpenApps.Stable(@"C:\A\app-data\X.exe") == @"C:\A\app-data\X.exe" && OpenApps.Stable(@"C:\A\app-1.0\bin\X.exe") == @"C:\A\app-1.0\bin\X.exe");
        Check("Update.exe names its program", OpenApps.Opens(@"C:\A\X\Update.exe", "--processStart X.exe") == @"C:\A\X\X.exe"
            && OpenApps.Opens(@"C:\A\X\Update.exe", "--processStart \"My App.exe\" --process-start-args \"-m\"") == @"C:\A\X\My App.exe");
        Check("a plain shortcut stays", OpenApps.Opens(@"C:\A\X\X.exe", "--processStart Y.exe") == @"C:\A\X\X.exe" && OpenApps.Opens(@"C:\A\X\Update.exe", "") == @"C:\A\X\Update.exe");
        string files = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Check("launcher and program in one app folder", OpenApps.Related(files + @"\App\Start.exe", files + @"\App\bin\App.exe") && OpenApps.Related(files + @"\App\bin\Start.exe", files + @"\App\App.exe"));
        Check("two apps in Program Files are strangers", !OpenApps.Related(files + @"\A.exe", files + @"\B\B.exe") && !OpenApps.Related(files + @"\A\A.exe", files + @"\AB\B.exe"));
        Check("Windows' own tools are strangers", !OpenApps.Related(@"C:\Windows\explorer.exe", @"C:\Windows\System32\notepad.exe"));
        Check("a game is not its store", !OpenApps.Related(@"D:\Steam\steam.exe", @"D:\Steam\steamapps\common\Game\game.exe") && OpenApps.Related(@"D:\Steam\steam.exe", @"D:\Steam\bin\cef\steamwebhelper.exe"));

        // Made-up apps, built here: one like Discord, one with a launcher that stays, one with a launcher that goes.
        string root = Path.Combine(Path.GetFullPath(folder), "apps");
        string Program(string place, string body)
        {
            string file = Path.Combine(root, place), source = Path.Combine(root, "source.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(source, "using System;using System.Diagnostics;using System.IO;using System.Windows.Forms;static class P{[STAThread]static void Main(){" + body + "}}");
            using var build = Process.Start(new ProcessStartInfo(@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", ["/nologo", "/target:winexe", "/out:" + file, source]) { CreateNoWindow = true })!;
            build.WaitForExit();
            return file;
        }
        static string Shows(string title) => $"var f=new Form{{Text=\"{title}\",Width=300,Height=120}};var t=new Timer{{Interval=25000}};t.Tick+=(a,b)=>f.Close();t.Start();Application.Run(f);";
        static string Opens(string file, string then) => "var d=AppDomain.CurrentDomain.BaseDirectory;var p=new ProcessStartInfo(Path.Combine(d,@\"" + file + "\")){UseShellExecute=false};Process.Start(p);" + then;
        string old = Program(@"Chat\app-1.0.1\Chat.exe", Shows("Example chat")), now = Program(@"Chat\app-1.0.2\Chat.exe", Shows("Example chat"));
        string update = Program(@"Chat\Update.exe", Opens(@"app-1.0.2\Chat.exe", ""));
        string stays = Program(@"Stay\Start.exe", Opens(@"bin\Real.exe", "System.Threading.Thread.Sleep(20000);")), stayed = Program(@"Stay\bin\Real.exe", Shows("Example stay"));
        string goes = Program(@"Go\Start.exe", Opens(@"bin\Real.exe", "")), gone = Program(@"Go\bin\Real.exe", Shows("Example go"));
        string quiet = Program(@"Near\Start.exe", "System.Threading.Thread.Sleep(9000);"), near = Program(@"Near\Other.exe", Shows("Example near"));

        string link = Path.Combine(root, "Chat.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic shortcut = shell.CreateShortcut(link);
        (shortcut.TargetPath, shortcut.Arguments) = (update, "--processStart Chat.exe");
        shortcut.Save();

        Check("the newest version is started", OpenApps.Current(@$"{root}\Chat\app-1.0.0\Chat.exe") == now);
        Check("an installed old version is kept only without another", OpenApps.Current(old) == old);
        Check("two versions become one pin", OpenApps.Tidy([old, @"app:Some.App_x!App", now]).Count == 2);
        Check("a shortcut wins over a version", OpenApps.Tidy([old, link, now]).SequenceEqual([link]));
        Check("other pins are left alone", OpenApps.Tidy([link, stays, goes]).SequenceEqual([link, stays, goes]));

        var started = new List<Process>();
        async Task<bool> Until(Func<bool> done, int seconds = 12)
        {
            for (int i = 0; i < seconds * 5; i++) { if (done()) return true; await Task.Delay(200); }
            return false;
        }
        int Icons(List<BarApp> apps, string title, string? pin = null) => apps.Count(a => a.Windows.Any(w => w.Title == title) || pin is not null && a.Pin == pin);

        try
        {
            OpenApps.Launch(OpenApps.Read([link])[0]);
            Check("opened through Update.exe", await Until(() => Icons(OpenApps.Read([]), "Example chat") == 1));
            Check("one icon with its shortcut", Icons(OpenApps.Read([link]), "Example chat", link) == 1);
            Check("one icon with a pin from the last version", Icons(OpenApps.Read([old]), "Example chat", old) == 1);

            foreach (var (pin, title, what) in new[] { (stays, "Example stay", "launcher that stays"), (goes, "Example go", "launcher that goes") })
            {
                Dictionary<string, string>? known = null;
                OpenApps.Launch(OpenApps.Read([pin])[0]);
                await Until(() =>
                {
                    if (OpenApps.Learn(OpenApps.Read([pin], known)) is var (p, program)) known = new() { [p] = program };
                    return known is not null;
                });
                Check($"{what}: two icons without it", Icons(OpenApps.Read([pin]), title, pin) == 2);
                Check($"{what}: one icon", known is not null && Icons(OpenApps.Read([pin], known), title, pin) == 1);
                var kept = Settings.Read(new Settings { TaskbarPins = [pin], TaskbarPrograms = known }.Written());
                Check($"{what}: remembered", known is not null && kept.TaskbarPrograms?[pin] == known[pin]);
            }

            OpenApps.Launch(OpenApps.Read([quiet])[0]);
            started.Add(Process.Start(near)!);
            bool learned = false;
            await Until(() => { learned |= OpenApps.Learn(OpenApps.Read([quiet])) is not null; return learned; }, 5);
            Check("a neighbour opened by someone else keeps its own icon", !learned && Icons(OpenApps.Read([quiet]), "Example near") == 1);

            // The real one, when it is there.
            string discord = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Discord\Discord.exe");
            var open = OpenApps.Read([]).Where(a => a.Windows.Any(w => OpenApps.Stable(w.Path).Equals(discord, StringComparison.OrdinalIgnoreCase))).ToList();
            if (open.Count == 0 || !File.Exists(discord)) Log.Add("real Discord: not open");
            else
            {
                string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), @"Discord Inc\Discord.lnk");
                foreach (string pin in new[] { menu, discord, open[0].Windows[0].Path }.Where(File.Exists))
                    Check($"real Discord, one icon with {(pin == menu ? "its shortcut" : pin == discord ? "its program" : "its version")}",
                        OpenApps.Read([pin]) is var all && all[0].Windows.Count > 0 && !all.Skip(1).Any(a => a.Windows.Any(w => OpenApps.Stable(w.Path).Equals(discord, StringComparison.OrdinalIgnoreCase))));
                Check("real Discord has a picture", await OpenApps.Picture(OpenApps.Read([discord])[0].Picture) is not null);
            }
        }
        catch (Exception e) { Check(e.ToString(), false); }
        foreach (var process in Process.GetProcesses())
            if (AppWatch.PathOf((uint)process.Id).StartsWith(root, StringComparison.OrdinalIgnoreCase)) process.Kill();
        End(folder);
    }

    /// <summary>The Windows 10 ways, tried on whatever Windows this is, with a stand-in for its window of hidden icons.</summary>
    public static async Task Ten(Application app, string folder, Func<Window, string, int, Task> shot, BitmapSource cover)
    {
        Windows10.Pretend = true;
        var settings = new Settings { TaskbarLook = TaskbarLook.Glass };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        island.Media.LoadDemo(cover);
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { }, demo: true);
        bar.Show();
        await Task.Delay(500);
        bar.RealGlass();
        Check("no glass that cannot blur", !bar.GlassNow);
        await shot(bar, "glass", 300);
        settings.TaskbarFull = true;
        await shot(bar, "full", 500);
        settings.TaskbarFull = false;
        await Task.Delay(300);

        bool taken = FindWindow(Windows10.Overflow, null) != IntPtr.Zero;
        Log.Add($"this Windows has its own {Windows10.Overflow}: {taken}");
        if (!taken)
        {
            bar.HiddenIcons();
            await Task.Delay(500);
            Check("nothing happens without that window", bar.Overflow10 == IntPtr.Zero);

            WindowProc proc = DefWindowProc;
            var kind = new Kind { Size = Marshal.SizeOf<Kind>(), Proc = Marshal.GetFunctionPointerForDelegate(proc), Name = Windows10.Overflow, Brush = 6 };
            RegisterClassEx(ref kind);
            var window = CreateWindowEx(0x88, Windows10.Overflow, "", 0x80000000, 40, 40, 180, 140, 0, 0, 0, 0);
            bar.HiddenIcons();
            await Task.Delay(700);
            GetWindowRect(window, out var box);
            var arrow = bar.CaretNow.PointToScreen(new(bar.CaretNow.ActualWidth / 2, 0));
            Check("the arrow shows the hidden icons", IsWindowVisible(window));
            Check($"right above the arrow: {(box.Left + box.Right) / 2} and {arrow.X:F0}, bottom {box.Bottom} over {arrow.Y:F0}", Math.Abs((box.Left + box.Right) / 2 - arrow.X) <= 2 && box.Bottom <= arrow.Y && arrow.Y - box.Bottom < 60);
            Log.Add($"in front: {AppWatch.ClassOf(Native.GetForegroundWindow())}");
            bar.LookAround();
            Check("it stays while nothing else is used", IsWindowVisible(window));
            bar.HiddenIcons();
            await Task.Delay(300);
            Check("a second click closes it", !IsWindowVisible(window) && bar.Overflow10 == IntPtr.Zero);
            bar.HiddenIcons();
            await Task.Delay(700);
            var other = new Window { Title = "Example window", Width = 300, Height = 120 };
            other.Show();
            other.Activate();
            await Task.Delay(400);
            bool front = Native.GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(other).Handle;
            bar.LookAround();
            Log.Add($"other window in front: {front}");
            if (front) Check("another window closes it", !IsWindowVisible(window));
            other.Close();
            DestroyWindow(window);
            GC.KeepAlive(proc);
        }

        // The volume slider is the same program on Windows 10 and 11.
        var before = Process.GetProcessesByName("sndvol").Select(p => p.Id).ToHashSet();
        var sound = bar.CaretNow.PointToScreen(new(60, 0));
        await Windows10.OpenVolume((int)sound.X, (int)sound.Y);
        await Task.Delay(1200);
        var mine = Process.GetProcessesByName("sndvol").Where(p => !before.Contains(p.Id)).ToList();
        Check("the volume slider opens", mine.Count == 1);
        foreach (var process in mine)
        {
            process.Refresh();
            GetWindowRect(process.MainWindowHandle, out var at);
            Check($"near the button: {at.Left},{at.Top} to {at.Right},{at.Bottom}, button {sound.X:F0},{sound.Y:F0}", Math.Abs((at.Left + at.Right) / 2 - (int)sound.X) <= 2 && at.Bottom == (int)sound.Y);
            process.Kill();
        }
        End(folder);
    }

    private delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Kind { public int Size, Style; public IntPtr Proc; public int More, MoreWindow; public IntPtr Program, Icon, Cursor, Brush; public string? Menu; public string Name; public IntPtr Small; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref Kind kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint more, string type, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr program, IntPtr data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string? title);
}
#endif
