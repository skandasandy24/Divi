using System.Runtime.InteropServices;

namespace Divi;

/// <summary>What the taskbar's buttons need on Windows 10, where the panels of Windows 11 don't exist.</summary>
internal static class Windows10
{
    /// <summary>The little window with the hidden icons.</summary>
    public const string Overflow = "NotifyIconOverflowWindow";

    private static readonly bool Real = Environment.OSVersion.Version.Build < 22000;
#if DEBUG
    /// <summary>For tests on Windows 11.</summary>
    internal static bool Pretend;
    public static bool Here => Real || Pretend;
#else
    public static bool Here => Real;
#endif

    /// <summary>The arrow on Windows' own taskbar. Zero when there are no hidden icons.</summary>
    private static IntPtr Arrow => FindWindowEx(FindWindowEx(RealTaskbar.Window, IntPtr.Zero, "TrayNotifyWnd", null), IntPtr.Zero, "Button", null);

    /// <summary>Presses Windows' own arrow, which works while its taskbar is hidden. If nothing comes, the window is shown directly.</summary>
    /// <returns>The window, or zero if this Windows has none.</returns>
    public static async Task<IntPtr> OpenOverflow()
    {
        var window = FindWindow(Overflow, null);
        if (window == IntPtr.Zero) return window;
        if (Arrow is var arrow && arrow != IntPtr.Zero)
        {
            PostMessage(arrow, 0x00F5, IntPtr.Zero, IntPtr.Zero); // A click.
            for (int i = 0; i < 10 && !IsWindowVisible(window); i++) await Task.Delay(30);
        }
        if (!IsWindowVisible(window)) ShowWindow(window, 8);
        return window;
    }

    public static void Hide(IntPtr window) => ShowWindow(window, 0);

    /// <summary>Windows 10 has no volume in its action center: its small volume slider, with its middle above this spot.</summary>
    public static async Task OpenVolume(int x, int y)
    {
        try
        {
            using var slider = System.Diagnostics.Process.Start("sndvol.exe", $"-f {(uint)(y << 16 | x & 0xFFFF)}");
            // While the Windows taskbar is hidden, it opens in the top left corner of the screen.
            for (int i = 0; i < 60 && slider is { HasExited: false }; i++)
            {
                await Task.Delay(15);
                slider.Refresh();
                var window = slider.MainWindowHandle;
                if (window == IntPtr.Zero || !GetWindowRect(window, out var box) || box.Right <= box.Left) continue;
                int width = box.Right - box.Left, height = box.Bottom - box.Top;
                SetWindowPos(window, IntPtr.Zero, Math.Max(8, x - width / 2), Math.Max(8, y - height), 0, 0, 0x0001 | 0x0004);
                Native.SetForegroundWindow(window); // So it closes when something else is clicked.
                return;
            }
        }
        catch (System.ComponentModel.Win32Exception) { QuickControls.Open("ms-settings:sound"); }
        catch (InvalidOperationException) { /* Closed already. */ }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
}
