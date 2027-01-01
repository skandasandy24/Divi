using System.Windows;

namespace Divi;

public partial class App : Application
{
#if DEBUG
    // So tests can run next to the installed Divi, and update tests next to each other.
    internal static readonly string InstanceName = @"Local\Divi.Debug" + Environment.GetEnvironmentVariable("DIVI_UPDATE_NAME");
#else
    internal const string InstanceName = @"Local\Divi.SingleInstance";
#endif

    private Mutex? _single;
    private EventWaitHandle? _openSettings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Updater.Finish(e.Args) || AppEvents.Forward(e.Args))
        {
            Environment.Exit(0);
            return;
        }
#if DEBUG
        if (e.Args is ["--release-files", var zip, var folder, ..]) Environment.Exit(Patch.Release(zip, folder, e.Args[3..]));
#endif
        CrashLog.Start(this);
#if DEBUG
        if (DebugUpdates.Run(this) || DebugShots.Run(this, e.Args)) return;
#endif

        bool signIn = e.Args is [QuickControls.StartArgument, ..];
        _single = new Mutex(true, InstanceName, out bool first);
        _openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Divi.OpenSettings");
        if (!first)
        {
            // Already running: starting Divi again opens its settings, unless Windows did it.
            if (!signIn) _openSettings.Set();
            Shutdown();
            return;
        }

        // Right after signing in, the desktop is sometimes not there yet.
        for (int i = 0; signIn && i < 100 && Native.GetShellWindow() == 0; i++) Thread.Sleep(200);

        var settings = Settings.Load();
        if (!settings.Taskbar) RealTaskbar.Restore(); // Left hidden by a crash.
        Exit += (_, _) => RealTaskbar.Restore();
        var window = new MainWindow(settings);
        MainWindow = window;
        window.Show();

        var tray = new TrayIcon(window, settings);
        window.TrayMessage += tray.Say;
        Dispatcher.BeginInvoke(QuickControls.KeepStartup, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Exit += (_, _) => tray.Dispose();
        Task.Run(() => HdCovers.RemoveSaved());

        ThreadPool.RegisterWaitForSingleObject(_openSettings,
            (_, _) => Dispatcher.BeginInvoke(window.OpenSettings), null, Timeout.Infinite, executeOnlyOnce: false);
    }
}
