using System.Diagnostics;
using System.IO;

namespace Divi;

/// <summary>
/// Opens Divi again after it stopped by itself, but not a second time within ten minutes: then something is
/// wrong that opening it again does not solve. Quitting, updating and ending it in Task Manager are no crashes.
/// </summary>
internal static class Reopen
{
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(10);
    private static readonly string LastPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi", "reopened.state");

    /// <summary>How Windows and .NET end a program that failed: 0xC0000005, 0xE0434352, 0x80131623 and the like. -1 is how another program ends it.</summary>
    internal static bool IsCrash(int code) => code < -1 && (uint)code != 0xC000013A;

    internal static bool MayReopen(DateTime? last, DateTime now) => last is not { } l || l > now || now - l > Again;

    /// <summary>Called by the helper process once Divi has ended.</summary>
    public static void After(int code)
    {
        if (!IsCrash(code)) return;
        // An update that is being tried out has its own way back, and needs Divi.exe for itself.
        foreach (var process in Process.GetProcesses())
            using (process) if (process.ProcessName.StartsWith("Divi.old-", StringComparison.OrdinalIgnoreCase)) return;
        if (Mutex.TryOpenExisting(App.InstanceName, out var other)) { other.Dispose(); return; }

        if (!MayReopen(Last(), DateTime.UtcNow)) { CrashLog.Note($"Divi stopped by itself again (0x{code:X8}) and stays closed"); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LastPath)!);
            File.WriteAllText(LastPath, DateTime.UtcNow.Ticks.ToString());
            CrashLog.Note($"Divi stopped by itself (0x{code:X8}) and is opened again");
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [QuickControls.StartArgument]) { UseShellExecute = false })?.Dispose();
        }
        // Without a note of when, it could go on forever: then it stays closed.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }

    private static DateTime? Last()
    {
        try { return File.Exists(LastPath) && long.TryParse(File.ReadAllText(LastPath), out long ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks ? new(ticks, DateTimeKind.Utc) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.UtcNow; }
    }
}
