using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Divi;

/// <summary>
/// Hides the Windows taskbar while Divi's own is on, and brings it back. How it was set is kept in
/// %APPDATA%\Divi\taskbar.state for as long as it is hidden, so that the helper process, or the next
/// start of Divi, can put everything right after a crash.
/// </summary>
internal static class RealTaskbar
{
    public const string GuardArgument = "--taskbar-guard";
    private const string Crashed = "crashed";
    private const uint GetState = 4, SetState = 10;

    private static readonly string StatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi", "taskbar.state");

    private static Process? _guard;

    public static IntPtr Window => FindWindow("Shell_TrayWnd", null);
    public static bool Changed => File.Exists(StatePath);
    public static bool Visible => IsWindowVisible(Window);

    /// <summary>False if the old state could not be written down. Then nothing is hidden.</summary>
    public static bool Hide()
    {
        if (Window == IntPtr.Zero) return false;
        try
        {
            if (!Changed)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                File.WriteAllText(StatePath, ((int)State).ToString());
            }
            StartGuard();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Restore();
            return false;
        }
        State = State | 1; // Auto-hide gives its space back to other windows.
        ShowWindow(Window, 0);
        return true;
    }

    /// <summary>Windows brings its taskbar back now and then, for example when Explorer restarts.</summary>
    public static void KeepHidden()
    {
        var window = Window;
        if (window == IntPtr.Zero) return;
        if ((State & 1) == 0) State |= 1;
        if (IsWindowVisible(window)) ShowWindow(window, 0);
    }

    public static void Show() => ShowWindow(Window, 8);

    public static void Restore()
    {
        try
        {
            if (!Changed || Window == IntPtr.Zero) return;
            State = int.TryParse(File.ReadAllText(StatePath), out int before) ? before : 0;
            Show();
            File.Delete(StatePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Show(); }
    }

    /// <summary>A second Divi that does nothing but wait for the first one to end.</summary>
    /// <param name="crashed">Divi is just stopping by itself, and the helper may come too late to see how it ends.</param>
    internal static void StartGuard(bool crashed = false)
    {
        if (_guard is { HasExited: false }) return;
        string[] told = [GuardArgument, Environment.ProcessId.ToString()];
        _guard = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, crashed ? [.. told, Crashed] : told) { UseShellExecute = false });
    }

    public static bool Guard(string[] args)
    {
        if (args is not [GuardArgument, var id, .. var more]) return false;
        int code = more is [Crashed] ? unchecked((int)0xE0434352) : 0; // An error that nothing caught, in .NET's words.
        try
        {
            using var divi = Process.GetProcessById(int.Parse(id));
            _ = divi.SafeHandle; // Held from now on: how it ended can only be asked with it.
            divi.WaitForExit();
            if (more is not [Crashed]) code = divi.ExitCode;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException or System.ComponentModel.Win32Exception) { /* Already gone. */ }

        // If Explorer is restarting, wait for its taskbar. A Divi that was started anew looks after it itself.
        for (int i = 0; i < 60 && Changed; i++)
        {
            if (Mutex.TryOpenExisting(App.InstanceName, out var other)) { other.Dispose(); break; }
            Restore();
            if (Changed) Thread.Sleep(500);
        }
        Reopen.After(code);
        return true;
    }

    private static int State
    {
        get { var data = New(); return (int)SHAppBarMessage(GetState, ref data); }
        set { var data = New(); data.Param = value; SHAppBarMessage(SetState, ref data); }
    }

    private static BarData New() => new() { Size = Marshal.SizeOf<BarData>(), Window = Window };

    [StructLayout(LayoutKind.Sequential)]
    public struct BarData
    {
        public int Size;
        public IntPtr Window;
        public uint Message, Edge;
        public int Left, Top, Right, Bottom;
        public IntPtr Param;
    }

    [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(uint message, ref BarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string type, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
}
