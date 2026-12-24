#if DEBUG
using System.IO;
using System.Windows;

namespace Divi;

/// <summary>
/// Test helper, debug builds only. With DIVI_UPDATE_TEST=folder Divi opens no window: it takes the next
/// line of folder\todo.txt (newer, same, older 1.2.3, cancel, look), does it and writes down what happened.
/// The next version, started by the updater, goes on with the next line.
/// </summary>
internal static class DebugUpdates
{
    private static Mutex? _single;

    public static bool Run(Application app)
    {
        if (Environment.GetEnvironmentVariable("DIVI_UPDATE_TEST") is not { Length: > 0 } folder) return false;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        string log = Path.Combine(folder, "log.txt"), todo = Path.Combine(folder, "todo.txt");
        void Say(string text) => File.AppendAllText(log, $"[{Updater.Running}] {text}\n");
        if (Environment.GetEnvironmentVariable("DIVI_BROKEN_VERSION") == Updater.Running.ToString())
        {
            Say("pretends to be broken and stops");
            Environment.Exit(3);
        }
        if (Environment.GetEnvironmentVariable("DIVI_UPDATE_PAGE") is not null) { Page(); return true; }
        _single = new Mutex(true, App.InstanceName, out bool first);
        Say($"started, first {first}, installed '{Updater.Memory.Installed}', failed '{Updater.Memory.Failed}'");
        Go();
        return true;

        // The Updates page, outside the screen and without taking the keyboard: every button clicked, every state drawn.
        async void Page()
        {
            try
            {
                var window = new SettingsWindow(new MainWindow(new Settings()) { IsDemo = true }, new Settings())
                    { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                window.ShowUpdates();
                await Picture("1-start");
                Click(window.CheckButton);
                for (int i = 0; i < 50 && (Updater.Checking || Updater.Releases.Count == 0); i++) await Task.Delay(100);
                await Picture("2-checked");
                Click(window.OlderButton);
                await Picture("3-older");
                Click(window.OlderCancel);
                Say($"cancel hides the question: {window.OlderAlert.Visibility}, nothing starts: {Updater.Installing is null}");
                foreach (var (button, name) in new[] { (window.UpdateButton, "update"), (window.ReinstallButton, "reinstall") })
                {
                    if (button.Visibility != Visibility.Visible) { Say($"{name}: not shown"); continue; }
                    Click(button);
                    await Task.Delay(500);
                    Say($"{name}: {window.UpdateNote.Text}");
                    if (name == "update") await Picture("4-downloading");
                    Click(window.CancelUpdate);
                    for (int i = 0; i < 50 && Updater.Installing is not null; i++) await Task.Delay(100);
                    Say($"{name} after cancel: {window.UpdateNote.Text}");
                }
                Click(window.OlderButton);
                Click(window.OlderYes);
                await Task.Delay(500);
                Say($"older: {window.UpdateNote.Text}");
                Click(window.CancelUpdate);
                for (int i = 0; i < 50 && Updater.Installing is not null; i++) await Task.Delay(100);
                Say("page done");

                Task Picture(string name) => DebugShots.Shot(window, folder, name, 400);
                static void Click(System.Windows.Controls.Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            catch (Exception e) { Say(e.ToString()); }
            Environment.Exit(0);
        }

        async void Go()
        {
            try
            {
                while (true)
                {
                    var lines = File.ReadAllLines(todo);
                    if (lines.Length == 0) break;
                    File.WriteAllLines(todo, lines[1..]);
                    string what = lines[0];
                    if (what == "wait") { await Task.Delay(9000); await Updater.CleanUp(); Say("left beside it: " + string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(Environment.ProcessPath!)!).Select(Path.GetFileName))); continue; }
                    bool looked = await Updater.Check();
                    Say($"{what}: looked {looked}, versions {string.Join(" ", Updater.Releases.Select(r => r.Version))}, newer {Updater.Newer?.Version}, changed {Updater.SameChanged}, news {Updater.News?.Version} {Updater.Problem}");
                    if (what == "look") continue;
                    if (what == "cancel") Updater.Changed += () => { if (Updater.Progress is > 0.1 and < 1) Updater.Cancel(); };
                    var pick = what is "newer" or "cancel" ? Updater.Newer : what == "same" ? Updater.Same : Updater.Older.First(r => "older " + r.Version == what);
                    bool done = await Updater.Install(pick!);
                    Say($"{what}: done {done}, {Updater.Progress:P0}, problem '{Updater.Problem}', nothing new {Updater.NothingNew}, size {Updater.Downloading}");
                    if (done) break;
                }
            }
            catch (Exception e) { Say(e.ToString()); }
            Say("closes");
            app.Shutdown();
        }
    }
}
#endif
