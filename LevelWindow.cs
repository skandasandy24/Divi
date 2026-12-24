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

    private IslandDesign _design;
    private Brush? _fill;
    private Pen? _outline;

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
        _body = new Grid
        {
            Background = Brushes.Transparent, Opacity = 0, RenderTransform = _shift, Children = { _shell, _parts },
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
        if (icon is not null) _icon.Kind = icon;
    }

    public void SetLook(Brush fill, Pen? outline, double scale, bool atEdge, IslandDesign design)
    {
        _atEdge = atEdge;
        (_design, _fill, _outline) = (design, fill, outline);
        double gap = IslandShape.TopGap(design), thick = atEdge ? Upright : Flat;
        _depth = gap + thick + OutlineRoom;

        DrawShape();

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
        double thick = _atEdge ? Upright : Flat;
        var box = new Rect(Shoulder, IslandShape.TopGap(_design), Length, thick);
        var shape = IslandShape.Build(_design, box, _atEdge ? 20 : thick / 2).Clone();
        if (_atEdge) shape.Transform = new MatrixTransform(_left ? new Matrix(0, 1, 1, 0, 0, 0) : new Matrix(0, 1, -1, 0, _depth, 0));
        shape.Freeze();
        _shell.Draw(shape, _fill, _outline);
    }

    /// <summary>Told a few dozen times a second whether the mouse is here. Once it has gone, so does the slider.</summary>
    public void Follow(bool mouseHere)
    {
        if (!Shown) return;
        if (mouseHere || _bar.IsMouseCaptured)
        {
            _hovered = true;
            _leave.Stop();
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
