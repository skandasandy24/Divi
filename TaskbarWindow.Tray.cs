using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Divi;

/// <summary>The menu that a program itself gives to its icon next to the clock, without Windows' box of hidden icons.</summary>
public sealed partial class TaskbarWindow
{
    private const string OverflowClass = "TopLevelWindowForOverflowXamlIsland";

    /// <summary>
    /// Only Windows can ask a program for that menu. So its box opens where nobody sees it, the icon in it gets the
    /// keyboard and the menu key, and the box goes again once the menu is done.
    /// </summary>
    internal async Task<MenuEnd> OwnMenu(HiddenApp app)
    {
        for (int i = 0; i < 30 && _opening; i++) await Task.Delay(50); // The one before is just being put away.
        if (_opening || _closing || Windows10.Here) return default;
        _opening = true;
        bool over = false, chosen = false, left = false;
        IntPtr front = IntPtr.Zero;
        IntPtr menu = IntPtr.Zero;
        try
        {
            var box = FindWindow(OverflowClass, null);
            // Some programs keep the keyboard after their last menu, in a window that nobody sees.
            Native.SetForegroundWindow(_handle);
            await Leave(box);
            Unsee(box, through: true);
            WatchOverflow(box, hidden: true);
            for (int attempt = 0; attempt < 3 && menu == IntPtr.Zero && !_closing; attempt++)
            {
                if (!await PressArrow()) continue;
                for (int i = 0; i < 14 && (box = FindWindow(OverflowClass, null)) == IntPtr.Zero | !IsWindowVisible(box); i++) await Task.Delay(25);
                if (box == IntPtr.Zero || !IsWindowVisible(box)) continue; // It was open for Windows, and is closed now. The next press opens it.
                Unsee(box, through: true);
                PlaceOverflow(box);
                bool there = false;
                for (int i = 0; i < 8 && !there; i++) { await Task.Delay(40); there = await Task.Run(() => FocusIcon(box, app)); }
                #if DEBUG
                Trace.Add($"try {attempt}: visible {IsWindowVisible(box)}, icon {there}");
#endif
                if (!there) { Keys(Escape); await Task.Delay(250); continue; }
                await Task.Delay(40);
                Keys(MenuKey);
                for (int i = 0; i < (Front(app.Path) ? 130 : 40) && menu == IntPtr.Zero; i++) { await Task.Delay(30); menu = MenuOf(app.Path); } // Longer for one that has answered but still thinks.
#if DEBUG
                Trace.Add($"menu {(menu == IntPtr.Zero ? "none" : AppWatch.ClassOf(menu))}, in front {AppWatch.ClassOf(Native.GetForegroundWindow())}, its own {Front(app.Path)}, box {IsWindowVisible(box)}");
#endif
                if (menu == IntPtr.Zero) { Keys(Escape); await Task.Delay(200); }
            }
            front = Native.GetForegroundWindow();
            foreach (int key in (int[])[Escape, Enter]) Native.GetAsyncKeyState(key); // Forgets what was pressed before.
            // The box stays unseen as long as the menu is there: some menus close with it.
            while (menu != IntPtr.Zero && !_closing && IsWindowVisible(box) && IsWindowVisible(menu) && (Native.GetForegroundWindow() == box || Front(app.Path)))
            {
                // Where the mouse is when the menu goes tells whether something in it was clicked.
                over = Native.GetCursorPos(out var at) && Native.RootAt(at.X, at.Y) is var under && (under == menu || AppWatch.ClassOf(under) == "#32768");
                left |= Native.GetAsyncKeyState(Escape) != 0;
                chosen |= Native.GetAsyncKeyState(Enter) != 0;
                await Task.Delay(40);
            }
            left |= Native.GetAsyncKeyState(Escape) != 0; // The key that closed it just now.
            chosen |= Native.GetAsyncKeyState(Enter) != 0;
        }
        finally
        {
            var box = FindWindow(OverflowClass, null);
            await Leave(box);
            if (box != IntPtr.Zero) SetWindowLong(box, -20, GetWindowLong(box, -20) & ~0x20);
            StopWatchingOverflow(); // Seen again the next time Windows opens it.
            _opening = false;
        }
        return new(menu != IntPtr.Zero, chosen || over && !left, front);
    }

    /// <summary>Closed as with the keyboard, if that is possible: hidden from outside, Windows still takes it for open, and the next press of the arrow only closes it.</summary>
    /// <remarks>With Divi in front it is hidden all the same, or the next menu would lose the keyboard and close.</remarks>
    private async Task Leave(IntPtr box)
    {
        for (int attempt = 0; attempt < (HideAtOnce || AppWatch.OwnedByDivi(Native.GetForegroundWindow()) ? 0 : 3) && box != IntPtr.Zero && IsWindowVisible(box); attempt++)
        {
            var front = Native.GetForegroundWindow();
            if (front != box) { Native.SetForegroundWindow(box); await Task.Delay(60); }
            if (Native.GetForegroundWindow() == box) Keys(Escape);
            for (int i = 0; i < 10 && IsWindowVisible(box); i++) await Task.Delay(30);
            if (front != box && front != IntPtr.Zero && IsWindowVisible(front)) Native.SetForegroundWindow(front); // What was chosen in the menu may have opened it.
        }
        // Never an unseen window in the way of the mouse.
        if (box != IntPtr.Zero && IsWindowVisible(box)) { ShowWindow(box, 0); await Task.Delay(60); }
    }

    /// <param name="through">The mouse doesn't find it either.</param>
    private void Unsee(IntPtr box, bool through = false)
    {
        if (box == IntPtr.Zero) return;
        SetWindowLong(box, -20, GetWindowLong(box, -20) | 0x80000 | (through ? 0x20 : 0));
        SetLayeredWindowAttributes(box, 0, 0, 2);
        _unseen = box;
    }

    /// <summary>The arrow of Windows' own taskbar, also while that is hidden.</summary>
    private async Task<bool> PressArrow()
    {
        Keys(WinKey, B);
        await Task.Delay(220);
        if (_closing) { Keys(Escape); return false; }
        bool pressed = await Task.Run(() =>
        {
            try
            {
                var focus = AutomationElement.FocusedElement;
                // Only the arrow, never another icon in its place. Its name is all that tells them apart.
#if DEBUG
                Trace.Add($"focus {focus?.Current.Name}/{focus?.Current.ClassName}");
#endif
                if (focus is null || !focus.Current.Name.Contains("hidden", StringComparison.OrdinalIgnoreCase) || !focus.Current.ClassName.StartsWith("SystemTray.")) return false;
                if (!focus.TryGetCurrentPattern(InvokePattern.Pattern, out var press)) return false;
                ((InvokePattern)press).Invoke();
                return true;
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException)
            {
#if DEBUG
                Trace.Add($"{e.GetType().Name} with {AppWatch.ClassOf(Native.GetForegroundWindow())} in front");
#endif
                return false;
            }
        });
        if (!pressed) Keys(Escape);
        return pressed;
    }

    /// <summary>Icons only have the words that show under the mouse, and those change: "Discord", "Phone Link - Disconnected".</summary>
    private static bool FocusIcon(IntPtr box, HiddenApp app)
    {
        try
        {
            AutomationElement? best = null;
            int most = 0;
            foreach (AutomationElement icon in AutomationElement.FromHandle(box).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.NormalButton")))
            {
                int score = Alike(icon.Current.Name, app);
                if (score > most) (best, most) = (icon, score);
            }
            if (best is null) return false;
            best.SetFocus();
            return true;
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException) { return false; }
    }

    internal static int Alike(string words, HiddenApp app)
    {
        string said = Plain(words), name = Plain(app.Name), called = Plain(AppWatch.Called(app.Path, "")), file = Plain(System.IO.Path.GetFileNameWithoutExtension(app.Path));
        if (said == "") return 0;
        if (said == name) return 5;
        if (name != "" && said.StartsWith(name)) return 4;
        if (called != "" && called != "theapp" && said.StartsWith(called)) return 3;
        if (name.Length > 3 && said.Contains(name) || file.Length > 3 && said.Contains(file)) return 2;
        if (said.Length > 3 && (name.StartsWith(said) || file.StartsWith(said))) return 2;
        // "Riot Vanguard" is "Vanguard Tray", "Windows Security - Actions recommended" is "Windows Security notification icon".
        return Parts(words).Intersect(Parts(app.Name + " " + AppWatch.Called(app.Path, ""))).Any() ? 1 : 0;

        static IEnumerable<string> Parts(string text) => text.Split([' ', '-', '.', ',', '\n', '\u200E'], StringSplitOptions.RemoveEmptyEntries).Select(Plain).Where(p => p.Length > 4 && p is not ("windows" or "launcher" or "service" or "notification" or "microsoft" or "helper" or "client"));
        static string Plain(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }

    /// <summary>The menu that this program has open: one of Windows' kind, or a window of its own in front.</summary>
    private static IntPtr MenuOf(string path)
    {
        for (var menu = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "#32768", null); menu != IntPtr.Zero; menu = FindWindowEx(IntPtr.Zero, menu, "#32768", null))
            if (IsWindowVisible(menu) && Of(menu)) return menu;
        var front = Native.GetForegroundWindow();
        return IsWindowVisible(front) && GetWindowRect(front, out var at) && at.Right - at.Left > 8 && at.Bottom - at.Top > 8 && Of(front) ? front : IntPtr.Zero; // Some keep a window without a size for their icon.

        bool Of(IntPtr window) => IsOf(window, path);
    }

    private static bool Front(string path) => IsOf(Native.GetForegroundWindow(), path);

    private static bool IsOf(IntPtr window, string path)
    {
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out uint process);
        string its = AppWatch.PathOf(process);
        // Drivers with more rights than Divi don't say who they are. Nobody else takes the keyboard right after the menu key.
        if (its == "") return process != 0 && !AppWatch.IsShell(window);
        return OpenApps.Stable(its).Equals(OpenApps.Stable(path), StringComparison.OrdinalIgnoreCase);
    }

#if DEBUG
    internal static readonly System.Collections.Concurrent.ConcurrentBag<string> Trace = [];
    /// <summary>The program's menu can be seen and clicked, nothing of Divi's lies over it.</summary>
    internal static bool OnTop(string path) => MenuOf(path) is var menu && menu != IntPtr.Zero && GetWindowRect(menu, out var at) && Native.RootAt((at.Left + at.Right) / 2, (at.Top + at.Bottom) / 2) is var there && AppWatch.TitleOf(there) != "Divi box"; // Some menus have a see-through middle.
    /// <summary>The unseen box catches the mouse.</summary>
    internal static bool InTheWay => FindWindow(OverflowClass, null) is var box && box != IntPtr.Zero && IsWindowVisible(box) && GetWindowRect(box, out var at) && new[] { 0.1, 0.5, 0.9 }.Any(p => Native.RootAt((int)(at.Left + (at.Right - at.Left) * p), (int)(at.Top + (at.Bottom - at.Top) * p)) == box);
    internal static string Over(string path) => MenuOf(path) is var menu && menu != IntPtr.Zero && GetWindowRect(menu, out var at) ? $"{AppWatch.ClassOf(menu)} {at.Left},{at.Top},{at.Right},{at.Bottom} under {AppWatch.ClassOf(Native.RootAt((at.Left + at.Right) / 2, (at.Top + at.Bottom) / 2))} {AppWatch.TitleOf(Native.RootAt((at.Left + at.Right) / 2, (at.Top + at.Bottom) / 2))}" : "";
    internal static bool MenuThere(string path) => MenuOf(path) != IntPtr.Zero;
    internal static bool OverflowThere => FindWindow(OverflowClass, null) is var box && box != IntPtr.Zero && IsWindowVisible(box);
    /// <summary>Windows' box is there and not see-through.</summary>
    internal static bool OverflowSeen => OverflowThere && !(GetLayeredWindowAttributes(FindWindow(OverflowClass, null), out _, out byte alpha, out _) && alpha == 0);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);
#endif

#if DEBUG
    internal static bool HideAtOnce;
#else
    private const bool HideAtOnce = false;
#endif

    private const byte MenuKey = 0x5D, Enter = 0x0D;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
}
