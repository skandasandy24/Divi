using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Divi;

/// <summary>
/// Real frosted glass for the Glass taskbar. WPF cannot blur what is behind a window, so this is a
/// separate window right below the bar, where Windows itself draws the blur.
/// </summary>
internal sealed class GlassPane : IDisposable
{
    private static object? _queue; // Windows' compositor needs one per thread, for as long as the thread lives.

    private readonly IntPtr _window;
    private readonly Compositor _compositor;
    private readonly DesktopWindowTarget _target;
    private readonly SpriteVisual _glass;
    private readonly CompositionRoundedRectangleGeometry _shape;
    private readonly ContainerVisual _all;
    private readonly List<Piece> _pieces = [];

#if DEBUG
    /// <summary>How many there are now.</summary>
    internal static int Alive;
#endif

    private GlassPane()
    {
        if (_queue is null)
        {
            CreateDispatcherQueueController(new() { Size = 12, Thread = 2 }, out IntPtr queue);
            _queue = DispatcherQueueController.FromAbi(queue);
        }
        // Click-through, never active, not in Alt+Tab, and without a surface of its own.
        _window = CreateWindowEx(0x00200000 | 0x08000000 | 0x80 | 0x20 | 0x8, "Static", "Divi glass", 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
        if (_window == IntPtr.Zero) throw new COMException("No window for the glass");
        int on = 1;
        DwmSetWindowAttribute(_window, 17, ref on, 4);

        _compositor = new Compositor();
        var desktop = (IDesktop)Marshal.GetObjectForIUnknown(((IWinRTObject)_compositor).NativeObject.ThisPtr);
        desktop.CreateDesktopWindowTarget(_window, false, out IntPtr target);
        _target = DesktopWindowTarget.FromAbi(target);

        _glass = _compositor.CreateSpriteVisual();
        _glass.Brush = _compositor.CreateHostBackdropBrush();
        _shape = _compositor.CreateRoundedRectangleGeometry();
        _glass.Clip = _compositor.CreateGeometricClip(_shape);
        _all = _compositor.CreateContainerVisual();
        _all.Children.InsertAtTop(_glass);
        _target.Root = _all;
#if DEBUG
        Alive++;
#endif
    }

    /// <summary>Null on a Windows that cannot do this. The bar is then only tinted.</summary>
    public static GlassPane? Create()
    {
        if (LightMode.Now) return null; // The blur is what costs the graphics card most.
        if (Windows10.Here) return null; // It only blurs behind another window from Windows 11 on. The bar gets a stronger tint instead.
        try { var pane = new GlassPane(); CrashLog.Note("Glass made"); return pane; }
        catch (Exception e) { CrashLog.Note($"Glass could not be made: {e.GetType().Name} 0x{e.HResult:X8}"); return null; }
    }

    /// <param name="area">The whole bar window, in screen pixels.</param>
    /// <param name="bar">The bar inside it, also in pixels.</param>
    /// <param name="radius">In pixels. Without one, the ends are fully round.</param>
    /// <param name="square">Square corners, for a strip from edge to edge.</param>
    public void Place(IntPtr below, Int32Rect area, Rect bar, bool square = false, double? radius = null)
    {
        SetWindowPos(_window, below, area.X, area.Y, area.Width, area.Height, 0x0010 | 0x0040);
        _glass.Size = new(area.Width, area.Height);
        // A hair smaller, so the line around the bar covers its edge.
        _shape.Offset = new((float)bar.X + 0.5f, (float)bar.Y + 0.5f);
        _shape.Size = new(Math.Max(0, (float)bar.Width - 1), Math.Max(0, (float)bar.Height - 1));
        _shape.CornerRadius = new(square ? 0 : (float)(radius ?? bar.Height / 2));
    }

    /// <param name="Cut">Instead of round corners: how much is cut off at the top left and bottom right, in pixels. The other two lose less.</param>
    /// <param name="Seen">How much of it is there, 0 to 1. It comes and goes together with the box in front of it.</param>
    internal readonly record struct Spot(Rect Box, double Radius, bool Cut, double Seen = 1);

    private sealed record Piece(ContainerVisual Frame, SpriteVisual Glass, CompositionRoundedRectangleGeometry Shape, CompositionRectangleGeometry Turned, CompositionGeometricClip Corners);

    private (IntPtr, Int32Rect) _at;

    /// <summary>Several pieces of glass in one window, for the boxes.</summary>
    public void Place(IntPtr below, Int32Rect area, IReadOnlyList<Spot> spots)
    {
        if (_at != (below, area)) SetWindowPos(_window, below, area.X, area.Y, area.Width, area.Height, 0x0010 | 0x0040);
        _at = (below, area);
        _glass.Size = default;
        while (_pieces.Count < spots.Count)
        {
            var frame = _compositor.CreateContainerVisual();
            var glass = _compositor.CreateSpriteVisual();
            glass.Brush = _compositor.CreateHostBackdropBrush();
            var shape = _compositor.CreateRoundedRectangleGeometry();
            glass.Clip = _compositor.CreateGeometricClip(shape);
            var turned = _compositor.CreateRectangleGeometry();
            var corners = _compositor.CreateGeometricClip(turned);
            frame.Children.InsertAtTop(glass);
            _all.Children.InsertAtTop(frame);
            _pieces.Add(new(frame, glass, shape, turned, corners));
        }
        for (int i = 0; i < _pieces.Count; i++)
        {
            var piece = _pieces[i];
            piece.Frame.IsVisible = i < spots.Count;
            if (i >= spots.Count) continue;
            var (box, radius, cut, seen) = spots[i];
            piece.Frame.Opacity = (float)Math.Clamp(seen, 0, 1);
            float w = Math.Max(0, (float)box.Width - 1), h = Math.Max(0, (float)box.Height - 1);
            piece.Frame.Offset = new((float)box.X + 0.5f, (float)box.Y + 0.5f, 0);
            piece.Frame.Size = piece.Glass.Size = piece.Shape.Size = new(w, h);
            piece.Shape.CornerRadius = new(cut ? 0 : (float)radius);
            if (!cut) { piece.Frame.Clip = null; continue; }
            // A rectangle standing on its corner takes the four corners off.
            float half = (w + h) / (2 * MathF.Sqrt(2)), more = half - (float)radius / MathF.Sqrt(2), less = half - (float)radius * 0.45f / MathF.Sqrt(2);
            piece.Turned.Size = new(more * 2, less * 2);
            piece.Turned.Offset = new(w / 2 - more, h / 2 - less);
            piece.Corners.CenterPoint = new(w / 2, h / 2);
            piece.Corners.RotationAngleInDegrees = 45;
            piece.Frame.Clip = piece.Corners;
        }
    }

    public void Hide() => ShowWindow(_window, 0);

    public void Dispose()
    {
        CrashLog.Note("Glass removed");
#if DEBUG
        Alive--;
#endif
        _target.Dispose();
        _compositor.Dispose();
        DestroyWindow(_window);
    }

    [StructLayout(LayoutKind.Sequential)] private struct QueueOptions { public int Size, Thread, Apartment; }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktop { void CreateDesktopWindowTarget(IntPtr window, bool onTop, out IntPtr target); }

    [DllImport("CoreMessaging.dll", PreserveSig = false)] private static extern void CreateDispatcherQueueController(QueueOptions options, out IntPtr queue);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int which, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint more, string type, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr program, IntPtr data);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
}
