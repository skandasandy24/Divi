using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>
/// A time as four rolling digits, minutes and seconds, like the iPhone's picker. Click it and type:
/// the digits fill in from the right. Each digit can also be scrolled or dragged.
/// </summary>
public sealed class TimeWheel : FrameworkElement
{
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(TimeWheel), new FrameworkPropertyMetadata(32.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private const int Count = 4;
    /// <summary>Angle between two digits on the drum, in radians.</summary>
    private const double Turn = 0.62;

    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Band = Frozen(0x1C), BandTyping = Frozen(0x3A);

    /// <summary>Where each drum has turned to. The digit shown is this, modulo 10.</summary>
    private readonly Spring[] _drums = [new(0, 0.36, 0.14), new(0, 0.36, 0.14), new(0, 0.36, 0.14), new(0, 0.36, 0.14)];
    private TimeSpan _lastFrame;
    private bool _rolling, _dragged;
    private int _held = -1;
    private double _heldY, _heldAt;

    public event Action? Changed;
    /// <summary>It was clicked and needs the keyboard.</summary>
    public event Action? TypingWanted;
    public event Action? TypingEnded;
    /// <summary>Enter was pressed.</summary>
    public event Action? Accepted;

    public bool Typing { get; private set; }
    public bool InUse => Typing || _held >= 0;

    public TimeWheel()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        ClipToBounds = true;
    }

    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    public TimeSpan Time => new(0, Digit(0) * 10 + Digit(1), Digit(2) * 10 + Digit(3));

    private double Cell => FontSize * 0.7;
    private double Colon => FontSize * 0.42;
    private double Row => FontSize * 1.12;
    private double Middle(int i) => (ActualWidth - Cell * Count - Colon) / 2 + Cell * (i + 0.5) + (i >= 2 ? Colon : 0);

    private int Digit(int i) => (((int)Math.Round(_drums[i].Target) % 10) + 10) % 10;

    /// <summary>The new digit arrives on the right and the others move one place left.</summary>
    internal void Type(int digit)
    {
        if (Digit(0) != 0) return; // Full.
        SetDigits(Digit(1), Digit(2), Digit(3), digit);
    }

    private void SetDigits(params int[] digits)
    {
        for (int i = 0; i < Count; i++)
        {
            // Roll whichever way round is shorter.
            int turn = (digits[i] - Digit(i) + 10) % 10;
            _drums[i].Target = Math.Round(_drums[i].Target) + (turn > 5 ? turn - 10 : turn);
        }
        Roll();
        Changed?.Invoke();
    }

    // ---- Keyboard -----------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Typing || (Keyboard.Modifiers & ~ModifierKeys.Shift) != 0) return;
        if (e.Key is >= Key.D0 and <= Key.D9) Type(e.Key - Key.D0);
        else if (e.Key is >= Key.NumPad0 and <= Key.NumPad9) Type(e.Key - Key.NumPad0);
        else if (e.Key == Key.Back) SetDigits(0, Digit(0), Digit(1), Digit(2));
        else if (e.Key == Key.Delete) SetDigits(0, 0, 0, 0);
        else if (e.Key == Key.Enter) Accepted?.Invoke();
        else if (e.Key == Key.Escape) StopTyping();
        else return;
        e.Handled = true;
    }

    internal void StartTyping()
    {
        if (Typing) return;
        Typing = true;
        SetDigits(0, 0, 0, 0);
        InvalidateVisual();
        TypingWanted?.Invoke();
    }

    public void StopTyping()
    {
        if (!Typing) return;
        Typing = false;
        InvalidateVisual();
        TypingEnded?.Invoke();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => StopTyping();

    // ---- Mouse --------------------------------------------------------------

    private int DigitAt(double x) => Enumerable.Range(0, Count).MinBy(i => Math.Abs(Middle(i) - x));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        _held = DigitAt(p.X);
        _heldY = p.Y;
        _heldAt = _drums[_held].Target;
        _dragged = false;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_held < 0) return;
        double moved = e.GetPosition(this).Y - _heldY;
        if (Math.Abs(moved) > 4) _dragged = true;
        if (!_dragged) return;
        _drums[_held].Target = _heldAt - moved / Row;
        Roll();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_held < 0) return;
        ReleaseMouseCapture();
        if (!_dragged) StartTyping();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_held < 0) return;
        _drums[_held].Target = Math.Round(_drums[_held].Target);
        _held = -1;
        Roll();
        Changed?.Invoke();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var drum = _drums[DigitAt(e.GetPosition(this).X)];
        drum.Target = Math.Round(drum.Target) - Math.Sign(e.Delta);
        Roll();
        Changed?.Invoke();
        e.Handled = true; // Not a page change.
    }

    // ---- Drawing ------------------------------------------------------------

    private void Roll()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            foreach (var drum in _drums) drum.Snap();
            InvalidateVisual();
            return;
        }
        if (_rolling) return;
        _rolling = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double seconds = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05);
        _lastFrame = now;
        bool done = true;
        foreach (var drum in _drums)
        {
            // One unit is a whole digit here, so it has to come much closer than the island's springs.
            drum.Advance(seconds, 0.002);
            done &= drum.Value == drum.Target;
        }
        InvalidateVisual();
        if (!done) return;
        CompositionTarget.Rendering -= OnFrame;
        _rolling = false;
    }

    protected override Size MeasureOverride(Size available) => new(Cell * Count + Colon + 12, Math.Ceiling(Row * 2.9));

    protected override void OnRender(DrawingContext dc)
    {
        double middle = ActualHeight / 2, drumSize = Row / Math.Sin(Turn);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(Typing ? BandTyping : Band, null, new Rect(0, middle - Row * 0.56, ActualWidth, Row * 1.12), 11, 11);

        for (int i = 0; i < Count; i++)
        {
            double at = _drums[i].Value;
            int nearest = (int)Math.Round(at);
            for (int n = nearest - 2; n <= nearest + 2; n++)
            {
                double angle = (n - at) * Turn;
                if (Math.Abs(angle) > 1.45) continue;
                double away = Math.Abs(n - at);
                double strength = away < 1 ? 1 - 0.72 * away : 0.28 * Math.Max(0, 2 - away);
                Draw(dc, (((n % 10) + 10) % 10).ToString(), Middle(i), middle + drumSize * Math.Sin(angle), Math.Cos(angle), strength);
            }
        }
        Draw(dc, ":", (Middle(1) + Middle(2)) / 2, middle - FontSize * 0.05, 1, 1);
    }

    private void Draw(DrawingContext dc, string text, double x, double y, double squash, double strength)
    {
        var words = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, FontSize, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.PushOpacity(strength);
        dc.PushTransform(new MatrixTransform(1, 0, 0, squash, x - words.Width / 2, y - words.Height / 2 * squash));
        dc.DrawText(words, new Point());
        dc.Pop();
        dc.Pop();
    }

    private static SolidColorBrush Frozen(byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }
}
