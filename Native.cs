using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Divi;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct CursorPoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryPercent, SystemStatus;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, AvailableExtended;
    }

    private const int ExStyle = -20, ToolWindow = 0x80, NoActivate = 0x08000000;

    /// <summary>Never take focus from the app being used, and stay out of Alt+Tab.</summary>
    public static void MakeOverlay(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | NoActivate | ToolWindow);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr handle, int index, int value);

    /// <summary>The window that can be seen and clicked at this place.</summary>
    public static IntPtr WindowAt(int x, int y) => WindowFromPoint((long)y << 32 | (uint)x);
    public static IntPtr RootAt(int x, int y) => GetAncestor(WindowAt(x, y), 2);
    /// <summary>Always on top, like the island itself.</summary>
    public static bool IsOnTop(IntPtr handle) => (GetWindowLong(GetAncestor(handle, 2), ExStyle) & 8) != 0;
    /// <summary>Whether the second window lies over the first. If it does not and still shows, the first is not being drawn.</summary>
    public static bool IsCoveredBy(IntPtr handle, IntPtr other)
    {
        other = GetAncestor(other, 2);
        for (var above = GetWindow(handle, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
            if (above == other) return true;
        return false;
    }
    /// <summary>
    /// An ordinary window that stands above this always-on-top one and covers part of the area (in screen pixels).
    /// Windows should never allow it, but games that change their place in the order when they win or lose the focus
    /// can end up there. Other always-on-top windows above are left alone: that is how it should be.
    /// </summary>
    public static IntPtr NormalWindowAbove(IntPtr handle, int left, int top, int right, int bottom, Func<IntPtr, bool> skip)
    {
        int count = 0;
        for (var above = GetWindow(handle, 3); above != IntPtr.Zero && count++ < 400; above = GetWindow(above, 3))
        {
            if (!IsWindowVisible(above) || (GetWindowLong(above, ExStyle) & 8) != 0 || skip(above)) continue;
            if (DwmGetWindowAttribute(above, 14, out int cloaked, 4) == 0 && cloaked != 0) continue;
            if (!GetWindowRect(above, out var r) || r.Right <= left || r.Left >= right || r.Bottom <= top || r.Top >= bottom) continue;
            return above;
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out Rect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr handle, int what, out int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr handle, uint which);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(long point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint which);

    /// <summary>Above other always-on-top windows, without taking focus.</summary>
    public static void PutOnTop(IntPtr handle) => SetWindowPos(handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern int SetDisplayConfig(uint paths, IntPtr pathArray, uint modes, IntPtr modeArray, uint flags);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(IntPtr handle, uint message, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
}
