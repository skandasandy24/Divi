using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>What is animated: the window, its icon in screen pixels, and the icon with the app's name as a picture.</summary>
/// <param name="Above">The top of Divi's taskbar in screen pixels. The window is behind it until it moves.</param>
internal sealed record WindowMove(IntPtr Window, WindowAnimation Style, Int32Rect Icon, byte[] Label, float LabelWidth, int Above);

/// <summary>
/// Puts windows away into the taskbar and brings them back with one of <see cref="WindowArt"/>'s animations.
/// A picture of the window moves in a see-through window over everything, while Windows' own animation is switched
/// off for that one window. It runs on a thread of its own. If anything is in the way, the window goes the usual way.
/// </summary>
internal sealed class WindowAnimator : IDisposable
{
    private const int Margin = 4;
    private enum Stage { Leaving, Moving, Arriving, Fading, Over }

    private sealed class Move(WindowMove what, bool opening)
    {
        public readonly WindowMove What = what;
        public readonly Motion Motion = new(what.Style, opening ? 1 : 0, opening ? 0 : 1);
        public Painter.Picture? Window, Label;
        public Scene Scene;
        public Stage Stage = opening ? Stage.Moving : Stage.Leaving;
        public long Since = Stopwatch.GetTimestamp();
        public double Waited => Stopwatch.GetElapsedTime(Since).TotalMilliseconds;
        public void Next(Stage stage) => (Stage, Since) = (stage, Stopwatch.GetTimestamp());
    }

    private readonly ConcurrentQueue<Action> _asked = new();
    private readonly AutoResetEvent _call = new(false);
    private readonly ConcurrentDictionary<IntPtr, bool> _moving = new(); // For the taskbar's thread.
    private readonly Dictionary<IntPtr, Box> _places = [];                 // Where windows were when they left, for snapped ones.
    private readonly List<Move> _moves = [];
    private readonly Mesh _mesh = new();
    private readonly Thread _thread;
    private volatile bool _closing;

    private Painter? _painter;
    private IntPtr _window, _frame;
    private Box _screen;
    private bool _shown, _surface;
    private long _idleSince;

    /// <summary>A window landed in its icon. Comes on the animation's thread.</summary>
    public event Action<IntPtr, WindowAnimation>? Landed;

    public WindowAnimator()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Window animation", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public bool IsMoving(IntPtr window) => _moving.ContainsKey(window);

    /// <summary>A window on its way goes back to where it came from.</summary>
    public void Turn(IntPtr window) => Ask(() =>
    {
        if (_moves.Find(m => m.What.Window == window) is { Stage: Stage.Leaving or Stage.Moving } move) move.Motion.Goal = 1 - move.Motion.Goal;
    });

    public void Start(WindowMove what, bool opening)
    {
        _moving[what.Window] = opening;
        Ask(() => Begin(what, opening));
    }

    private void Ask(Action what) { _asked.Enqueue(what); _call.Set(); }

    public void Dispose()
    {
        _closing = true;
        _call.Set();
        _thread.Join(1500);
    }

    // ---- The thread ---------------------------------------------------------

    private void Run()
    {
        SetThreadDpiAwarenessContext(-4);
        try { _painter = new(); }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException) { CrashLog.Note($"No window animations: {e.Message} 0x{e.HResult:X8}"); }
        // Clicks go through it, it is never active and not in Alt+Tab. The second one only holds a picture of a window that is away.
        _window = CreateWindowEx(0x00200000 | 0x08000000 | 0x80000 | 0x80 | 0x20 | 0x8, "Static", "Divi window animation", 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
        SetLayeredWindowAttributes(_window, 0, 255, 2);
        _frame = CreateWindowEx(0x08000000 | 0x80 | 0x20, "Static", "Divi window picture", 0x80000000, -32000, -32000, 1, 1, 0, 0, 0, 0);

        long last = Stopwatch.GetTimestamp();
        IntPtr call = _call.SafeWaitHandle.DangerousGetHandle();
        while (!_closing)
        {
            while (PeekMessage(out var message, 0, 0, 0, 1)) DispatchMessage(ref message);
            while (_asked.TryDequeue(out var asked)) { asked(); last = Stopwatch.GetTimestamp(); }
            if (_moves.Count == 0)
            {
                if (_shown) { ShowWindow(_window, 0); _shown = false; _idleSince = Environment.TickCount64; }
                if (_surface && Environment.TickCount64 - _idleSince > 20_000) { _painter?.LeaveSurface(); _surface = false; }
                MsgWaitForMultipleObjectsEx(1, ref call, _surface ? 5000u : uint.MaxValue, 0x04FF, 0x4);
                last = Stopwatch.GetTimestamp();
                continue;
            }
            long now = Stopwatch.GetTimestamp();
            double seconds = Math.Min(Stopwatch.GetElapsedTime(last, now).TotalSeconds, 0.04);
            last = now;
            try { Frame(seconds); }
            catch (COMException e) { GiveUp(e); }
        }
        foreach (var move in _moves) Finish(move, now: true);
        foreach (var move in _moves) { move.Window?.Dispose(); move.Label?.Dispose(); }
        _painter?.Dispose();
        DestroyWindow(_window);
        DestroyWindow(_frame);
        GC.KeepAlive(_call);
    }

    /// <summary>The graphics card went away, or was restarted: everything goes to its place, and the next time starts afresh.</summary>
    private void GiveUp(COMException e)
    {
        CrashLog.Note($"Window animation stopped: 0x{e.HResult:X8}");
        foreach (var move in _moves) { Finish(move, now: true); move.Window?.Dispose(); move.Label?.Dispose(); }
        _moves.Clear();
        _moving.Clear();
        _painter?.Dispose();
        _surface = false;
        try { _painter = new(); } catch (COMException) { _painter = null; }
    }

    private void Begin(WindowMove what, bool opening)
    {
        var move = new Move(what, opening);
        try
        {
            // A window that Divi may not touch, that hides its picture from others, or that hangs, goes the usual way.
            if (_painter is null || _moves.Any(m => m.What.Window == what.Window) || IsHungAppWindow(what.Window) || GetWindowDisplayAffinity(what.Window, out int hides) && hides != 0
                || Capture(what.Window, opening, out bool fills) is not { } picture) { Usual(what.Window, opening); return; }
            using (picture)
            {
                var place = picture.Place;
                MonitorOf(place, out var there);
                MonitorOf(new() { Left = what.Icon.X, Top = what.Icon.Y, Right = what.Icon.X + what.Icon.Width, Bottom = what.Icon.Y + what.Icon.Height }, out var here);
                var screen = new Box { Left = Math.Min(there.Left, here.Left), Top = Math.Min(there.Top, here.Top), Right = Math.Max(there.Right, here.Right), Bottom = Math.Max(there.Bottom, here.Bottom) };
                if (_moves.Count > 0 && !screen.Same(_screen)) { Usual(what.Window, opening); return; } // Two at once, on different screens.
                if (!_surface || !screen.Same(_screen))
                {
                    _painter.UseWindow(_window, screen.Wide, screen.High);
                    (_screen, _surface) = (screen, true);
                }
                move.Window = picture.Load(_painter);
                move.Label = _painter.Load(what.Label, WindowArt.LabelWide, WindowArt.LabelHigh);
                move.Scene = new(new(place.Left - screen.Left, place.Top - screen.Top, place.Wide, place.High),
                    new(what.Icon.X - screen.Left, what.Icon.Y - screen.Top, what.Icon.Width, what.Icon.Height), here.High / 800f, picture.Tone, what.LabelWidth, fills);
                if (!opening) _places[what.Window] = place;
            }
        }
        catch (COMException e)
        {
            Usual(what.Window, opening);
            move.Window?.Dispose();
            move.Label?.Dispose();
            GiveUp(e);
            return;
        }
        int off = 1;
        DwmSetWindowAttribute(what.Window, 3, ref off, 4);
        _moves.Add(move);
        try { Draw(); } catch (COMException e) { GiveUp(e); return; }
        // Above the taskbar, so windows go into the icons and not behind them.
        SetWindowPos(_window, -1, _screen.Left, _screen.Top, _screen.Wide, _screen.High, 0x0010 | 0x0040);
        _shown = true;
        if (opening) return;
        DwmFlush();
        DwmFlush(); // The picture is on the screen now, so the window under it can go.
        ShowWindowAsync(what.Window, 6);
        move.Next(Stage.Leaving);
    }

    private void Usual(IntPtr window, bool opening)
    {
        _moving.TryRemove(window, out _);
        if (opening) OpenApps.Activate(window); else ShowWindowAsync(window, 6);
    }

    private void Frame(double seconds)
    {
        foreach (var move in _moves)
        {
            var window = move.What.Window;
            bool gone = !IsWindow(window);
            switch (move.Stage)
            {
                case Stage.Leaving:
                    if (IsIconic(window) || !IsWindowVisible(window)) { DwmFlush(); move.Next(Stage.Moving); }
                    else if (move.Waited > 400) move.Next(Stage.Over); // It stays, so its picture goes.
                    break;
                case Stage.Moving:
                    if (move.Motion.Step(seconds)) Landed?.Invoke(window, move.What.Style);
                    if (!move.Motion.Resting) break;
                    if (move.Motion.Goal == 1 || gone) { move.Next(Stage.Over); break; }
                    OpenApps.Activate(window);
                    move.Next(Stage.Arriving);
                    break;
                case Stage.Arriving:
                    // The picture stays a moment longer: some apps show an empty window first.
                    if (!IsIconic(window) && move.Waited > 70 || move.Waited > 700 || gone) move.Next(Stage.Fading);
                    break;
                case Stage.Fading:
                    if (move.Waited > 90) move.Next(Stage.Over);
                    break;
            }
        }
        foreach (var move in _moves.Where(m => m.Stage == Stage.Over).ToList())
        {
            _moves.Remove(move);
            Finish(move);
            move.Window?.Dispose();
            move.Label?.Dispose();
        }
        Draw();
    }

    /// <param name="now">In the middle of it: the window goes straight where it was going.</param>
    private void Finish(Move move, bool now = false)
    {
        var window = move.What.Window;
        if (now && move.Motion.Goal == 0 && move.Stage is Stage.Leaving or Stage.Moving && IsIconic(window)) OpenApps.Activate(window);
        int on = 0;
        DwmSetWindowAttribute(window, 3, ref on, 4);
        _moving.TryRemove(window, out _);
    }

    private void Draw()
    {
        _painter!.Begin();
        foreach (var move in _moves)
        {
            _mesh.Clear();
            if (move.Stage == Stage.Fading) _mesh.Alpha = (float)Math.Clamp(1 - move.Waited / 90, 0, 1);
            WindowArt.Draw(_mesh, move.What.Style, (float)move.Motion.At, move.Scene);
            _painter.Draw(_mesh, move.Window!, move.Label!, move.Motion.At == 0 ? move.What.Above - _screen.Top : null);
        }
        _painter.Present();
#if DEBUG
        long now = Stopwatch.GetTimestamp();
        if (Frames is { } frames && _moves.Count > 0) frames.Add(Stopwatch.GetElapsedTime(_lastDrawn, now).TotalMilliseconds);
        _lastDrawn = now;
#endif
    }

#if DEBUG
    internal List<double>? Frames { get; set; }
    private long _lastDrawn;
    internal string LastCapture = "";
    internal IntPtr Overlay => _window;
    internal Rect LastPlace;
#endif

    // ---- Pictures of windows ------------------------------------------------

    /// <summary>The window as it is seen, without the invisible edge Windows puts round it.</summary>
    private sealed unsafe class Seen : IDisposable
    {
        public Box Place;
        public int Tone;
        public IntPtr Dc, Bitmap, Before;
        public uint* Pixels;
        public int Line, Left, Top;

        public Seen(int width, int height)
        {
            Dc = CreateCompatibleDC(0);
            var info = stackalloc int[10] { 40, width, -height, 1 | 32 << 16, 0, 0, 0, 0, 0, 0 };
            Bitmap = CreateDIBSection(Dc, info, 0, out var pixels, 0, 0);
            if (Bitmap == 0) { DeleteDC(Dc); throw new COMException("No memory for a picture", unchecked((int)0x8007000E)); }
            Before = SelectObject(Dc, Bitmap);
            Pixels = (uint*)pixels;
            Line = width;
        }

        private uint* Row(int y) => Pixels + (Top + y) * Line + Left;

        /// <summary>Solid, with round corners unless it fills the screen, and its colours mixed into one.</summary>
        public void Prepare(float round)
        {
            GdiFlush();
            int width = Place.Wide, height = Place.High;
            for (int y = 0; y < height; y++) { var p = Row(y); for (int x = 0; x < width; x++) p[x] |= 0xFF000000; }
            for (int y = 0; y < Math.Ceiling(round); y++)
                for (int x = 0; x < Math.Ceiling(round); x++)
                {
                    float dx = round - x - 0.5f, dy = round - y - 0.5f, inside = Math.Clamp(round - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0, 1);
                    if (inside >= 1) continue;
                    for (int n = 0; n < 4; n++)
                    {
                        int px = n % 2 == 0 ? x : width - 1 - x, py = n < 2 ? y : height - 1 - y;
                        // The colour comes from a little further in, where the corner is not cut yet.
                        int ix = Math.Clamp(px + (px < width / 2 ? 3 : -3), 0, width - 1), iy = Math.Clamp(py + (py < height / 2 ? 3 : -3), 0, height - 1);
                        uint c = Row(iy)[ix];
                        Row(py)[px] = (uint)(255 * inside) << 24 | (uint)((c >> 16 & 255) * inside) << 16 | (uint)((c >> 8 & 255) * inside) << 8 | (uint)((c & 255) * inside);
                    }
                }
            long r = 0, g = 0, b = 0, count = 0;
            for (int y = 2; y < height; y += Math.Max(1, height / 40))
                for (int x = 2; x < width; x += Math.Max(1, width / 60), count++) { uint c = Row(y)[x]; r += c >> 16 & 255; g += c >> 8 & 255; b += c & 255; }
            if (count > 0) Tone = (int)(r / count) << 16 | (int)(g / count) << 8 | (int)(b / count);
        }

        public Painter.Picture Load(Painter painter) => painter.Load(Row(0), Place.Wide, Place.High, Line * 4);

        public void Dispose() { SelectObject(Dc, Before); DeleteObject(Bitmap); DeleteDC(Dc); }
    }

    /// <param name="fills">It takes the whole free part of its screen.</param>
    private Seen? Capture(IntPtr window, bool away, out bool fills)
    {
        fills = false;
        long began = Stopwatch.GetTimestamp();
        Box place, whole;
        if (!away)
        {
            if (!GetWindowRect(window, out whole)) return null;
            if (DwmGetWindowAttribute(window, 9, out place, 16) != 0) place = whole;
            place = new() { Left = Math.Max(place.Left, whole.Left), Top = Math.Max(place.Top, whole.Top), Right = Math.Min(place.Right, whole.Right), Bottom = Math.Min(place.Bottom, whole.Bottom) };
            fills = IsZoomed(window);
        }
        else
        {
            // Windows keeps the last picture of a window that is away, for its own little previews.
            if (Away(window, out fills) is not { } found) return null;
            whole = place = found;
        }
        MonitorOf(place, out var screen);
        if (place.Wide < 40 || place.High < 40 || place.Wide > 16000 || place.High > 16000) return null;
        if (place.Covers(screen) && !(fills && (GetWindowLong(window, -16) & 0x00C00000) == 0x00C00000)) return null; // Fullscreen, most of all a game: untouched.

        var seen = new Seen(whole.Wide, whole.High) { Place = place, Left = place.Left - whole.Left, Top = place.Top - whole.Top };
        try
        {
            if (!away) { if (!PrintWindow(window, seen.Dc, 2)) { seen.Dispose(); return null; } }
            else if (!PrintAway(window, seen, place)) { seen.Dispose(); return null; }
            bool square = fills || DwmGetWindowAttribute(window, 33, out int corners, 4) == 0 && corners == 1 || (GetWindowLong(window, -16) & 0x00C40000) == 0;
            seen.Prepare(square ? 0 : 8 * screen.Scale());
        }
        catch { seen.Dispose(); throw; }
#if DEBUG
        LastPlace = new(place.Left, place.Top, place.Wide, place.High);
        LastCapture = $"{place.Wide}x{place.High} at {place.Left},{place.Top} in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:F0} ms";
#endif
        return seen;
    }

    private bool PrintAway(IntPtr window, Seen seen, Box place)
    {
        if (DwmRegisterThumbnail(_frame, window, out var link) != 0) return false;
        try
        {
            SetWindowPos(_frame, 0, -32000, -32000, place.Wide, place.High, 0x0010 | 0x0040 | 0x0004);
            var how = new Link { Flags = 1 | 4 | 8 | 16, To = new() { Right = place.Wide, Bottom = place.High }, Strength = 255, Visible = 1 };
            if (DwmUpdateThumbnailProperties(link, ref how) != 0) return false;
            DwmFlush();
            return PrintWindow(_frame, seen.Dc, 2);
        }
        finally { ShowWindow(_frame, 0); DwmUnregisterThumbnail(link); }
    }

    /// <summary>
    /// Where a window that is away will come back. Windows only says so for normal and maximized ones; a window
    /// snapped to a side comes back there, which Divi knows if it put it away. The size of its picture tells which it is.
    /// </summary>
    private Box? Away(IntPtr window, out bool fills)
    {
        fills = false;
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(window, ref placement) || DwmRegisterThumbnail(_frame, window, out var link) != 0) return null;
        int found = DwmQueryThumbnailSourceSize(link, out var size);
        DwmUnregisterThumbnail(link);
        if (found != 0) return null;

        var normal = placement.Normal;
        MonitorOf(normal, out var screen, out var free);
        if ((placement.Flags & 2) != 0) { fills = true; return Near(free) ? free : null; }
        normal.Move(free.Left - screen.Left, free.Top - screen.Top); // Counted from the free part of the screen.
        int edge = (normal.Wide - size.Width) / 2; // The invisible edge left, right and below.
        if (edge is >= 0 and < 32 && Math.Abs(normal.High - size.Height - edge) <= edge + 2)
            return new() { Left = normal.Left + edge, Top = normal.Top + (normal.High - size.Height > edge + 1 ? edge : 0), Right = normal.Left + edge + size.Width, Bottom = normal.Top + (normal.High - size.Height > edge + 1 ? edge : 0) + size.Height };
        return _places.TryGetValue(window, out var before) && Near(before) ? before : null;

        bool Near(Box box) => Math.Abs(box.Wide - size.Width) <= Margin && Math.Abs(box.High - size.Height) <= Margin;
    }

    private static void MonitorOf(Box box, out Box screen) => MonitorOf(box, out screen, out _);
    private static void MonitorOf(Box box, out Box screen, out Box free)
    {
        var info = new Monitor { Size = Marshal.SizeOf<Monitor>() };
        GetMonitorInfo(MonitorFromRect(ref box, 2), ref info);
        (screen, free) = (info.Screen, info.Free);
    }

    // ---- The label ----------------------------------------------------------

    /// <summary>The app's icon and its name in white, drawn on the taskbar's thread.</summary>
    public static (byte[] Pixels, float Width) Label(ImageSource? icon, string name)
    {
        var words = new FormattedText(name, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 62, Brushes.White, 1)
        { MaxTextWidth = WindowArt.LabelWide - WindowArt.NameAt - 8, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        var drawing = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        using (var pen = drawing.RenderOpen())
        {
            if (icon is not null) pen.DrawImage(icon, new(0, 0, WindowArt.LabelHigh, WindowArt.LabelHigh));
            pen.DrawText(words, new(WindowArt.NameAt, (WindowArt.LabelHigh - words.Height) / 2));
        }
        var picture = new RenderTargetBitmap(WindowArt.LabelWide, WindowArt.LabelHigh, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        var pixels = new byte[WindowArt.LabelWide * WindowArt.LabelHigh * 4];
        picture.CopyPixels(pixels, WindowArt.LabelWide * 4, 0);
        return (pixels, (float)(words.WidthIncludingTrailingWhitespace / WindowArt.LabelWide));
    }

    // ---- Windows ------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    internal struct Box
    {
        public int Left, Top, Right, Bottom;
        public readonly int Wide => Right - Left;
        public readonly int High => Bottom - Top;
        public readonly bool Same(Box b) => (Left, Top, Right, Bottom) == (b.Left, b.Top, b.Right, b.Bottom);
        public readonly bool Covers(Box b) => Left <= b.Left && Top <= b.Top && Right >= b.Right && Bottom >= b.Bottom;
        public void Move(int x, int y) => (Left, Top, Right, Bottom) = (Left + x, Top + y, Right + x, Bottom + y);
        public readonly float Scale()
        {
            var box = this;
            return GetDpiForMonitor(MonitorFromRect(ref box, 2), 0, out int dpi, out _) == 0 ? dpi / 96f : 1;
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Pair { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct Link { public int Flags; public Box To, From; public byte Strength; public int Visible, ClientOnly; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Length, Flags, Show; public Pair Small, Large; public Box Normal; }
    [StructLayout(LayoutKind.Sequential)] private struct Monitor { public int Size; public Box Screen, Free; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint What; public IntPtr W, L; public uint Time; public int X, Y, More; }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint more, string type, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr program, IntPtr data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr window, out int hides);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, int flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref Box box, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref Monitor info);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Message message, IntPtr window, uint first, uint last, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, ref IntPtr handles, uint wait, uint wake, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out int x, out int y);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern unsafe IntPtr CreateDIBSection(IntPtr dc, int* info, uint usage, out IntPtr pixels, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int which, out Box value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int which, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int which, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr to, IntPtr from, out IntPtr link);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr link);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr link, out Pair size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr link, ref Link how);
}
