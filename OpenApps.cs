using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Divi;

/// <param name="Id">The name Windows knows the app by, if it has one.</param>
public sealed record OpenWindow(IntPtr Handle, string Title, string? Id, string Path);

/// <summary>One picture on the taskbar: a pinned app, an open one, or both.</summary>
/// <param name="Pin">A shortcut, a program, or "app:" and a name from Windows' list of apps.</param>
public sealed record BarApp(string Key, string? Pin, string Name, string Picture, IReadOnlyList<OpenWindow> Windows);

/// <summary>Pinned apps and open windows, sorted into the apps they belong to. All read on this PC, nothing is kept.</summary>
public static partial class OpenApps
{
    private const string Explorer = "Microsoft.Windows.Explorer", AppList = @"shell:AppsFolder\";
    private static readonly HashSet<string> NotApps = new(StringComparer.Ordinal)
        { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow" };

    private static readonly Dictionary<string, (string? Id, string Path, string Name)?> PinInfo = [];
    private static readonly Dictionary<string, (string Name, string Picture)> AppInfo = [];
    private static readonly Dictionary<string, Task<BitmapSource?>> Pictures = [];
    private static readonly SemaphoreSlim OneByOne = new(1);

    /// <param name="programs">Pins whose windows come from another program, see <see cref="Learn"/>.</param>
    public static List<BarApp> Read(IReadOnlyList<string> pins, IReadOnlyDictionary<string, string>? programs = null)
    {
        var windows = Windows();
        var apps = new List<BarApp>();
        foreach (string pin in pins)
        {
            if (Describe(pin) is not { } info) continue;
            var mine = windows.Where(w => Belongs(w, info.Id, info.Path)).ToList();
            windows.RemoveAll(mine.Contains);
            apps.Add(new(pin, pin, info.Name, pin.StartsWith("app:") ? AppList + pin[4..] : Current(pin), mine));
        }
        // Only for windows that are left, so no pin loses its own.
        for (int i = 0; i < apps.Count && programs is not null; i++)
        {
            if (apps[i].Windows.Count > 0 || !programs.TryGetValue(apps[i].Key, out string? program)) continue;
            var mine = windows.Where(w => !IsWebApp(w) && SameProgram(w.Path, program)).ToList();
            windows.RemoveAll(mine.Contains);
            apps[i] = apps[i] with { Windows = mine };
        }
        // In no lasting order: the bar keeps each app where it first appeared.
        foreach (var group in windows.GroupBy(w => w.Id ?? Stable(w.Path).ToLowerInvariant()))
        {
            var first = group.First();
            var (name, picture) = Describe(first);
            apps.Add(new(group.Key, null, name, picture, group.ToList()));
        }
        return apps;
    }

    private static bool Belongs(OpenWindow window, string? id, string path)
    {
        bool webApp = IsWebApp(window); // An installed website has its own picture.
        if (id is not null && window.Id is not null)
            return window.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || !webApp && window.Id.StartsWith(id + ".", StringComparison.OrdinalIgnoreCase);
        return !webApp && SameProgram(window.Path, path);
    }

    // ---- Pins ---------------------------------------------------------------

    /// <summary>What is pinned to the Windows taskbar, in the same order.</summary>
    public static List<string> WindowsPins()
    {
        var found = new List<(int Place, string Pin)>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband");
            string list = Encoding.Latin1.GetString(key?.GetValue("Favorites") as byte[] ?? []);
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (Directory.Exists(folder))
                foreach (string file in Directory.GetFiles(folder, "*.lnk"))
                {
                    int place = list.IndexOf(Encoding.Latin1.GetString(Encoding.Unicode.GetBytes(Path.GetFileName(file))), StringComparison.OrdinalIgnoreCase);
                    if (place >= 0) found.Add((place, file)); // Unpinned shortcuts sometimes stay behind in the folder.
                }
            foreach (Match match in StoreApp().Matches(list))
            {
                string pin = "app:" + match.Value.Replace("\0", "");
                if (found.All(f => f.Pin != pin)) found.Add((match.Index, pin));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return found.OrderBy(f => f.Place).Select(f => f.Pin).ToList();
    }

    [GeneratedRegex(@"(?:[\w.\-]\0)+_\0(?:[a-z0-9]\0){13}!\0(?:[\w.]\0)+", RegexOptions.ECMAScript)]
    private static partial Regex StoreApp();

    /// <summary>What to remember when this open app gets pinned.</summary>
    public static string PinFor(BarApp app) =>
        app.Picture.StartsWith(AppList) ? "app:" + app.Picture[AppList.Length..] : Current(app.Windows[0].Path);

    private static (string? Id, string Path, string Name)? Describe(string pin)
    {
        if (PinInfo.TryGetValue(pin, out var known)) return known;
        (string?, string, string)? info = null;
        if (pin.StartsWith("app:")) { if (NameOf(AppList + pin[4..]) is { } name) info = (pin[4..], "", name); }
        else if (File.Exists(Current(pin)))
        {
            bool link = pin.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
            string target = link ? Opens(Property(pin, TargetKey) ?? "", Property(pin, ArgumentsKey) ?? "") : Current(pin);
            string? id = link ? Property(pin, IdKey) : null;
            if (id is null && (target == "" && link || target.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase))) id = Explorer;
            info = (id, target, link ? Path.GetFileNameWithoutExtension(pin) : AppWatch.Called(target, Path.GetFileNameWithoutExtension(pin)));
        }
        return PinInfo[pin] = info;
    }

    private static (string Name, string Picture) Describe(OpenWindow window)
    {
        string key = window.Id ?? window.Path;
        if (AppInfo.TryGetValue(key, out var known)) return known;
        if (window.Id is not null && NameOf(AppList + window.Id) is { } name) return AppInfo[key] = (name, AppList + window.Id);
        return AppInfo[key] = (AppWatch.Called(window.Path, Path.GetFileNameWithoutExtension(window.Path)), window.Path);
    }

    /// <summary>Name and picture of a running program.</summary>
    internal static (string Name, string Picture) Called(string path, uint process)
    {
        if (PackageOf(process) is { } id && NameOf(AppList + id) is { } name) return (name, AppList + id);
        return (AppWatch.Called(path, Path.GetFileNameWithoutExtension(path)), path);
    }

    // ---- Windows ------------------------------------------------------------

    /// <summary>Windows that belong on a taskbar, the one used last first.</summary>
    private static List<OpenWindow> Windows()
    {
        var found = new List<OpenWindow>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window)) return true;
            long style = GetWindowLongPtr(window, -20);
            if ((style & 0x08000020) == 0x08000020) return true; // Mouse and keyboard pass it by: an overlay. Closing it could end an app that runs on in the background.
            bool asks = (style & 0x40000) != 0;
            if (!asks && ((style & 0x08000080) != 0 || GetWindow(window, 4) != IntPtr.Zero)) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0) return true; // Another desktop, or asleep.
            string title = AppWatch.TitleOf(window);
            if (title == "" || NotApps.Contains(AppWatch.ClassOf(window))) return true;

            GetWindowThreadProcessId(window, out uint pid);
            string path = AppWatch.PathOf(pid);
            string? id = IdOf(window) ?? PackageOf(pid);
            if (id is null && path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)) id = Explorer;
            if (path != "" || id is not null) found.Add(new(window, title, id, path));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    internal static string? PackageOf(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var text = new StringBuilder(256);
            int size = text.Capacity;
            return GetApplicationUserModelId(process, ref size, text) == 0 ? text.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Brings it to the front, or puts the app away if it already is.</summary>
    public static void Switch(BarApp app, IntPtr front)
    {
        if (app.Windows.Count == 0) Launch(app);
        else if (app.Windows.All(w => w.Handle != front)) Activate(app.Windows[0].Handle);
        else if (app.Windows.Count == 1) ShowWindowAsync(front, 6);
        else Activate(app.Windows[^1].Handle); // The one not used for longest, so clicking goes round.
    }

    public static void Activate(IntPtr window)
    {
        if (IsIconic(window)) ShowWindowAsync(window, 9);
        Native.SetForegroundWindow(window);
    }

    public static bool IsAway(IntPtr window) => IsIconic(window);

    public static void Close(BarApp app)
    {
        foreach (var window in app.Windows) Close(window.Handle);
    }

    public static void Close(IntPtr window) => PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);

    public static void Launch(BarApp app)
    {
        Expect(app);
        Start(app.Picture);
    }

    public static void Start(string what)
    {
        try
        {
            if (what.StartsWith(AppList)) Process.Start("explorer.exe", what);
            else Process.Start(new ProcessStartInfo(what) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { /* Removed, or the user said no to Windows. */ }
    }

    // ---- Pictures and names from Windows ------------------------------------

    public static Task<BitmapSource?> Picture(string of)
    {
        if (!Pictures.TryGetValue(of, out var picture)) Pictures[of] = picture = Load(of);
        return picture;
    }

    private static async Task<BitmapSource?> Load(string of)
    {
        for (int i = 0; i < 4; i++)
        {
            if (i > 0) await Task.Delay(400);
            await OneByOne.WaitAsync(); // Asked for many at once, Windows leaves some out.
            try { if (await Task.Run(() => LoadPicture(of)) is { } picture) return picture; }
            finally { OneByOne.Release(); }
        }
        return null;
    }

    /// <summary>The large picture, or a smaller one if Windows only has that and would put a frame around it.</summary>
    private static BitmapSource? LoadPicture(string of)
    {
        BitmapSource? first = null;
        foreach (int side in (int[])[96, 48, 32])
        {
            if (LoadPicture(of, side) is not { } picture) return first;
            if (!AppPictures.Framed(picture)) return AppPictures.Filled(picture);
            first ??= picture;
        }
        return first;
    }

#if DEBUG
    /// <summary>As Windows gives it, for tests.</summary>
    internal static BitmapSource? RawPicture(string of) => LoadPicture(of, 96);
    internal static BitmapSource? PictureNow(string of) => LoadPicture(of);
#endif

    private static BitmapSource? LoadPicture(string of, int side)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            var type = typeof(IPictures).GUID;
            SHCreateItemFromParsingName(of, IntPtr.Zero, ref type, out object item);
            if (((IPictures)item).GetImage(new() { Width = side, Height = side }, 4, out handle) != 0) return null;
            int got = GetObject(handle, Marshal.SizeOf<Bits>(), out Bits bits);
            if (got == 0 || bits.Pixel != 32 || bits.Data == IntPtr.Zero) return null;
            var pixels = new byte[bits.Line * bits.Height];
            Marshal.Copy(bits.Data, pixels, 0, pixels.Length);
            var upsideDown = BitmapSource.Create(bits.Width, bits.Height, 96, 96, AppPictures.Straight(pixels) ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, pixels, bits.Line);
            var picture = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(upsideDown, new ScaleTransform(1, -1)), PixelFormats.Pbgra32, null, 0));
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is COMException or IOException or ArgumentException or InvalidCastException or UnauthorizedAccessException) { return null; }
        finally { if (handle != IntPtr.Zero) DeleteObject(handle); }
    }

    private static string? NameOf(string of)
    {
        try
        {
            var type = typeof(IItem).GUID;
            SHCreateItemFromParsingName(of, IntPtr.Zero, ref type, out object item);
            ((IItem)item).GetDisplayName(0, out string name);
            return name;
        }
        catch (Exception e) when (e is COMException or IOException or ArgumentException) { return null; }
    }

    private static readonly PropertyKey IdKey = new(new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
    private static readonly PropertyKey ArgumentsKey = new(new("436F2667-14E2-4FEB-B30A-146C53B5B674"), 100);
    private static readonly PropertyKey TargetKey = new(new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);

    private static string? IdOf(IntPtr window)
    {
        var type = typeof(IStore).GUID;
        return SHGetPropertyStoreForWindow(window, ref type, out var store) == 0 ? Text(store, IdKey) : null;
    }

    private static string? Property(string file, PropertyKey key)
    {
        var type = typeof(IStore).GUID;
        return SHGetPropertyStoreFromParsingName(file, IntPtr.Zero, 0, ref type, out var store) == 0 ? Text(store, key) : null;
    }

    private static string? Text(IStore store, PropertyKey key)
    {
        try
        {
            if (store.GetValue(ref key, out var value) != 0) return null;
            string? text = value.Type == 31 ? Marshal.PtrToStringUni(value.Data) : null;
            PropVariantClear(ref value);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct Bits { public int Type, Width, Height, Line; public short Planes, Pixel; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PropertyKey(Guid set, int id) { public Guid Set = set; public int Id = id; }
    [StructLayout(LayoutKind.Sequential)] private struct Variant { public short Type, A, B, C; public IntPtr Data, More; }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPictures { [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap); }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid type, out IntPtr result);
        void GetParent(out IntPtr parent);
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out Variant value);
    }

    private delegate bool WindowFound(IntPtr window, IntPtr data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string name, IntPtr context, ref Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object item);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid type, out IStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string name, IntPtr context, int flags, ref Guid type, out IStore store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(IntPtr handle, int size, out Bits bits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int which, out int value, int size);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowFound found, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int how);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern long GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref int size, StringBuilder text);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
