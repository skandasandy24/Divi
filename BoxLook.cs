using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Divi;

/// <summary>The boxes that open from the taskbar.</summary>
public enum BoxKind { Start, Search, Hidden, Quick, News, Clipboard }

public enum BoxDesign { Aurora, Islands, Notch, Facet }

internal enum PlateShape { Round, Cut, Hexagon, Flare }

/// <summary>A shape with things on it.</summary>
internal sealed class Plate : Decorator
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Plate), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Pen? Edge { get; set; }
    public PlateShape Shape { get; set; }
    public double Radius { get; set; }
    public Thickness Room { get; set; }

    protected override Size MeasureOverride(Size room)
    {
        double w = Room.Left + Room.Right, h = Room.Top + Room.Bottom;
        Child?.Measure(new(Math.Max(0, room.Width - w), Math.Max(0, room.Height - h)));
        return new((Child?.DesiredSize.Width ?? 0) + w, (Child?.DesiredSize.Height ?? 0) + h);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new(Room.Left, Room.Top, Math.Max(0, size.Width - Room.Left - Room.Right), Math.Max(0, size.Height - Room.Top - Room.Bottom)));
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double line = Edge?.Thickness ?? 0;
        if (ActualWidth <= line || ActualHeight <= line) return;
        var shape = Outline(new(line / 2, line / 2, ActualWidth - line, ActualHeight - line), Shape, Radius);
        dc.DrawGeometry(Fill ?? Brushes.Transparent, Edge, shape);
    }

    public const double FlareWide = 22;

    public static Geometry Outline(Rect r, PlateShape shape, double radius)
    {
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        if (shape == PlateShape.Round) return new RectangleGeometry(r, radius, radius);
        var drawn = new StreamGeometry();
        using (var g = drawn.Open())
        {
            if (shape == PlateShape.Cut)
            {
                // Two opposite corners, as on the Facet bar's gems.
                g.BeginFigure(new(r.Left + radius, r.Top), true, true);
                g.PolyLineTo([new(r.Right - radius * 0.45, r.Top), new(r.Right, r.Top + radius * 0.45), new(r.Right, r.Bottom - radius), new(r.Right - radius, r.Bottom), new(r.Left + radius * 0.45, r.Bottom), new(r.Left, r.Bottom - radius * 0.45), new(r.Left, r.Top + radius)], true, false);
            }
            else if (shape == PlateShape.Hexagon)
            {
                double side = Math.Min(r.Height * 0.29, r.Width / 2);
                g.BeginFigure(new(r.Left + side, r.Top), true, true);
                g.PolyLineTo([new(r.Right - side, r.Top), new(r.Right, r.Top + r.Height / 2), new(r.Right - side, r.Bottom), new(r.Left + side, r.Bottom), new(r.Left, r.Top + r.Height / 2)], true, false);
            }
            else
            {
                // Stands on the bar and flows into it at both sides.
                double f = FlareWide, a = r.Left + f, b = r.Right - f;
                g.BeginFigure(new(r.Left, r.Bottom), true, true);
                g.ArcTo(new(a, r.Bottom - f), new(f, f), 0, false, SweepDirection.Counterclockwise, true, false);
                g.LineTo(new(a, r.Top + radius), true, false);
                g.ArcTo(new(a + radius, r.Top), new(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new(b - radius, r.Top), true, false);
                g.ArcTo(new(b, r.Top + radius), new(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new(b, r.Bottom - f), true, false);
                g.ArcTo(new(r.Right, r.Bottom), new(f, f), 0, false, SweepDirection.Counterclockwise, true, false);
            }
        }
        drawn.Freeze();
        return drawn;
    }
}

/// <summary>Colours, shapes and small parts of one design. Every box is made of these, so all five belong together.</summary>
internal sealed class BoxLook
{
    /// <summary>Every theme of the bar has its own boxes. A strip from edge to edge has those of the glass bar.</summary>
    public static BoxDesign Of(Settings settings) => settings switch
    {
        { TaskbarFull: true } => BoxDesign.Aurora,
        { TaskbarLook: TaskbarLook.Notch } => BoxDesign.Notch,
        { TaskbarLook: TaskbarLook.Facet } => BoxDesign.Facet,
        { TaskbarLook: TaskbarLook.Trio } => BoxDesign.Islands,
        _ => BoxDesign.Aurora,
    };

    public BoxDesign Design { get; }
    public Color Accent { get; }
    public Brush AccentBrush { get; }
    /// <summary>Several plates with air between them instead of one.</summary>
    public bool Split => Design == BoxDesign.Islands;
    public bool Attached => Design == BoxDesign.Notch;
    /// <summary>How much shows through: exactly as much as through the bar, except that a bar without any background would leave nothing to read on.</summary>
    public double Clear { get; }
    /// <summary>Blurred behind, so that words stay readable on whatever is there.</summary>
    public bool Blurred => Clear > 0;
    public double Radius { get; }
    public PlateShape Shape { get; }
    public PlateShape TileShape { get; }
    public double TileRadius { get; }
    public Brush Fill { get; }
    public Pen? Edge { get; }
    public Brush Tile { get; }
    public Pen? TileEdge { get; }
    public Brush Hover { get; }
    public Brush On { get; }
    public Brush OnInk { get; }
    public Brush Dim { get; }
    public Thickness Room => Attached ? new(24 + Plate.FlareWide, 24, 24 + Plate.FlareWide, 18) : new(24, 22, 24, 16);

    public BoxLook(Settings settings)
    {
        var design = Design = Of(settings);
        Clear = Math.Min(TaskbarWindow.SeeThrough(settings), Settings.MaxTransparency);
        Dim = Paint((byte)(0x9C + 0x38 * Clear / Settings.MaxTransparency), 0xFFFFFF); // Quiet words need more strength on glass.
        var vivid = Wallpaper.Vivid;
        // The bar's own colour. How see-through it is comes on top, see Back.
        Fill = settings switch
        {
            { TaskbarFull: true, TaskbarBackground: TaskbarBackground.Opaque } => Paint(0xFF, 0x0E0E10),
            { TaskbarFull: true } => new SolidColorBrush(BarPaint.Base(Clear, Rgb(0x0A0E12))),
            { TaskbarLook: TaskbarLook.Glass } => new LinearGradientBrush(BarPaint.Base(Clear, Rgb(0x101820)), BarPaint.Base(Clear, Rgb(0x060C10)), 90),
            _ => new SolidColorBrush(BarPaint.Base(Clear, Colors.Black)),
        };
        switch (design)
        {
            case BoxDesign.Aurora:
                Accent = Soft(vivid);
                (Radius, TileRadius) = (30, 18);
                Edge = Line(new LinearGradientBrush(Color.FromArgb(0x96, 255, 255, 255), Color.FromArgb(0x20, 255, 255, 255), 70), 1.2);
                Tile = Paint(0x1C, 0xFFFFFF);
                TileEdge = Line(Paint(0x1E, 0xFFFFFF), 1);
                Hover = Paint(0x34, 0xFFFFFF);
                (On, OnInk) = (Paint(0xF0, 0xFFFFFF), Paint(0xFF, 0x14121A));
                break;
            case BoxDesign.Islands:
                Accent = Soft(vivid);
                (Radius, TileRadius) = (28, 22);
                Edge = Line(Paint(0x50, 0xFFFFFF), 1);
                Tile = Paint(0x18, 0xFFFFFF);
                Hover = Paint(0x30, 0xFFFFFF);
                (On, OnInk) = (new SolidColorBrush(Accent), Paint(0xFF, 0x101014));
                break;
            case BoxDesign.Notch:
                Accent = Rgb(0xFFB340);
                (Radius, TileRadius, Shape) = (36, 24, PlateShape.Flare);
                Tile = Paint(0x1C, 0xFFFFFF);
                Hover = Paint(0x34, 0xFFFFFF);
                (On, OnInk) = (new SolidColorBrush(Accent), Paint(0xFF, 0x1A1002));
                break;
            default:
                Accent = Rgb(0x6FE3FF);
                (Radius, TileRadius, Shape, TileShape) = (30, 14, PlateShape.Cut, PlateShape.Cut);
                Edge = Line(new LinearGradientBrush(new GradientStopCollection { new(Rgb(0x6FE3FF), 0), new(Color.FromArgb(0x50, 0x8E, 0x9A, 0xC8), 0.35), new(Color.FromArgb(0x50, 0x8E, 0x9A, 0xC8), 0.65), new(Rgb(0xB48CFF), 1) }, 45), 1.5);
                Tile = new LinearGradientBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), 60);
                TileEdge = Line(Paint(0x38, 0xBFD0FF), 1);
                Hover = new LinearGradientBrush(Color.FromArgb(0x60, 0x6F, 0xE3, 0xFF), Color.FromArgb(0x40, 0xB4, 0x8C, 0xFF), 45);
                (On, OnInk) = (new LinearGradientBrush(Rgb(0x7DE7FF), Rgb(0xB995FF), 45), Paint(0xFF, 0x0C0E18));
                break;
        }
        AccentBrush = new SolidColorBrush(Accent);
        foreach (var brush in new[] { AccentBrush, Fill, Tile, Hover, On, OnInk }) if (brush.CanFreeze) brush.Freeze();
    }

    public static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    public static SolidColorBrush Paint(byte alpha, int rgb)
    {
        var c = Rgb(rgb);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }
    private static Pen Line(Brush brush, double width) { var pen = new Pen(brush, width); pen.Freeze(); return pen; }
    /// <summary>Halfway to white, so it can be read on dark.</summary>
    private static Color Soft(Color c) => Color.FromRgb((byte)(c.R + (255 - c.R) * 0.42), (byte)(c.G + (255 - c.G) * 0.42), (byte)(c.B + (255 - c.B) * 0.42));

    // ---- Words --------------------------------------------------------------

    public TextBlock Text(string text, double size = 13, bool strong = false, bool dim = false) => new()
    {
        Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center, Foreground = dim ? Dim : Brushes.White,
    };

    /// <summary>A heading, with something to click at the right if wanted.</summary>
    public FrameworkElement Heading(string text, string? more = null, Action? click = null)
    {
        var line = new DockPanel { Margin = new(0, 0, 0, 10), Height = 28 };
        if (more is not null)
        {
            var words = Text(more, 12.5);
            var button = Tap(words, click!, more, room: new(12, 5, 12, 5));
            button.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(button, Dock.Right);
            line.Children.Add(button);
        }
        var title = Text(text, 15, strong: true);
        if (Design == BoxDesign.Facet)
        {
            // A small gem before every heading.
            var gem = new Plate { Shape = PlateShape.Hexagon, Fill = On, Width = 11, Height = 10, Margin = new(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(gem);
        }
        line.Children.Add(title);
        return line;
    }

    // ---- Things to click ----------------------------------------------------

    /// <param name="bare">Only gets a background while the mouse is on it.</param>
    public Button Tap(UIElement face, Action click, string name, Thickness? room = null, bool bare = false, bool on = false, double? radius = null, PlateShape? shape = null, HorizontalAlignment fill = HorizontalAlignment.Center)
    {
        var rest = on ? On : bare ? Brushes.Transparent : Tile;
        var plate = new Plate { Child = face, Fill = rest, Edge = bare || on ? null : TileEdge, Radius = radius ?? TileRadius, Shape = shape ?? TileShape, Room = room ?? new(0) };
        if (face is FrameworkElement inner && fill != HorizontalAlignment.Stretch) (inner.HorizontalAlignment, inner.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        var button = new Button { Style = Filled, Content = plate, Cursor = Cursors.Hand, Foreground = on ? OnInk : Brushes.White };
        AutomationProperties.SetName(button, name);
        button.MouseEnter += (_, _) => { if (!on) plate.Fill = Hover; else plate.Opacity = 0.88; };
        button.MouseLeave += (_, _) => { plate.Fill = rest; plate.Opacity = 1; };
        plate.RenderTransformOrigin = new(0.5, 0.5);
        var press = new ScaleTransform();
        plate.RenderTransform = press;
        void To(double size)
        {
            var move = new DoubleAnimation(size, TimeSpan.FromMilliseconds(90));
            press.BeginAnimation(ScaleTransform.ScaleXProperty, move);
            press.BeginAnimation(ScaleTransform.ScaleYProperty, move);
        }
        button.PreviewMouseLeftButtonDown += (_, _) => To(0.96);
        button.PreviewMouseLeftButtonUp += (_, _) => To(1);
        button.MouseLeave += (_, _) => To(1);
        button.Click += (_, _) => click();
        return button;
    }

    private static readonly Style Filled = MakeFilled();
    private static Style MakeFilled()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        style.Setters.Add(new Setter(Control.TemplateProperty, System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Stretch' /></ControlTemplate>")));
        style.Seal();
        return style;
    }

    /// <summary>A round (or hexagon) button with one icon.</summary>
    public Button Round(string icon, Action click, string name, double size = 38, bool on = false, bool bare = false)
    {
        var button = Tap(new Icon(icon, size * 0.46), click, name, bare: bare, on: on, radius: size / 2, shape: Design == BoxDesign.Facet ? PlateShape.Hexagon : PlateShape.Round);
        (button.Width, button.Height, button.ToolTip) = (Design == BoxDesign.Facet ? size * 1.12 : size, size, name);
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    public FrameworkElement Divider() => new Border { Height = 1, Background = Paint(0x18, 0xFFFFFF), Margin = new(0, 14, 0, 14) };

    /// <summary>The picture of an app or a file, which comes a moment later.</summary>
    /// <param name="otherwise">If there is none.</param>
    public static Image Picture(string of, double size, ImageSource? otherwise = null)
    {
        var image = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _ = Load();
        return image;
        async Task Load() => image.Source = (of == "" ? null : await OpenApps.Picture(of)) ?? otherwise;
    }

    // ---- Putting it together ------------------------------------------------

    /// <summary>All parts in the design's body: one plate, or one for each part.</summary>
    public FrameworkElement Assemble(IEnumerable<FrameworkElement> parts, double width)
    {
        if (Split)
        {
            var stack = new StackPanel { Width = width };
            foreach (var part in parts)
                Put(stack, part, inner => new Border { Padding = new(0, stack.Children.Count == 0 ? 0 : 10, 0, 0), Child = new Grid { Children = { Back(), new Border { Padding = new(20, 16, 20, 16), Child = inner } } } });
            return stack;
        }
        var inside = new StackPanel();
        foreach (var part in parts)
            Put(inside, part, inner => inside.Children.Count == 0 ? inner : new StackPanel { Children = { Divider(), inner } });
        var body = new Grid { Width = width + (Attached ? Plate.FlareWide * 2 : 0), Children = { Back() } };
        body.Children.Add(new Border { Padding = Room, Child = inside });
        return body;
    }

    /// <summary>What folds away takes everything around it along.</summary>
    private static void Put(Panel all, FrameworkElement part, Func<UIElement, UIElement> around)
    {
        if (part is not Fold { Child: { } inner } fold) { all.Children.Add(around(part)); return; }
        fold.Child = null;
        fold.Child = around(inner);
        all.Children.Add(fold);
    }

    /// <summary>What everything stands on. All its colours become see-through together, its line doesn't.</summary>
    private Grid Back()
    {
        var colours = new Grid { Opacity = 1 - Clear, Children = { new Plate { Fill = Fill, Shape = Shape, Radius = Radius } } };
        // A shadow would show through glass and make it dirty.
        if (Clear <= 0 && !Attached && !LightMode.Now) colours.Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black };
        var back = new Grid { Children = { colours, new Plate { Edge = Edge, Shape = Shape, Radius = Radius } } };
        Backs.Add(back);
        return back;
    }

    /// <summary>Every piece that needs the blur behind it.</summary>
    public List<FrameworkElement> Backs { get; } = [];
}
