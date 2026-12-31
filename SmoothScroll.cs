using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Divi;

/// <summary>Lets a list glide to where the wheel sends it instead of jumping, and fade out where it goes on.</summary>
internal sealed class SmoothScroll
{
    private const double Fade = 26;

    private readonly ScrollViewer _view;
    private readonly GradientStop _top = new(Colors.Black, 0), _bottom = new(Colors.Black, 1);
    private readonly GradientStop _topEnd = new(Colors.Black, 0), _bottomStart = new(Colors.Black, 1);
    private readonly LinearGradientBrush _mask;
    private double _target;
    private long _last, _wheelAt;
    private bool _moving;

    /// <summary>Turned up while already at the top, after a pause. The whole turn of the wheel that got there doesn't count.</summary>
    public Action? PastTop { get; set; }

    public SmoothScroll(ScrollViewer view)
    {
        _view = view;
        _mask = new() { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), GradientStops = { _top, _topEnd, _bottomStart, _bottom } };
        view.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            long now = Environment.TickCount64;
            bool fresh = now - _wheelAt > 350;
            _wheelAt = now;
            if (e.Delta > 0 && fresh && _view.VerticalOffset < 1 && PastTop is { } past) { past(); return; }
            _target = Math.Clamp((_moving ? _target : _view.VerticalOffset) - e.Delta * 0.8, 0, _view.ScrollableHeight);
            Start();
        };
        view.ScrollChanged += (_, _) => Shade();
        view.SizeChanged += (_, _) => Shade();
        view.Unloaded += (_, _) => Stop();
    }

    private void Start()
    {
        if (_moving || Math.Abs(_target - _view.VerticalOffset) < 0.5) return;
        _moving = true;
        _last = System.Diagnostics.Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_moving) return;
        _moving = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double passed = Math.Min(0.05, (now - _last) / (double)System.Diagnostics.Stopwatch.Frequency);
        _last = now;
        _target = Math.Clamp(_target, 0, _view.ScrollableHeight);
        double at = _view.VerticalOffset, left = _target - at;
        // Quick at first, then slower and slower, equally on every screen.
        if (Math.Abs(left) < 0.6) { _view.ScrollToVerticalOffset(_target); Stop(); return; }
        double step = left * (1 - Math.Exp(-passed / 0.075));
        if (Math.Abs(step) < 0.4) step = 0.4 * Math.Sign(left);
        _view.ScrollToVerticalOffset(at + step);
    }

    /// <summary>Only at the end where there is more, and the more there is, the stronger.</summary>
    private void Shade()
    {
        double high = _view.ActualHeight, above = _view.VerticalOffset, below = _view.ScrollableHeight - above;
        if (high < Fade * 2 || _view.ScrollableHeight < 1) { _view.OpacityMask = null; return; }
        _mask.EndPoint = new(0, high);
        static Color Seen(double hidden) => Color.FromArgb((byte)(255 * (1 - Math.Clamp(hidden / Fade, 0, 1))), 0, 0, 0);
        (_top.Color, _bottom.Color) = (Seen(above), Seen(below));
        (_topEnd.Offset, _bottomStart.Offset) = (Fade / high, 1 - Fade / high);
        _view.OpacityMask = _mask;
    }
}

/// <summary>A part that slides open and shut.</summary>
internal sealed class Fold : Decorator
{
    public static readonly DependencyProperty OpenProperty = DependencyProperty.Register(nameof(Open), typeof(double), typeof(Fold),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    /// <summary>0 is shut, 1 is open.</summary>
    public double Open { get => (double)GetValue(OpenProperty); set => SetValue(OpenProperty, value); }

    public Fold() => ClipToBounds = true;

    protected override Size MeasureOverride(Size room)
    {
        Child?.Measure(new(room.Width, double.PositiveInfinity));
        return new(Child?.DesiredSize.Width ?? 0, (Child?.DesiredSize.Height ?? 0) * Math.Clamp(Open, 0, 1));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new(0, 0, size.Width, Child.DesiredSize.Height));
        return size;
    }

    public void Slide(bool open, bool now)
    {
        if (open) Visibility = Visibility.Visible;
        if (now)
        {
            BeginAnimation(OpenProperty, null);
            Open = open ? 1 : 0;
            if (!open) Visibility = Visibility.Collapsed;
            return;
        }
        var move = new System.Windows.Media.Animation.DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(open ? 260 : 190)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
        move.Completed += (_, _) => { if (Open < 0.001) Visibility = Visibility.Collapsed; };
        BeginAnimation(OpenProperty, move);
    }
}
