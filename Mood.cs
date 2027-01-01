using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// The background of the music page: soft spots in the cover's colours that drift around and melt
/// into each other. Only moves while it can be seen. Fills all the room it gets, so it has no edge that
/// an island of some other shape could reach past.
/// </summary>
public sealed class Mood : FrameworkElement
{
    // Calculated this small, and stretched when drawn. A blur has no details to lose.
    private const int W = 48, H = 27;

    private readonly WriteableBitmap _picture = new(W, H, 96, 96, PixelFormats.Bgr32, null);
    private readonly byte[] _pixels = new byte[W * H * 4];
    private readonly double[] _from = new double[CoverArt.Colors * 3], _now = new double[CoverArt.Colors * 3], _to = new double[CoverArt.Colors * 3];
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
    private double _time = 20, _change = 1;
    private long _last;

    /// <summary>The part where the spots drift: about the size of the music page.</summary>
    public Rect Home { get; set { if (field == value) return; field = value; Paint(); } }

    private readonly ImageBrush _fill;

    /// <summary>Drawn in this shape. Without one, it fills all its room.</summary>
    public Geometry? Shape { get; set { if (field == value) return; field = value; InvalidateVisual(); } }

    public Mood()
    {
        _fill = new(_picture) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute };
        RenderOptions.SetBitmapScalingMode(_fill, BitmapScalingMode.HighQuality);
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        _timer.Tick += (_, _) => Step();
    }

    /// <summary>Whether it is in view.</summary>
    public bool Moving
    {
        get => _timer.IsEnabled;
        set
        {
            if (_timer.IsEnabled == value) return;
            _last = Environment.TickCount64;
            // Light mode, or "Animation effects" is off in Windows settings: only a still picture.
            _timer.IsEnabled = value && LightMode.Moves;
            if (!_timer.IsEnabled) _change = 1;
            if (value) Paint();
        }
    }

    /// <summary>The new colours flow in if it is in view.</summary>
    public void Show(Color[] colors)
    {
        _now.CopyTo(_from, 0);
        for (int k = 0; k < CoverArt.Colors; k++) (_to[k * 3], _to[k * 3 + 1], _to[k * 3 + 2]) = (colors[k].B, colors[k].G, colors[k].R);
        _change = _timer.IsEnabled ? 0 : 1;
        Paint();
    }

    private void Step()
    {
        long now = Environment.TickCount64;
        double seconds = Math.Min(0.1, (now - _last) / 1000.0);
        _last = now;
        _time += seconds;
        _change = Math.Min(1, _change + seconds / 0.9);
        Paint();
    }

    private void Paint()
    {
        double part = _change * _change * (3 - 2 * _change);
        for (int i = 0; i < _now.Length; i++) _now[i] = _from[i] + (_to[i] - _from[i]) * part;

        // Each spot goes its own way around, at its own speed, so that the pattern does not repeat in sight.
        Span<double> x = stackalloc double[CoverArt.Colors], y = stackalloc double[CoverArt.Colors];
        for (int k = 0; k < CoverArt.Colors; k++)
        {
            double turn = k * Math.Tau / CoverArt.Colors;
            x[k] = 0.5 + 0.52 * Math.Sin(_time * (0.31 + 0.055 * k) + turn);
            y[k] = 0.5 + 0.55 * Math.Cos(_time * (0.43 - 0.045 * k) + turn * 2);
        }

        // The picture covers everything, and the spots are placed by the part in view.
        bool placed = Home.Width > 0 && Home.Height > 0 && ActualWidth > 0 && ActualHeight > 0;
        double wide = placed ? ActualWidth / Home.Width : 1, high = placed ? ActualHeight / Home.Height : 1;
        double left = placed ? -Home.X / Home.Width : 0, top = placed ? -Home.Y / Home.Height : 0;

        for (int py = 0, i = 0; py < H; py++)
        {
            for (int px = 0; px < W; px++, i += 4)
            {
                double b = 0, g = 0, r = 0, all = 0;
                for (int k = 0; k < CoverArt.Colors; k++)
                {
                    double dx = left + (px + 0.5) / W * wide - x[k], dy = (top + (py + 0.5) / H * high - y[k]) * 0.62;
                    double weight = 1 / (0.02 + dx * dx + dy * dy);
                    weight *= weight;
                    b += _now[k * 3] * weight;
                    g += _now[k * 3 + 1] * weight;
                    r += _now[k * 3 + 2] * weight;
                    all += weight;
                }
                _pixels[i] = (byte)(b / all);
                _pixels[i + 1] = (byte)(g / all);
                _pixels[i + 2] = (byte)(r / all);
            }
        }
        _picture.WritePixels(new(0, 0, W, H), _pixels, W * 4, 0);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo change)
    {
        base.OnRenderSizeChanged(change);
        Paint();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var room = new Rect(0, 0, ActualWidth, ActualHeight);
        if (Shape is null) { dc.DrawImage(_picture, room); return; }
        _fill.Viewport = room;
        dc.DrawGeometry(_fill, null, Shape);
    }
}
