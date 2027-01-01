using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Divi;

/// <summary>What a dot beside the island shows, in the Trio design.</summary>
public enum DotKind { None, Media, Calendar, Battery, Timer, Processor, Memory, Claude, Codex }

/// <param name="Icon">Shown when there is no text and no picture.</param>
/// <param name="Ring">0 to 1, or below 0 for no ring.</param>
internal sealed record DotFace(string Icon, string Text = "", double Ring = -1, Brush? Ink = null, Brush? Art = null, bool Dim = false, string Badge = "");

/// <summary>A round little island. It has the island's own colour and outline.</summary>
public sealed class IslandDot : FrameworkElement
{
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush Track = Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Shade = Frozen(Color.FromArgb(0x80, 0, 0, 0));

    private readonly ScaleTransform _swell = new();
    private readonly MatrixTransform _place = new();
    private readonly Icon _icon = new("", 16) { IsHitTestVisible = false };
    private DotFace _face = new("");
    private Brush _fill = Brushes.Black;
    private Pen? _outline;

    public IslandDot()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Cursor = System.Windows.Input.Cursors.Hand;
        Visibility = Visibility.Hidden;
        RenderTransform = new TransformGroup { Children = { _swell, _place } };
        AddVisualChild(_icon);
        MouseEnter += (_, _) => Swell(1.09);
        MouseLeave += (_, _) => Swell(1);
    }

    internal DotKind Kind { get; set; }
    /// <summary>It shows something else for now, and is there even if it is switched off.</summary>
    internal bool Lent { get; set; }
    internal DotFace Now => _face;

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _icon;
    protected override Size MeasureOverride(Size available) { _icon.Measure(available); return new(Width, Height); }

    protected override Size ArrangeOverride(Size final)
    {
        _icon.Arrange(new(new((final.Width - _icon.Size) / 2, (final.Height - _icon.Size) / 2), new Size(_icon.Size, _icon.Size)));
        return final;
    }

    internal void SetSize(double size)
    {
        if (Width == size) return;
        Width = Height = size;
        _icon.Size = Math.Round(size * 0.24) * 2;
        _swell.CenterX = _swell.CenterY = size / 2;
    }

    internal void SetLook(Brush fill, Pen? outline)
    {
        (_fill, _outline) = (fill, outline);
        InvalidateVisual();
    }

    internal void Show(DotFace face)
    {
        if (face == _face) return;
        _face = face;
        _icon.Kind = face.Text == "" && face.Art is null ? face.Icon : "";
        _icon.Foreground = face.Ink ?? Brushes.White;
        InvalidateVisual();
    }

    /// <param name="amount">0 inside the island, 1 out in its own place.</param>
    internal void Place(double x, double y, double amount)
    {
        bool seen = (Kind != DotKind.None || Lent) && amount > 0.02;
        Visibility = seen ? Visibility.Visible : Visibility.Hidden;
        if (!seen) return;
        double scale = 0.5 + 0.5 * Math.Min(1, amount), half = Width / 2;
        _place.Matrix = new Matrix(scale, 0, 0, scale, x - half * scale, y - half * scale);
        Opacity = Math.Clamp(amount * 1.6 - 0.3, 0, 1);
        IsHitTestVisible = amount > 0.6;
    }

    private void Swell(double to)
    {
        var grow = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 140 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _swell.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        _swell.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = ActualWidth, half = size / 2, thick = size * 0.075;
        var middle = new Point(half, half);
        dc.DrawEllipse(Brushes.Transparent, null, middle, half, half); // Clickable also when the body is see-through.
        dc.DrawEllipse(_fill, _outline, middle, half, half);

        double ring = half - thick * 1.55;
        if (_face.Art is { } art)
        {
            double cover = _face.Ring >= 0 ? ring - thick * 1.15 : half - thick;
            dc.DrawEllipse(art, null, middle, cover, cover);
            if (_face.Dim) dc.DrawEllipse(Shade, null, middle, cover, cover);
        }
        if (_face.Ring >= 0)
        {
            dc.DrawEllipse(null, new Pen(Track, thick), middle, ring, ring);
            double part = Math.Clamp(_face.Ring, 0, 1);
            var pen = new Pen(_face.Ink ?? Brushes.White, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (part > 0.995) dc.DrawEllipse(null, pen, middle, ring, ring);
            else if (part > 0.005)
            {
                double angle = part * 2 * Math.PI;
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(new(half, half - ring), false, false);
                    g.ArcTo(new(half + ring * Math.Sin(angle), half - ring * Math.Cos(angle)), new(ring, ring), 0, part > 0.5, SweepDirection.Clockwise, true, false);
                }
                dc.DrawGeometry(null, pen, arc);
            }
        }
        if (_face.Badge != "")
        {
            // At the upper right, a little past the dot.
            double high = size * 0.44;
            var number = new FormattedText(_face.Badge, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, high * 0.7, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double wide = Math.Max(high, number.Width + high * 0.55), left = size + 3 - wide;
            dc.DrawRoundedRectangle(_face.Ink ?? Brushes.White, null, new(left, -2, wide, high), high / 2, high / 2);
            dc.DrawText(number, new(left + (wide - number.Width) / 2, -2 + (high - number.Height) / 2));
        }
        if (_face.Text == "") return;
        // Alone it is large, inside a ring it has to fit between its sides.
        double font = size * (_face.Ring >= 0 ? 0.34 : 0.46), room = _face.Ring >= 0 ? (ring - thick) * 1.75 : size * 0.8;
        var words = new FormattedText(_face.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, font, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (words.Width > room) words.SetFontSize(font * room / words.Width);
        dc.DrawText(words, new(half - words.Width / 2, half - words.Height / 2));
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
