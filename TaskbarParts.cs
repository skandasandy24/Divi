using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Divi;

/// <summary>Gives its content room bit by bit, so everything beside it glides along.</summary>
/// <param name="grow">Start from nothing. Otherwise it has its full size right away.</param>
internal sealed class Smooth(bool grow = false) : Decorator
{
    private readonly Spring _width = new(0, 0.28, 0.1);
    private bool _known = grow, _moving;
    private TimeSpan _lastFrame;
    private Action? _gone;

    /// <summary>Shrinks to nothing, then says so.</summary>
    public void Leave(Action gone)
    {
        _gone = gone;
        IsHitTestVisible = false;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size room)
    {
        Child?.Measure(new(double.PositiveInfinity, room.Height));
        double target = _gone is null && Child is not null ? Child.DesiredSize.Width : 0;
        if (target != _width.Target || !_known)
        {
            _width.Target = target;
            if (!_known || !SystemParameters.ClientAreaAnimation) _width.Snap();
            else if (!_moving)
            {
                _moving = ClipToBounds = true;
                _lastFrame = TimeSpan.Zero;
                CompositionTarget.Rendering += OnFrame;
            }
            _known = true;
        }
        if (_gone is { } gone && !_moving) Dispatcher.BeginInvoke(gone);
        return new(Math.Max(0, _width.Value), Child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size room)
    {
        if (Child is { } child) child.Arrange(new(0, 0, child.DesiredSize.Width, room.Height));
        return room;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        _width.Advance(_lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05));
        _lastFrame = now;
        InvalidateMeasure();
        if (!_width.Settled) return;
        _moving = ClipToBounds = false;
        CompositionTarget.Rendering -= OnFrame;
    }
}

/// <summary>
/// Three parts across the whole width: the first at the left, the second in the middle of the
/// width, the third at the right. The middle one moves aside rather than cover the others.
/// </summary>
internal sealed class Spread : Panel
{
    protected override Size MeasureOverride(Size room)
    {
        foreach (UIElement part in Children) part.Measure(new(double.PositiveInfinity, room.Height));
        double side = Math.Max(Children[0].DesiredSize.Width, Children[2].DesiredSize.Width);
        return new(side * 2 + Children[1].DesiredSize.Width, Children.Cast<UIElement>().Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size room)
    {
        double start = Children[0].DesiredSize.Width, middle = Children[1].DesiredSize.Width, end = Children[2].DesiredSize.Width;
        double x = (room.Width - middle) / 2;
        x = Math.Max(start, Math.Min(x, room.Width - end - middle));
        Children[0].Arrange(new(0, 0, start, room.Height));
        Children[1].Arrange(new(Math.Max(0, x), 0, middle, room.Height));
        Children[2].Arrange(new(Math.Max(0, room.Width - end), 0, end, room.Height));
        return room;
    }
}

/// <summary>One body with things on it: the whole bar, or one of the three islands.</summary>
internal sealed class Segment : Grid
{
    private readonly Shell _shell = new();
    private readonly Action _draw;
    private Brush _fill;

    /// <summary>Another background, with everything on it left alone.</summary>
    public void Paint(Brush fill)
    {
        _fill = fill;
        if (ActualWidth > 0) _draw();
    }

    /// <param name="full">A flat strip from edge to edge, with the line only along its top.</param>
    /// <param name="shadow">A faint shadow behind what is on it, for a strip with nothing behind the icons.</param>
    public Segment(TaskbarLook look, Brush fill, Pen? outline, Thickness room, UIElement content, bool full = false, bool shadow = false)
    {
        Background = Brushes.Transparent;
        Children.Add(_shell);
        var holder = new Border { Padding = room, Child = content };
        if (shadow) holder.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black };
        Children.Add(holder);
        _fill = fill;
        _draw = () =>
        {
            if (full) _shell.Draw(new RectangleGeometry(new(0, 0, ActualWidth, ActualHeight)), _fill, null, outline is null ? null : new LineGeometry(new(0, outline.Thickness / 2), new(ActualWidth, outline.Thickness / 2)), outline);
            else _shell.Draw(Outline(DesignOf(look), new(0, 0, ActualWidth, ActualHeight)), _fill, outline);
        };
        SizeChanged += (_, _) => _draw();
    }

    public static IslandDesign DesignOf(TaskbarLook look) => look switch
    {
        TaskbarLook.Facet => IslandDesign.Facet,
        TaskbarLook.Notch => IslandDesign.Notch,
        _ => IslandDesign.Floating,
    };

    /// <summary>The island's shape, standing on the bottom of the screen instead of hanging from the top.</summary>
    public static Geometry Outline(IslandDesign design, Rect box)
    {
        var shape = IslandShape.Build(design, new(box.X, 0, box.Width, box.Height), design == IslandDesign.Notch ? Math.Min(26, box.Height * 0.4) : box.Height / 2).Clone();
        shape.Transform = new MatrixTransform(1, 0, 0, -1, 0, box.Bottom);
        shape.Freeze();
        return shape;
    }
}

/// <summary>Buttons on the bar: a plain face, with the light or the movement added by the bar itself.</summary>
internal static class BarButtons
{
    /// <summary>No light of its own, unlike the island's buttons, whose light was too big for these.</summary>
    public static readonly Style Plain = MakePlain();

    private static readonly Brush Light = MakeLight();

    private static Style MakePlain()
    {
        var style = new Style(typeof(ButtonBase));
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.TemplateProperty, System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ButtonBase'>" +
            "<Border Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' /></Border>" +
            "</ControlTemplate>")));
        style.Seal();
        return style;
    }

    private static Brush MakeLight()
    {
        var light = new RadialGradientBrush { GradientStops = { new(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), 0), new(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), 0.45), new(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1) } };
        light.Freeze();
        return light;
    }

    /// <summary>
    /// Puts a soft light right behind one thing on a button. It is drawn larger than its place, so
    /// nothing around it can cut it off.
    /// </summary>
    /// <param name="reach">How far the light goes past the thing on each side.</param>
    public static Grid Lit(FrameworkElement thing, List<UIElement> lights, double reach = 8)
    {
        var light = new System.Windows.Shapes.Ellipse
        {
            Fill = Light, Opacity = 0, IsHitTestVisible = false, RenderTransformOrigin = new(0.5, 0.5),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
        };
        var spot = new Grid { Children = { light, thing }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        spot.SizeChanged += (_, _) =>
        {
            double w = Math.Max(spot.ActualWidth, 1), h = Math.Max(spot.ActualHeight, 1);
            light.RenderTransform = new ScaleTransform((w + reach * 2) / w, (h + reach * 2) / h);
        };
        lights.Add(light);
        return spot;
    }

    /// <summary>Lights up the lights of a button while the mouse is on it, and gives a small press.</summary>
    public static void Glow(ButtonBase button, UIElement face, List<UIElement> lights)
    {
        void Fade(bool on)
        {
            foreach (var light in lights) light.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 140 : 220)));
        }
        button.MouseEnter += (_, _) => Fade(true);
        button.MouseLeave += (_, _) => Fade(false);
        face.RenderTransformOrigin = new(0.5, 0.5);
        var press = new ScaleTransform();
        face.RenderTransform = press;
        button.IsEnabledChanged += (_, _) => Fade(false);
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(ButtonBase)).AddValueChanged(button, (_, _) =>
        {
            var to = new DoubleAnimation(button.IsPressed ? 0.9 : 1, TimeSpan.FromMilliseconds(90));
            press.BeginAnimation(ScaleTransform.ScaleXProperty, to);
            press.BeginAnimation(ScaleTransform.ScaleYProperty, to);
        });
    }
}

/// <summary>One app on the bar, with a mark below it while it is open. It rises a little under the mouse.</summary>
internal sealed class AppButton : Grid
{
    private const double Rise = -7, Dip = -3, DragAfter = 6;
    private static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x9C, 0xFF, 0xFF, 0xFF));

    private readonly Image _picture = new() { Width = 36, Height = 36, Stretch = Stretch.Uniform };
    private readonly Grid _face = new() { IsHitTestVisible = false };
    private readonly TranslateTransform _lift = new();
    private readonly Button _button;
    private readonly TextBlock _name = new() { FontSize = 13, MaxWidth = 116, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(-2, 0, 14, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Border _mark;
    private readonly bool _facet;
    private string _shown = "";
    private double _markWidth;
    private bool _named, _dragging, _tipAlways = true;
    private Point? _downAt;

    public BarApp Entry { get; private set; }

    public event Action<AppButton>? Clicked, MiddleClicked, MenuWanted, DragStarted, Dragged, Dropped;

    public AppButton(BarApp entry, TaskbarLook look, double height)
    {
        Entry = entry;
        _facet = look == TaskbarLook.Facet;
        Height = height;
        Background = Brushes.Transparent; // So the very edge of the screen counts too.
        RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
        bool attached = look is TaskbarLook.Facet or TaskbarLook.Notch;
        _face.Children.Add(_picture);
        _face.RenderTransform = _lift;
        _button = new Button { Style = BarButtons.Plain, Width = 52, Height = 52, Content = _face, VerticalAlignment = VerticalAlignment.Center };
        _mark = new Border
        {
            CornerRadius = new(_facet ? 0 : 1.75), Width = 0, Height = _facet ? 4 : 3.5, Margin = new(0, 0, 0, 6), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, attached ? 5 : 0), Children = { _button, _name } });
        Children.Add(_mark);

        _button.Click += (_, _) => Clicked?.Invoke(this);
        MouseLeftButtonUp += (_, _) => Clicked?.Invoke(this); // Only next to the button, which keeps its own clicks.
        MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) MiddleClicked?.Invoke(this); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; MenuWanted?.Invoke(this); };
        MouseEnter += (_, _) => Lift(Rise, 260);
        MouseLeave += (_, _) => { if (!_dragging) Lift(0, 200); };
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(ButtonBase)).AddValueChanged(_button, (_, _) =>
        {
            if (!_dragging) Lift(_button.IsPressed ? Dip : IsMouseOver ? Rise : 0, 110);
        });

        // Dragging sideways moves the app to another place. A tiny movement still counts as a click.
        PreviewMouseLeftButtonDown += (_, e) => _downAt = e.GetPosition(this);
        PreviewMouseMove += (_, e) =>
        {
            if (_dragging) { Dragged?.Invoke(this); return; }
            if (_downAt is not { } down || e.LeftButton != MouseButtonState.Pressed) { _downAt = null; return; }
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - down.X) < DragAfter && Math.Abs(now.Y - down.Y) < DragAfter) return;
            _dragging = true; // First, because taking the mouse can bring this here once more.
            if (!CaptureMouse()) { _dragging = false; return; } // Takes the press away from the button, so letting go is no click.
            DragStarted?.Invoke(this);
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            _downAt = null;
            if (!_dragging) return;
            e.Handled = true;
            EndDrag();
        };
        // Only its own loss counts: the button inside losing the mouse to it says the same, as it bubbles up.
        LostMouseCapture += (_, e) => { if (_dragging && e.OriginalSource == this) EndDrag(); };
        ToolTipService.SetInitialShowDelay(this, 500);
        ToolTipService.SetPlacement(this, PlacementMode.Top);
    }

    public bool IsDragging => _dragging;

    private void EndDrag()
    {
        _dragging = false;
        _downAt = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Lift(IsMouseOver ? Rise : 0, 200);
        Dropped?.Invoke(this);
    }

    private void Lift(double to, int ms) =>
        _lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = to < _lift.Y ? new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut },
        });

    /// <summary>After it was pinned by dragging, so the bar knows it as the same app.</summary>
    public void Pinned(string pin) => Entry = Entry with { Key = pin, Pin = pin };

    /// <summary>The app's name beside it, for apps that are open.</summary>
    public void ShowName(bool on)
    {
        on &= Entry.Windows.Count > 0;
        if (on == _named) return;
        _named = on;
        _name.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <param name="calling">The app wants attention.</param>
    public void Show(BarApp entry, bool active, bool calling)
    {
        Entry = entry;
        if (_name.Text != entry.Name) _name.Text = entry.Name;
        System.Windows.Automation.AutomationProperties.SetName(_button, entry.Name);
        ShowTip(_tipAlways);
        if (_shown != entry.Picture) Load(_shown = entry.Picture);

        double width = entry.Windows.Count == 0 ? 0 : active ? (_facet ? 26 : 20) : _facet ? 7 : calling ? 12 : 5;
        _mark.Background = calling ? Brushes.Orange : active ? Brushes.White : Dim;
        if (width == _markWidth) return;
        _markWidth = width;
        if (_facet)
        {
            bool small = width < 8;
            (_mark.Width, _mark.Height, _mark.Margin) = (width, small ? 7 : 4, new(0, 0, 0, small ? 4.5 : 6));
            _mark.Clip = width == 0 ? null : Angled(width);
        }
        else _mark.BeginAnimation(WidthProperty, new DoubleAnimation(width, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase() });
    }

    /// <summary>Slanted ends when the app is in front, a small diamond otherwise.</summary>
    private static Geometry Angled(double width) => Geometry.Parse(width < 8
        ? "M3.5,0 L7,3.5 3.5,7 0,3.5Z"
        : FormattableString.Invariant($"M4,0 L{width - 4},0 {width},4 0,4Z"));

    /// <summary>Where the picture is on the screen, in pixels and without the lift under the mouse, and the picture itself.</summary>
    internal (Int32Rect Place, ImageSource? Picture) ForAnimation()
    {
        Point first = _button.PointToScreen(new(8, 8)), last = _button.PointToScreen(new(_button.ActualWidth - 8, _button.ActualHeight - 8));
        return (new((int)first.X, (int)first.Y, (int)(last.X - first.X), (int)(last.Y - first.Y)), _picture.Source);
    }

    /// <summary>A window landed in the icon: it gives a little, more or less by style.</summary>
    internal void Catch(WindowAnimation style)
    {
        double speed = style switch { WindowAnimation.Throw => 5, WindowAnimation.Spring => 3.6, WindowAnimation.Pill or WindowAnimation.PaperPlane => 1.6, _ => 0 };
        if (speed == 0) return;
        bool flat = style == WindowAnimation.Throw; // Pressed down and wider, instead of larger.
        var size = new ScaleTransform();
        var down = new TranslateTransform();
        _picture.RenderTransformOrigin = new(0.5, 0.5);
        _picture.RenderTransform = new TransformGroup { Children = { size, down } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, Give(1));
        size.BeginAnimation(ScaleTransform.ScaleYProperty, Give(flat ? -1 : 1));
        if (flat) down.BeginAnimation(TranslateTransform.YProperty, Give(16, 0));

        // A spring that starts with a push: 1 + e^(-7.5t) * sin(19t), as one picture every 60th of a second.
        DoubleAnimationUsingKeyFrames Give(double by, double from = 1)
        {
            var moves = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            for (int i = 0; i <= 36; i++)
            {
                double t = i / 60.0, x = i == 36 ? 0 : speed / 19.1 * Math.Exp(-7.5 * t) * Math.Sin(19.1 * t);
                moves.KeyFrames.Add(new LinearDoubleKeyFrame(from + by * x, TimeSpan.FromSeconds(t)));
            }
            return moves;
        }
    }

    internal ImageSource? PictureNow => _picture.Source;

    /// <summary>The app's name in a small box. With previews on only for apps that are not open: the previews say more.</summary>
    internal void ShowTip(bool always)
    {
        _tipAlways = always;
        string? tip = always || Entry.Windows.Count == 0 ? Entry.Name : null;
        if (!Equals(ToolTip, tip)) ToolTip = tip;
    }

    internal void ShowPicture(ImageSource picture)
    {
        _picture.Source = picture;
        if (_face.Children[0] != _picture) { _face.Children.Clear(); _face.Children.Add(_picture); }
    }

    private async void Load(string of)
    {
        var picture = await OpenApps.Picture(of) ?? (Entry.Windows.Count > 0 ? await OpenApps.Picture(Entry.Windows[0].Path) : null);
        if (_shown != of) return;
        if (picture is not null) ShowPicture(picture);
        else if (_picture.Source is null) { _face.Children.Clear(); _face.Children.Add(new Icon("squares-four", 30)); }
    }
}
