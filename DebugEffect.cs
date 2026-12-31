#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Divi.exe --lyrics-effect folder: the word by word lyrics on the real screen, with made-up lines. No mouse.</summary>
internal static class DebugEffect
{
    public static async Task Run(Application app, string folder, BitmapSource cover)
    {
        var log = new List<string>();
        int wrong = 0;
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, "effect.txt"), log); }
        void Check(bool good, string text) { if (!good) wrong++; Note($"{(good ? "ok   " : "WRONG")} {text}"); }
        static LyricLine L(double at, string text) => new(TimeSpan.FromSeconds(at), text);
        LyricLine[] lines =
        [
            L(1, "City lights are calling you"), L(4, "Stay with me tonight"), L(6.5, "Oh (oh, oh)"), L(8, "Unbelievably extraordinarily supercalifragilistic"),
            L(12, "I and you and me and we go on and on and on and up"), L(14, "Now it is quick"), L(14.6, "and quicker"), L(15.1, "still"), L(16, ""), L(20, "♪"), L(24, "नई सुबह की रोशनी"),
            L(27, "కొత్త ఉదయం వెలుగు"), L(30, "新しい朝の光がまぶしい"), L(33, "The end - of it"),
        ];
        try
        {
            var settings = new Settings { Lyrics = true, LyricsShown = true };
            var island = new MainWindow(settings) { IsDemo = true };
            app.MainWindow = island;
            island.Media.DemoSeeks = [];
            island.Show();
            island.Media.LoadDemo(cover, "Example song", "Example artist", 200);
            island.DemoLyrics(new(true, lines));
            island.OpenLyricsScreen();
            await Task.Delay(1200);
            var screen = island.Screen!;
            var effect = screen.Effect;
            Check(!screen.EffectOn && !effect.Running, "normal look at first");
            Note($"plan: {string.Join(" | ", effect.Plan.Select(w => $"{w.At:F2} {w.Text}"))}");
            Check(effect.Plan.Zip(effect.Plan.Skip(1)).All(p => p.First.At < p.Second.At), "words in order");
            Check(!effect.Plan.Any(w => w.Text == "-"), "no dash on its own");
            // Every newest word is whole on the screen once it has come to rest, up to the moment the next one comes.
            double worst = 0; string which = "";
            for (int n = 0; n < effect.Plan.Count; n++)
            {
                if (effect.Plan[n].Text == "") continue;
                double next = n + 1 < effect.Plan.Count ? effect.Plan[n + 1].At : effect.Plan[n].At + 2;
                for (double t = effect.Plan[n].At + 0.12; t < Math.Min(next - 0.1, effect.Plan[n].At + 2); t += 0.03)
                {
                    var box = effect.BoxOf(n, t);
                    double over = Math.Max(Math.Max(-box.Left, box.Right - effect.ActualWidth), Math.Max(-box.Top, box.Bottom - effect.ActualHeight));
                    if (over > worst) (worst, which) = (over, $"{effect.Plan[n].Text} {t - effect.Plan[n].At:F2} s after");
                }
            }
            Check(worst < 25, $"words stay on the screen, at most {worst:F0} over the edge {which}");

            foreach (var (look, name) in new[] { (LyricsEffect.WhiteOnBlack, "white on black"), (LyricsEffect.BlackOnWhite, "black on white") })
            {
                screen.PressEffects();
                Check(settings.LyricsEffect == look && screen.EffectOn && effect.Running && !screen.MoodMoving, $"{name}: on");
                await island.Media.Seek(TimeSpan.FromSeconds(0.2));
                var times = new List<double>();
                TimeSpan last = default;
                void Frame(object? s, EventArgs e) { var now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return; if (last != default) times.Add((now - last).TotalMilliseconds); last = now; }
                CompositionTarget.Rendering += Frame;
                var gc = GC.CollectionCount(2);
                var began = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await Task.Delay(9000);
                CompositionTarget.Rendering -= Frame;
                double busy = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - began).TotalMilliseconds / clock.ElapsedMilliseconds * 100;
                var sorted = times.Order().ToList();
                Check(times.Count / clock.Elapsed.TotalSeconds > 55 && times.Count(t => t > 34) < 6, $"{name}: {times.Count / clock.Elapsed.TotalSeconds:F0} pictures a second, 99 of 100 within {sorted[(int)(sorted.Count * 0.99)]:F0} ms, longest {sorted[^1]:F0}, {times.Count(t => t > 34)} late, {busy:F0}% of one core, {effect.PaintTime:F1} ms to work one out");
                Check(Math.Abs(effect.Clock - island.Media.Position.TotalSeconds - 0.25) < 0.08, $"{name}: in time, {effect.Clock - island.Media.Position.TotalSeconds - 0.25:F3} s off");
                foreach (double at in look == LyricsEffect.WhiteOnBlack ? new[] { 1.7, 2.65, 3.88, 4.9, 10.5, 13.4 } : [2.9, 3.9, 18, 25.5, 28.5, 31.5])
                {
                    await island.Media.Seek(TimeSpan.FromSeconds(at));
                    await Task.Delay(100);
                    Screen(Path.Combine(folder, $"{name} {at}.png"));
                }
                Check(true, $"{name}: pictures");
            }
            // Only the words, once the mouse rests.
            screen.RestNow();
            await Task.Delay(600);
            Check(!screen.ControlsShown, "buttons gone while the mouse rests");
            Screen(Path.Combine(folder, "resting.png"));
            await island.Media.Seek(TimeSpan.FromSeconds(4.9));
            screen.WakeNow();
            await Task.Delay(500);
            Check(screen.ControlsShown && screen.Panel.Height < 50 && screen.Panel.Top > screen.ActualHeight * 0.9, $"small row at the bottom with the mouse: {screen.Panel}, of {screen.ActualHeight}");
            Screen(Path.Combine(folder, "buttons.png"));
            // With the mouse lying on the play button, playing and paused.
            Native.GetCursorPos(out var home);
            foreach (bool playing in new[] { true, false })
            {
                island.Media.DemoPlaying(playing);
                var on = screen.Controls.Play.PointToScreen(new(38, 38));
                SetCursorPos((int)on.X + 6, (int)on.Y); await Task.Delay(60);
                SetCursorPos((int)on.X, (int)on.Y); await Task.Delay(400);
                bool over = screen.Controls.Play.IsMouseOver, shown = screen.ControlsShown;
                await Task.Delay(1200); bool still1 = screen.ControlsShown;
                await Task.Delay(1000);
                Check(over && shown && still1 && !screen.ControlsShown, $"{(playing ? "playing" : "paused")}, mouse resting on play: there at first {over}/{shown}/{still1}, gone after 2 seconds {!screen.ControlsShown}");
                await Task.Delay(500);
                Check(!screen.ControlsShown, "stays away");
            }
            SetCursorPos(home.X, home.Y);
            await Task.Delay(300);
            Check(screen.ControlsShown, "back when the mouse moves");
            island.Media.DemoPlaying(true);
            island.Media.DemoPlaying(false);
            await Task.Delay(500);
            double still = effect.Clock;
            await Task.Delay(500);
            Check(Math.Abs(effect.Clock - still) < 0.03, $"stands still on pause, {still:F3} to {effect.Clock:F3}, player {island.Media.Position.TotalSeconds:F3}");
            island.Media.DemoPlaying(true);

            // Between two songs.
            screen.Say("Looking for lyrics…");
            await Task.Delay(400);
            Check(screen.EffectOn, "waits for the next words");
            await Task.Delay(2600);
            Check(!screen.EffectOn && screen.MoodMoving && screen.ControlsShown, "no lyrics: the normal look");
            Screen(Path.Combine(folder, "note.png"));
            island.DemoLyrics(new(true, lines));
            Check(screen.EffectOn, "back with the next words");
            island.DemoLyrics(new(false, lines));
            await Task.Delay(2800);
            Check(!screen.EffectOn && settings.LyricsEffect == LyricsEffect.BlackOnWhite, "lyrics without times: the normal look, the choice stays");
            screen.PressEffects(); screen.PressEffects();
            await Task.Delay(300);
            Screen(Path.Combine(folder, "hint.png"));
            island.DemoLyrics(new(true, lines));
            Check(screen.EffectOn, "chosen meanwhile, shown with timed words");
            screen.PressEffects(); screen.PressEffects();
            await Task.Delay(500);
            Check(!screen.EffectOn && settings.LyricsEffect == LyricsEffect.None && !effect.Running && screen.MoodMoving, "back to normal");
            Screen(Path.Combine(folder, "normal.png"));
            // The letters button: only for songs with both, in the normal look and in the effect.
            Check(!screen.Letters.IsVisible, "no letters button without other letters");
            LyricLine[] own = [L(1, "నీ కోసం ఈ పాట"), L(5, "నా మనసు నీదే"), L(12, "ఈ రాత్రి")], english = [L(1, "Nee kosam ee paata"), L(5, "Naa manasu needhe"), L(12, "Ee raatri")];
            island.DemoLyrics(new(true, english, own));
            await island.Media.Seek(TimeSpan.FromSeconds(2.5));
            screen.WakeNow();
            await Task.Delay(700);
            Check(screen.Letters.IsVisible && screen.Letters.Opacity > 0.4, "letters button there");
            Screen(Path.Combine(folder, "letters normal.png"));
            bool was = settings.LyricsOriginal;
            screen.PressLetters();
            await Task.Delay(500);
            Check(settings.LyricsOriginal != was, $"a click changes the letters, now {(settings.LyricsOriginal ? "original" : "English")}: {screen.Letters.ToolTip}");
            Screen(Path.Combine(folder, "letters other.png"));
            screen.PressEffects();
            for (int i = 0; i < 2; i++)
            {
                await island.Media.Seek(TimeSpan.FromSeconds(4.2));
                screen.WakeNow();
                await Task.Delay(500);
                string first = effect.Plan.First(w => w.Text != "").Text;
                Check(screen.EffectOn && (first == "Nee") != settings.LyricsOriginal, $"in the effect: {(settings.LyricsOriginal ? "original" : "English")}, first word {first}");
                Screen(Path.Combine(folder, $"letters effect {i}.png"));
                screen.PressLetters();
            }
            screen.RestNow(); await Task.Delay(600);
            Check(screen.Letters.Opacity < 0.01, "goes away with the others");
            screen.WakeNow(); await Task.Delay(300);
            Check(screen.Letters.Opacity > 0.4, "comes back with the others");
            island.DemoLyrics(new(true, lines));
            Check(!screen.Letters.IsVisible, "gone with the next song");
            settings.LyricsEffect = LyricsEffect.BlackOnWhite;
            screen.Close();
            await Task.Delay(300);
            Check(!effect.Running, "stops when closed");
            island.OpenLyricsScreen();
            await Task.Delay(600);
            Check(island.Screen!.EffectOn, "opened again: the last choice is on");
            island.Screen.Close();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Note($"{wrong} wrong");
        Environment.Exit(wrong == 0 ? 0 : 1);

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        static void Screen(string file)
        {
            var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var picture = new System.Drawing.Bitmap(size.Width, size.Height);
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(0, 0, 0, 0, picture.Size);
            picture.Save(file);
        }
    }
}
#endif
