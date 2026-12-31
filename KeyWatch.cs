using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// The Windows key or Ctrl+Esc, and Windows with S, Q, A, N or B, open Divi's boxes instead of Windows' own, never both. Looks only at those
/// keys, notes nothing, and lets everything through while a game or fullscreen app is there. On its own thread: a keyboard
/// must never wait for the rest of Divi.
/// </summary>
internal sealed class KeyWatch : IDisposable
{
    private const int Down = 0x100, SysDown = 0x104, Injected = 0x10;
    private const uint LeftWin = 0x5B, RightWin = 0x5C, Nothing = 0xE8;

    /// <summary>Put on the keys pressed here.</summary>
    internal const nuint Mine = 0xD1B1;
    /// <summary>Tests press keys without hands.</summary>
    internal static bool Tested { get; set; }

    private readonly Action<BoxKind> _open;
    private readonly HookProc _proc;
    private readonly Thread _thread;
    private Dispatcher? _loop;
    private IntPtr _hook;
    private bool _held, _used, _ours;
    private uint _swallowed;

    /// <summary>Off: every key does what it does in Windows.</summary>
    public volatile bool On;

    /// <param name="open">Called on the watching thread, so it only passes the word on.</param>
    public KeyWatch(Action<BoxKind> open)
    {
        (_open, _proc) = (open, Look);
        _thread = new Thread(() =>
        {
            _loop = Dispatcher.CurrentDispatcher;
            _hook = SetWindowsHookEx(13, _proc, GetModuleHandle(null), 0);
            Dispatcher.Run();
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        }) { IsBackground = true, Name = "Divi keys", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Dispose()
    {
        On = false;
        _loop?.BeginInvokeShutdown(DispatcherPriority.Send);
    }

    private IntPtr Look(int code, IntPtr what, ref Key key)
    {
        if (code < 0 || (key.Flags & Injected) != 0 && !(Tested && key.More != Mine)) return Pass(code, what, ref key); // Also what Divi presses itself.
        bool down = (int)what is Down or SysDown;
        if (key.Code is LeftWin or RightWin)
        {
            if (down) { if (!_held) (_held, _used, _ours) = (true, false, On); return Pass(code, what, ref key); }
            bool alone = _held && !_used && _ours && On;
            _held = false;
            if (!alone) return Pass(code, what, ref key);
            // Windows opens Start when its key goes up with nothing in between. A key that means nothing goes in between.
            keybd_event((byte)Nothing, 0, 0, Mine);
            keybd_event((byte)Nothing, 0, 2, Mine);
            keybd_event((byte)key.Code, 0, 1 | 2, Mine);
            _open(BoxKind.Start);
            return 1;
        }
        if (!down && key.Code == _swallowed) { _swallowed = 0; return 1; }
        // Ctrl+Esc is the other key for Start. With Shift it is Task Manager's.
        if (down && !_held && key.Code == 0x1B && On && GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x10) >= 0 && GetAsyncKeyState(0x12) >= 0)
        {
            if (_swallowed != key.Code) { _swallowed = key.Code; _open(BoxKind.Start); }
            return 1;
        }
        if (!down || !_held) return Pass(code, what, ref key);
        if (GetAsyncKeyState((int)LeftWin) >= 0 && GetAsyncKeyState((int)RightWin) >= 0) { _held = false; return Pass(code, what, ref key); } // It went up where nobody could see, as after Windows+L.
        _used = true;
        BoxKind? box = key.Code switch { 0x53 or 0x51 => BoxKind.Search, 0x42 => BoxKind.Hidden, 0x41 => BoxKind.Quick, 0x4E => BoxKind.News, _ => null };
        // Windows+Shift+S and the like stay Windows' own.
        if (box is null || !On || GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0) return Pass(code, what, ref key);
        if (_swallowed == key.Code) return 1; // Held down, it repeats.
        _swallowed = key.Code;
        keybd_event((byte)Nothing, 0, 0, Mine);
        keybd_event((byte)Nothing, 0, 2, Mine);
        _open(box.Value);
        return 1;
    }

    private IntPtr Pass(int code, IntPtr what, ref Key key) => CallNextHookEx(_hook, code, what, ref key);

    private delegate IntPtr HookProc(int code, IntPtr what, ref Key key);
    [StructLayout(LayoutKind.Sequential)] private struct Key { public uint Code, Scan; public uint Flags, Time; public nuint More; }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr what, ref Key key);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint more);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
