using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>All days of a month. A small lit line marks today and the day that is picked.</summary>
public sealed class MonthGrid : FrameworkElement
{
    private const double Heading = 20, Row = 34;

    private static readonly FontFamily Family = new("Segoe UI Variable Display, Segoe UI");
    private static readonly Typeface Strong = new(Family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Usual = new(Family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush WhiteLight = Light(Colors.White);
    private Brush Orange = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x40))), OrangeLight = Light(Color.FromRgb(0xFF, 0xB3, 0x40));
    /// <summary>The colour of today, orange unless told otherwise.</summary>
    public Color Accent { set { (Orange, OrangeLight) = (Frozen(new SolidColorBrush(value)), Light(value)); InvalidateVisual(); } }

    /// <summary>How far the new month still has to slide.</summary>
    private readonly Spring _slide = new(0, 0.3, 0);
    private TimeSpan _lastFrame;
    private bool _moving;
    private int _pointed = -1;

    /// <summary>A day was clicked.</summary>
    public event Action<DateTime>? Picked;
    /// <summary>Another month is showing.</summary>
    public event Action? Changed;

    /// <summary>The first day of the month.</summary>
    public DateTime Month { get; private set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime Today { get; private set; } = DateTime.Today;
    public DateTime Day { get; private set; } = DateTime.Today;
    public double TextScale { get; set { if (field == value) return; field = value; InvalidateVisual(); } } = 1;

    /// <summary>The Sunday that the first row starts with.</summary>
    private DateTime First => Month.AddDays(-(int)Month.DayOfWeek);
    public int Rows => ((int)Month.DayOfWeek + DateTime.DaysInMonth(Month.Year, Month.Month) + 6) / 7;

    public static double HeightOf(int rows, double text) => (Heading + Row * rows) * (1 + (text - 1) * 0.6);
    private double Stretch => 1 + (TextScale - 1) * 0.6;

    public MonthGrid() => Cursor = Cursors.Hand;

    public void Open(DateTime day, DateTime today)
    {
        (Day, Today, _pointed) = (day.Date, today.Date, -1);
        _slide.SnapTo(0);
        Month = new(day.Year, day.Month, 1);
        InvalidateVisual();
        Changed?.Invoke();
    }

    public void GoTo(DateTime day)
    {
        var month = new DateTime(day.Year, day.Month, 1);
        if (month == Month) return;
        int direction = month > Month ? 1 : -1;
        (Month, _pointed) = (month, -1);
        _slide.SnapTo(SystemParameters.ClientAreaAnimation ? 46 * direction : 0);
        _slide.Target = 0;
        InvalidateVisual();
        if (!_moving && _slide.Value != 0)
        {
            _moving = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
        Changed?.Invoke();
    }

    /// <summary>Months on or back. Stays within the years that the calendar knows.</summary>
    public void Turn(int months)
    {
        if (Month.Year + months / 12.0 is > 2 and < 9998) GoTo(Month.AddMonths(months));
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        _slide.Advance(_lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05), 0.1);
        _lastFrame = now;
        InvalidateVisual();
        if (_slide.Value != 0 && IsVisible) return;
        _slide.SnapTo(0);
        CompositionTarget.Rendering -= OnFrame;
        _moving = false;
    }

    // ---- Mouse --------------------------------------------------------------

    /// <returns>Which place it is, counted from the first row's Sunday, or -1.</returns>
    private int PlaceAt(Point p)
    {
        double y = p.Y - Heading * Stretch;
        int column = (int)(p.X / (ActualWidth / 7)), row = (int)(y / (Row * Stretch));
        return y < 0 || p.X < 0 || column > 6 || row >= Rows ? -1 : row * 7 + column;
    }

    protected override void OnMouseMove(MouseEventArgs e) => PointAt(PlaceAt(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => PointAt(-1);

    private void PointAt(int place)
    {
        if (place == _pointed) return;
        _pointed = place;
        Cursor = place < 0 ? null : Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        ClickAt(e.GetPosition(this));
    }

    internal void ClickAt(Point p)
    {
        if (PlaceAt(p) is >= 0 and var place) Picked?.Invoke(First.AddDays(place));
    }

    internal Point PlaceOf(DateTime day)
    {
        int place = (day.Date - First).Days;
        return new((place % 7 + 0.5) * ActualWidth / 7, (Heading + (place / 7 + 0.5) * Row) * Stretch);
    }

    // ---- Drawing ------------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        double dots = VisualTreeHelper.GetDpi(this).PixelsPerDip, column = ActualWidth / 7;
        for (int i = 0; i < 7; i++)
        {
            bool now = (int)Today.DayOfWeek == i && Today.Year == Month.Year && Today.Month == Month.Month;
            dc.PushOpacity(now ? 1 : 0.5);
            Draw(CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedDayNames[i], Usual, 11, now ? Orange : Brushes.White, (i + 0.5) * column, Heading * Stretch / 2 - 2);
            dc.Pop();
        }

        dc.PushOpacity(1 - Math.Min(1, Math.Abs(_slide.Value) / 50));
        dc.PushTransform(new TranslateTransform(_slide.Value, 0));
        for (int place = 0; place < Rows * 7; place++)
        {
            var day = First.AddDays(place);
            var at = PlaceOf(day);
            bool today = day == Today, picked = day == Day, other = day.Month != Month.Month;
            bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if (today || picked)
            {
                // The light lies under the number, brightest at the line.
                var line = new Point(at.X, at.Y + 12 * Stretch);
                dc.DrawEllipse(today ? OrangeLight : WhiteLight, null, line, 24 * Stretch, 13 * Stretch);
                dc.DrawRoundedRectangle(today ? Orange : Brushes.White, null, new(line.X - 10 * Stretch, line.Y - 1.5, 20 * Stretch, 3), 1.5, 1.5);
            }
            dc.PushOpacity(today || picked || place == _pointed ? 1 : other ? 0.24 : weekend ? 0.52 : 1);
            Draw(day.Day.ToString(CultureInfo.InvariantCulture), today || picked ? Strong : Usual, place == _pointed ? 17 : 15.5, today ? Orange : Brushes.White, at.X, at.Y - (today || picked ? 1.5 : 0));
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();

        void Draw(string text, Typeface face, double size, Brush brush, double x, double y)
        {
            var words = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size * TextScale, brush, dots);
            dc.DrawText(words, new(x - words.Width / 2, y - words.Height / 2));
        }
    }

    private static Brush Light(Color color)
    {
        var light = new RadialGradientBrush();
        foreach (var (at, alpha) in new[] { (0.0, 0xA0), (0.35, 0x58), (0.7, 0x18), (1.0, 0) }) light.GradientStops.Add(new(Color.FromArgb((byte)alpha, color.R, color.G, color.B), at));
        return Frozen(light);
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
