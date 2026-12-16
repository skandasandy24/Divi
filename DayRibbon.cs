using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>
/// Days in a row: the middle one is big and the others shrink and fade away to both sides. Scroll
/// or drag to move through time, or click a day to bring it to the middle.
/// </summary>
public sealed class DayRibbon : FrameworkElement
{
    // For a day in the middle, one next to it, two away and so on. In between, it changes smoothly.
    private static readonly double[] Places = [0, 68, 112, 148, 178, 204], Sizes = [56, 30, 24, 19, 16, 13], Strengths = [1, 0.8, 0.55, 0.36, 0.2, 0];

    private static readonly FontFamily Family = new("Segoe UI Variable Display, Segoe UI");
    private static readonly Typeface Strong = new(Family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Plain = new(Family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Brush Orange = Frozen(Color.FromRgb(0xFF, 0xB3, 0x40));

    /// <summary>Days from <see cref="_first"/> that are in the middle.</summary>
    private readonly Spring _at = new(0, 0.32, 0.08);
    private DateTime _first = DateTime.Today;
    private TimeSpan _lastFrame;
    private bool _moving, _held, _dragged;
    private double _heldX, _heldAt;

    /// <summary>Another day is in the middle.</summary>
    public event Action? Changed;
    /// <summary>The big day in the middle was clicked.</summary>
    public event Action? MiddleClicked;

    public DateTime Today { get; private set; } = DateTime.Today;
    public DateTime Day => _first.AddDays(Math.Round(_at.Target));
    public bool InUse => _held;

    public DayRibbon() => Cursor = Cursors.Hand;

    /// <summary>Called regularly, so that a new day is noticed at midnight.</summary>
    public void SetToday(DateTime today)
    {
        if (today == Today) return;
        bool follow = Day == Today;
        Today = today;
        if (follow) GoTo(today);
        InvalidateVisual();
        Changed?.Invoke();
    }

    public void GoTo(DateTime day, bool smooth = true)
    {
        _at.Target = (day.Date - _first).TotalDays;
        if (!smooth) _at.Snap();
        Move();
        Changed?.Invoke();
    }

    // ---- Mouse --------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        GoTo(Day.AddDays(-Math.Sign(e.Delta)));
        e.Handled = true; // Not a page change.
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _held = CaptureMouse();
        _dragged = false;
        _heldX = e.GetPosition(this).X;
        _heldAt = _at.Target;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_held) return;
        double moved = e.GetPosition(this).X - _heldX;
        if (Math.Abs(moved) > 4) _dragged = true;
        if (!_dragged) return;
        _at.Target = _heldAt - moved / 46;
        Move();
        Changed?.Invoke();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_held) return;
        double x = e.GetPosition(this).X - ActualWidth / 2;
        bool click = !_dragged;
        ReleaseMouseCapture();
        int steps = Enumerable.Range(0, Places.Length - 1).MinBy(i => Math.Abs(Places[i] - Math.Abs(x)));
        if (click && steps == 0) MiddleClicked?.Invoke();
        else if (click) GoTo(Day.AddDays(Math.Sign(x) * steps));
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (!_held) return;
        _held = false;
        GoTo(Day);
    }

    // ---- Drawing ------------------------------------------------------------

    private void Move()
    {
        if (!SystemParameters.ClientAreaAnimation) _at.Snap();
        InvalidateVisual();
        if (_moving || _at.Value == _at.Target) return;
        _moving = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double seconds = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05);
        _lastFrame = now;
        _at.Advance(seconds, 0.002);
        InvalidateVisual();
        if (_at.Value != _at.Target) return;
        CompositionTarget.Rendering -= OnFrame;
        _moving = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        int nearest = (int)Math.Round(_at.Value);
        for (int n = nearest - 5; n <= nearest + 5; n++)
        {
            double off = n - _at.Value, away = Math.Abs(off), strength = Between(Strengths, away);
            if (strength < 0.01) continue;
            var day = _first.AddDays(n);
            double size = Between(Sizes, away), x = ActualWidth / 2 + Math.Sign(off) * Between(Places, away), line = ActualHeight * 0.6;
            bool today = day == Today;
            dc.PushOpacity(strength);
            Draw(day.Day.ToString(CultureInfo.InvariantCulture), Strong, size, Brushes.White, x, line);
            double label = 11 + 2 * Math.Max(0, 1 - away);
            Draw(day.ToString("ddd", CultureInfo.InvariantCulture), today || away < 0.5 ? Strong : Plain, label, today ? Orange : Brushes.White, x, line - size * 0.52 - label * 0.75);
            dc.Pop();
        }

        void Draw(string text, Typeface face, double size, Brush brush, double x, double y)
        {
            var words = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(words, new(x - words.Width / 2, y - words.Height / 2));
        }
    }

    private static double Between(double[] steps, double at)
    {
        int low = (int)at;
        return low >= steps.Length - 1 ? steps[^1] : steps[low] + (steps[low + 1] - steps[low]) * (at - low);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
