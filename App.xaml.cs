using System.Windows;

namespace Divi;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _openSettings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (AppEvents.Forward(e.Args))
        {
            Environment.Exit(0);
            return;
        }
#if DEBUG
        if (DebugShots.Run(this, e.Args)) return;
#endif

        _single = new Mutex(true, @"Local\Divi.SingleInstance", out bool first);
        _openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Divi.OpenSettings");
        if (!first)
        {
            // Already running: starting Divi again opens its settings.
            _openSettings.Set();
            Shutdown();
            return;
        }

        var settings = Settings.Load();
        var window = new MainWindow(settings);
        MainWindow = window;
        window.Show();

        var tray = new TrayIcon(window, settings);
        Exit += (_, _) => tray.Dispose();

        ThreadPool.RegisterWaitForSingleObject(_openSettings,
            (_, _) => Dispatcher.BeginInvoke(window.OpenSettings), null, Timeout.Infinite, executeOnlyOnce: false);
    }
}
