using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Divi;

/// <summary>How the menu of a program ended.</summary>
/// <param name="Chosen">Something in it was clicked, not beside it.</param>
/// <param name="Front">The window in front while it was open: the menu's own, or the program's.</param>
internal readonly record struct MenuEnd(bool Came, bool Chosen, IntPtr Front);

/// <summary>Opens and closes Divi's boxes. There is never more than one.</summary>
internal sealed class Boxes : IDisposable
{
    public Settings Settings { get; }
    public MediaService Media { get; }
    public AudioService Audio { get; }
    public BrightnessService? Brightness { get; }
    /// <summary>The button on the bar that a box belongs to, and the top of the bar, both in WPF's units.</summary>
    public Func<BoxKind, Rect> Spot { get; }
    public Func<double> BarTop { get; }
    public ClipboardHistory? Copies { get; init; }
    /// <summary>Opens the menu that a program gives to its hidden icon. Ready when that is closed.</summary>
    public Func<HiddenApp, Task<MenuEnd>>? OwnMenu { get; init; }

    private readonly KeyWatch? _keys;
    private readonly DispatcherTimer _outside = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly IntPtr _bar;
    private IntPtr _before;
    private bool _wasDown = true;
    /// <summary>The box that the mouse just closed by going down on the bar, and when.</summary>
    private (BoxKind Kind, long At)? _pressedAway;

#if DEBUG
    internal string LastLeft = "";
    internal string BeforeTitle => AppWatch.TitleOf(_before);
#endif

    public BoxWindow? Now { get; private set; }
    public bool On => Settings.DiviBoxes;

    public Boxes(Settings settings, MediaService media, AudioService audio, BrightnessService? brightness, IntPtr bar, Func<BoxKind, Rect> spot, Func<double> barTop, bool keys)
    {
        (Settings, Media, Audio, Brightness, _bar, Spot, BarTop) = (settings, media, audio, brightness, bar, spot, barTop);
        var ui = Dispatcher.CurrentDispatcher;
        if (keys) _keys = new(kind => ui.BeginInvoke(DispatcherPriority.Send, () => Toggle(kind)));
        _outside.Tick += (_, _) => LookOutside();
        if (On && keys && !LightMode.Now) // In light mode only what is opened is read.
        {
            // Read ahead, so the first opening doesn't wait.
            _ = BoxData.Apps();
            _ = BoxData.Pinned(settings);
        }
    }

    /// <summary>Whether the Windows key is Divi's now.</summary>
    public void Listen(bool on) { if (_keys is not null) _keys.On = on && On; }

    public void Toggle(BoxKind kind)
    {
        if (Now is { } open)
        {
            bool same = open.Kind == kind;
            Close(back: same, now: !same);
            if (same) return;
        }
        else if (_pressedAway is var (gone, at) && gone == kind && Environment.TickCount64 - at < 1500)
        {
            // The second click on its button: going down it closed the box already, so coming up must not open it anew.
            _pressedAway = null;
            if (_before != IntPtr.Zero) Native.SetForegroundWindow(_before);
            return;
        }
        else Remember();
        _pressedAway = null;
        var box = Now = new BoxWindow(this, kind);
        box.Prepare();
        _coming = true;
        try
        {
            box.Show();
            TakeFront(new WindowInteropHelper(box).Handle);
        }
        finally { _coming = false; }
        if (Native.GetForegroundWindow() is var front && front != IntPtr.Zero && front != new WindowInteropHelper(box).Handle) Left(box);
        if (Now != box) return; // Something else took the keyboard at once, and the box is closed again.
        box.Begin();
        _wasDown = true;
        _outside.Start();
    }

    /// <summary>Which app gets the keyboard back later. The bar asks before a click makes the bar itself the window in front.</summary>
    public void Remember()
    {
        var front = Native.GetForegroundWindow();
        if (front != IntPtr.Zero && front != _bar && (Now is null || front != new WindowInteropHelper(Now).Handle)) _before = front;
    }

    /// <summary>
    /// A box is on its way to the front. File Explorer takes the keyboard back for a blink while that happens;
    /// only who has it afterwards counts.
    /// </summary>
    private bool _coming;

    /// <summary>Something else has the keyboard now.</summary>
    public void Left(BoxWindow box)
    {
        if (Now != box || _coming) return;
#if DEBUG
        LastLeft = $"{Environment.TickCount64 % 100000} '{AppWatch.TitleOf(Native.GetForegroundWindow())}' {AppWatch.ClassOf(Native.GetForegroundWindow()).Split(';')[0]}, left button {(Native.GetAsyncKeyState(1) & 0x8000) != 0}";
#endif
        bool onBar = (Native.GetAsyncKeyState(1) & 0x8000) != 0 && Native.GetCursorPos(out var at) && Native.RootAt(at.X, at.Y) == _bar;
        Close();
        _pressedAway = onBar ? (box.Kind, Environment.TickCount64) : null;
    }

    /// <param name="back">The app used before gets the keyboard again.</param>
    /// <param name="now">Without its closing movement, because another one opens.</param>
    public void Close(bool back = false, bool now = false)
    {
        if (Now is not { } box) return;
        Now = null;
        _outside.Stop();
        box.End(now);
        Tidy.Soon();
        if (back && _before != IntPtr.Zero) Native.SetForegroundWindow(_before);
    }

    /// <summary>The keyboard comes back to the box.</summary>
    public void Return(BoxWindow box)
    {
        if (Now != box) return;
        _coming = true;
        try { TakeFront(new WindowInteropHelper(box).Handle); }
        finally { _coming = false; }
    }

    /// <summary>Usually Windows says when something else is clicked. Not if the box could not get the keyboard, so Divi looks as well.</summary>
    private void LookOutside()
    {
        bool down = (Native.GetAsyncKeyState(1) & 0x8000) != 0, began = down && !_wasDown;
        _wasDown = down;
        if (!began || Now is not { MenuOpen: false, Waiting: false } box || !Native.GetCursorPos(out var at)) return;
        var there = Native.RootAt(at.X, at.Y);
        if (there != new WindowInteropHelper(box).Handle && there != _bar && !AppWatch.OwnedByDivi(there)) Close();
    }

    /// <summary>See LyricsScreen: joined to the input of the app in front for a moment, Windows lets the box come forward.</summary>
    private static void TakeFront(IntPtr handle)
    {
        var front = Native.GetForegroundWindow();
        if (front == handle) return;
        uint theirs = GetWindowThreadProcessId(front, IntPtr.Zero), ours = GetCurrentThreadId();
        bool joined = theirs != 0 && theirs != ours && AttachThreadInput(ours, theirs, true);
        try { BringWindowToTop(handle); Native.SetForegroundWindow(handle); }
        finally { if (joined) AttachThreadInput(ours, theirs, false); }
    }

    public void Dispose()
    {
        _keys?.Dispose();
        Close(now: true);
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool join);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
}
