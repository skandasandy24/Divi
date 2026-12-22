using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Divi;

public enum AppKind { Other, Game, Show, Video, Code, Browser, Presentation }

/// <param name="Name">What to call it in a message. Never a page or file title.</param>
public sealed record FullApp(IntPtr Window, AppKind Kind, string Name);

/// <summary>
/// Finds the app that fills the main screen, fullscreen or borderless, or (if asked) a game in a window. Everything is read on this PC and nothing is kept.
/// </summary>
public static class AppWatch
{
    private static readonly HashSet<string> ShellWindows = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow", "TaskSwitcherWnd",
    };
    /// <summary>These cover the screen for a moment, but nobody is settling into them.</summary>
    private static readonly HashSet<string> Passing = new(StringComparer.OrdinalIgnoreCase)
    {
        "SnippingTool", "ScreenClippingHost", "ScreenSketch", "LockApp", "LogonUI", "ShareX", "explorer",
        "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost", "GameBar", "PowerToys.MeasureToolUI", "PowerToys.PowerOCR",
    };
    // Known by name, because Windows sometimes lists these as games.
    private static readonly Dictionary<string, AppKind> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = AppKind.Browser, ["msedge"] = AppKind.Browser, ["firefox"] = AppKind.Browser, ["brave"] = AppKind.Browser,
        ["opera"] = AppKind.Browser, ["opera_gx"] = AppKind.Browser, ["vivaldi"] = AppKind.Browser, ["arc"] = AppKind.Browser,
        ["zen"] = AppKind.Browser, ["comet"] = AppKind.Browser,
        ["vlc"] = AppKind.Show, ["mpv"] = AppKind.Show, ["mpc-hc64"] = AppKind.Show, ["PotPlayerMini64"] = AppKind.Show,
        ["wmplayer"] = AppKind.Show, ["Microsoft.Media.Player"] = AppKind.Show, ["Netflix"] = AppKind.Show,
        ["Code"] = AppKind.Code, ["devenv"] = AppKind.Code, ["Cursor"] = AppKind.Code, ["Antigravity"] = AppKind.Code, ["Antigravity IDE"] = AppKind.Code,
        ["Windsurf"] = AppKind.Code, ["WindowsTerminal"] = AppKind.Code,
        ["POWERPNT"] = AppKind.Presentation, ["Discord"] = AppKind.Other, ["obs64"] = AppKind.Other,
    };
    private static readonly (string Name, AppKind Kind)[] Sites =
    [
        ("YouTube", AppKind.Video), ("Twitch", AppKind.Video), ("Netflix", AppKind.Show), ("Prime Video", AppKind.Show), ("Hotstar", AppKind.Show),
        ("Disney+", AppKind.Show), ("Crunchyroll", AppKind.Show), ("SonyLIV", AppKind.Show), ("ZEE5", AppKind.Show), ("Hulu", AppKind.Show),
    ];
    /// <summary>Game stores and launchers. Some sit in a games folder, but nobody is playing yet.</summary>
    private static readonly string[] Launchers =
        [@"\Riot Client\", @"\Epic Games\Launcher\", @"\EpicGamesLauncher", @"\GalaxyClient", @"\steam.exe", @"\steamwebhelper.exe", @"\UbisoftConnect.exe", @"\upc.exe",
         @"\EA Desktop\", @"\Rockstar Games\Launcher\", @"\Battle.net", @"\XboxPcApp.exe", @"\LeagueClient"];
    private static readonly string[] GameFolders =
        [@"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\Rockstar Games\"];

    /// <param name="current">The app found last time. It stays while other screens or the Alt+Tab list are used.</param>
    public static FullApp? Find(FullApp? current, bool windowedGames)
    {
        var front = GetForegroundWindow();
        bool passing = front == IntPtr.Zero || ShellWindows.Contains(ClassOf(front)) || !OnMainScreen(front) || OwnedByDivi(front);
        if (current is not null)
        {
            bool still = IsWindowVisible(current.Window) && !IsIconic(current.Window) && (Covers(current.Window) || windowedGames && current.Kind == AppKind.Game);
            if (still && (front == current.Window || passing)) return current;
        }
        if (passing || !IsWindowVisible(front) || IsIconic(front)) return null;

        SHQueryUserNotificationState(out int state);
        bool full = state == 3 || Covers(front);
        if (!full && !windowedGames) return null;
        var app = Describe(front, state);
        return full || app?.Kind == AppKind.Game ? app : null;
    }

    private static FullApp? Describe(IntPtr window, int state)
    {
        GetWindowThreadProcessId(window, out uint pid);
        string path = PathOf(pid), exe = Path.GetFileNameWithoutExtension(path);
        if (Passing.Contains(exe)) return null;

        string title = TitleOf(window);
        if (state == 4) return new(window, AppKind.Presentation, "");
        if (Known.TryGetValue(exe, out var kind))
        {
            var site = kind == AppKind.Browser ? Sites.FirstOrDefault(s => title.Contains(s.Name, StringComparison.OrdinalIgnoreCase)) : default;
            return site.Name is null ? new(window, kind, Called(path, exe)) : new(window, site.Kind, site.Name);
        }
        // A game's window title is nearly always its name.
        if (state == 3 || IsGame(path)) return new(window, AppKind.Game, Short(title) ?? Called(path, exe));
        return new(window, AppKind.Other, Called(path, exe));
    }

    /// <summary>In a games folder, or on the list of games that Windows keeps for Game Mode.</summary>
    private static bool IsGame(string path)
    {
        if (path == "" || Launchers.Any(l => path.Contains(l, StringComparison.OrdinalIgnoreCase))) return false;
        if (GameFolders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase))) return true;
        try
        {
            using var list = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (string name in list?.GetSubKeyNames() ?? [])
            {
                using var game = list!.OpenSubKey(name);
                if (path.Equals(game?.GetValue("MatchedExeFullPath") as string, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }

    internal static string Called(string path, string exe)
    {
        try { if (Short(FileVersionInfo.GetVersionInfo(path).FileDescription) is { } name) return name; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        return Short(exe) ?? "the app";
    }

    private static string? Short(string? name) => string.IsNullOrWhiteSpace(name) || name.Length > 34 ? null : name.Trim();

    /// <summary>True if the window fills the whole main screen. A normal maximized window doesn't count.</summary>
    private static bool Covers(IntPtr window)
    {
        const int style = -16, caption = 0x00C00000;
        if (!GetWindowRect(window, out var r)) return false;
        if (r.Left > 0 || r.Top > 0 || r.Right < GetSystemMetrics(0) || r.Bottom < GetSystemMetrics(1)) return false;
        return !(IsZoomed(window) && (GetWindowLong(window, style) & caption) == caption);
    }

    private static bool OnMainScreen(IntPtr window) => MonitorFromWindow(window, 2) == MonitorFromPoint(0, 1);

    /// <summary>Windows' own desktop, taskbar, Start, Task View and Alt+Tab.</summary>
    internal static bool IsShell(IntPtr window) => ShellWindows.Contains(ClassOf(window));

    internal static bool OwnedByDivi(IntPtr window)
    {
        GetWindowThreadProcessId(window, out uint pid);
        return pid == Environment.ProcessId;
    }

    internal static string ClassOf(IntPtr window)
    {
        var text = new StringBuilder(128);
        GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    internal static string TitleOf(IntPtr window)
    {
        var text = new StringBuilder(256);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    internal static string PathOf(uint pid)
    {
        // The smallest right there is. It also works for games with anti-cheat.
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return "";
        try
        {
            var text = new StringBuilder(1024);
            int size = text.Capacity;
            return QueryFullProcessImageName(process, 0, text, ref size) ? text.ToString() : "";
        }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(long point, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder text, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
