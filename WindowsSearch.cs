using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Divi;

/// <summary>
/// Opens Windows' own Search by pressing the search button of its taskbar, which answers even while that taskbar is hidden.
/// Win+S is not enough: some versions of Windows 11 open the Start menu with it and keep the new Search for the button.
/// </summary>
internal static class WindowsSearch
{
    /// <summary>False if the button isn't there or doesn't answer.</summary>
    public static bool Press(IntPtr bar) => Try(() =>
    {
        How = "no button";
        if (Button("SearchButton") is not { } button) return false;
        for (int i = 1; i <= 3; i++)
        {
            if (IsOn(button)) return true;
            // With Start or another panel still open, or closed but left in front unseen, Windows waits two seconds before it opens Search.
            // Start and Search share one window: Start has to be gone altogether, or its end takes Search along.
            if (IsPanel(Native.GetForegroundWindow()) && Leave(bar)) Thread.Sleep(300);
            AllowSetForegroundWindow(uint.MaxValue);
            var before = Native.GetForegroundWindow();
            How = $"press {i}, from {AppWatch.ClassOf(before)}";
            button.Toggle();
            for (long end = Environment.TickCount64 + 350 * i; Environment.TickCount64 < end; Thread.Sleep(30))
                if (IsOn(button) || Came(before)) return true;
        }
        How = "not opened";
        return false;
    });

    /// <summary>How the last press went, for the tests.</summary>
    internal static string How { get; private set; } = "";

    /// <summary>Another panel of Windows came to the front, in case the button doesn't show that Search is open.</summary>
    private static bool Came(IntPtr before)
    {
        var front = Native.GetForegroundWindow();
        return front != before && IsPanel(front) && !Gone(front);
    }

    public static bool IsOpen() => Try(() => Button("SearchButton") is { } button && IsOn(button));

    /// <summary>Start, Search or another panel of Windows has the keyboard now, seen or unseen.</summary>
    public static bool PanelInFront => IsPanel(Native.GetForegroundWindow());

    /// <summary>Closes Search as Esc does. By its button, Windows would leave it in front unseen, and the keyboard would go nowhere.</summary>
    /// <param name="app">What was in front before Search. It gets the keyboard back.</param>
    public static bool Close(IntPtr app) => Try(() => Leave(app));

    /// <summary>Gets a panel of Windows out of the way. The first Esc may only empty its search field.</summary>
    private static bool Leave(IntPtr to)
    {
        for (int i = 0; i < 3 && IsPanel(Native.GetForegroundWindow()); i++)
        {
            if (Gone(Native.GetForegroundWindow())) Native.SetForegroundWindow(to);
            else
            {
                keybd_event(0x1B, 0, 0, 0);
                keybd_event(0x1B, 0, 2, 0);
            }
            for (int n = 0; n < 15 && IsPanel(Native.GetForegroundWindow()); n++) Thread.Sleep(20);
        }
        return !IsPanel(Native.GetForegroundWindow());
    }

    private static bool IsPanel(IntPtr window) => AppWatch.ClassOf(window) == "Windows.UI.Core.CoreWindow";

    /// <summary>A panel that is closed, but that Windows still counts as the window in front.</summary>
    private static bool Gone(IntPtr window) => IsPanel(window) && DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0;

    private static bool Try(Func<bool> work)
    {
        try { return work(); }
        catch (Exception e) when (e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or TimeoutException) { return false; }
    }

    private static bool IsOn(TogglePattern button) => button.Current.ToggleState == ToggleState.On;

    private static TogglePattern? Button(string id)
    {
        IntPtr site = IntPtr.Zero;
        EnumChildWindows(RealTaskbar.Window, (window, _) =>
        {
            if (AppWatch.ClassOf(window) != "Windows.UI.Input.InputSite.WindowClass") return true;
            site = window;
            return false;
        }, IntPtr.Zero);
        if (site == IntPtr.Zero) return null;
        var button = AutomationElement.FromHandle(site).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        return button is not null && button.TryGetCurrentPattern(TogglePattern.Pattern, out var press) ? (TogglePattern)press : null;
    }

#if DEBUG
    /// <summary>Which of the two is open now, as Windows' own buttons show it.</summary>
    internal static string Now() => $"Start {Button("StartButton")?.Current.ToggleState.ToString() ?? "missing"}, Search {Button("SearchButton")?.Current.ToggleState.ToString() ?? "missing"}";
#endif

    private delegate bool EachWindow(IntPtr window, IntPtr more);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EachWindow each, IntPtr more);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int what, out int value, int size);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint more);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint process);
}
