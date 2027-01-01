#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>The lyrics on the whole screen: buttons, letters, resting and closing. With "hold" they only stay open, to be measured from outside.</summary>
internal static class DebugLyricsFull
{
    public static async Task Run(Application app, string folder, BitmapSource cover, string? hold)
    {
        var log = new List<string>();
        int wrong = 0;
        void Note(string text) { log.Add(text); File.WriteAllLines(Path.Combine(folder, "full.txt"), log); }
        void Check(bool good, string text) { if (!good) wrong++; Note($"{(good ? "ok   " : "WRONG")} {text}"); }
        static LyricLine L(double at, string text) => new(TimeSpan.FromSeconds(at), text);
        // A new line every 3 seconds, as in a real song.
        string[] some = ["City lights are calling you", "Stay with me tonight", "We go on and on and on, all the way up to the morning", "Now it is quick", "Nothing left to say", "The river knows your name"];
        LyricLine[] lines = [.. Enumerable.Range(0, 60).Select(i => L(1 + i * 3, some[i % some.Length]))];
        try
        {
            var settings = new Settings { Lyrics = true, LyricsShown = true };
            var island = new MainWindow(settings) { IsDemo = true };
            app.MainWindow = island;
            island.Media.DemoSeeks = [];
            island.Show();
            island.Media.LoadDemo(cover, "Example song", "Example artist", 200);
            island.DemoLyrics(new(true, lines));
            if (hold?.StartsWith("island") == true)
            {
                settings.LyricsShown = hold.Contains("words");
                settings.PillSize = 1.05;
                island.SetOpen(true);
                island.GoTo(MainWindow.Page.Now);
                await island.Media.Seek(TimeSpan.FromSeconds(4.2));
                await Task.Delay(2500);
                Screen(Path.Combine(folder, $"{hold}.png"));
                await Task.Delay(10500);
                Environment.Exit(0);
            }
            island.OpenLyricsScreen();
            var screen = island.Screen!;
            await island.Media.Seek(TimeSpan.FromSeconds(4.2));
            await Task.Delay(1500);
            Screen(Path.Combine(folder, $"full {hold}.png"));
            if (hold is not null) { await Task.Delay(11000); Environment.Exit(0); }

            Check(screen.MoodMoving, "colours drift");
            Check(!screen.Letters.IsVisible, "no letters button without other letters");
            LyricLine[] own = [L(1, "నీ కోసం ఈ పాట"), L(5, "నా మనసు నీదే"), L(12, "ఈ రాత్రి")], english = [L(1, "Nee kosam ee paata"), L(5, "Naa manasu needhe"), L(12, "Ee raatri")];
            island.DemoLyrics(new(true, english, own));
            await island.Media.Seek(TimeSpan.FromSeconds(2.5));
            screen.WakeNow();
            await Task.Delay(700);
            Check(screen.Letters.IsVisible && screen.Letters.Opacity > 0.4, "letters button there");
            Screen(Path.Combine(folder, "letters english.png"));
            bool was = settings.LyricsOriginal;
            screen.PressLetters();
            await Task.Delay(500);
            Check(settings.LyricsOriginal != was, $"a click changes the letters: {screen.Letters.ToolTip}");
            Screen(Path.Combine(folder, "letters own.png"));
            screen.RestNow(); await Task.Delay(600);
            Check(screen.Letters.Opacity < 0.01, "goes away while the mouse rests");
            screen.WakeNow(); await Task.Delay(300);
            Check(screen.Letters.Opacity > 0.4, "comes back with the mouse");
            island.DemoLyrics(new(true, lines));
            Check(!screen.Letters.IsVisible, "gone with the next song");
            screen.Say("Looking for lyrics…"); await Task.Delay(500);
            Screen(Path.Combine(folder, "note.png"));
            screen.Say(null);
            // A click on a line goes there, also through the kept picture.
            int seeks = island.Media.DemoSeeks.Count;
            await island.Media.Seek(TimeSpan.FromSeconds(13.5)); await Task.Delay(900);
            screen.ClickWords(new(200, 640));
            await Task.Delay(700);
            Check(island.Media.DemoSeeks.Count > seeks + 1, "a click on a line goes there");
            screen.Close();
            await Task.Delay(300);
            Check(!screen.MoodMoving, "stops when closed");
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Note($"{wrong} wrong");
        Environment.Exit(wrong == 0 ? 0 : 1);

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
