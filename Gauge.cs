using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Divi;

/// <summary>A round level that only shows something: the ring, and a value in the middle.</summary>
public sealed class Gauge : FrameworkElement
{
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush Track = Frozen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

    /// <summary>0 to 1.</summary>
    public double Value { get; private set; }
    public string Text { get; private set; } = "";
    public Brush Ink { get; private set; } = Brushes.White;

    public void Show(double value, string text, Brush? ink = null)
    {
        value = Math.Clamp(double.IsNaN(value) ? 0 : value, 0, 1);
        ink ??= Brushes.White;
        if (Math.Abs(value - Value) < 0.0005 && text == Text && ink == Ink) return;
        (Value, Text, Ink) = (value, text, ink);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = ActualWidth, ring = size * 0.08;
        var middle = new Point(size / 2, size / 2);
        double radius = (size - ring) / 2;
        dc.DrawEllipse(Brushes.Transparent, null, middle, size / 2, size / 2); // So that pointing at it shows the tooltip.
        dc.DrawGeometry(null, Line(Track), Arc(middle, radius, 1));
        if (Value > 0.002) dc.DrawGeometry(null, Line(Ink), Arc(middle, radius, Value));

        var words = new FormattedText(Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size * 0.27, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // Long values like "1024" still have to fit between the ring's sides.
        double fit = Math.Min(1, (size - ring * 3.6) / Math.Max(1, words.Width));
        if (fit < 1) words.SetFontSize(size * 0.27 * fit);
        dc.DrawText(words, new(middle.X - words.Width / 2, middle.Y - words.Height / 2));

        Pen Line(Brush brush) => new(brush, ring) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    }

    /// <summary>The ring goes three quarters of the way around, from the bottom left, in degrees.</summary>
    private const double Sweep = 270;

    private static StreamGeometry Arc(Point middle, double radius, double part)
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
            double angle = (135 + Sweep * at) * Math.PI / 180;
            return new(middle.X + radius * Math.Cos(angle), middle.Y + radius * Math.Sin(angle));
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
