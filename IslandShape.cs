using System.Windows;
using System.Windows.Media;

namespace Divi;

/// <summary>Draws the outline of each island design around a box. The box is where the content goes.</summary>
public static class IslandShape
{
    /// <summary>Attached designs run a little past the top of the screen so their outline has no top edge.</summary>
    private const double Above = -3;

    /// <summary>Not attached to the top of the screen.</summary>
    public static bool Floats(IslandDesign design) => design is IslandDesign.Floating or IslandDesign.Trio;

    public static double TopGap(IslandDesign design) => Floats(design) ? 8 : 0;

    public static Geometry Build(IslandDesign design, Rect box, double radius)
    {
        double l = box.Left, t = box.Top, r = box.Right, b = box.Bottom, w = box.Width, h = box.Height;
        if (Floats(design))
        {
            double round = Math.Clamp(radius, 0, Math.Min(w, h) / 2);
            return new RectangleGeometry(box, round, round);
        }

        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            if (design == IslandDesign.Facet)
            {
                double lean = Math.Min(16, h * 0.4), cut = Math.Min(16, h * 0.34);
                g.BeginFigure(new(l - lean, t + Above), true, true);
                g.LineTo(new(r + lean, t + Above), true, false);
                g.LineTo(new(r, b - cut), true, false);
                g.LineTo(new(r - cut, b), true, false);
                g.LineTo(new(l + cut, b), true, false);
                g.LineTo(new(l, b - cut), true, false);
            }
            else
            {
                // Curved shoulders that flow into the top edge of the screen.
                double flare = Math.Min(10, h / 2), round = Math.Clamp(radius, 0, Math.Min(h - flare, w / 2));
                var corner = new Size(round, round);
                g.BeginFigure(new(l - flare, t + Above), true, true);
                g.LineTo(new(r + flare, t + Above), true, false);
                g.LineTo(new(r + flare, t), true, false);
                g.QuadraticBezierTo(new(r, t), new(r, t + flare), true, false);
                g.LineTo(new(r, b - round), true, false);
                g.ArcTo(new(r - round, b), corner, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new(l + round, b), true, false);
                g.ArcTo(new(l, b - round), corner, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new(l, t + flare), true, false);
                g.QuadraticBezierTo(new(l, t), new(l - flare, t), true, false);
            }
        }
        shape.Freeze();
        return shape;
    }
}

/// <summary>The island's body. Redrawn directly each frame, without any layout.</summary>
public sealed class Shell : FrameworkElement
{
    private readonly DrawingVisual _body = new();

    public Shell()
    {
        IsHitTestVisible = false;
        AddVisualChild(_body);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _body;

    public void Draw(Geometry shape, Brush fill, Pen? outline)
    {
        using var dc = _body.RenderOpen();
        dc.DrawGeometry(fill, outline, shape);
    }

    /// <summary>The shape, and a line of its own on top, such as along one edge only.</summary>
    public void Draw(Geometry shape, Brush fill, Pen? outline, Geometry? line, Pen? linePen)
    {
        using var dc = _body.RenderOpen();
        dc.DrawGeometry(fill, outline, shape);
        if (line is not null && linePen is not null) dc.DrawGeometry(null, linePen, line);
    }
}
