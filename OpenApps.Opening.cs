using System.IO;
using System.Runtime.InteropServices;

namespace Divi;

/// <summary>
/// The one way Divi opens apps, files and links. Windows opens the entry itself: explorer.exe can't read a
/// game's link such as steam://rungameid/1 when it is handed over as text, and shows Documents instead.
/// </summary>
public static partial class OpenApps
{
    private const int SaidNo = 1223;

    /// <summary>Gets the name of what could not be opened, on a thread of its own.</summary>
    public static event Action<string>? CouldNotOpen;

    /// <param name="what">An app in Windows' list of apps, a file, a folder or a program.</param>
    /// <param name="name">For the message if it can't be opened.</param>
    public static void Start(string what, string? name = null) => OnShell(() => Run(what), () => string.IsNullOrEmpty(name) ? NameOf(what) ?? "" : name);

    /// <summary>Windows' shell wants a thread of the old kind, and a slow disk must not hold up the bar.</summary>
    private static void OnShell(Func<bool> open, Func<string> name)
    {
        var thread = new Thread(() => { if (!open()) CouldNotOpen?.Invoke(name()); }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static bool Run(string what)
    {
        const uint ById = 0x4, Wait = 0x100, Quiet = 0x400;
        var how = new Opening { Size = Marshal.SizeOf<Opening>(), Mask = Wait | Quiet, Show = 1 };
        IntPtr item = IntPtr.Zero;
        try
        {
            if (what.StartsWith(AppList))
            {
                if (SHParseDisplayName(what, IntPtr.Zero, out item, 0, out _) != 0) return false; // Removed.
                (how.Mask, how.Item) = (how.Mask | ById, item);
            }
            else
            {
                how.File = what;
                if (Path.IsPathRooted(what) && what.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) how.Folder = Path.GetDirectoryName(what);
            }
            return ShellExecuteEx(ref how) || Marshal.GetLastWin32Error() == SaidNo;
        }
        finally { Marshal.FreeCoTaskMem(item); }
    }

#if DEBUG
    /// <summary>Whether Windows finds it, without opening it.</summary>
    internal static bool Finds(string what)
    {
        bool found = SHParseDisplayName(what, IntPtr.Zero, out var item, 0, out _) == 0;
        Marshal.FreeCoTaskMem(item);
        return found;
    }
#endif

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Opening
    {
        public int Size;
        public uint Mask;
        public IntPtr Window;
        public string? Verb, File, Arguments, Folder;
        public int Show;
        public IntPtr Instance, Item;
        public string? Class;
        public IntPtr ClassKey;
        public uint HotKey;
        public IntPtr Icon, Process;
    }

    [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ShellExecuteEx(ref Opening how);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint ask, out uint told);
    [DllImport("shell32.dll")] private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint how);
}
