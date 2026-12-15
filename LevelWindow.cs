using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// One slider in the same design as the island: brightness on the left, volume on the right.
/// Beside the island it lies flat and drops in from the top of the screen. At the screen edges it
/// stands upright and comes in from the side.
/// </summary>
public sealed class LevelWindow : Window
{
    /// <summary>How far the slider runs along its edge of the screen, with and without its shoulders.</summary>
    public const double Length = 196, FullLength = Length + Shoulder * 2;
    public const double Shoulder = 18;
    private const double Flat = 38, Upright = 48, OutlineRoom = 2;

    private readonly bool _left;
    private bool _atEdge;
    private double _depth;
    private readonly LevelBar _bar = new() { Thickness = 6 };
    private readonly TextBlock _percent = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly Icon _icon = new("sun", 17) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _button;
    private readonly DockPanel _parts;
    private readonly Shell _shell = new();
    private readonly Grid _body;
    private readonly TranslateTransform _shift = new();
    private readonly DispatcherTimer _leave = new();
    private bool _hovered;

    // Thread design: a thin line showing the level, which opens into the full slider for the mouse.
    private const double Line = 8;
    private readonly Border _lineFill = new() { Background = Brushes.White, CornerRadius = new(1.5) };
    private readonly Grid _line;
    private readonly Spring _open = new(1, 0.22, 0.12);
    private IslandDesign _design;
    private Brush? _fill;
    private Pen? _outline;
    private TimeSpan _lastFrame;
    private bool _opening;


    public event Action<double>? Moved;
    public event Action? IconClicked;

    public bool Shown { get; private set; }

    public bool InUse => Shown && (_hovered || _bar.IsMouseCaptured);

    public LevelWindow(bool left)
    {
        _left = left;
        Title = left ? "Divi brightness" : "Divi volume";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        Foreground = Brushes.White;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        UseLayoutRounding = true;

        _button = new Border { Background = Brushes.Transparent, Child = _icon };
        _parts = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { _button, _percent, _bar } };
        _line = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Children = { new Border { Background = new SolidColorBrush(Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF)), CornerRadius = new(1.5) }, _lineFill },
        };
        _body = new Grid
        {
            Background = Brushes.Transparent, Opacity = 0, RenderTransform = _shift, Children = { _shell, _line, _parts },
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Content = new Grid { Children = { _body } };

        _bar.Moved += v => { Stay(); SetLevel(v); Moved?.Invoke(v); };
        _button.MouseLeftButtonDown += (_, _) => { Stay(); IconClicked?.Invoke(); };
        _leave.Tick += (_, _) => { if (!InUse) Leave(); };
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
    }

    public void SetLevel(double level, string? icon = null)
    {
        _bar.Value = level;
        _percent.Text = level.ToString("P0");
        ShowLine();
        if (icon is not null) _icon.Kind = icon;
    }

    public void SetLook(Brush fill, Pen? outline, double scale, bool atEdge, IslandDesign design)
    {
        _atEdge = atEdge;
        (_design, _fill, _outline) = (design, fill, outline);
        if (design != IslandDesign.Thread || !Shown) OpenTo(design == IslandDesign.Thread ? 0 : 1, now: true);
        double gap = IslandShape.TopGap(design), thick = atEdge ? Upright : Flat;
        _depth = gap + thick + OutlineRoom;

        DrawShape();
        ShowLine();

        _body.Width = atEdge ? _depth : FullLength;
        _body.Height = atEdge ? FullLength : _depth;
        _body.LayoutTransform = new ScaleTransform(scale, scale);
        Width = Math.Ceiling(_body.Width * scale);
        Height = Math.Ceiling(_body.Height * scale);

        _parts.Width = atEdge ? thick : Length;
        _parts.Height = atEdge ? Length : thick;
        _parts.Margin = atEdge ? new(_left ? gap : OutlineRoom, Shoulder, 0, 0) : new(Shoulder, gap, 0, 0);
        DockPanel.SetDock(_button, atEdge ? Dock.Bottom : Dock.Left);
        DockPanel.SetDock(_percent, atEdge ? Dock.Top : Dock.Right);
        _button.Padding = atEdge ? new(0, 8, 0, 14) : new(16, 0, 10, 0);
        _percent.Width = atEdge ? thick : 38;
        _percent.Margin = atEdge ? new(0, 14, 0, 8) : new(4, 0, 17, 0);
        _percent.TextAlignment = atEdge ? TextAlignment.Center : TextAlignment.Right;
        _percent.VerticalAlignment = VerticalAlignment.Center;
        _bar.Orientation = atEdge ? Orientation.Vertical : Orientation.Horizontal;
        _bar.InvalidateVisual();
    }

    /// <summary>Drawn hanging from the top, then turned to hang from the left or right edge.</summary>
    private void DrawShape()
    {
        if (_fill is null) return;
        double open = _open.Value, full = _atEdge ? Upright : Flat, thick = Math.Max(Line, Line + (full - Line) * open);
        var box = new Rect(Shoulder, IslandShape.TopGap(_design), Length, thick);
        // An open thread has the notch shape, the same as the island's.
        var design = _design == IslandDesign.Thread ? IslandDesign.Notch : _design;
        var shape = IslandShape.Build(design, box, Math.Min(thick / 2, _atEdge ? 20 : full / 2)).Clone();
        if (_atEdge) shape.Transform = new MatrixTransform(_left ? new Matrix(0, 1, 1, 0, 0, 0) : new Matrix(0, 1, -1, 0, _depth, 0));
        shape.Freeze();
        _shell.Draw(shape, _fill, _outline);

        // The line fades out early and the contents fade in late, so they never overlap.
        _line.Opacity = Math.Clamp(1 - open * 2.5, 0, 1);
        _parts.Opacity = Math.Clamp(open * 2.5 - 1.5, 0, 1);
        _parts.IsHitTestVisible = open > 0.5;
    }

    private void ShowLine()
    {
        const double thin = 3, inset = (Line - thin) / 2, end = 10, length = Length - end * 2;
        (_line.Width, _line.Height) = _atEdge ? (thin, length) : (length, thin);
        _line.Margin = _atEdge ? new(_left ? inset : _depth - inset - thin, Shoulder + end, 0, 0) : new(Shoulder + end, inset, 0, 0);
        double filled = length * _bar.Value;
        (_lineFill.Width, _lineFill.Height) = _atEdge ? (thin, filled) : (filled, thin);
        _lineFill.HorizontalAlignment = HorizontalAlignment.Left;
        _lineFill.VerticalAlignment = VerticalAlignment.Bottom;
    }

    private void OpenTo(double target, bool now = false)
    {
        _open.Target = target;
        if (now || !SystemParameters.ClientAreaAnimation)
        {
            _open.Snap();
            DrawShape();
        }
        else if (!_opening && _open.Value != target)
        {
            _opening = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        _open.Advance(_lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05), 0.004);
        _lastFrame = now;
        DrawShape();
        if (_open.Value != _open.Target) return;
        CompositionTarget.Rendering -= OnFrame;
        _opening = false;
    }

    /// <summary>Told a few dozen times a second whether the mouse is here. Once it has gone, so does the slider.</summary>
    public void Follow(bool mouseHere)
    {
        if (!Shown) return;
        if (mouseHere || _bar.IsMouseCaptured)
        {
            _hovered = true;
            _leave.Stop();
            if (_design == IslandDesign.Thread) OpenTo(1);
        }
        else if (_hovered)
        {
            _hovered = false;
            LeaveIn(90);
        }
    }

    public void Appear()
    {
        Stay();
        if (Shown) return;
        Shown = true;
        if (!IsVisible)
        {
            if (_design == IslandDesign.Thread) OpenTo(0, now: true);
            _shift.BeginAnimation(TranslateTransform.XProperty, null);
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            (_shift.X, _shift.Y) = (Outside.X, Outside.Y);
        }
        Show();
        Animate(1, default, 150, EasingMode.EaseOut);
    }

    public void Leave()
    {
        _leave.Stop();
        if (!Shown) return;
        Shown = _hovered = false;
        Animate(0, Outside, 120, EasingMode.EaseIn);
    }

    /// <summary>Where the slider waits, just past the edge of the screen.</summary>
    private Vector Outside => _atEdge ? new(_left ? -_depth : _depth, 0) : new(0, -_depth);

    /// <summary>Long enough to read after a volume or brightness key.</summary>
    private void Stay() => LeaveIn(1300);

    private void LeaveIn(int milliseconds)
    {
        _leave.Stop();
        _leave.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _leave.Start();
    }

    private void Animate(double opacity, Vector shift, int milliseconds, EasingMode mode)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        var fade = new DoubleAnimation(opacity, time);
        fade.Completed += (_, _) => { if (!Shown) Hide(); };
        _body.BeginAnimation(OpacityProperty, fade);
        var ease = new CubicEase { EasingMode = mode };
        _shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(shift.X, time) { EasingFunction = ease });
        _shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(shift.Y, time) { EasingFunction = ease });
    }
}
