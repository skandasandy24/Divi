using System.Windows;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>A picture from <see cref="Icons"/>, drawn in the text colour around it.</summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The Codex logo is a picture with its own colours. It belongs to OpenAI.</summary>
    private static readonly Lazy<ImageSource> Codex = new(() => Picture("Codex")), CodexWhite = new(() => Picture("Codex-white"));

    private static BitmapImage Picture(string name)
    {
        var logo = new BitmapImage(new Uri($"pack://application:,,,/Assets/{name}.png"));
        logo.Freeze();
        return logo;
    }

    public Icon() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    public Icon(string kind, double size) : this()
    {
        Kind = kind;
        Size = size;
    }

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size available) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        if (Kind == "") return;
        if (Kind is "codex" or "codex-white")
        {
            dc.DrawImage((Kind == "codex" ? Codex : CodexWhite).Value, new(0, 0, Size, Size));
            return;
        }
        double scale = Size / Icons.Grid;
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Foreground, null, Icons.Get(Kind));
        dc.Pop();
    }
}

/// <summary>Lets XAML write an icon as a value: Content="{local:IconOf play, Size=24}".</summary>
[MarkupExtensionReturnType(typeof(Icon))]
public sealed class IconOf(string kind) : MarkupExtension
{
    public double Size { get; set; } = 16;
    public override object ProvideValue(IServiceProvider services) => new Icon(kind, Size);
}

/// <summary>A battery filled to its real level, with a bolt while charging.</summary>
public sealed class BatteryIcon : FrameworkElement
{
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Green = Frozen(Color.FromRgb(0x34, 0xD1, 0x58));
    private static readonly Brush Red = Frozen(Color.FromRgb(0xFF, 0x5A, 0x52));
    private static readonly Pen Halo = new(Frozen(Color.FromRgb(0x10, 0x10, 0x12)), 34) { LineJoin = PenLineJoin.Round };

    private double _level;
    private bool _charging;

    public BatteryIcon() : this(25) { }

    public BatteryIcon(double width)
    {
        Width = width;
        Height = Math.Round(width * 0.48);
        SnapsToDevicePixels = true;
    }

    public void Show(int percent, bool charging)
    {
        _level = percent / 100.0;
        _charging = charging;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, line = Math.Max(1, h / 11);
        double body = w - h * 0.2, round = h * 0.32, gap = line + Math.Max(1, h / 11);
        var shell = new Rect(line / 2, line / 2, body - line, h - line);
        dc.DrawRoundedRectangle(null, new Pen(Edge, line), shell, round, round);
        dc.DrawRoundedRectangle(Edge, null, new Rect(body + h * 0.07, h * 0.33, h * 0.12, h * 0.34), h * 0.06, h * 0.06);

        var inside = new Rect(gap, gap, body - gap * 2, h - gap * 2);
        double innerRound = Math.Max(1, round - gap * 0.7);
        // Cut out of the full shape, so every level keeps matching corners.
        dc.PushClip(new RectangleGeometry(inside, innerRound, innerRound));
        double filled = Math.Max(inside.Width * _level, 2);
        dc.DrawRectangle(_charging ? Green : _level <= 0.2 ? Red : Brushes.White, null, new Rect(inside.X, inside.Y, filled, inside.Height));
        dc.Pop();

        if (!_charging) return;
        double size = h * 1.12, scale = size / Icons.Grid;
        dc.PushTransform(new TranslateTransform((body - size) / 2, (h - size) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, Halo, Icons.Get("lightning"));
        dc.DrawGeometry(Brushes.White, null, Icons.Get("lightning"));
        dc.Pop();
        dc.Pop();
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
