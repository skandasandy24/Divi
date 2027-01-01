#if DEBUG
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// Divi.exe --features folder words|island|boxes: the shelf, clipboard, sums, reminders, focus timer and light mode, with example data.
/// The clipboard test has a clipboard of its own, so the user's is neither read nor changed.
/// </summary>
internal static class DebugFeatures
{
    public static async Task Run(Application app, string folder, string? part, Func<Window, string, int, Task> shot, BitmapSource cover)
    {
        folder = Path.GetFullPath(folder);
        var log = new List<string>();
        void Check(string what, bool good) => log.Add($"{(good ? "ok" : "WRONG")}: {what}");
        if (part == "words") { Words(folder, Check); await Clip(folder, Check); }
        else if (part == "boxes") await BoxTest(app, folder, Check, cover);
        else await Island(folder, Check, shot, cover);
        log.Add($"{log.Count(l => l.StartsWith("WRONG"))} wrong of {log.Count}");
        File.WriteAllLines(Path.Combine(folder, $"{part ?? "island"}.txt"), log);
        Environment.Exit(0);
    }

    private static void Words(string folder, Action<string, bool> check)
    {
        foreach (var (typed, wanted) in new (string, string?)[]
        {
            ("250*18%", "45"), ("1,200 + 18%", "1,416"), ("1,200 - 10%", "1,080"), ("(45+15)/4", "15"), ("2^10", "1,024"), ("2^3^2", "512"), ("-2^2", "-4"), ("0.1+0.2", "0.3"), ("1/3", "0.33333333"), ("10/3", "3.3333"),
            ("5 x 3", "15"), ("5x3", "15"), ("18% of 250", "45"), ("7 ÷ 2", "3.5"), ("6 × 7 =", "42"), ("-5+3", "-2"), ("3*-2", "-6"), ("1,00,000 * 2", "200,000"), ("1e5", null), ("50%", null), ("1/0", null), ("0/0", null),
            ("5 km in miles", "3.1069 miles"), ("72 f to c", "22.2222 °C"), ("100 c in f", "212 °F"), ("0 k to c", "-273.15 °C"), ("2 gb in mb", "2,048 MB"), ("6 feet in cm", "182.88 cm"), ("5 in in cm", "12.7 cm"), ("10 kg to lbs", "22.0462 pounds"),
            ("100 km/h in mph", "62.1371 mph"), ("90 min in hours", "1.5 hours"), ("1 litre in cups", "4.2268 cups"), ("5 km in kg", null), ("5 usd in inr", null), ("5 km in", null),
            ("no", null), ("notepad 7", null), ("12", null), ("-12", null), ("7-zip", null), ("c++", null), ("a+b", null), ("12 5", null), ("1,2+3", null), ("2027-01-02", null), ("01/02/2027", null), ("040-123456", null), ("192.168.1.1", null),
            ("(1+2", null), ("1+", null), ("*5", null), ("", null), ("999999999*999999999", "1e+18"), (new string('(', 150) + "1+1", null), ("5..2+1", null), ("4 (5)", null),
        })
            check($"sum '{(typed.Length > 40 ? typed[..40] : typed)}' = {Calculator.Of(typed)?.Text ?? "nothing"}, wanted {wanted ?? "nothing"}", Calculator.Of(typed)?.Text == wanted);
        check("what is copied is a plain number", Calculator.Of("1,200 + 18%")?.Plain == "1416" && Calculator.Of("5 km in miles")?.Plain == "3.1069");

        var now = new DateTime(2027, 1, 2, 16, 20, 30); // A Saturday.
        foreach (var (typed, text, when) in new (string, string?, string?)[]
        {
            ("call mom 6pm", "Call mom", "2 18:00"), ("Call mom at 6 pm", "Call mom", "2 18:00"), ("call mom 3pm", "Call mom", "3 15:00"), ("meeting tomorrow 10am", "Meeting", "3 10:00"), ("meeting 10am tomorrow", "Meeting", "3 10:00"),
            ("tomorrow at 10:30 am meeting with sam", "Meeting with sam", "3 10:30"), ("tea in 20 minutes", "Tea", "2 16:40"), ("in 2 hours call dad", "Call dad", "2 18:20"), ("remind me to water plants 7pm", "Water plants", "2 19:00"), ("remind me in an hour to stretch", "To stretch", "2 17:20"),
            ("pizza in half an hour", "Pizza", "2 16:50"), ("wash in 1 hour 30 min", "Wash", "2 17:50"), ("wash in 1.5 hours", "Wash", "2 17:50"), ("pay rent monday 9am", "Pay rent", "4 09:00"), ("gym on saturday 5pm", "Gym", "2 17:00"), ("gym saturday 9am", "Gym", "9 09:00"),
            ("lunch 12pm", "Lunch", "3 12:00"), ("sleep 12am", "Sleep", "3 00:00"), ("lunch tomorrow at noon", "Lunch", "3 12:00"), ("train 18:45", "Train", "2 18:45"), ("train 6:45", "Train", "2 18:45"), ("remind me to call mom at 5", "Call mom", "2 17:00"), ("movie tonight 9:15 pm", "Movie", "2 21:15"),
            ("meds in 3 days", "Meds", "5 16:20"), ("call mom", null, null), ("6pm", null, null), ("in 20 minutes", null, null), ("call mom 13pm", null, null), ("call mom 6:75pm", null, null), ("look at 5 cars", null, null), ("notepad 7", null, null), ("chrome", null, null), ("spider man", null, null), ("fifa 23", null, null),
            ("in 5 km", null, null), ("5 km in m", null, null), ("tea in 0 minutes", null, null), ("tea in 99999999 days", null, null), ("camp in 7 hills", null, null),
        })
        {
            var got = Reminders.Parse(typed, now);
            check($"reminder '{typed}' = {(got is null ? "nothing" : $"{got.Text}, {got.When:d HH:mm:ss}")}, wanted {text ?? "nothing"} {when}", got?.Text == text && (got is null || $"{got.When:d HH:mm}" == when));
        }
        check("with a 24 hour clock 6:45 is the morning", Reminders.Parse("train 6:45", now, clock24: true)?.When == new DateTime(2027, 1, 3, 6, 45, 0));
        foreach (string typed in new[] { "250*18%", "5 km in miles", "90 min in hours", "1 day in hours" }) check($"'{typed}' is no reminder", Reminders.Parse(typed, now) is null);

        // Kept over a restart, in a file of its own.
        string file = Path.Combine(folder, "reminders.json");
        File.Delete(file);
        Reminders.UseFile(file);
        Reminders.Add(new("Later", now.AddYears(1)));
        Reminders.Add(new("Sooner", now.AddMonths(6)));
        Reminders.UseFile(file);
        check("two reminders are there after a restart, the next one first", Reminders.All is [{ Text: "Sooner" }, { Text: "Later" }] && Reminders.All[0].When == now.AddMonths(6));
        Reminders.Told(Reminders.All[0]);
        Reminders.UseFile(file);
        check("that it was shown is kept too", Reminders.All is [{ Told: true }, { Told: false }]);
        Reminders.Remove(new("Sooner", now.AddMonths(6)));
        Reminders.UseFile(file);
        check("a removed one stays away", Reminders.All is [{ Text: "Later" }]);
        File.WriteAllText(file, "[{\"Te");
        Reminders.UseFile(file);
        check("a broken file is no reason to stop", Reminders.All.Count == 0);
        Reminders.UseFile(null);

        // The shelf.
        string one = Path.Combine(folder, "Example one.txt"), two = Path.Combine(folder, "Example two.txt");
        File.WriteAllText(one, "1"); File.WriteAllText(two, "2");
        var shelf = new Shelf();
        shelf.Add([one, two, one.ToUpperInvariant(), Path.Combine(folder, "not there.txt")]);
        check("the shelf takes each file once and nothing that is not there", shelf.Count == 2);
        shelf.Remove([one]);
        check("taken off the shelf, the file itself stays", shelf.Count == 1 && File.Exists(one));
        File.Delete(two);
        shelf.Look();
        check("a deleted file leaves the shelf", shelf.Count == 0);

        // Settings.
        check("settings are kept", Settings.Read(new Settings { LightMode = LightChoice.Battery, Shelf = false, FocusWork = 45, FocusBreak = 10, ClipboardHistory = false, Reminders = false }.Written())
            is { LightMode: LightChoice.Battery, Shelf: false, FocusWork: 45, FocusBreak: 10, ClipboardHistory: false, Reminders: false });
        check("old settings get the usual values", Settings.Read("{\"AutoHide\":true}") is { AutoHide: true, LightMode: LightChoice.Off, LightSuggested: false, Shelf: true, FocusWork: 25, FocusBreak: 5, ClipboardHistory: true, Reminders: true });
        check("work and break stay in their limits", new Settings { FocusWork = 500, FocusBreak = 1 } is { FocusWork: 90, FocusBreak: 5 });

        // Light mode.
        LightMode.Set(LightChoice.Battery, false); check("on battery: off while plugged in", !LightMode.Now);
        LightMode.Set(LightChoice.Battery, true); check("on battery: on without the charger", LightMode.Now && !LightMode.Moves && GlassPane.Create() is null);
        LightMode.Set(LightChoice.Off, true); check("off means off", !LightMode.Now);
        check("suggested for 4 GB, two threads or weak graphics, not for an ordinary PC", LightMode.Suits(3.9, 8, 2) && LightMode.Suits(16, 2, 2) && LightMode.Suits(16, 8, 1) && !LightMode.Suits(7.8, 8, 2) && !LightMode.Suits(15.7, 12, 2));
    }

    // ---- The clipboard ------------------------------------------------------

    private static async Task Clip(string folder, Action<string, bool> check)
    {
        // A window station has a clipboard of its own.
        var station = CreateWindowStation(null, 0, 0x37F, 0);
        if (station == 0 || !SetProcessWindowStation(station) || CreateDesktop("Default", 0, 0, 0, 0x1FF, 0) == 0) { check($"own clipboard ({Marshal.GetLastWin32Error()})", false); return; }
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            _ = Work();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task;

        async Task Work()
        {
            try
            {
                // Only the end of an earlier run of this test may be left in it.
                string? left = Clipboard.GetDataObject()?.GetFormats().Length is null or 0 ? null : Clipboard.GetText();
                check($"the test's clipboard is not the user's: {(left is null ? "empty" : left == "on again" ? "from the last test" : "something else")}", left is null or "on again");
                if (left is not (null or "on again")) { done.SetResult(); return; }
                var history = new ClipboardHistory(Dispatcher.CurrentDispatcher) { On = true };
                async Task Put(object what, string? format = null, (string, int)? mark = null)
                {
                    var data = new DataObject();
                    if (what is BitmapSource picture) data.SetImage(picture); else data.SetData(format ?? DataFormats.UnicodeText, what);
                    if (mark is var (name, value)) data.SetData(name, new MemoryStream(BitConverter.GetBytes(value)));
                    await ClipboardHistory.Put(() => data);
                    await Task.Delay(260);
                }
                await Put("first text");
                check("a text is taken", history.All is [{ Kind: CopiedKind.Text, Text: "first text" }]);
                await Put("https://example.com/page");
                await Put("#C9A4EC");
                check("a link and a colour are known as such", history.All is [{ Kind: CopiedKind.Colour, Colour: { R: 0xC9, G: 0xA4, B: 0xEC } }, { Kind: CopiedKind.Link }, _]);
                await Put("secret", mark: ("ExcludeClipboardContentFromMonitorProcessing", 1));
                await Put("secret", mark: ("CanIncludeInClipboardHistory", 0));
                await Put("secret", mark: ("Clipboard Viewer Ignore", 1));
                check("marked as private: left out", history.All.Count == 3 && history.All.All(c => c.Text != "secret"));
                await Put("allowed", mark: ("CanIncludeInClipboardHistory", 1));
                check("marked as allowed: taken", history.All[0].Text == "allowed");
                await Put(new[] { Path.Combine(folder, "Example one.txt") }, DataFormats.FileDrop);
                await Put("   \n ");
                check("files and empty text are left out", history.All.Count == 4);
                await Put("first text");
                check("copied twice, it is there once and on top", history.All.Count == 4 && history.All[0].Text == "first text");

                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) dc.DrawRectangle(new LinearGradientBrush(Colors.Orange, Colors.Purple, 45), null, new(0, 0, 1280, 720));
                var drawn = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
                drawn.Render(visual);
                await Put(drawn);
                await Task.Delay(500);
                check($"a picture: {history.All[0].Title}, {history.All[0].Picture?.Length / 1024} KB kept, small one {history.All[0].Small?.PixelWidth} x {history.All[0].Small?.PixelHeight}", history.All[0] is { Kind: CopiedKind.Picture, Title: "Picture 1280 x 720", Small.PixelHeight: 72 });
                var kept = history.All[0];
                var pixel = new byte[4];
                kept.Small!.CopyPixels(new(kept.Small.PixelWidth / 2, 36, 1, 1), pixel, 4, 0);
                check("it can be seen", pixel[3] == 255 && pixel[2] > 60);

                var text = history.All.First(c => c.Text == "allowed");
                int place = history.All.ToList().IndexOf(text), said = 0;
                history.Changed += () => said++;
                check("copied again", await history.Copy(text));
                await Task.Delay(300);
                check("it is on the clipboard, and keeps its place in the list", Clipboard.GetText() == "allowed" && history.All.ToList().IndexOf(text) == place && said == 0);
                check("the picture too", await history.Copy(kept) && Clipboard.GetImage() is { PixelWidth: 1280, PixelHeight: 720 });
                await Task.Delay(400);
                check("and is not listed twice", history.All.Count(c => c.Kind == CopiedKind.Picture) == 1);

                history.Pin(text, true);
                for (int i = 0; i < 30; i++) history.Add(ClipboardHistory.OfText($"number {i}"));
                check("25 at most, and the pinned one stays", history.All.Count == 26 && history.All.Contains(text));
                history.Forget();
                check("Clear leaves the pinned one", history.All is [var only] && only == text);
                history.On = false;
                await Put("after it was switched off");
                check("switched off: empty, and nothing more is read", history.All.Count == 0);
                history.On = true;
                await Put("on again");
                check("switched on again", history.All is [{ Text: "on again" }]);
                history.Dispose();
            }
            catch (Exception e) { check($"clipboard test stopped: {e.Message}", false); }
            done.SetResult();
        }
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowStationW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowStation(string? name, uint how, uint access, IntPtr safety);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint how, uint access, IntPtr safety);

    // ---- The island ---------------------------------------------------------

    private static async Task Island(string folder, Action<string, bool> check, Func<Window, string, int, Task> shot, BitmapSource cover)
    {
        // Started with light mode on already.
        foreach (var design in Enum.GetValues<IslandDesign>())
        {
            string wrong = "";
            LightMode.Set(LightChoice.Off, false);
            try
            {
                var lit = new MainWindow(new Settings { Design = design, LightMode = LightChoice.On }) { IsDemo = true };
                lit.Show();
                await Task.Delay(250);
                lit.SetOpen(true);
                await Task.Delay(350);
                if (!LightMode.Now || lit.Backdrop.Moving) wrong = "light mode is not on";
                lit.Close();
            }
            catch (Exception e) { wrong = e.GetType().Name; }
            check($"starts with light mode on, {design} {wrong}", wrong == "");
        }
        LightMode.Set(LightChoice.Off, false);

        var settings = new Settings { Design = IslandDesign.Trio, LeftDot = DotKind.Memory, RightDot = DotKind.Media, Clock24 = false };
        var island = new MainWindow(settings) { IsDemo = true };
        island.Show();
        island.CheckBattery((76, true));
        island.PretendLoad(0.23, 7.4, 16);
        island.Media.LoadDemo(cover);
        await Task.Delay(3300); // The new song has been shown.
        var files = new List<string>();
        foreach (string name in new[] { "Holiday plan.txt", "Homework.pdf", "Notes.txt", "Song idea.mp3", "A file with quite a long name.docx", "Six.txt" })
        {
            files.Add(Path.Combine(folder, name));
            File.WriteAllText(files[^1], "example");
        }

        // Shelf.
        island.PretendDrop();
        await shot(island, "1-drop-here", 700);
        check("Drop here is shown", island.DropView.IsHitTestVisible);
        island.EndDrop();
        await Task.Delay(300);
        check("and gone when the files leave", !island.DropView.IsHitTestVisible);
        island.Files.Add(files.Take(3));
        await shot(island, "1-shelf-waiting-trio", 700);
        check("the shelf takes the dot without music", island.DotLeft.Now.Badge == "3" && island.DotRight.Now.Badge == "");
        island.OpenDot(island.DotLeft);
        await shot(island, "1-shelf-open", 900);
        check("a click on it opens the shelf", island.ShelfView.IsHitTestVisible);
        island.Files.Add(files);
        await shot(island, "1-shelf-six", 900);
        island.Files.Remove(files.Take(1));
        check("five are left", island.Files.Count == 5 && File.Exists(files[0]));
        island.SetOpen(false);
        foreach (var design in new[] { IslandDesign.Floating, IslandDesign.Notch, IslandDesign.Facet })
        {
            settings.Design = design;
            await shot(island, $"1-shelf-waiting-{design}", 600);
            check($"{design}: the number is in the island", island.IdleShelf.Visibility == Visibility.Visible && island.CompactShelf.Visibility == Visibility.Visible);
        }
        settings.Design = IslandDesign.Trio;
        (settings.LeftDot, settings.RightDot) = (DotKind.None, DotKind.None);
        await Task.Delay(500);
        check("with both dots off, one comes for the shelf", island.DotRight.IsVisible && island.DotRight.Now.Badge == "5");
        island.Files.Clear();
        await Task.Delay(500);
        check("and goes with the last file", !island.DotRight.IsVisible);
        (settings.LeftDot, settings.RightDot) = (DotKind.Memory, DotKind.Media);

        // Reminders.
        var now = DateTime.Now;
        island.GoTo(MainWindow.Page.Calendar);
        island.SetOpen(true);
        await shot(island, "2-calendar-empty", 800);
        double empty = island.CalendarView.Height;
        island.ReminderField.Text = "water plants";
        island.AddReminder();
        await shot(island, "2-calendar-help", 300);
        check($"without a time it asks for one: '{island.DayNote.Text}'", Reminders.All.Count == 0 && island.DayNote.Text.StartsWith("Add a time") && island.ReminderField.Text == "water plants ");
        island.ReminderField.Text = "water plants tomorrow 7pm";
        island.AddReminder();
        check("with one it is in the list", Reminders.All is [{ Text: "Water plants" }] && island.ReminderField.Text == "" && !island.DayNote.Text.StartsWith("Add"));
        Reminders.Add(new("Meeting", now.Date.AddDays(1).AddHours(10)), say: false);
        await shot(island, "2-calendar-two", 800);
        Reminders.Add(new("A reminder with rather a lot of words in it", now.Date.AddDays(3).AddHours(15)), say: false);
        Reminders.Add(new("Fourth", now.Date.AddDays(20).AddHours(15)), say: false);
        await shot(island, "2-calendar-four", 800);
        check("the page grows with the list, up to three", island.CalendarView.Height > empty + 90 && island.CalendarView.Height < empty + 105);
        (settings.PillSize, settings.TextSize) = (Settings.MaxPill, Settings.MaxText);
        await shot(island, "2-calendar-large", 900);
        (settings.PillSize, settings.TextSize) = (1, 1);
        settings.Reminders = false;
        await shot(island, "2-calendar-without", 800);
        settings.Reminders = true;
        island.SetOpen(false);
        foreach (var old in Reminders.All.ToList()) Reminders.Remove(old);
        await Task.Delay(300);

        Button[] Buttons() => [.. island.AlertButtons.Children.OfType<Button>()];
        void Press(int which) => Buttons()[which].RaiseEvent(new(ButtonBase.ClickEvent));
        bool Asking() => island.AlertView.IsHitTestVisible;
        Reminders.Add(new("Call mom", now.Date.AddHours(18)));
        await shot(island, "3-reminder-set", 500);
        check($"Reminder set: '{island.AlertText.Text}'", island.AlertTitle.Text == "Reminder set" && island.AlertText.Text is "Call mom, today 6:00 PM" or "Call mom, yesterday 6:00 PM" && Buttons().Length == 0);
        foreach (var old in Reminders.All.ToList()) Reminders.Remove(old);
        await Task.Delay(3600);

        Reminders.Add(new("Call mom", DateTime.Now.AddSeconds(1)), say: false);
        await shot(island, "3-reminder-due", 1900);
        check("it comes at its time, with two buttons", Asking() && island.AlertTitle.Text == "Call mom" && Buttons().Length == 2);
        island.UsbAlert(["Example USB Mouse"], true);
        await Task.Delay(500);
        check("another message comes on top, without its buttons", island.AlertTitle.Text == "Example USB Mouse" && Buttons().Length == 0);
        await Task.Delay(3900);
        check("and then the reminder is back", Asking() && island.AlertTitle.Text == "Call mom" && Buttons().Length == 2);
        Press(0);
        await Task.Delay(300);
        check("10 more min: it waits again", !Asking() && Reminders.All is [{ Text: "Call mom", Told: false } later] && Math.Abs((later.When - DateTime.Now).TotalMinutes - 10) < 0.1);
        Reminders.Remove(Reminders.All[0]);

        island.GoTo(MainWindow.Page.Calendar);
        island.SetOpen(true);
        Reminders.Add(new("While a page is open", DateTime.Now), say: false);
        await Task.Delay(900);
        check("not over an open page", !Asking());
        island.SetOpen(false);
        await Task.Delay(700);
        check("but right after it", Asking() && island.AlertTitle.Text == "While a page is open");
        Press(1);
        await Task.Delay(300);
        check("Done: it is gone for good", !Asking() && Reminders.All.Count == 0);

        Reminders.Add(new("Call mom", now.Date.AddMinutes(-30)), say: false);
        await shot(island, "3-reminder-missed", 900);
        check($"missed: '{island.AlertTitle.Text}', '{island.AlertText.Text}'", island.AlertTitle.Text == "Missed: Call mom" && island.AlertText.Text == "Yesterday, 11:30 PM, while the PC was off" && Buttons().Length == 1);
        Press(0);
        await Task.Delay(500);

        // Focus.
        island.GoTo(MainWindow.Page.Timer);
        island.ShowFocusTab(false);
        island.SetOpen(true);
        await shot(island, "4-timer", 800);
        island.ShowFocusTab(true);
        settings.FocusWork = 30;
        await shot(island, "4-focus-setup", 400);
        check("the steps are shown", island.WorkText.Text == "30" && island.BreakText.Text == "5");
        island.StartWork();
        await shot(island, "4-focus-open", 1700);
        check($"it runs: {island.FocusText.Text}, {island.FocusNote.Text}", island.FocusText.Text.StartsWith("29:5") && island.FocusNote.Text == "Work, then 5 min break");
        island.SetOpen(false);
        await shot(island, "4-focus-small-trio", 700);
        check("the time is in the middle and a ring beside it", island.IdleClock.Text.StartsWith("29:5") && island.DotLeft.Now.Icon == "target" && island.DotRight.Now.Icon != "target");
        settings.Design = IslandDesign.Floating;
        await shot(island, "4-focus-small-floating", 700);
        check("with music the time takes the place of the bars", island.CompactTimer.Visibility == Visibility.Visible && island.Bars.Visibility == Visibility.Collapsed);
        settings.Design = IslandDesign.Trio;
        island.PretendFocus(FocusPart.Work, TimeSpan.FromSeconds(1));
        await shot(island, "4-focus-over", 2000);
        check($"the work is over: {island.AlertText.Text}", Asking() && island.AlertTitle.Text == "Time for a break" && island.FocusNow == FocusPart.WorkOver);
        Press(1);
        await shot(island, "4-focus-break", 1500);
        check("Start break", island.FocusNow == FocusPart.Break && island.DotLeft.Now.Icon == "coffee" && island.IdleClock.Text.StartsWith("4:5"));
        island.GoTo(MainWindow.Page.Timer);
        island.SetOpen(true);
        await shot(island, "4-focus-break-open", 800);
        island.PretendFocus(FocusPart.Break, TimeSpan.FromSeconds(1));
        await shot(island, "4-focus-break-over-open", 1700);
        check("the page has the next step too", (string)island.FocusPause.Content == "Start work");
        island.StartWork();
        island.SetOpen(false);
        await Task.Delay(900);
        check("answered on the page, the message does not come any more", !Asking() && island.FocusNow == FocusPart.Work);
        island.StopFocus();
        await Task.Delay(300);
        check("stopped, the clock is back", island.IdleClock.Text.EndsWith('M') && island.DotLeft.Now.Icon != "target");

        // Light mode.
        island.AskLight();
        await shot(island, "5-light-question", 800);
        check("light mode asks", Asking() && Buttons().Length == 2);
        Press(1);
        await Task.Delay(300);
        check("Turn on turns it on", settings.LightMode == LightChoice.On && LightMode.Now);
        island.GoTo(MainWindow.Page.Now);
        island.SetOpen(true);
        await shot(island, "5-music-light", 900);
        check("the background stands still", !island.Backdrop.Moving);
        settings.LightMode = LightChoice.Battery;
        await Task.Delay(400);
        check("on battery, plugged in: it moves", island.Backdrop.Moving && !LightMode.Now);
        settings.BatteryAlerts = false;
        island.CheckBattery((75, false));
        await Task.Delay(300);
        check("unplugged: it stands still", !island.Backdrop.Moving && LightMode.Now);
        island.CheckBattery((75, true));
        await Task.Delay(300);
        check("plugged in again: it moves", island.Backdrop.Moving && !LightMode.Now);
        island.SetOpen(false);
        settings.Timer = settings.Shelf = settings.Calendar = false;
        island.GoTo(MainWindow.Page.Now);
        island.SetOpen(true);
        await Task.Delay(500);
        check("switched off, their pages are gone", island.PageCount == 4);
    }

    // ---- The boxes ----------------------------------------------------------

    private static async Task BoxTest(Application app, string folder, Action<string, bool> check, BitmapSource cover)
    {
        BoxData.Demo = true;
        var settings = new Settings { TaskbarLook = TaskbarLook.Trio, TaskbarTransparency = 0.5, Clock24 = false };
        var island = new MainWindow(settings) { IsDemo = true };
        app.MainWindow = island;
        var copies = new ClipboardHistory(app.Dispatcher);
        const double high = 785;
        var boxes = new Boxes(settings, island.Media, island.Audio, null, 0, _ => new(700, high, 40, 40), () => high, keys: false) { Copies = copies };

        var box = new BoxWindow(boxes, BoxKind.Clipboard, demo: true) { Left = -4000 };
        box.Show();
        box.Left = -4000;
        await Task.Delay(400);
        DebugBoxes.Save(box, folder, "clip-0-empty");
        copies.Add(new() { Kind = CopiedKind.Text, Text = "Example Street 12, Example City", Key = "a", At = DateTime.Now.AddMinutes(-90), Pinned = true });
        copies.Add(new() { Kind = CopiedKind.Colour, Text = "#C9A4EC", Colour = Color.FromRgb(0xC9, 0xA4, 0xEC), Key = "b", At = DateTime.Now.AddMinutes(-20) });
        copies.Add(new() { Kind = CopiedKind.Picture, Small = cover, Size = (1280, 720), Key = "c", At = DateTime.Now.AddMinutes(-12) });
        copies.Add(new() { Kind = CopiedKind.Text, Text = "See you at 6, I will bring the snacks and also a few other things that make this line too long", Key = "d", At = DateTime.Now.AddMinutes(-4) });
        copies.Add(new() { Kind = CopiedKind.Link, Text = "https://example.com/holiday-plan", Key = "e", At = DateTime.Now.AddMinutes(-1) });
        foreach (var look in Enum.GetValues<TaskbarLook>())
        {
            settings.TaskbarLook = look;
            box.Left = -4000;
            await Task.Delay(350);
            DebugBoxes.Save(box, folder, $"clip-{look}");
        }
        settings.TaskbarLook = TaskbarLook.Trio;
        await Task.Delay(300);
        check("rows can be named by a screen reader", box.Row("Copy https://example.com/holiday-plan") is not null);
        box.Row("Copy https://example.com/holiday-plan")!.RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(200);
        DebugBoxes.Save(box, folder, "clip-copied");
        for (int i = 0; i < 25; i++) copies.Add(ClipboardHistory.OfText($"Example number {i}"));
        await Task.Delay(300);
        DebugBoxes.Save(box, folder, "clip-many");
        check($"many: {box.Body.ActualHeight:F0} high of {box.Height:F0}", box.Body.ActualHeight < box.Height);
        box.Close();

        box = new BoxWindow(boxes, BoxKind.Search, demo: true) { Left = -4000 };
        box.Show();
        box.Left = -4000;
        await Task.Delay(500);
        foreach (var (typed, name) in new[] { ("250*18%", "sum"), ("5 km in miles", "units"), ("call mom 6pm", "reminder"), ("no", "words") })
        {
            box.Type(typed);
            await Task.Delay(450);
            foreach (var look in name is "sum" or "reminder" ? Enum.GetValues<TaskbarLook>() : [TaskbarLook.Trio])
            {
                if (settings.TaskbarLook != look) { settings.TaskbarLook = look; box.Left = -4000; await Task.Delay(300); box.Type(""); box.Type(typed); await Task.Delay(400); }
                DebugBoxes.Save(box, folder, $"search-{name}-{look}");
            }
            settings.TaskbarLook = TaskbarLook.Trio;
            check($"'{typed}': {string.Join(" | ", box.Found.Take(3))}", name switch { "sum" => box.Found[0] == "45", "units" => box.Found[0] == "3.1069 miles", "reminder" => box.Found[0] == "Call mom", _ => box.Found[0] != "no" });
        }
        box.Type("");
        box.Type("250*18%");
        await Task.Delay(400);
        box.Enter1();
        await Task.Delay(200);
        DebugBoxes.Save(box, folder, "search-copied");
        box.Type("call mom 6pm");
        await Task.Delay(300);
        box.Enter1();
        await Task.Delay(200);
        check("Enter sets the reminder", Reminders.All is [{ Text: "Call mom" }]);
        box.Close();

        // The bar with its new button, in every theme.
        foreach (var look in Enum.GetValues<TaskbarLook>())
        {
            settings.TaskbarLook = look;
            var bar = new TaskbarWindow(settings, island.Media, island.Audio, () => { }, demo: true);
            bar.Show();
            await Task.Delay(500);
            DebugBoxes.Save(bar, folder, $"bar-{look}");
            settings.ClipboardHistory = false;
            await Task.Delay(60);
            check($"{look}: the button goes with its switch", !bar.ClipboardShown);
            settings.ClipboardHistory = true;
            await Task.Delay(60);
            check($"{look}: and comes back", bar.ClipboardShown);
            bar.Close();
        }
    }
}
#endif
