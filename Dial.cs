using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>
/// A round level with its number in the middle and an icon in the gap at the bottom. Turn it by
/// dragging along the ring, or scroll on it. The icon can be clicked too.
/// </summary>
public sealed class Dial : FrameworkElement
{
    /// <summary>The ring starts at the bottom left and goes three quarters of the way around, in degrees.</summary>
    private const double Start = 135, Sweep = 270, Ring = 9;

    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Pen Track = RoundPen(0x24), Full = RoundPen(0xFF), Faint = RoundPen(0x70);

    private bool _turning;

    /// <summary>The user moved it. Not raised when <see cref="Value"/> is set from code.</summary>
    public event Action<double>? Moved;
    public event Action? IconClicked;

    public string Icon { get; set { if (field != value) { field = value; InvalidateVisual(); } } } = "sun";
    /// <summary>Faded, with this word instead of the number.</summary>
    public string? Off { get; set { if (field != value) { field = value; InvalidateVisual(); } } }

    public double Value
    {
        get;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (Math.Abs(field - value) < 0.0005) return;
            field = value;
            InvalidateVisual();
        }
    }

    public Dial() => Cursor = Cursors.Hand;

    private Point Middle => new(ActualWidth / 2, ActualWidth / 2);
    private double Radius => (ActualWidth - Ring) / 2;
    private Point IconAt => new(Middle.X, Middle.Y + Radius * 0.88);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawEllipse(Brushes.Transparent, null, Middle, ActualWidth / 2, ActualWidth / 2);
        dc.DrawGeometry(null, Track, Arc(Middle, Radius, 1));
        if (Value > 0.002) dc.DrawGeometry(null, Off is null ? Full : Faint, Arc(Middle, Radius, Value));

        var words = new FormattedText(Off ?? Math.Round(Value * 100).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Face, Off is null ? ActualWidth * 0.26 : ActualWidth * 0.15, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(words, new(Middle.X - words.Width / 2, Middle.Y - words.Height / 2));

        const double size = 18;
        dc.PushTransform(new TranslateTransform(IconAt.X - size / 2, IconAt.Y - size / 2));
        dc.PushTransform(new ScaleTransform(size / Icons.Grid, size / Icons.Grid));
        dc.DrawGeometry(Brushes.White, null, Icons.Get(Icon));
        dc.Pop();
        dc.Pop();
    }

    internal static StreamGeometry Arc(Point middle, double radius, double part)
    {
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(On(0), false, false);
            g.ArcTo(On(part), new(radius, radius), 0, part * Sweep > 180, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        return arc;

        Point On(double at)
        {
            double angle = (Start + Sweep * at) * Math.PI / 180;
            return new(middle.X + radius * Math.Cos(angle), middle.Y + radius * Math.Sin(angle));
        }
    }

    // ---- Mouse --------------------------------------------------------------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        e.Handled = true;
        if ((p - IconAt).Length < 17) { IconClicked?.Invoke(); return; }
        // The middle is too close to the centre to say which way it should turn.
        if ((p - Middle).Length < Radius * 0.55) return;
        CaptureMouse();
        _turning = false;
        TurnTo(p);
        _turning = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) TurnTo(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Value += Math.Sign(e.Delta) * 0.04;
        Moved?.Invoke(Value);
        e.Handled = true; // Not a page change.
    }

    private void TurnTo(Point p)
    {
        double angle = Math.Atan2(p.Y - Middle.Y, p.X - Middle.X) * 180 / Math.PI;
        double along = ((angle - Start) % 360 + 360) % 360;
        // In the gap at the bottom, the nearer end counts.
        double to = along <= Sweep ? along / Sweep : along < (Sweep + 360) / 2 ? 1 : 0;
        // Pulling past an end must not jump from silent to full volume.
        if (_turning && Math.Abs(to - Value) > 0.5) return;
        Value = to;
        Moved?.Invoke(Value);
    }

    private static Pen RoundPen(byte alpha)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)), Ring) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
}
