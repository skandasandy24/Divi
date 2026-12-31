using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Divi;

/// <summary>
/// How far the song is. Drag it to any place, or click there: the song jumps when the mouse lets go, not on the way,
/// because players stutter when they are asked again and again. Works in windows that never take focus.
/// </summary>
public sealed class SongBar : FrameworkElement
{
    private static readonly Brush Track = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    /// <summary>The round handle, from 0 (gone) to 1. It comes with the mouse.</summary>
    private static readonly DependencyProperty HandleProperty = DependencyProperty.Register("Handle", typeof(double), typeof(SongBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Thickness { get; set; } = 6;

    /// <summary>Held by the mouse, or on its way to the chosen place.</summary>
    public bool Held { get; private set; }

    /// <summary>It was moved or let go: the times beside it have to follow.</summary>
    public event Action? Moved;

    private MediaService? _media;
    private (string?, string?) _song;
    private double _part;

    public SongBar() => Cursor = Cursors.Hand;

    /// <summary>Shows where the song is. While the bar is held, that is where the mouse is.</summary>
    /// <returns>The time to show beside it.</returns>
    public TimeSpan Follow(MediaService media)
    {
        _media = media;
        if (Held && Song != _song) LetGo(); // Another song began: the place was meant for the one before.
        var length = media.Duration;
        if (!Held) Show(length > TimeSpan.Zero ? media.Position / length : 0);
        return Held ? length * _part : media.Position;
    }

    private (string?, string?) Song => (_media?.Track?.Title, _media?.Track?.Artist);

    private void Show(double part)
    {
        part = Math.Clamp(part, 0, 1);
        if (Math.Abs(part - _part) * ActualWidth < 0.05) return;
        _part = part;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Also makes the space around the thin bar clickable.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double round = Thickness / 2, middle = ActualHeight / 2, filled = ActualWidth * _part;
        var full = new Rect(0, middle - round, ActualWidth, Thickness);
        dc.DrawRoundedRectangle(Track, null, full, round, round);
        // Cut out of the full shape, so the first seconds keep the rounded end.
        dc.PushClip(new RectangleGeometry(full, round, round));
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(0, full.Y, filled, Thickness), Math.Min(round, filled / 2), Math.Min(round, filled / 2));
        dc.Pop();
        double handle = (double)GetValue(HandleProperty), size = Thickness * 1.15 * handle;
        if (handle > 0.01) dc.DrawEllipse(Brushes.White, null, new Point(Math.Clamp(filled, Math.Min(size, ActualWidth / 2), Math.Max(ActualWidth - size, ActualWidth / 2)), middle), size, size);
    }

    protected override void OnMouseEnter(MouseEventArgs e) => ShowHandle();
    protected override void OnMouseLeave(MouseEventArgs e) => ShowHandle();

    private void ShowHandle() => BeginAnimation(HandleProperty, new DoubleAnimation(IsMouseOver || IsMouseCaptured ? 1 : 0, TimeSpan.FromMilliseconds(120)));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Held || _media is not { } media || media.Duration <= TimeSpan.Zero || ActualWidth <= 0 || !CaptureMouse()) return;
        Held = true;
        _song = Song;
        MoveTo(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Held && IsMouseCaptured) MoveTo(e);
    }

    private void MoveTo(MouseEventArgs e)
    {
        Show(e.GetPosition(this).X / ActualWidth);
        Moved?.Invoke();
    }

    protected override async void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Held || !IsMouseCaptured || _media is not { } media) return;
        e.Handled = true;
        MoveTo(e); // Notices another song as well, and lets go then.
        if (!Held) return;
        _jumping = true;
        ReleaseMouseCapture();
        // Held until the player has answered, so the bar doesn't jump back for a moment.
        try { await media.Seek(media.Duration * _part); }
        finally { _jumping = false; LetGo(); }
    }

    private bool _jumping;

    /// <summary>The mouse was taken away, by a game or a closing island: the song stays where it is.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (!_jumping) LetGo();
        ShowHandle();
    }

    /// <summary>Not while it is held: the wheel would turn the page under the mouse.</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e) => e.Handled = Held;

    private void LetGo()
    {
        if (!Held) return;
        Held = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Moved?.Invoke();
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

#if DEBUG
    internal double PartNow => _part;
    internal double HandleNow => (double)GetValue(HandleProperty);
#endif
}
