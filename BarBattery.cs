using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Divi;

/// <summary>How the battery looks on the taskbar. The user picked these five from six drawings.</summary>
public enum BatteryStyle { Outside, Inside, Ring, RingNumber, Pill }

/// <summary>
/// The battery on the taskbar, right of the sound, in one of five styles. Green while charging,
/// red at 20% or less, and in the colour styles yellow up to half.
/// </summary>
internal sealed class BarBattery : FrameworkElement
{
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Track = Frozen(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Green = Frozen(Color.FromRgb(0x34, 0xD1, 0x58));
    private static readonly Brush Yellow = Frozen(Color.FromRgb(0xFF, 0xD6, 0x0A));
    private static readonly Brush Red = Frozen(Color.FromRgb(0xFF, 0x5A, 0x52));
    private static readonly Pen Shade = MakeShade();
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Semi = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private BatteryStyle _style;
    private int _percent = 100;
    private bool _charging;

    public BarBattery(BatteryStyle style)
    {
        _style = style;
        SnapsToDevicePixels = true;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    public BatteryStyle Kind
    {
        get => _style;
        set { _style = value; InvalidateMeasure(); InvalidateVisual(); }
    }

    public void Show(int percent, bool charging)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (percent == _percent && charging == _charging) return;
        bool wider = percent.ToString(CultureInfo.InvariantCulture).Length != _percent.ToString(CultureInfo.InvariantCulture).Length || charging != _charging;
        (_percent, _charging) = (percent, charging);
        if (wider) InvalidateMeasure();
        InvalidateVisual();
    }

    private Brush Plain => _charging ? Green : _percent <= 20 ? Red : Brushes.White;
    private Brush Coloured => _charging ? Green : _percent <= 20 ? Red : _percent <= 50 ? Yellow : Green;

    protected override Size MeasureOverride(Size room) => _style switch
    {
        BatteryStyle.Outside => new(27 + (_charging ? 13 : 5) + Words($"{_percent}%", Semi, 13, Brushes.White).Width, 18),
        BatteryStyle.Inside => new(38, 18),
        BatteryStyle.Ring => new(24, 24),
        BatteryStyle.RingNumber => new(30, 30),
        _ => new(_charging ? 48 : 44, 20),
    };

    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight;
        switch (_style)
        {
            case BatteryStyle.Outside:
            {
                double top = (h - 13) / 2;
                Shell(dc, new(0, top, 27, 13), Plain);
                double x = 32;
                if (_charging) { Bolt(dc, new(x - 1, (h - 13) / 2, 9, 13), Green, null); x += 8; }
                var words = Words($"{_percent}%", Semi, 13, Brushes.White);
                dc.DrawText(words, new(x, (h - words.Height) / 2));
                break;
            }
            case BatteryStyle.Inside:
            {
                Shell(dc, new(0, 0, 38, 18), Coloured);
                var words = Words(_percent.ToString(CultureInfo.InvariantCulture), Bold, 11, Brushes.White);
                double body = 34, x = (body - words.Width) / 2;
                if (_charging)
                {
                    double width = 7 + 1.5 + words.Width;
                    x = (body - width) / 2;
                    Bolt(dc, new(x, 4.5, 7, 9), Brushes.White, Shade);
                    x += 8.5;
                }
                Outlined(dc, words, new(x, (18 - words.Height) / 2));
                break;
            }
            case BatteryStyle.Ring:
                Ring(dc, 12, 8.5, 3);
                if (_charging) Bolt(dc, new(8, 7, 8, 10), Green, null);
                break;
            case BatteryStyle.RingNumber:
            {
                Ring(dc, 15, 11.5, 2.6);
                var words = Words(_percent.ToString(CultureInfo.InvariantCulture), Bold, 10.5, Brushes.White);
                dc.DrawText(words, new(15 - words.Width / 2, 15 - words.Height / 2));
                break;
            }
            default:
            {
                double width = ActualWidth;
                var pill = new RectangleGeometry(new(0, 0, width, 20), 10, 10);
                dc.PushClip(pill);
                dc.DrawRectangle(Track, null, new(0, 0, width, 20));
                dc.PushOpacity(0.92);
                dc.DrawRectangle(Coloured, null, new(0, 0, width * _percent / 100.0, 20));
                dc.Pop();
                dc.Pop();
                var words = Words($"{_percent}%", Bold, 11.5, Brushes.White);
                double x = (width - words.Width) / 2;
                if (_charging)
                {
                    double all = 7 + 1.5 + words.Width;
                    x = (width - all) / 2;
                    Bolt(dc, new(x, 5.5, 7, 9), Brushes.White, Shade);
                    x += 8.5;
                }
                Outlined(dc, words, new(x, (20 - words.Height) / 2));
                break;
            }
        }
    }

    /// <summary>A battery outline with a cap, filled to the level.</summary>
    private void Shell(DrawingContext dc, Rect box, Brush fill)
    {
        double line = 1.5, body = box.Width - 4, round = box.Height * 0.3, gap = 2.6;
        dc.DrawRoundedRectangle(null, new Pen(Edge, line), new(box.X + line / 2, box.Y + line / 2, body - line, box.Height - line), round, round);
        dc.DrawRoundedRectangle(Edge, null, new(box.X + body + 0.6, box.Y + box.Height * 0.32, 2.4, box.Height * 0.36), 1, 1);
        var inside = new Rect(box.X + gap, box.Y + gap, body - gap * 2, box.Height - gap * 2);
        double inner = Math.Max(1, round - 2);
        dc.PushClip(new RectangleGeometry(inside, inner, inner));
        dc.DrawRectangle(fill, null, new(inside.X, inside.Y, Math.Max(inside.Width * _percent / 100.0, 2), inside.Height));
        dc.Pop();
    }

    /// <summary>A ring that fills clockwise from the top.</summary>
    private void Ring(DrawingContext dc, double middle, double radius, double thick)
    {
        dc.DrawEllipse(null, new Pen(Track, thick), new(middle, middle), radius, radius);
        double part = _percent / 100.0;
        var pen = new Pen(Coloured, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (part >= 0.999) { dc.DrawEllipse(null, pen, new(middle, middle), radius, radius); return; }
        double angle = Math.Max(part, 0.01) * 2 * Math.PI;
        var start = new Point(middle, middle - radius);
        var end = new Point(middle + radius * Math.Sin(angle), middle - radius * Math.Cos(angle));
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(start, false, false);
            g.ArcTo(end, new(radius, radius), 0, angle > Math.PI, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);
    }

    private static void Bolt(DrawingContext dc, Rect box, Brush fill, Pen? outline)
    {
        var bolt = new StreamGeometry();
        using (var g = bolt.Open())
        {
            // Drawn on a 10 by 14 grid.
            Point P(double x, double y) => new(box.X + x / 10 * box.Width, box.Y + y / 14 * box.Height);
            g.BeginFigure(P(6, 0), true, true);
            g.PolyLineTo([P(0, 8), P(4.5, 8), P(3.5, 14), P(10, 5.5), P(5.5, 5.5)], true, true);
        }
        bolt.Freeze();
        if (outline is not null) dc.DrawGeometry(null, outline, bolt);
        dc.DrawGeometry(fill, null, bolt);
    }

    /// <summary>White words with a dark rim, readable on every colour.</summary>
    private static void Outlined(DrawingContext dc, FormattedText words, Point at)
    {
        var shape = words.BuildGeometry(at);
        dc.DrawGeometry(null, Shade, shape);
        dc.DrawGeometry(Brushes.White, null, shape);
    }

    private FormattedText Words(string text, Typeface face, double size, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Pen MakeShade()
    {
        var pen = new Pen(Frozen(Color.FromArgb(0x8C, 0, 0, 0)), 2.2) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
