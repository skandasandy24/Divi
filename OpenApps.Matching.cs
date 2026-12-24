using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Divi;

/// <summary>
/// Which window belongs to which pin when their programs are not the same file: apps that live in a folder
/// with their version (Discord, GitHub Desktop), and apps that are opened by a small launcher.
/// </summary>
public static partial class OpenApps
{
    // ---- Apps in a folder with their version --------------------------------

    /// <summary>…\Discord\app-1.0.9275\Discord.exe: the folder changes with every update.</summary>
    [GeneratedRegex(@"\\app-\d[^\\]*(?=\\[^\\]+\.exe$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionFolder();

    [GeneratedRegex(@"--processStart(?:AndWait)?[= ]+(?:""([^""\\/]+\.exe)""|([^\s""\\/]+\.exe))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Starts();

    /// <summary>The same path without the folder of the version.</summary>
    internal static string Stable(string path) => VersionFolder().Replace(path, "");

    private static bool SameProgram(string a, string b) => a != "" && Stable(a).Equals(Stable(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>What a shortcut really opens: older ones go through Update.exe and name the program behind it.</summary>
    internal static string Opens(string target, string arguments) =>
        Path.GetFileName(target).Equals("Update.exe", StringComparison.OrdinalIgnoreCase) && Starts().Match(arguments) is { Success: true } named
            ? Path.Combine(Path.GetDirectoryName(target) ?? "", named.Groups[1].Success ? named.Groups[1].Value : named.Groups[2].Value)
            : target;

    /// <summary>A program that can be started now: the one outside the version folders if there is one, else the newest version.</summary>
    internal static string Current(string path)
    {
        string stable = Stable(path);
        if (stable == path || File.Exists(stable)) return stable;
        if (File.Exists(path)) return path;
        try
        {
            string name = Path.GetFileName(path);
            return Directory.GetDirectories(Path.GetDirectoryName(stable)!, "app-*")
                .Select(d => (File: Path.Combine(d, name), Number: Version.TryParse(Path.GetFileName(d)[4..].Split('-')[0], out var v) ? v : new()))
                .Where(d => File.Exists(d.File)).OrderByDescending(d => d.Number).Select(d => d.File).FirstOrDefault() ?? path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>Pins without version folders, and without a second pin for the same app that such a folder had left behind.</summary>
    internal static List<string> Tidy(IReadOnlyList<string> pins)
    {
        var kept = new List<string>();
        foreach (string pin in pins)
        {
            bool versioned = IsVersioned(pin);
            string now = versioned ? Current(pin) : pin;
            if (kept.Contains(now)) continue;
            if (versioned && pins.Any(p => p != pin && !IsVersioned(p) && Describe(p) is { } other && SameProgram(other.Path, pin))) continue;
            if (versioned && kept.Any(k => IsVersioned(k) && SameProgram(k, pin))) continue;
            kept.Add(now);
        }
        return kept;

        static bool IsVersioned(string pin) => !pin.StartsWith("app:") && VersionFolder().IsMatch(pin);
    }

    // ---- Apps with a launcher -----------------------------------------------

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private static (string Pin, string Path, long Since, HashSet<IntPtr> Before)? _started;

    /// <summary>A pinned app without windows was started: its first window may come from another program.</summary>
    private static void Expect(BarApp app)
    {
        _started = null;
        if (app.Pin is { } pin && app.Windows.Count == 0 && Describe(pin) is { Path: not "" } info)
            _started = (pin, info.Path, Environment.TickCount64, Windows().Select(w => w.Handle).ToHashSet());
    }

    /// <summary>The program that turned out to belong to a pin that was just started, once.</summary>
    internal static (string Pin, string Program)? Learn(IReadOnlyList<BarApp> apps)
    {
        if (_started is not { } started) return null;
        if (Environment.TickCount64 - started.Since > Patience.TotalMilliseconds || apps.FirstOrDefault(a => a.Pin == started.Pin) is not { Windows.Count: 0 })
        {
            _started = null; // Too long ago, unpinned, or it has a window of its own.
            return null;
        }
        var found = apps.Where(a => a.Pin is null && a.Windows.All(w => !started.Before.Contains(w.Handle) && !IsWebApp(w)
                && Related(started.Path, w.Path) && StartedBy(w.Handle, started.Path)))
            .Select(a => Stable(a.Windows[0].Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (found.Count == 0) return null;
        _started = null;
        return found.Count == 1 ? (started.Pin, found[0]) : null; // Two at once: better two icons than a wrong one.
    }

    private static bool IsWebApp(OpenWindow window) => window.Id?.Contains("._crx_") == true;

    /// <summary>One lies in the folder of the other, and that folder belongs to one app only.</summary>
    internal static bool Related(string launcher, string program)
    {
        if (launcher == "" || program == "") return false;
        string a = Path.GetDirectoryName(Stable(launcher)) ?? "", b = Path.GetDirectoryName(Stable(program)) ?? "";
        string outer = a.Length <= b.Length ? a : b, inner = a.Length <= b.Length ? b : a;
        if (!(inner + @"\").StartsWith(outer.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase)) return false;
        // A store such as Steam keeps other apps inside its own folder.
        const string games = @"\steamapps\common\";
        if (program.Contains(games, StringComparison.OrdinalIgnoreCase) && !launcher.Contains(games, StringComparison.OrdinalIgnoreCase)) return false;
        return !IsShared(outer);
    }

    private static bool IsShared(string folder)
    {
        folder = folder.TrimEnd('\\');
        if (folder.Length <= 2 || Path.GetFileName(folder).Equals("common", StringComparison.OrdinalIgnoreCase)) return true;
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if ((folder + @"\").StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase)) return true;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] shared =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            home, Path.GetDirectoryName(home) ?? "", Path.Combine(home, "Downloads"), Path.Combine(home, "AppData"), local, Path.Combine(local, "Programs"), Path.Combine(local, "Temp"),
        ];
        return shared.Contains(folder, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The launcher opened it, itself or through a helper. A launcher that is gone already gets the benefit of the doubt.</summary>
    private static bool StartedBy(IntPtr window, string launcher)
    {
        GetWindowThreadProcessId(window, out uint pid);
        for (int i = 0; i < 6; i++)
        {
            pid = ParentOf(pid);
            string path = pid == 0 ? "" : AppWatch.PathOf(pid);
            if (path == "") return true;
            if (SameProgram(path, launcher)) return true;
            if (!Related(launcher, path)) return false; // Explorer or another app opened it.
        }
        return false;
    }

    private static uint ParentOf(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return 0;
        try { return NtQueryInformationProcess(process, 0, out var basics, Marshal.SizeOf<Basics>(), out _) == 0 ? (uint)basics.Parent : 0; }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Basics { public nint Exit, Block, Affinity, Priority, Id, Parent; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int what, out Basics basics, int size, out int got);
}
