using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>Turns a height into the corner radius that gives fully round ends.</summary>
public sealed class RoundEnds : IValueConverter
{
    public static RoundEnds Converter { get; } = new();
    public object Convert(object value, Type type, object parameter, CultureInfo culture) => new CornerRadius((double)value / 2);
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A rounded level that can be dragged or scrolled. Works in windows that never take focus.</summary>
public sealed class LevelBar : FrameworkElement
{
    private static readonly Brush Track = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    public Orientation Orientation { get; set; }
    public double Thickness { get; set; } = 6;

    /// <summary>The user moved it. Not raised when <see cref="Value"/> is set from code.</summary>
    public event Action<double>? Moved;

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

    public LevelBar() => Cursor = Cursors.Hand;

    protected override void OnRender(DrawingContext dc)
    {
        // Also makes the space around the thin bar clickable.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        bool across = Orientation == Orientation.Horizontal;
        double length = across ? ActualWidth : ActualHeight, side = across ? ActualHeight : ActualWidth;
        double at = (side - Thickness) / 2, round = Thickness / 2, filled = length * Value;
        Rect full = across ? new(0, at, length, Thickness) : new(at, 0, Thickness, length);
        dc.DrawRoundedRectangle(Track, null, full, round, round);
        if (filled < 1) return;

        // Cut out of the full shape, so low levels keep the rounded end.
        dc.PushClip(new RectangleGeometry(full, round, round));
        dc.DrawRoundedRectangle(Brushes.White, null,
            across ? new(0, at, filled, Thickness) : new(at, length - filled, Thickness, filled), Math.Min(round, 3), Math.Min(round, 3));
        dc.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        CaptureMouse();
        MoveTo(e);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) MoveTo(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Value += Math.Sign(e.Delta) * 0.04;
        Moved?.Invoke(Value);
        e.Handled = true;
    }

    private void MoveTo(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        Value = Orientation == Orientation.Horizontal ? p.X / ActualWidth : 1 - p.Y / ActualHeight;
        Moved?.Invoke(Value);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
