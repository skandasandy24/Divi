#if DEBUG
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Divi.exe --song-bar folder [tap]: drags and clicks the song bar with the real mouse, on the island and on the full-screen lyrics. With an example song, no player is touched.</summary>
internal static class DebugSongBar
{
    public static async Task Run(Application app, string folder, BitmapSource cover, bool tapOnly)
    {
        var log = new List<string>();
        int wrong = 0;
        void Check(bool good, string text) { if (!good) wrong++; log.Add($"{(good ? "ok   " : "WRONG")} {text}"); File.WriteAllLines(Path.Combine(folder, "song.txt"), log); }
        var settings = new Settings { Lyrics = true, LyricsShown = false };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var seeks = island.Media.DemoSeeks = [];
        Native.GetCursorPos(out var home);
        LyricsScreen? screen = null;
        try
        {
            island.Show();
            island.Media.LoadDemo(cover);
            island.SetOpen(true);
            island.GoTo(MainWindow.Page.Now);
            await Task.Delay(1500);
            await Try("island", island, island.SeekBar, () => island.ElapsedText.Text, () => island.Pill.IsMouseOver);
            screen = new LyricsScreen(island.Media, settings);
            screen.Show();
            await Task.Delay(1500);
            await Try("full screen", screen, screen.SeekNow, () => screen.TimesNow, () => screen.IsVisible);
        }
        catch (Exception e) { Check(false, e.ToString()); }
        mouse_event(4, 0, 0, 0, 0);
        SetCursorPos(home.X, home.Y);
        screen?.Close();
        log.Add($"{wrong} wrong");
        File.WriteAllLines(Path.Combine(folder, "song.txt"), log);
        Environment.Exit(0);

        async Task Try(string where, Window window, SongBar bar, Func<string> time, Func<bool> open)
        {
            var media = island.Media;
            Point At(double part, double down = 0) => bar.PointToScreen(new(bar.ActualWidth * part, bar.ActualHeight / 2 + down));
            void Go(Point p) => SetCursorPos((int)Math.Round(p.X), (int)Math.Round(p.Y));
            async Task Press(double part)
            {
                var aimed = At(part);
                Go(aimed);
                await Task.Delay(250);
                Native.GetCursorPos(out var mouse);
                if (Math.Abs(mouse.X - aimed.X) > 1.5 || Math.Abs(mouse.Y - aimed.Y) > 1.5) log.Add($"      someone else moved the mouse: from {aimed} to {mouse.X},{mouse.Y}");
                if ((At(part) - aimed).Length > 1.5) log.Add($"      the bar moved: from {aimed} to {At(part)}");
                // Never a click on anything but this test's own window.
                var p = At(part);
                if (Native.RootAt((int)p.X, (int)p.Y) != new System.Windows.Interop.WindowInteropHelper(window).Handle) throw new InvalidOperationException($"{where}: at {p}, window {window.Left},{window.Top}, covered by {AppWatch.ClassOf(Native.RootAt((int)p.X, (int)p.Y))} \"{AppWatch.TitleOf(Native.RootAt((int)p.X, (int)p.Y))}\"");
                mouse_event(2, 0, 0, 0, 0);
                await Task.Delay(60);
                if (bar.Held) return;
                Native.GetCursorPos(out var now);
                var there = Native.RootAt(now.X, now.Y);
                log.Add($"      press lost: wanted {p}, mouse {now.X},{now.Y}, there {AppWatch.ClassOf(there)} \"{AppWatch.TitleOf(there)}\", over bar {bar.IsMouseOver}, over {System.Windows.Input.Mouse.DirectlyOver}, button {System.Windows.Input.Mouse.LeftButton}, key {Native.GetAsyncKeyState(1):X}, song {media.Track?.Title} {media.Duration}, captured {System.Windows.Input.Mouse.Captured}");
            }
            async Task Release() { mouse_event(4, 0, 0, 0, 0); await Task.Delay(40); }
            async Task Slide(double from, double to, int steps, int wait, double down = 0)
            {
                for (int i = 1; i <= steps; i++) { Go(At(from + (to - from) * i / steps, down)); await Task.Delay(wait); }
                await Task.Delay(60);
            }
            bool Near(double a, double b) => Math.Abs(a - b) < 0.012;
            double Last() => seeks.Count == 0 ? -1 : seeks[^1] / media.Duration;
            string Told() => $"bar {bar.PartNow:F3}, time {time()}, jumps {seeks.Count}, last {Last():F3}";
            async Task Fresh() { await Task.Delay(300); media.LoadDemo(cover); seeks.Clear(); await Task.Delay(120); }
            void Picture(string name)
            {
                var a = bar.PointToScreen(new(-60, -12)); var b = bar.PointToScreen(new(bar.ActualWidth + 60, bar.ActualHeight + 12));
                using var picture = new System.Drawing.Bitmap((int)(b.X - a.X), (int)(b.Y - a.Y));
                using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen((int)a.X, (int)a.Y, 0, 0, picture.Size);
                picture.Save(Path.Combine(folder, $"{where}-{name}.png"));
            }

            await Fresh();
            Go(At(0.5, 400));
            await Task.Delay(400);
            Check(bar.HandleNow < 0.01, $"{where}: no handle without the mouse");
            Picture("rest");
            await Press(0.7);
            Check(Near(bar.PartNow, 0.7) && seeks.Count == 0, $"{where}, tap, pressed: {Told()}");
            await Release();
            Check(Near(bar.PartNow, 0.7), $"{where}, tap, while the player answers: {Told()}");
            await Task.Delay(300);
            Check(seeks.Count == 1 && Near(Last(), 0.7) && !bar.Held && Near(bar.PartNow, 0.7), $"{where}, tap: {Told()}");

            if (tapOnly) return;

            await Fresh();
            await Press(0.38);
            await Slide(0.38, 0.8, 25, 12);
            Check(bar.Held && seeks.Count == 0 && Near(bar.PartNow, 0.8) && time() == "2:43", $"{where}, slow drag, held: {Told()}");
            await Task.Delay(900);
            Check(Near(bar.PartNow, 0.8), $"{where}, holding still: {Told()}, handle {bar.HandleNow:F1}");
            Picture("held");
            await Release();
            await Task.Delay(300);
            Check(seeks.Count == 1 && Near(Last(), 0.8) && Near(bar.PartNow, 0.8), $"{where}, slow drag: {Told()}");

            await Fresh();
            await Press(0.9);
            await Slide(0.9, 0.2, 3, 8);
            await Release();
            await Task.Delay(300);
            Check(seeks.Count == 1 && Near(Last(), 0.2) && Near(bar.PartNow, 0.2), $"{where}, fast drag back: {Told()}");

            await Fresh();
            await Press(0.3);
            await Slide(0.3, 0.6, 15, 12, down: 260);
            Check(bar.Held && open() && Near(bar.PartNow, 0.6), $"{where}, slipped far off the bar: {Told()}, still open {open()}");
            await Release();
            await Task.Delay(300);
            Check(seeks.Count == 1 && Near(Last(), 0.6), $"{where}, let go off the bar: {Told()}");

            foreach (var (end, wanted) in new[] { (-0.3, 0.0), (1.3, 1.0) })
            {
                await Fresh();
                await Press(0.5);
                await Slide(0.5, end, 12, 12);
                Check(bar.PartNow == wanted, $"{where}, past the end {wanted}: {Told()}");
                await Release();
                await Task.Delay(300);
                Check(seeks.Count == 1 && Last() == wanted, $"{where}, let go past the end {wanted}: {Told()}");
            }

            await Fresh();
            await Press(0.4);
            await Slide(0.4, 0.7, 10, 12);
            media.LoadDemo(cover, "Another Song", "Another Artist", 180);
            await Task.Delay(300);
            await Slide(0.7, 0.9, 5, 12);
            await Release();
            await Task.Delay(300);
            Check(seeks.Count == 0 && !bar.Held && bar.PartNow < 0.5, $"{where}, another song in the middle of a drag: {Told()}");

            await Fresh();
            await Press(0.4);
            await Slide(0.4, 0.7, 10, 12);
            bar.ReleaseMouseCapture();
            await Release();
            await Task.Delay(300);
            Check(seeks.Count == 0 && !bar.Held && bar.PartNow < 0.5, $"{where}, mouse taken away: {Told()}");
        }
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nuint more);
}
#endif
