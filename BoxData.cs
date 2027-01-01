using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Divi;

/// <param name="Open">What to start: a file, a shortcut, a page, or an app in Windows' list of apps.</param>
/// <param name="Icon">Drawn instead of a picture from Windows.</param>
/// <param name="Do">What a click does, instead of opening something.</param>
internal sealed record Found(string Name, string Note, string Open, string? Icon = null, Action? Do = null);

internal sealed record HiddenApp(string Name, string Path, uint Process, ImageSource? Picture, string Look = "");

internal sealed record News(uint Id, string App, string AppId, string Title, string Text, DateTimeOffset When, ImageSource? Picture);

/// <summary>What the boxes show. Everything is read on this PC, and nothing goes online.</summary>
internal static partial class BoxData
{
    private const string AppList = @"shell:AppsFolder\";
    /// <summary>For pictures and tests: made-up people, apps and messages.</summary>
    internal static bool Demo { get; set; }

    // ---- Apps ---------------------------------------------------------------

    private static Task<List<Found>>? _apps;
    private static long _appsAt;

    /// <summary>Every app Windows lists, by name. Read again after ten minutes.</summary>
    public static Task<List<Found>> Apps()
    {
        if (_apps is { IsFaulted: false } && Environment.TickCount64 - _appsAt < 600_000) return _apps;
        _appsAt = Environment.TickCount64;
        return _apps = OnShellThread(() =>
        {
            var found = new List<Found>();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            {
                string name = item.Name, id = item.Path;
                if (Unwanted().IsMatch(name) || id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(new(name, "App", AppList + id));
            }
            return found.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });
    }

    [GeneratedRegex(@"\b(uninstall|readme|release notes|manuals?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Unwanted();

    /// <summary>Windows' shell wants a thread of the old kind.</summary>
    private static Task<T> OnShellThread<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { done.SetResult(work()); } catch (Exception e) { done.SetException(e); } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static Task<List<string>>? _windowsPins;

    /// <summary>The apps pinned in Start: Divi's own list once something was changed there, Windows' until then.</summary>
    public static async Task<List<Found>> Pinned(Settings settings)
    {
        if (Demo) return Example;
        var pins = settings.StartPins ?? await (_windowsPins ??= Task.Run(ReadWindowsPins));
        if (pins.Count == 0) pins = settings.TaskbarPins ?? [];
        List<Found> apps;
        try { apps = await Apps(); } catch (Exception) { apps = []; }
        var names = apps.GroupBy(a => a.Open, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        var found = new List<Found>();
        foreach (string pin in pins)
        {
            string open = pin.StartsWith("app:") ? AppList + pin[4..] : pin;
            if (names.TryGetValue(open, out var name)) found.Add(new(name, "App", open));
            else if (!open.StartsWith(AppList) && File.Exists(open)) found.Add(new(Path.GetFileNameWithoutExtension(open), "App", open));
        }
        return found;
    }

    /// <summary>Windows writes its Start layout to a file when asked, and that is the only way to read it.</summary>
    private static List<string> ReadWindowsPins()
    {
        string file = Path.Combine(Path.GetTempPath(), $"divi-start-{Guid.NewGuid():N}.json");
        try
        {
            var how = new ProcessStartInfo("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", "Export-StartLayout -Path $env:DIVI_START"]) { CreateNoWindow = true, UseShellExecute = false };
            how.Environment["DIVI_START"] = file;
            using (var run = Process.Start(how)!) if (!run.WaitForExit(20_000)) { run.Kill(); return []; }
            using var read = JsonDocument.Parse(File.ReadAllText(file));
            var pins = new List<string>();
            foreach (var pin in read.RootElement.GetProperty("pinnedList").EnumerateArray())
            {
                if (pin.TryGetProperty("desktopAppLink", out var link)) pins.Add(Environment.ExpandEnvironmentVariables(link.GetString()!));
                else if (pin.TryGetProperty("packagedAppId", out var id) || pin.TryGetProperty("desktopAppId", out id)) pins.Add(AppList + id.GetString());
            }
            return pins;
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { return []; }
        finally { try { File.Delete(file); } catch (Exception) { } }
    }

    // ---- Files --------------------------------------------------------------

    /// <summary>Files used last, the newest first.</summary>
    public static Task<List<Found>> Recent(int count) => Demo ? Task.FromResult(ExampleFiles) : OnShellThread(() =>
    {
        var found = new List<Found>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var link in new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)).GetFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(count * 5))
        {
            string target;
            try { target = shell.CreateShortcut(link.FullName).TargetPath; } catch (Exception) { continue; }
            if (target.StartsWith(@"\\") || !File.Exists(target) || found.Exists(f => f.Open == target)) continue; // Not a folder, and never waits for another PC.
            found.Add(new(Path.GetFileName(target), Ago(link.LastWriteTime), target));
            if (found.Count == count) break;
        }
        return found;
    });

    public static string Ago(DateTime when) => (DateTime.Now - when) switch
    {
        { TotalMinutes: < 1 } => "Just now",
        { TotalMinutes: < 60 } t => $"{(int)t.TotalMinutes}m ago",
        _ when when.Date == DateTime.Today => $"{(int)(DateTime.Now - when).TotalHours}h ago",
        _ when when.Date == DateTime.Today.AddDays(-1) => "Yesterday",
        _ => when.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>Files whose names have the word in them, from the index Windows keeps.</summary>
    private static Task<List<Found>> Files(string text) => OnShellThread(() =>
    {
        var found = new List<Found>();
        string safe = LikeSigns().Replace(text, "").Replace("'", "''");
        if (safe.Trim().Length < 2) return found;
        dynamic index = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection")!)!;
        index.ConnectionTimeout = 3;
        index.CommandTimeout = 3;
        index.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
        try
        {
            dynamic rows = index.Execute($"SELECT TOP 24 System.ItemPathDisplay FROM SystemIndex WHERE SCOPE='file:' AND System.FileName LIKE '%{safe}%' ORDER BY System.DateModified DESC");
            while (!rows.EOF && found.Count < 6)
            {
                if (rows.Fields.Item(0).Value is string path && (File.Exists(path) || Directory.Exists(path)) && !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    found.Add(new(Path.GetFileName(path), Path.GetFileName(Path.GetDirectoryName(path)) ?? "", path));
                rows.MoveNext();
            }
        }
        finally { index.Close(); }
        return found;
    });

    [GeneratedRegex(@"[%_\[\]""\r\n]")]
    private static partial Regex LikeSigns();

    // ---- Search -------------------------------------------------------------

    private static readonly (string Name, string Words, string Page)[] Pages =
    [
        ("Display", "screen brightness resolution scale night light", "display"), ("Sound", "volume speaker microphone audio", "sound"),
        ("Notifications", "do not disturb focus", "notifications"), ("Power and battery", "sleep energy saver", "powersleep"),
        ("Storage", "disk space cleanup", "storagesense"), ("About this PC", "system info rename windows version", "about"),
        ("Bluetooth and devices", "headphones pair", "bluetooth"), ("Printers and scanners", "print", "printers"), ("Mouse", "pointer cursor speed", "mousetouchpad"),
        ("Touchpad", "gestures scroll", "devices-touchpad"), ("Wi-Fi", "network internet", "network-wifi"), ("Airplane mode", "flight", "network-airplanemode"),
        ("VPN", "network", "network-vpn"), ("Mobile hotspot", "share internet", "network-mobilehotspot"), ("Background", "wallpaper desktop picture", "personalization-background"),
        ("Colors", "dark mode light accent theme", "colors"), ("Themes", "look", "themes"), ("Lock screen", "", "lockscreen"), ("Taskbar", "", "taskbar"),
        ("Installed apps", "uninstall remove program", "appsfeatures"), ("Default apps", "browser open with", "defaultapps"), ("Startup apps", "autostart boot", "startupapps"),
        ("Your account", "user picture name", "yourinfo"), ("Sign-in options", "password pin fingerprint face", "signinoptions"), ("Date and time", "clock time zone", "dateandtime"),
        ("Language and region", "keyboard", "regionlanguage"), ("Game Mode", "gaming", "gaming-gamemode"), ("Accessibility", "text size magnifier", "easeofaccess"),
        ("Live captions", "subtitles", "easeofaccess-closedcaptioning"), ("Privacy", "permissions camera microphone location", "privacy"), ("Windows Update", "updates", "windowsupdate"),
    ];

    public static IEnumerable<Found> SettingsFor(string text) => Pages
        .Select(p => (p, Score: Score(p.Name, text) is > 0 and var s ? s : p.Words.Split(' ').Any(w => w.StartsWith(text, StringComparison.OrdinalIgnoreCase)) ? 1 : 0))
        .Where(p => p.Score > 0).OrderByDescending(p => p.Score).Select(p => new Found(p.p.Name, "Windows setting", "ms-settings:" + p.p.Page, "gear"));

    /// <summary>The start of the name counts most, then the start of a word, then anything inside.</summary>
    internal static int Score(string name, string text)
    {
        if (name.Equals(text, StringComparison.CurrentCultureIgnoreCase)) return 5;
        if (name.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)) return 4;
        if (name.Split(' ', '-', '_', '(').Any(w => w.StartsWith(text, StringComparison.CurrentCultureIgnoreCase))) return 3;
        if (string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0])).StartsWith(text, StringComparison.CurrentCultureIgnoreCase) && text.Length > 1) return 2;
        return name.Contains(text, StringComparison.CurrentCultureIgnoreCase) ? 1 : 0;
    }

    public static async Task<List<Found>> FindApps(string text)
    {
        List<Found> apps;
        try { apps = Demo ? Example : await Apps(); } catch (Exception) { return []; }
        return apps.Select(a => (a, S: Score(a.Name, text))).Where(a => a.S > 0).OrderByDescending(a => a.S).ThenBy(a => a.a.Name.Length).Select(a => a.a).DistinctBy(a => a.Name).ToList();
    }

    public static async Task<List<Found>> FindFiles(string text)
    {
        if (Demo) return ExampleFiles.Where(f => Score(f.Name, text) > 0).ToList();
        try { return await Files(text); } catch (Exception) { return []; } // The index is off, or busy.
    }

    /// <summary>Only opened when it is clicked. Nothing that is typed goes online by itself.</summary>
    public static Found Web(string text) => new($"Search the web for “{text}”", "Opens in your browser", "https://www.bing.com/search?q=" + Uri.EscapeDataString(text), "globe");

    // ---- The person ---------------------------------------------------------

    private static (string Name, ImageSource? Picture)? _person;

    public static async Task<(string Name, ImageSource? Picture)> Person()
    {
        if (Demo) return ("Example User", null);
        if (_person is { } known) return known;
        string name = Environment.UserName;
        ImageSource? picture = null;
        try
        {
            var user = (await Windows.System.User.FindAllAsync()).FirstOrDefault();
            if (user is not null)
            {
                if (await user.GetPropertyAsync(Windows.System.KnownUserProperties.DisplayName) is string { Length: > 0 } called) name = called;
                if (await user.GetPictureAsync(Windows.System.UserPictureSize.Size208x208) is { } file) picture = await Read(file);
            }
        }
        catch (Exception) { /* Then the short name has to do. */ }
        _person = (name, picture);
        return _person.Value;
    }

    private static async Task<ImageSource?> Read(Windows.Storage.Streams.IRandomAccessStreamReference? of)
    {
        if (of is null) return null;
        try
        {
            using var source = await of.OpenReadAsync();
            using var copy = new MemoryStream();
            await source.AsStreamForRead().CopyToAsync(copy);
            return Decode(copy.ToArray());
        }
        catch (Exception) { return null; }
    }

    private static BitmapSource? Decode(byte[] bytes)
    {
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new MemoryStream(bytes);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException) { return null; }
    }

    // ---- Hidden icons -------------------------------------------------------

    /// <summary>Programs with an icon next to the clock that run now. Windows keeps a small picture of each.</summary>
    public static Task<List<HiddenApp>> Hidden() => Demo ? Task.FromResult(ExampleHidden()) : Task.Run(() =>
    {
        var running = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process) if (AppWatch.PathOf((uint)process.Id) is { Length: > 0 } path) running.TryAdd(path, (uint)process.Id);
        var found = new List<HiddenApp>();
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            foreach (string name in all?.GetSubKeyNames() ?? [])
            {
                using var one = all!.OpenSubKey(name);
                string path = Real(one?.GetValue("ExecutablePath") as string ?? "");
                if (!running.TryGetValue(path, out uint process) || found.Exists(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
                if (path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) || process == Environment.ProcessId) continue;
                string tip = (one!.GetValue("InitialTooltip") as string ?? "").Split('\n')[0].Trim();
                string called = OpenApps.Called(path, process).Name;
                found.Add(new(tip is { Length: > 0 and < 40 } ? tip : called, path, process, one.GetValue("IconSnapshot") is byte[] { Length: > 0 } bytes ? Decode(bytes) : null, LookOf(path, process)));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return found.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    /// <summary>Where the app's large picture is. What Windows keeps for the tray is tiny, and only used for programs without a picture of their own.</summary>
    private static string LookOf(string path, uint process) =>
        OpenApps.PackageOf(process) is { } id ? AppList + id : ExtractIconEx(path, -1, 0, 0, 0) > 0 ? path : "";

    [System.Runtime.InteropServices.DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int which, nint large, nint small, uint count);

    /// <summary>Windows writes some folders as their number.</summary>
    private static string Real(string path)
    {
        if (path.StartsWith('{') && path.IndexOf('}') is > 0 and var end && Guid.TryParse(path[..(end + 1)], out var folder) && SHGetKnownFolderPath(folder, 0, 0, out string real) == 0) return real + path[(end + 1)..];
        return path;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid folder, uint flags, nint token, out string path);

    // ---- Notifications ------------------------------------------------------

    /// <returns>Null if Windows doesn't let Divi read them.</returns>
    public static async Task<List<News>?> Notifications()
    {
        if (Demo) return ExampleNews();
        try
        {
            if (!await MessageWatch.Allowed()) return null;
            var found = new List<News>();
            foreach (var one in (await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast)).OrderByDescending(n => n.CreationTime).Take(30))
            {
                try
                {
                    var words = one.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text).ToList() ?? [];
                    string app = "", id = "";
                    ImageSource? picture = null;
                    try { (app, id) = (one.AppInfo.DisplayInfo.DisplayName, one.AppInfo.AppUserModelId); picture = await Read(one.AppInfo.DisplayInfo.GetLogo(new(128, 128))); } catch (Exception) { /* The app is gone. */ }
                    found.Add(new(one.Id, app == "" ? "Windows" : app, id, words.FirstOrDefault() ?? app, string.Join("\n", words.Skip(1)), one.CreationTime, picture));
                }
                catch (Exception) { /* Went away while it was read. */ }
            }
            return found;
        }
        catch (Exception) { return null; }
    }

    public static void Forget(uint? id)
    {
        if (Demo) return;
        try { if (id is { } one) UserNotificationListener.Current.RemoveNotification(one); else UserNotificationListener.Current.ClearNotifications(); }
        catch (Exception) { }
    }

    // ---- Examples -----------------------------------------------------------

    private static string Win(string file) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), file);

    private static readonly List<Found> Example =
    [
        new("File Explorer", "App", Win("explorer.exe")), new("Notepad", "App", Win(@"System32\notepad.exe")), new("Task Manager", "App", Win(@"System32\Taskmgr.exe")),
        new("Command Prompt", "App", Win(@"System32\cmd.exe")), new("Control Panel", "App", Win(@"System32\control.exe")), new("Registry", "App", Win("regedit.exe")),
        new("Character Map", "App", Win(@"System32\charmap.exe")), new("Disk Cleanup", "App", Win(@"System32\cleanmgr.exe")), new("Magnifier", "App", Win(@"System32\Magnify.exe")),
        new("Keyboard", "App", Win(@"System32\osk.exe")), new("Remote Desktop", "App", Win(@"System32\mstsc.exe")), new("System Info", "App", Win(@"System32\msinfo32.exe")),
        new("Defragment", "App", Win(@"System32\dfrgui.exe")), new("Resources", "App", Win(@"System32\perfmon.exe")), new("Fonts", "App", Win(@"System32\fontview.exe")),
        new("Volume", "App", Win(@"System32\SndVol.exe")), new("Steps", "App", Win(@"System32\psr.exe")), new("Memory Check", "App", Win(@"System32\MdSched.exe")),
    ];
    private static readonly List<Found> ExampleFiles =
    [
        new("Example notes.txt", "12m ago", Win("win.ini")), new("Holiday plan.txt", "2h ago", Win("win.ini")), new("Shopping list.txt", "Yesterday", Win("win.ini")),
        new("Example letter.txt", "Yesterday", Win("win.ini")), new("Song ideas.txt", "28 Dec", Win("win.ini")), new("Game scores.txt", "27 Dec", Win("win.ini")),
    ];
    private static List<HiddenApp> ExampleHidden() => [.. Example.Take(12).Select(e => new HiddenApp(e.Name, e.Open, 0, null))];
    private static List<News> ExampleNews() =>
    [
        new(1, "Messages", "", "Example Person", "Are we still on for tomorrow?", DateTimeOffset.Now.AddMinutes(-3), null),
        new(2, "Calendar", "", "Team lunch", "Starts in 30 minutes", DateTimeOffset.Now.AddMinutes(-18), null),
        new(3, "Pictures", "", "Screenshot saved", "It is in your screenshots folder", DateTimeOffset.Now.AddHours(-2), null),
    ];
}
