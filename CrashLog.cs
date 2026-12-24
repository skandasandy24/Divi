using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Divi;

/// <summary>
/// Writes what went wrong to %APPDATA%\Divi\crash.log, so a friend's report says more than "it broke".
/// Only the error and where in Divi it happened: no songs, names or messages.
/// </summary>
internal static class CrashLog
{
    private static readonly string LogFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi", "crash.log");
    private static readonly object Lock = new();
    private static Exception? _last;

    private static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

    public static void Start(Application app)
    {
        app.DispatcherUnhandledException += (_, e) => Write("Divi stopped (main thread)", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Write(e.IsTerminating ? "Divi stopped (background)" : "Error (background)", e.ExceptionObject as Exception);
            // Only Divi's taskbar has the helper that opens Divi again from the start. Here is a last chance to call it.
            if (!e.IsTerminating) return;
            try { RealTaskbar.StartGuard(crashed: true); }
            catch (Exception) { /* Then it stays closed. */ }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Write("Error in a background task, Divi kept running", e.Exception);

        // Short notes of what happened around an error: a report then shows what came just before it.
        Note($"Divi {Version} started, Windows {Environment.OSVersion.Version}");
        app.Exit += (_, _) => Note("Divi closed");
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Suspend) Note("PC going to sleep");
            else if (e.Mode == PowerModes.Resume) Note("PC woke up");
        };
        SystemEvents.DisplaySettingsChanged += (_, _) =>
            Note($"Screens changed: main {SystemParameters.PrimaryScreenWidth:F0}x{SystemParameters.PrimaryScreenHeight:F0}, {GetSystemMetrics(80)} screen(s)");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    /// <summary>One line, for something that happened. Never a song, name, title or message.</summary>
    internal static void Note(string what) => Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Environment.NewLine}");

    internal static void Write(string what, Exception? error)
    {
        if (error is not null && ReferenceEquals(error, _last)) return; // The same error reaches more than one handler.
        _last = error;
        Append($"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Environment.NewLine}" +
               $"Divi {Version}, Windows {Environment.OSVersion.Version}, thread {Environment.CurrentManagedThreadId}{Environment.NewLine}" +
               $"{error?.ToString() ?? "(no details)"}{Environment.NewLine}{Environment.NewLine}");
    }

    private static void Append(string text)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 200_000) File.Delete(LogFile);
                // The user's folder name is personal; the rest of a path is enough.
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (home.Length > 3) text = text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
                File.AppendAllText(LogFile, text);
            }
        }
        catch (Exception) { /* A log must never be the reason Divi stops. */ }
    }
}
