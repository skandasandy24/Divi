#if DEBUG
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Divi;

/// <summary>Test helper, debug builds only: quick clicks on the arrow, and the window previews.</summary>
internal static partial class DebugPreviews
{
    private static readonly List<string> Log = [];
    private static int _wrong;
    private static string _file = "";
    private static void Note(string text) { Log.Add(text); File.WriteAllLines(_file, Log); }
    private static void Check(string what, bool good) { if (!good) _wrong++; Note($"{(good ? "ok" : "WRONG")}: {what}"); }

    /// <summary>The arrow for hidden icons clicked again and again, faster than Divi stops watching that window.</summary>
    public static async Task Arrow(Application app, string folder)
    {
        _file = Path.Combine(folder, "arrow.txt");
        var island = new MainWindow(new Settings()) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(new Settings(), island.Media, island.Audio, () => { });
        bar.Show();
        await Task.Delay(1500);
        for (int round = 0; round < 6; round++)
        {
            for (int click = 0; click < 3; click++) { bar.HiddenIcons(); await Task.Delay(click == 1 ? 120 : 800); }
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            await Task.Delay(300);
            Note($"round {round}: still running, moves seen {bar.OverflowMoves}");
        }
        // The bar goes away while the little window is being opened.
        bar.HiddenIcons();
        await Task.Delay(150);
        bar.Close();
        await Task.Delay(1500);
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        await Task.Delay(1500);
        Check("nothing is watched any more", WindowWatch.Count == 0);
        Check("Windows taskbar back", RealTaskbar.Visible && !RealTaskbar.Changed);
        Note($"wrong {_wrong}");
        Environment.Exit(_wrong == 0 ? 0 : 1);
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nuint more);

    /// <summary>In small steps, like a hand, so everything on the way notices the mouse.</summary>
    private static async Task Go(double x, double y, int steps = 6)
    {
        Native.GetCursorPos(out var from);
        for (int i = 1; i <= steps; i++) { SetCursorPos((int)(from.X + (x - from.X) * i / steps), (int)(from.Y + (y - from.Y) * i / steps)); await Task.Delay(12); }
    }
    private static Task Go(Rect to) => Go(to.X + to.Width / 2, to.Y + to.Height / 2);
    private static async Task Click() { mouse_event(2, 0, 0, 0, 0); await Task.Delay(40); mouse_event(4, 0, 0, 0, 0); }
    private static Rect On(FrameworkElement part) => new(part.PointToScreen(new(0, 0)), part.PointToScreen(new(part.ActualWidth, part.ActualHeight)));
    private static async Task<bool> Until(Func<bool> done, int ms = 2500) { for (int i = 0; i < ms / 50; i++) { if (done()) return true; await Task.Delay(50); } return done(); }

    private static void Picture(Rect of, string file, double around = 12)
    {
        of.Inflate(around, around);
        of.Intersect(new(0, 0, System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width, System.Windows.Forms.Screen.PrimaryScreen.Bounds.Height));
        using var picture = new System.Drawing.Bitmap((int)of.Width, (int)of.Height);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen((int)of.X, (int)of.Y, 0, 0, picture.Size);
        picture.Save(file);
    }
    /// <summary>The colour in the middle of a place on the screen.</summary>
    private static Color At(Rect of)
    {
        using var picture = new System.Drawing.Bitmap(1, 1);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen((int)(of.X + of.Width / 2), (int)(of.Y + of.Height / 2), 0, 0, picture.Size);
        var c = picture.GetPixel(0, 0);
        return Color.FromRgb(c.R, c.G, c.B);
    }
    private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 24;

    /// <summary>The previews on the real taskbar, with real windows of this test and the real mouse. Only their own part of the screen is pictured.</summary>
    public static async Task Show(Application app, string folder)
    {
        _file = Path.Combine(folder, "previews.txt");
        foreach (int code in new[] { unchecked((int)0x80131623), unchecked((int)0xE0434352), unchecked((int)0xC0000005) }) Check($"0x{code:X8} is a crash", Reopen.IsCrash(code));
        foreach (int code in new[] { 0, 1, -1, 0x40010004, unchecked((int)0xC000013A) }) Check($"0x{code:X8} is not", !Reopen.IsCrash(code));
        var now = DateTime.UtcNow;
        Check("opened again once in ten minutes", Reopen.MayReopen(null, now) && !Reopen.MayReopen(now.AddMinutes(-9), now) && Reopen.MayReopen(now.AddMinutes(-11), now) && Reopen.MayReopen(now.AddDays(1), now));
        Check("on by default, and kept", new Settings().TaskbarPreviews && !Settings.Read(new Settings { TaskbarPreviews = false }.Written()).TaskbarPreviews && Settings.Read("{}").TaskbarPreviews);

        var settings = new Settings { TaskbarPins = [] };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { });
        Color[] colours = [Colors.Crimson, Colors.SeaGreen, Colors.RoyalBlue, Colors.Goldenrod];
        var windows = new List<Window>();
        Window New(int i, double w, double h)
        {
            var window = new Window { Title = $"Example {i + 1}", Width = w, Height = h, Left = 60 + i % 8 * 70, Top = 60 + i % 5 * 40, Background = new SolidColorBrush(colours[i % 4]), ShowActivated = i < 4 };
            window.Show();
            windows.Add(window);
            return window;
        }
        Native.GetCursorPos(out var home);
        System.Diagnostics.Process? other = null;
        try
        {
            bar.Show();
            New(0, 900, 560); New(1, 420, 640); New(2, 760, 300);
            IntPtr Handle(Window w) => new WindowInteropHelper(w).Handle;
            AppButton? Mine() => bar.ButtonsNow.Find(b => windows.Count > 0 && b.Entry.Windows.Any(w => w.Handle == Handle(windows[0])));
            Rect Icon() => On(Mine()!);
            bool Open() => bar.PreviewsNow is { IsVisible: true, Busy: true };
            var size = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            Task Off() => Go(size.Width / 2, size.Height / 3);
            await Off();
            Check("on the bar", await Until(() => Mine()?.Entry.Windows.Count == 3, 4000));
            await Task.Delay(1200);

            await Go(Icon());
            await Task.Delay(120);
            Check("not at once", !Open());
            Check("shows after a moment", await Until(Open));
            await Task.Delay(500);
            var p = bar.PreviewsNow!;
            void Look(string what, int count)
            {
                var (cards, panel, icon) = (p.CardsNow, p.PanelNow, Icon());
                Check($"{what}: {cards.Length} side by side", cards.Length == count && cards.Zip(cards.Skip(1)).All(c => c.First.Card.Right < c.Second.Card.Left && Math.Abs(c.First.Card.Top - c.Second.Card.Top) < 1));
                Check($"{what}: on the screen, over the bar ({panel.Left:F0}-{panel.Right:F0}, {panel.Bottom:F0} over {icon.Top:F0})", panel.Left >= 0 && panel.Right <= size.Width && panel.Top >= 0 && panel.Bottom <= icon.Top + 14);
                Check($"{what}: over its icon", Math.Abs((panel.Left + panel.Right - icon.Left - icon.Right) / 2) < 3 || panel.Left < 12 || panel.Right > size.Width - 12);
            }
            Look("three", 3);
            Check("the name is not shown a second time", Mine()!.ToolTip is null && bar.ButtonsNow.All(b => b.Entry.Windows.Count > 0 || Equals(b.ToolTip, b.Entry.Name)));
            for (int i = 0; i < 3; i++)
            {
                var card = p.CardsNow[i];
                Check($"{card.Title} shows its own window: {At(card.Picture)}", card.Title == $"Example {i + 1}" && card.Live && Near(At(card.Picture), colours[i]));
            }
            Picture(p.PanelNow, Path.Combine(folder, "1-three.png"), 60);
            windows[1].Background = Brushes.White;
            windows[1].Title = "Another name";
            await Task.Delay(1400);
            Check("the picture and the name are live", Near(At(p.CardsNow[1].Picture), Colors.White) && p.CardsNow[1].Title == "Another name");

            await Go(p.CardsNow[2].Card);
            await Task.Delay(700);
            Check("stays while the mouse goes to it", Open());
            Picture(p.PanelNow, Path.Combine(folder, "2-mouse-on-one.png"), 30);
            await Go(p.CardsNow[0].Picture);
            await Click();
            Check("a click goes to that window", await Until(() => Native.GetForegroundWindow() == Handle(windows[0])));
            Check("and the previews go", await Until(() => !p.IsVisible));

            // One that is put away.
            windows[1].WindowState = WindowState.Minimized;
            await Task.Delay(700);
            await Go(Icon());
            await Until(Open);
            await Task.Delay(400);
            Look("one put away", 3);
            Check("the others stay in their places", p.CardsNow[0].Title == "Example 1" && p.CardsNow[2].Title == "Example 3" && p.CardsNow[0].Live && p.CardsNow[2].Live && !p.CardsNow[1].Live);
            Picture(p.PanelNow, Path.Combine(folder, "3-one-away.png"), 30);
            await Go(p.CardsNow[1].Picture);
            await Click();
            Check("a click brings it back", await Until(() => windows[1].WindowState == WindowState.Normal));
            await Task.Delay(900);

            // The X closes one, and the rest stay open.
            await Go(Icon());
            await Until(Open);
            await Task.Delay(400);
            bool closed = false;
            windows[2].Closed += (_, _) => closed = true;
            var last = p.CardsNow[2].Card;
            await Go(last.Right - 20, last.Top + 15);
            await Task.Delay(150);
            Picture(p.PanelNow, Path.Combine(folder, "4-on-the-x.png"), 30);
            await Click();
            Check("the X closes that window", await Until(() => closed));
            Check("and only that", await Until(() => p.CardsNow.Length == 2) && windows[0].IsVisible && windows[1].IsVisible);
            windows.RemoveAt(2);
            await Off();
            Check("they go when the mouse goes", await Until(() => !p.IsVisible, 1500));

            // From one app to another, with no wait.
            other = System.Diagnostics.Process.Start("charmap.exe");
            AppButton? Other() => bar.ButtonsNow.Find(b => b.Entry.Windows.Any(w => w.Path.EndsWith("charmap.exe", StringComparison.OrdinalIgnoreCase)));
            if (await Until(() => Other() is not null, 6000))
            {
                await Task.Delay(900);
                await Go(Icon());
                await Until(Open);
                await Go(On(Other()!));
                Check("another icon shows its own at once", await Until(() => p.CardsNow is [{ Live: true } one] && one.Title != "Example 1", 400));
                await Off();
                await Until(() => !p.IsVisible);
            }
            else Check("the second app opened", false);

            foreach (var look in Enum.GetValues<TaskbarLook>())
                foreach (bool full in new[] { false, true })
                {
                    (settings.TaskbarLook, settings.TaskbarFull) = (look, full);
                    await Task.Delay(700);
                    await Go(Icon());
                    await Until(Open);
                    await Task.Delay(350);
                    Look($"{look}{(full ? " full width" : "")}", 2);
                    if (!full) Picture(p.PanelNow, Path.Combine(folder, $"5-{look}.png"), 80);
                    await Off();
                    await Until(() => !p.IsVisible);
                }
            (settings.TaskbarLook, settings.TaskbarFull) = (default, false);

            // Auto-hide: the bar stays while the mouse is on the previews, and takes them along when it goes.
            settings.TaskbarAutoHide = true;
            await Task.Delay(1500);
            await Go(size.Width / 2, size.Height - 1);
            await Task.Delay(900);
            await Go(Icon());
            Check("auto-hide: previews open", await Until(Open));
            await Go(p.CardsNow[0].Picture);
            await Task.Delay(1500);
            Check("auto-hide: the bar waits", Open() && bar.StateNow.Contains(">0,"));
            await Off();
            Check("auto-hide: both go", await Until(() => !p.IsVisible && bar.StateNow.Contains(">1,"), 3000));
            settings.TaskbarAutoHide = false;
            await Task.Delay(900);

            // Many, and very many.
            foreach (int many in new[] { 9, 26 })
            {
                while (windows.Count < many) New(windows.Count + 1, 500, 340);
                await Until(() => Mine()?.Entry.Windows.Count == many, 5000);
                await Task.Delay(900);
                await Go(Icon());
                await Until(Open);
                await Task.Delay(500);
                int shown = p.CardsNow.Length;
                Look($"{many} windows", shown);
                Picture(p.PanelNow, Path.Combine(folder, $"6-many-{many}.png"));
                if (many == 9) Check("nine fit by getting smaller", shown == 9);
                else
                {
                    Check("very many are turned through", shown is > 3 and < 26);
                    await Go(p.CardsNow[1].Picture);
                    mouse_event(0x800, 0, 0, -120, 0);
                    Check("the wheel shows the next", await Until(() => p.FirstNow == 1));
                    for (int i = 0; i < 40; i++) p.TurnNow(1);
                    await Task.Delay(200);
                    Look("the end", p.CardsNow.Length);
                    Check("the last one is there", p.CardsNow[^1].Title == windows[^1].Title && p.CardsNow[^1].Live);
                    Picture(p.PanelNow, Path.Combine(folder, "6-many-end.png"));
                }
                await Off();
                await Until(() => !p.IsVisible);
            }

            // Right-click and the switch.
            await Go(Icon());
            await Until(Open);
            mouse_event(8, 0, 0, 0, 0); await Task.Delay(40); mouse_event(16, 0, 0, 0, 0);
            Check("a right-click opens the menu instead", await Until(() => bar.MenuOpen && !p.IsVisible));
            await Off();
            await Click();
            await Until(() => !bar.MenuOpen);
            settings.TaskbarPreviews = false;
            await Task.Delay(300);
            await Go(Icon());
            await Task.Delay(1000);
            Check("switched off: none, but the name again", !Open() && Equals(Mine()!.ToolTip, Mine()!.Entry.Name));
            settings.TaskbarPreviews = true;
            await Off();
            await Go(Icon());
            await Until(Open);
            bar.Close();
            await Task.Delay(400);
            Check("they close with the bar", !p.IsVisible && WindowWatch.Count == 0);
        }
        catch (Exception e) { Check(e.ToString(), false); }
        SetCursorPos(home.X, home.Y);
        try { other?.Kill(); } catch (InvalidOperationException) { }
        if (bar.IsVisible) bar.Close();
        await Task.Delay(800);
        Check("Windows taskbar back", RealTaskbar.Visible && !RealTaskbar.Changed);
        Note($"wrong {_wrong}");
        Environment.Exit(_wrong == 0 ? 0 : 1);
    }
}
#endif
