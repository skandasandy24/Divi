using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Divi;

/// <summary>Ends programs at once, as Task Manager does.</summary>
public static partial class OpenApps
{
    /// <summary>Not for Explorer, which is Windows' desktop as well, not for Divi, and not for a website whose browser would go with all its windows.</summary>
    public static bool CanEnd(BarApp app) => app.Windows.Count > 0 && !app.Windows.Any(IsWebApp) && Behind(app).Count > 0;

    /// <summary>The programs that the windows of this app belong to. Others of the same kind run on.</summary>
    private static HashSet<uint> Behind(BarApp app)
    {
        var all = new HashSet<uint>();
        foreach (var window in app.Windows)
        {
            GetWindowThreadProcessId(window.Handle, out uint process);
            if (AppWatch.PathOf(process).EndsWith(@"\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Windows' frame around a store app, the same one for all of them. The app is inside.
                uint inside = 0;
                EnumChildWindows(window.Handle, (child, _) =>
                {
                    GetWindowThreadProcessId(child, out uint its);
                    if (its != process) inside = its;
                    return inside == 0;
                }, IntPtr.Zero);
                process = inside;
            }
            if (process != 0 && process != Environment.ProcessId && !AppWatch.PathOf(process).EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)) all.Add(process);
        }
        return all;
    }

    /// <returns>False if Windows did not allow it.</returns>
    public static Task<bool> End(BarApp app)
    {
        var all = Behind(app);
        return Task.Run(() => End(all));
    }

    /// <summary>Every process of the program behind a hidden icon.</summary>
    internal static Task<bool> End(HiddenApp app) => Task.Run(() =>
    {
        var all = new List<uint>();
        int mine = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcesses())
            using (process)
                try { if (process.SessionId == mine && process.Id != Environment.ProcessId && AppWatch.PathOf((uint)process.Id).Equals(app.Path, StringComparison.OrdinalIgnoreCase)) all.Add((uint)process.Id); }
                catch (InvalidOperationException) { /* Just ended. */ }
        return End(all);
    });

    private static bool End(IEnumerable<uint> processes)
    {
        bool all = true;
        foreach (uint id in processes)
            try
            {
                using var process = Process.GetProcessById((int)id);
                process.Kill();
                all &= process.WaitForExit(3000);
            }
            catch (ArgumentException) { /* Gone already. */ }
            catch (InvalidOperationException) { /* Gone meanwhile. */ }
            catch (System.ComponentModel.Win32Exception) { all &= AppWatch.PathOf(id) == ""; }
        return all;
    }

    internal static void ShowFile(string path)
    {
        OnShell(() =>
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out var item, 0, out _) != 0) return false;
            try { return SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0; }
            finally { Marshal.FreeCoTaskMem(item); }
        }, () => Path.GetFileName(path));
    }

    /// <summary>How the bar remembers the program behind a hidden icon.</summary>
    internal static string PinFor(HiddenApp app) => PackageOf(app.Process) is { } id ? "app:" + id : Current(app.Path);

    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EachChild each, IntPtr more);
    private delegate bool EachChild(IntPtr window, IntPtr more);
}
