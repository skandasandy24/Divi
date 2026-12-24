#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Tests for the window animations: pictures of every style, and real windows of another program.</summary>
internal static class DebugWindows
{
    /// <summary>Every style in memory, on a made-up 1920x1080 desktop: nine moments each, as one strip.</summary>
    internal static async Task Art(Application app, string folder)
    {
        await Task.Yield();
        var log = new List<string>();
        using var painter = new Painter();
        var (pixels, w, h) = SettingsWindow.ExampleWindow(1100, 640);
        using var window = painter.Load(pixels, w, h);
        var (label, name) = WindowAnimator.Label(new DrawingImage(new GeometryDrawing(Brushes.Gold, null, new RectangleGeometry(new(0, 0, 40, 40), 9, 9))), "Notes");
        using var words = painter.Load(label, WindowArt.LabelWide, WindowArt.LabelHigh);
        var mesh = new Mesh();
        painter.UseMemory(1920, 1080);
        var frame = new byte[1920 * 1080 * 4];
        foreach (bool full in new[] { false, true })
            foreach (var style in Enum.GetValues<WindowAnimation>().Skip(1))
            {
                var scene = new Scene(full ? new(0, 0, 1920, 1014) : new(300, 130, 1100, 640), new(930, 1025, 40, 40), 1.35f, 0xF3E9CF, name, full);
                var strip = new DrawingVisual();
                double[] at = [0, 0.12, 0.25, 0.38, 0.5, 0.62, 0.74, 0.86, 0.95];
                int most = 0; double worst = 0;
                using (var pen = strip.RenderOpen())
                    for (int i = 0; i < at.Length; i++)
                    {
                        var watch = Stopwatch.StartNew();
                        mesh.Clear();
                        WindowArt.Draw(mesh, style, (float)at[i], scene);
                        worst = Math.Max(worst, watch.Elapsed.TotalMilliseconds);
                        most = Math.Max(most, mesh.Count);
                        bool numbers = mesh.Corners.Take(mesh.Count).All(c => float.IsFinite(c.At.X + c.At.Y + c.Uv.X + c.Uv.Y + c.Color.W) && c.Color.W is >= -0.001f and <= 1.001f);
                        if (!numbers) log.Add($"WRONG: {style} at {at[i]}: odd numbers");
                        painter.Begin();
                        painter.Draw(mesh, window, words);
                        painter.Read(frame);
                        var picture = BitmapSource.Create(1920, 1080, 96, 96, PixelFormats.Pbgra32, null, frame, 1920 * 4);
                        var box = new Rect(i % 3 * 640, i / 3 * 364, 632, 356);
                        pen.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x24, 0x40, 0x7C), Color.FromRgb(0x7D, 0x55, 0x77), 40), null, box);
                        pen.DrawRoundedRectangle(Brushes.Black, null, new(box.X + 180, box.Y + 334, 272, 22), 6, 6);
                        pen.DrawRoundedRectangle(Brushes.Gold, null, new(box.X + 930 * 0.3292, box.Y + 1025 * 0.3296, 13, 13), 3, 3);
                        pen.DrawImage(picture, box);
                    }
                Save(strip, 1912, 1084, Path.Combine(folder, $"{(full ? "full" : "window")}-{(int)style:00}-{style}.png"));
                log.Add($"ok: {style}{(full ? " full" : "")}: {most / 3} triangles, {worst:F1} ms to work out");
            }
        File.WriteAllLines(Path.Combine(folder, "art.txt"), log);
        Environment.Exit(0);
    }

    private static void Save(DrawingVisual what, int width, int height, string file)
    {
        var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(what);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var to = File.Create(file);
        png.Save(to);
    }

    /// <summary>The window the live test moves, in a program of its own.</summary>
    internal static void Example(Application app, string[] at)
    {
        var (pixels, w, h) = SettingsWindow.ExampleWindow(1100, 640);
        var window = new Window
        {
            Title = "Example window", WindowStartupLocation = WindowStartupLocation.Manual, Left = int.Parse(at[0]), Top = int.Parse(at[1]), Width = int.Parse(at[2]), Height = int.Parse(at[3]),
            Background = Brushes.Beige, Content = new System.Windows.Controls.Image { Source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4), Stretch = Stretch.Fill },
        };
        window.Closed += (_, _) => Environment.Exit(0);
        window.Show();
    }

    internal static async Task Live(Application app, string folder)
    {
        var log = new List<string>();
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, "live.txt"), log); }
        void Check(string what, bool good) => Note($"{(good ? "ok" : "WRONG")}: {what}");
        Process Open(string at) => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--example-window x " + at) { UseShellExecute = false })!;

        var first = Open("260 120 1100 680");
        await Task.Delay(1800);
        first.Refresh();
        var window = first.MainWindowHandle;
        var (label, name) = WindowAnimator.Label(null, "Example");
        var icon = new Int32Rect(930, 1025, 40, 40);
        using var animator = new WindowAnimator();
        var landed = 0;
        animator.Landed += (_, _) => landed++;
        await Task.Delay(700);
        WindowMove With(WindowAnimation style) => new(window, style, icon, label, name, 1014);
        async Task Settle() { for (int i = 0; i < 300 && animator.IsMoving(window); i++) await Task.Delay(10); }

        try
        {
            foreach (string state in new[] { "normal", "maximized" })
            {
                SetForegroundWindow(window);
                ShowWindow(window, state == "normal" ? 9 : 3);
                await Task.Delay(700);
                DwmGetWindowAttribute(window, 9, out Bounds before, 16);
                foreach (var style in Enum.GetValues<WindowAnimation>().Skip(1))
                {
                    if (AppWatch.Find(null, true) is { Kind: AppKind.Game }) { Note("a game is in front, stopped"); return; }
                    var frames = new List<double>();
                    var watch = Stopwatch.StartNew();
                    animator.Frames = null;
                    animator.Start(With(style), false);
                    while (!IsIconic(window) && watch.ElapsedMilliseconds < 1000) await Task.Delay(1);
                    long left = watch.ElapsedMilliseconds;
                    string taken = animator.LastCapture;
                    animator.Frames = frames;
                    bool through = WindowFromPoint(((long)500 << 32) | 700) != animator.Overlay;
                    await Task.Delay(180);
                    if (style is WindowAnimation.Genie or WindowAnimation.BlackHole or WindowAnimation.PaperPlane) Picture(Path.Combine(folder, $"{state}-{style}.png"));
                    await Settle();
                    animator.Frames = null;
                    bool away = IsIconic(window);
                    var closing = frames.Skip(1).ToList();
                    await Task.Delay(250);
                    frames = [];
                    watch.Restart();
                    animator.Start(With(style), true);
                    await Task.Delay(120);
                    animator.Frames = frames;
                    while (IsIconic(window) && watch.ElapsedMilliseconds < 3000) await Task.Delay(1);
                    long back = watch.ElapsedMilliseconds;
                    await Settle();
                    animator.Frames = null;
                    var place = animator.LastPlace;
                    DwmGetWindowAttribute(window, 9, out Bounds after, 16);
                    bool same = before == after && Math.Abs(place.Left - after.Left) <= 1 && Math.Abs(place.Top - after.Top) <= 1 && Math.Abs(place.Right - after.Right) <= 1 && Math.Abs(place.Bottom - after.Bottom) <= 1;
                    var all = closing.Concat(frames.Skip(1)).Order().ToList();
                    int late = all.Count(f => f > 25);
                    Check($"{state} {style}: away {away}, back {!IsIconic(window)}, front {Native.GetForegroundWindow() == window}, same place {same}{(same ? "" : $" ({place} now {after})")}, clicks go through {through}", away && !IsIconic(window) && same && through && Native.GetForegroundWindow() == window);
                    Note($"      gone after {left} ms, open after {back} ms; picture {taken}, back {animator.LastCapture}; {all.Count} frames, middle {all[all.Count / 2]:F1} ms, worst {all[^1]:F1} ms, over 25 ms: {late}");
                    await Task.Delay(200);
                }
            }
            Check($"landed {landed} times", landed == 22);

            ShowWindow(window, 9);
            await Task.Delay(500);
            // Turned round on the way, both ways.
            animator.Start(With(WindowAnimation.Genie), false);
            await Task.Delay(330);
            animator.Turn(window);
            await Settle();
            await Task.Delay(100);
            Check("turned round while closing: open again", !IsIconic(window));
            animator.Start(With(WindowAnimation.Genie), false);
            await Settle();
            animator.Start(With(WindowAnimation.Genie), true);
            await Task.Delay(300);
            animator.Turn(window);
            await Settle();
            Check("turned round while opening: away again", IsIconic(window));

            // Put away with its own button: Divi has never seen it leave.
            ShowWindow(window, 9);
            await Task.Delay(400);
            SetWindowPos(window, 0, 400, 200, 900, 600, 0x14);
            await Task.Delay(300);
            ShowWindow(window, 6);
            await Task.Delay(600);
            animator.Start(With(WindowAnimation.Glide), true);
            await Settle();
            DwmGetWindowAttribute(window, 9, out Bounds moved, 16);
            Check($"minimised by its own button, moved: comes back to {moved.Left},{moved.Top}, animated to {animator.LastPlace.Left},{animator.LastPlace.Top}", Math.Abs(moved.Left - animator.LastPlace.Left) <= 1 && Math.Abs(moved.Top - animator.LastPlace.Top) <= 1);

            // Fullscreen: left alone, and still put away.
            var second = Open("0 0 400 300");
            await Task.Delay(1500);
            second.Refresh();
            var big = second.MainWindowHandle;
            SetWindowLong(big, -16, unchecked((int)0x90000000));
            SetWindowPos(big, 0, 0, 0, 1920, 1080, 0x20);
            await Task.Delay(300);
            string last = animator.LastCapture;
            animator.Start(new(big, WindowAnimation.Dust, icon, label, name, 1014), false);
            await Task.Delay(500);
            Check("fullscreen window: no animation, but away", IsIconic(big) && animator.LastCapture == last && !animator.IsMoving(big));

            // Two at once, and a window that closes on the way.
            ShowWindow(big, 9);
            SetWindowLong(big, -16, 0x10CF0000);
            SetWindowPos(big, 0, 900, 300, 700, 500, 0x20);
            await Task.Delay(500);
            animator.Start(With(WindowAnimation.PaperPlane), false);
            animator.Start(new(big, WindowAnimation.PaperPlane, icon, label, name, 1014), false);
            await Task.Delay(1800);
            Check("two at once", IsIconic(window) && IsIconic(big));
            animator.Start(new(big, WindowAnimation.PaperPlane, icon, label, name, 1014), true);
            await Task.Delay(300);
            second.Kill();
            await Task.Delay(1500);
            Check("a window that ends on its way is let go", !animator.IsMoving(big) && !IsWindowVisible(animator.Overlay));
        }
        catch (Exception e) { Note("WRONG: " + e); }
        finally { if (!first.HasExited) first.Kill(); }
        await Task.Delay(300);
        Check("nothing left over the screen", !IsWindowVisible(animator.Overlay));
        Note($"memory {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB");
        animator.Dispose();
        Environment.Exit(0);
    }

    /// <summary>Whether anything flashes while the picture and the real window change places, and a window snapped to a side.</summary>
    internal static async Task Seam(Application app, string folder)
    {
        var log = new List<string>();
        void Check(string what, bool good) { log.Add($"{(good ? "ok" : "WRONG")}: {what}"); File.WriteAllLines(Path.Combine(folder, "seam.txt"), log); }
        var program = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--example-window x 260 120 1100 680") { UseShellExecute = false })!;
        await Task.Delay(1800);
        program.Refresh();
        var window = program.MainWindowHandle;
        var (label, name) = WindowAnimator.Label(null, "Example");
        using var animator = new WindowAnimator();
        await Task.Delay(700);
        async Task Settle() { for (int i = 0; i < 300 && animator.IsMoving(window); i++) await Task.Delay(10); }
        try
        {
            foreach (string state in new[] { "normal", "maximized", "left half" })
            {
                SetForegroundWindow(window);
                ShowWindow(window, state == "maximized" ? 3 : 9);
                await Task.Delay(600);
                if (state == "left half")
                {
                    if (Native.GetForegroundWindow() != window) { Check("the example window is not in front, no keys sent", false); break; }
                    keybd_event(0x5B, 0, 0, 0); keybd_event(0x25, 0, 1, 0); keybd_event(0x25, 0, 3, 0); keybd_event(0x5B, 0, 2, 0);
                    await Task.Delay(900);
                    keybd_event(0x1B, 0, 0, 0); keybd_event(0x1B, 0, 2, 0); // Windows' list of what to put beside it.
                    await Task.Delay(500);
                    SetForegroundWindow(window);
                    await Task.Delay(300);
                }
                DwmGetWindowAttribute(window, 9, out Bounds place, 16);
                foreach (var style in new[] { WindowAnimation.Glide, WindowAnimation.BlackHole })
                {
                    var what = new WindowMove(window, style, new(930, 1025, 40, 40), label, name, 1014);
                    // A place low in the window, which both styles leave late enough to see the change.
                    int x = (place.Left + place.Right) / 2, y = (place.Top + place.Bottom) / 2;
                    int real = Seen(x, y);
                    var seen = new List<(long At, int Color)>();
                    var watch = Stopwatch.StartNew();
                    animator.Start(what, false);
                    while (watch.ElapsedMilliseconds < 150) { seen.Add((watch.ElapsedMilliseconds, Seen(x, y))); await Task.Delay(1); }
                    Check($"{state} {style}, leaving: {Odd(seen, real)} of {seen.Count} looks were something else", Odd(seen, real) == 0);
                    await Settle();
                    await Task.Delay(200);
                    seen.Clear();
                    animator.Start(what, true);
                    while (IsIconic(window)) await Task.Delay(1);
                    watch.Restart();
                    while (watch.ElapsedMilliseconds < 400) { seen.Add((watch.ElapsedMilliseconds, Seen(x, y))); await Task.Delay(1); }
                    Check($"{state} {style}, back: {Odd(seen, real)} of {seen.Count} looks were something else", Odd(seen, real) == 0);
                    DwmGetWindowAttribute(window, 9, out Bounds after, 16);
                    Check($"{state} {style}: at {place}, back at {after}, animated to {animator.LastPlace}", place == after && Math.Abs(animator.LastPlace.Left - after.Left) <= 1 && Math.Abs(animator.LastPlace.Width - (after.Right - after.Left)) <= 1);
                }
            }
        }
        catch (Exception e) { Check(e.ToString(), false); }
        finally { program.Kill(); }
        Environment.Exit(0);

        static int Odd(List<(long, int Color)> seen, int real) => seen.Count(s => Math.Abs((s.Color >> 16 & 255) - (real >> 16 & 255)) + Math.Abs((s.Color >> 8 & 255) - (real >> 8 & 255)) + Math.Abs((s.Color & 255) - (real & 255)) > 24);
    }

    /// <summary>Clicks on the bar's own icon, with a real window behind it: away, back, twice quickly, and with the animation off.</summary>
    internal static async Task Bar(Application app, string folder)
    {
        var log = new List<string>();
        void Check(string what, bool good) { log.Add($"{(good ? "ok" : "WRONG")}: {what}"); File.WriteAllLines(Path.Combine(folder, "bar.txt"), log); }
        var program = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--example-window x 260 120 1100 680") { UseShellExecute = false })!;
        await Task.Delay(1800);
        program.Refresh();
        var window = program.MainWindowHandle;
        var settings = new Settings();
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { }, demo: true) { Top = -3000, DemoAnimates = true };
        bar.Show();
        var icon = await OpenApps.Picture(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        bar.Demo([(new BarApp("x", null, "Example", "x", [new(window, "Example", null, "x")]), icon!)], window);
        await Task.Delay(400);
        try
        {
            async Task Click(string what, bool away, bool animated)
            {
                bool front = Native.GetForegroundWindow() == window;
                bar.ClickFirst();
                await Task.Delay(30);
                bool moving = bar.AnimatorNow?.IsMoving(window) == true;
                await Task.Delay(1300);
                Check($"{what}: away {IsIconic(window)}, animated {moving}, was in front {front}, front {Native.GetForegroundWindow() == window}", IsIconic(window) == away && moving == animated && (away || Native.GetForegroundWindow() == window));
            }
            SetForegroundWindow(window);
            await Task.Delay(300);
            foreach (var style in new[] { WindowAnimation.Glide, WindowAnimation.Throw, WindowAnimation.Spring })
            {
                settings.WindowAnimation = style;
                await Click($"{style}, first click", true, true);
                await Click($"{style}, second click", false, true);
            }
            settings.WindowAnimation = WindowAnimation.Genie;
            bar.ClickFirst();
            await Task.Delay(250);
            bar.ClickFirst();
            await Task.Delay(1000);
            Check("a second click on the way brings it back", !IsIconic(window));
            settings.WindowAnimation = WindowAnimation.Off;
            SetForegroundWindow(window);
            await Task.Delay(200);
            await Click("Off, first click", true, false);
            await Click("Off, second click", false, false);
        }
        catch (Exception e) { Check(e.ToString(), false); }
        finally { program.Kill(); }
        Environment.Exit(0);
    }

    private static int Seen(int x, int y)
    {
        using var picture = new System.Drawing.Bitmap(1, 1);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(x, y, 0, 0, picture.Size);
        return picture.GetPixel(0, 0).ToArgb();
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint more);

    private static void Picture(string file)
    {
        var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var picture = new System.Drawing.Bitmap(size.Width, size.Height);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(0, 0, 0, 0, picture.Size);
        picture.Save(file);
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(long point);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int which, out Bounds value, int size);
    [StructLayout(LayoutKind.Sequential)] private record struct Bounds(int Left, int Top, int Right, int Bottom);
}
#endif
