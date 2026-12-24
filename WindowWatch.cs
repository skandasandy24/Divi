using System.Runtime.InteropServices;

namespace Divi;

/// <summary>
/// Tells when something happens to windows of other programs. Windows may still call back shortly after it was
/// told to stop, so what it calls is one method that is there for as long as Divi runs. A watch that was
/// forgotten or has ended is then only ignored, where a call into something already cleaned up ends Divi.
/// </summary>
internal sealed class WindowWatch : IDisposable
{
    private delegate void Happened(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time);
    private static readonly Happened Called = OnCalled;
    [ThreadStatic] private static Dictionary<IntPtr, Action<IntPtr, int>>? _watches; // Windows calls on the thread that asked.

    private IntPtr _hook;

    /// <param name="process">Only its windows, or 0 for every program but Divi.</param>
    /// <param name="then">Gets the window, and which part of it: 0 is the window itself.</param>
    public WindowWatch(uint first, uint last, uint process, Action<IntPtr, int> then)
    {
        // Called on this thread, without putting anything into other programs (0), and not for Divi's own windows (2).
        _hook = SetWinEventHook(first, last, IntPtr.Zero, Called, process, 0, 2);
        if (_hook != IntPtr.Zero) (_watches ??= [])[_hook] = then;
    }

    private static void OnCalled(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time)
    {
        if (_watches is not null && _watches.TryGetValue(hook, out var then)) then(window, thing);
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        _watches?.Remove(_hook);
        UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

#if DEBUG
    internal static int Count => _watches?.Count ?? 0;
#endif

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, Happened proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
}
