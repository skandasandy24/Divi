using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>
/// Lyrics that glide upwards: the line that is sung is large, the ones around it fade. Click a line
/// to go there. Lyrics without times stand still and are scrolled with the wheel.
/// </summary>
public sealed class LyricsView : FrameworkElement
{
    private const double Size = 15.5, Larger = 1.3;
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private readonly Spring _at = new(0, 0.5, 0);
    private readonly List<(int Line, Rect Box)> _places = [];
    private IReadOnlyList<LyricLine> _lines = [];
    private FormattedText[] _words = [];
    private bool _timed, _moving;
    private double _madeFor;
    private TimeSpan _lastFrame;

    /// <summary>A line was clicked: when it is sung.</summary>
    public event Action<TimeSpan>? Picked;

    public double TextScale { get; set { if (field == value) return; field = value; _madeFor = 0; InvalidateVisual(); } } = 1;

    /// <summary>Room between lines, before <see cref="TextScale"/>.</summary>
    public double LineGap { get; set; } = 5;

    public LyricsView()
    {
        ClipToBounds = true;
        var edges = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        foreach (var (at, alpha) in new[] { (0.0, 0), (0.14, 255), (0.86, 255), (1.0, 0) }) edges.GradientStops.Add(new(Color.FromArgb((byte)alpha, 0, 0, 0), at));
        edges.Freeze();
        OpacityMask = edges;
    }

    internal double EnglishPart => Romanize.EnglishPart(string.Concat(_lines.Select(l => l.Text)));

    public void Show(IReadOnlyList<LyricLine> lines, bool timed)
    {
        (_lines, _timed, _madeFor) = (lines, timed, 0);
        // Without times the first lines fill the view.
        _at.SnapTo(_timed ? 0 : Math.Min(2, _lines.Count - 1));
        InvalidateVisual();
    }

    /// <param name="now">Where the song is.</param>
    /// <param name="jump">Straight there, without gliding.</param>
    public void Follow(TimeSpan now, bool jump = false)
    {
        if (!_timed || _lines.Count == 0) return;
        int line = 0;
        while (line + 1 < _lines.Count && _lines[line + 1].At <= now) line++;
        GoTo(line, jump || Math.Abs(line - _at.Value) > 6);
    }

    private void GoTo(double line, bool jump)
    {
        if (_at.Target == line && !jump) return;
        _at.Target = line;
        if (jump || !SystemParameters.ClientAreaAnimation)
        {
            _at.Snap();
            InvalidateVisual();
        }
        else if (!_moving)
        {
            _moving = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        _at.Advance(_lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05), 0.004);
        _lastFrame = now;
        InvalidateVisual();
        if (!_at.Settled && IsVisible) return;
        CompositionTarget.Rendering -= OnFrame;
        _moving = false;
        _at.Snap();
    }

    private void MakeWords()
    {
        _madeFor = ActualWidth;
        double dots = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _words = [.. _lines.Select(line => new FormattedText(line.Text == "" ? "♪" : line.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Size * TextScale, Brushes.White, dots)
        {
            // Wrapped for the large size, so that a line doesn't break differently while it grows.
            MaxTextWidth = Math.Max(40, ActualWidth / (_timed ? Larger : 1)), MaxLineCount = 3, Trimming = TextTrimming.WordEllipsis,
        })];
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize)); // So that the gaps between lines can be clicked and scrolled.
        _places.Clear();
        if (_lines.Count == 0 || ActualWidth < 1) return;
        if (_madeFor != ActualWidth) MakeWords();

        double at = Math.Clamp(_at.Value, 0, _lines.Count - 1), gap = LineGap * TextScale;
        int low = (int)at, from = Math.Max(0, low - 4), to = Math.Min(_lines.Count - 1, low + 5);
        double top = 0, lowMiddle = 0, highMiddle = 0;
        var tops = new double[to - from + 1];
        for (int i = from; i <= to; i++)
        {
            double height = _words[i].Height * Grown(i);
            tops[i - from] = top;
            if (i == low) lowMiddle = highMiddle = top + height / 2;
            if (i == low + 1) highMiddle = top + height / 2;
            top += height + gap;
        }
        double shift = ActualHeight / 2 - (lowMiddle + (highMiddle - lowMiddle) * (at - low));

        for (int i = from; i <= to; i++)
        {
            double size = Grown(i), y = tops[i - from] + shift, height = _words[i].Height * size;
            if (y > ActualHeight || y + height < 0) continue;
            _places.Add((i, new(0, y - gap / 2, ActualWidth, height + gap)));
            double away = Math.Abs(i - at);
            dc.PushOpacity(!_timed ? 0.92 : away < 1 ? 1 - 0.5 * away : Math.Max(0.14, 0.5 - 0.24 * (away - 1)));
            dc.PushTransform(new MatrixTransform(size, 0, 0, size, 0, y));
            dc.DrawText(_words[i], new(0, 0));
            dc.Pop();
            dc.Pop();
        }

        double Grown(int line) => _timed ? 1 + (Larger - 1) * Math.Max(0, 1 - Math.Abs(line - at)) : 1;
    }

    // ---- Mouse --------------------------------------------------------------

    private int LineAt(Point p)
    {
        foreach (var (line, box) in _places) if (box.Contains(p)) return line;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) => Cursor = _timed && LineAt(e.GetPosition(this)) >= 0 ? Cursors.Hand : null;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        ClickAt(e.GetPosition(this));
    }

    internal void ClickAt(Point place)
    {
        if (_timed && LineAt(place) is >= 0 and var line) Picked?.Invoke(_lines[line].At);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_timed || _lines.Count == 0) return; // The wheel turns pages, as everywhere.
        e.Handled = true;
        int first = Math.Min(2, _lines.Count - 1);
        GoTo(Math.Clamp(_at.Target - Math.Sign(e.Delta) * 2, first, Math.Max(_lines.Count - 3, first)), false);
    }
}
