using System.Numerics;
using System.Runtime.InteropServices;

namespace Divi;

/// <summary>How a window goes into its icon on Divi's taskbar and comes out again. Off leaves it to Windows.</summary>
public enum WindowAnimation { Off, Glide, Genie, Pill, Spring, Dust, TvOff, BlackHole, Droplet, Fold, PaperPlane, Throw }

/// <summary>One corner of a triangle. Colours are premultiplied, sizes are in pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Corner
{
    public Vector2 At, Uv;
    public Vector4 Color;
    /// <summary>Place inside a rounded box and half its size. A negative size: no box.</summary>
    public Vector2 Local, Half;
    public float Radius, Soft, Kind, Extra;
}

internal readonly record struct Area(float X, float Y, float W, float H)
{
    public Vector2 Middle => new(X + W / 2, Y + H / 2);
}

/// <summary>Triangles for one picture. The painter puts them on the graphics card.</summary>
internal sealed class Mesh
{
    public const float Plain = 0, Window = 1, Label = 2, Shadow = 3, Blurred = 4;
    private static readonly Area Whole = new(0, 0, 1, 1);

    public Corner[] Corners = new Corner[6 * 1024];
    public int Count;
    /// <summary>Strength of everything drawn from here on.</summary>
    public float Alpha = 1;
    public Matrix3x2 Turn = Matrix3x2.Identity;

    public void Clear() => (Count, Alpha, Turn) = (0, 1, Matrix3x2.Identity);

    public static Vector4 White => Vector4.One;
    public static Vector4 Rgb(int rgb, float dark = 0) => new((rgb >> 16 & 255) / 255f * (1 - dark), (rgb >> 8 & 255) / 255f * (1 - dark), (rgb & 255) / 255f * (1 - dark), 1);

    private void Add(in Corner corner)
    {
        if (Count == Corners.Length) Array.Resize(ref Corners, Count * 2);
        ref var to = ref Corners[Count++];
        to = corner;
        to.At = Vector2.Transform(corner.At, Turn);
        to.Color *= Alpha;
    }

    private static Corner New(Vector2 at, Vector2 uv, Vector4 color, float kind) => new() { At = at, Uv = uv, Color = color, Half = new(-1), Kind = kind };

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, Vector4 color)
    {
        Add(New(a, default, color, Plain)); Add(New(b, default, color, Plain)); Add(New(c, default, color, Plain));
    }

    /// <summary>Four corners in order round the edge, the picture's own corners in the same order from the top left.</summary>
    public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector4 color, float kind = Plain, Area? part = null)
    {
        var p = part ?? Whole;
        Corner q = New(a, new(p.X, p.Y), color, kind), r = New(b, new(p.X + p.W, p.Y), color, kind), s = New(c, new(p.X + p.W, p.Y + p.H), color, kind), t = New(d, new(p.X, p.Y + p.H), color, kind);
        Add(q); Add(r); Add(s); Add(q); Add(s); Add(t);
    }

    public void Rect(float x, float y, float w, float h, Vector4 color, float kind = Plain, Area? part = null) =>
        Quad(new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h), color, kind, part);

    /// <summary>With round corners and a smooth edge.</summary>
    public void Box(float x, float y, float w, float h, float radius, Vector4 color, float kind = Plain, Area? part = null)
    {
        if (w <= 0 || h <= 0) return;
        var p = part ?? Whole;
        Vector2 half = new(w / 2, h / 2), middle = new(x + w / 2, y + h / 2), more = half + new Vector2(1);
        Rounded(middle, more, half, Math.Clamp(radius, 0, Math.Min(half.X, half.Y)), 1, color, kind, 0,
            v => new(p.X + p.W * (v.X / w + 0.5f), p.Y + p.H * (v.Y / h + 0.5f)));
    }

    /// <summary>The soft shadow round a box, not under it. With down = null it is a glow, also under the box.</summary>
    public void Shade(float x, float y, float w, float h, float radius, Vector4 color, float blur, float? down)
    {
        if (color.W <= 0.002f || w <= 0 || h <= 0) return;
        Vector2 half = new(w / 2, h / 2);
        float reach = blur * 3;
        Rounded(new(x + half.X, y + half.Y + (down ?? 0)), half + new Vector2(reach), half, Math.Clamp(radius, 0, Math.Min(half.X, half.Y)), blur, color, Shadow, down ?? 1e6f, _ => default);
    }

    private void Rounded(Vector2 middle, Vector2 more, Vector2 half, float radius, float soft, Vector4 color, float kind, float extra, Func<Vector2, Vector2> uv)
    {
        Corner At(float x, float y)
        {
            var local = new Vector2(x, y) * more;
            return new() { At = middle + local, Uv = uv(local), Color = color, Local = local, Half = half, Radius = radius, Soft = soft, Kind = kind, Extra = extra };
        }
        Corner a = At(-1, -1), b = At(1, -1), c = At(1, 1), d = At(-1, 1);
        Add(a); Add(b); Add(c); Add(a); Add(c); Add(d);
    }

    /// <summary>The window's picture as a sheet of small squares, each corner put where the map says.</summary>
    public void Sheet(int columns, int rows, Func<float, float, Vector2> map, Vector4 color)
    {
        var line = new Vector2[columns + 1];
        for (int x = 0; x <= columns; x++) line[x] = map((float)x / columns, 0);
        for (int y = 1; y <= rows; y++)
        {
            float v0 = (float)(y - 1) / rows, v1 = (float)y / rows;
            Vector2 left = map(0, v1);
            for (int x = 1; x <= columns; x++)
            {
                var right = map((float)x / columns, v1);
                Quad(line[x - 1], line[x], right, left, color, Window, new((float)(x - 1) / columns, v0, 1f / columns, v1 - v0));
                line[x - 1] = left;
                left = right;
            }
            line[columns] = left;
        }
    }

    /// <summary>A shape with points round a middle, in rings, so a colour can change from the middle to the edge.</summary>
    public void Blob(Vector2 middle, ReadOnlySpan<Vector2> edge, int rings, Func<Vector2, Vector2> uv, Func<Vector2, Vector4> color, float kind, float extra = 0)
    {
        for (int r = 0; r < rings; r++)
        {
            float a = (float)r / rings, b = (float)(r + 1) / rings;
            for (int i = 0; i < edge.Length; i++)
            {
                Vector2 p = edge[i], q = edge[(i + 1) % edge.Length];
                Corner At(Vector2 to, float t)
                {
                    var at = Vector2.Lerp(middle, to, t);
                    var corner = New(at, uv(at), color(at), kind);
                    corner.Extra = extra;
                    return corner;
                }
                Corner k = At(p, a), l = At(p, b), m = At(q, b), n = At(q, a);
                Add(k); Add(l); Add(m);
                if (r > 0) { Add(k); Add(m); Add(n); }
            }
        }
    }
}

/// <summary>What the pictures need to know about the window and its icon.</summary>
/// <param name="Size">Size of the scene: 1 on a screen 800 pixels high.</param>
/// <param name="Tone">The window's own colour, all of it mixed.</param>
/// <param name="LabelWidth">How wide the app's name is, as a share of the label picture. The icon takes the first fifth.</param>
/// <param name="Flat">Fills the screen: no round corners and no shadow until it moves.</param>
internal readonly record struct Scene(Area Window, Area Icon, float Size, int Tone, float LabelWidth, bool Flat);

/// <summary>Eleven ways into the icon. The same pictures run backwards when a window opens.</summary>
internal static class WindowArt
{
    /// <summary>The label picture: the icon, then the app's name in white.</summary>
    public const int LabelWide = 640, LabelHigh = 128, NameAt = 144;
    private const float IconShare = (float)LabelHigh / LabelWide;

    public static double Milliseconds(WindowAnimation style) => style switch
    {
        WindowAnimation.Glide => 270, WindowAnimation.Genie => 460, WindowAnimation.Pill => 440, WindowAnimation.Dust => 680, WindowAnimation.TvOff => 520,
        WindowAnimation.BlackHole => 620, WindowAnimation.Droplet => 640, WindowAnimation.Fold => 680, WindowAnimation.PaperPlane => 900, _ => 460,
    };

    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static float Part(float u, float a, float b) => Math.Clamp((u - a) / (b - a), 0, 1);
    private static float Smooth(float t) => t * t * (3 - 2 * t);
    private static float InOut(float t) => t < 0.5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2;
    /// <summary>Leaves gently, lands fast. Backwards it opens fast and settles.</summary>
    private static float Away(float t) => Mix(Smooth(t), t * t, 0.45f);
    private static float Curve(float a, float b, float c, float d, float t) { float m = 1 - t; return m * m * m * a + 3 * m * m * t * b + 3 * m * t * t * c + t * t * t * d; }
    private static float Chance(double n) { double v = Math.Sin(n * 127.1 + 11.7) * 43758.5453; return (float)(v - Math.Floor(v)); }

    /// <param name="u">0 = open, 1 = in the icon. The spring goes a little below 0.</param>
    public static void Draw(Mesh m, WindowAnimation style, float u, in Scene s)
    {
        if (u >= (style == WindowAnimation.Spring ? 0.995f : 1)) return;
        if (u <= 0 && style != WindowAnimation.Spring) style = WindowAnimation.Glide;
        switch (style)
        {
            case WindowAnimation.Genie: Genie(m, u, s); break;
            case WindowAnimation.Pill: Pill(m, u, s); break;
            case WindowAnimation.Spring: Shrunk(m, u, s, Math.Min(u, 1), 1 - Smooth(Part(u, 0.8f, 0.99f))); break;
            case WindowAnimation.Dust: Dust(m, u, s); break;
            case WindowAnimation.TvOff: Tv(m, u, s); break;
            case WindowAnimation.BlackHole: Hole(m, u, s); break;
            case WindowAnimation.Droplet: Droplet(m, u, s); break;
            case WindowAnimation.Fold: Fold(m, u, s); break;
            case WindowAnimation.PaperPlane: Plane(m, u, s); break;
            case WindowAnimation.Throw: Throw(m, u, s); break;
            default: Shrunk(m, u, s, Away(u), 1 - Smooth(Part(u, 0.62f, 1))); break;
        }
    }

    private static Vector4 Black(float alpha) => new(0, 0, 0, alpha);

    private static void Shadow(Mesh m, in Scene s, float u, float x, float y, float w, float h, float radius, float alpha)
    {
        if (s.Flat) alpha *= Part(u, 0, 0.15f);
        m.Shade(x, y, w, h, radius, Black(0.42f * alpha), 17 * s.Size, 12 * s.Size);
    }

    /// <summary>The shadow of a window that is about to change shape.</summary>
    private static void Leaving(Mesh m, in Scene s, float u, float until) =>
        Shadow(m, s, u, s.Window.X, s.Window.Y, s.Window.W, s.Window.H, 10 * s.Size, 1 - Part(u, 0, until));

    private static void Shrunk(Mesh m, float u, in Scene s, float e, float alpha)
    {
        float z = Mix(1, s.Icon.W / s.Window.W, e), w = s.Window.W * z, h = s.Window.H * z;
        var at = Vector2.Lerp(s.Window.Middle, s.Icon.Middle, e);
        m.Alpha *= Math.Clamp(alpha, 0, 1);
        Shadow(m, s, u, at.X - w / 2, at.Y - h / 2, w, h, 10 * s.Size * z, 1);
        m.Rect(at.X - w / 2, at.Y - h / 2, w, h, Mesh.White, Mesh.Window);
    }

    private static void Pill(Mesh m, float u, in Scene s)
    {
        float k = s.Size;
        Vector2 c = s.Window.Middle, i = s.Icon.Middle;
        float name = s.LabelWidth * LabelWide / LabelHigh * 26, wide = name > 0 ? 46 + name + 16 : 44;
        float size = InOut(Part(u, 0, 0.62f)), end = Smooth(Part(u, 0.74f, 1)), side = Smooth(Part(u, 0.05f, 0.75f)), down = Away(Part(u, 0.12f, 1));
        float w = Mix(Mix(s.Window.W, wide * k, size), s.Icon.W * 0.8f, end), h = Mix(Mix(s.Window.H, 42 * k, size), s.Icon.H * 0.8f, end);
        float x = Mix(c.X, i.X, side) - w / 2, y = Mix(c.Y, i.Y, down) - h / 2, r = Mix(s.Flat ? 0 : 8 * k, h / 2, Smooth(Part(u, 0.05f, 0.5f)));
        m.Alpha *= 1 - Part(u, 0.9f, 1);
        Shadow(m, s, u, x, y, w, h, r, 1);
        m.Box(x, y, w, h, r, Black(1));
        float seen = 1 - Smooth(Part(u, 0.14f, 0.44f));
        if (seen > 0)
        {
            float z = Math.Max(w / s.Window.W, h / s.Window.H), share = w / (s.Window.W * z);
            m.Box(x, y, w, h, r, Mesh.White * seen, Mesh.Window, new((1 - share) / 2, 0, share, h / (s.Window.H * z)));
        }
        float mark = Smooth(Part(u, 0.36f, 0.56f));
        if (mark <= 0) return;
        float q = Mix(26 * k, w * 0.8f, end), left = Mix(x + 9 * k, x + w / 2 - q / 2, end);
        m.Rect(left, y + h / 2 - q / 2, q, q, Mesh.White * mark, Mesh.Label, new(0, 0, IconShare, 1));
        float words = mark * Math.Clamp(1 - end * 5, 0, 1), fits = Math.Clamp((x + w - 12 * k - (x + 46 * k)) / (name * k), 0, 1);
        if (words > 0 && name > 0 && fits > 0) m.Rect(x + 46 * k, y + h / 2 - 13 * k, name * k * fits, 26 * k, Mesh.White * words, Mesh.Label, new((float)NameAt / LabelWide, 0, s.LabelWidth * fits, 1));
    }

    private static void Genie(Mesh m, float u, in Scene s)
    {
        var w = s.Window;
        Vector2 i = s.Icon.Middle;
        float bend = Smooth(Part(u, 0, 0.5f)), go = Away(Part(u, 0.26f, 1)), floor = i.Y;
        float top = Mix(w.Y, floor, go), low = Mix(w.Y + w.H, floor, Smooth(Part(u, 0, 0.46f)));
        Leaving(m, s, u, 0.12f);
        m.Alpha *= 1 - Smooth(Part(u, 0.88f, 1));
        const int rows = 120;
        float iconWidth = s.Icon.W, y0 = top;
        (float L, float R) Edge(float y)
        {
            float f = Smooth(Math.Clamp((y - w.Y) / Math.Max(1, floor - w.Y), 0, 1)) * bend;
            return (Mix(w.X, i.X - 0.36f * iconWidth, f), Mix(w.X + w.W, i.X + 0.36f * iconWidth, f));
        }
        var e0 = Edge(y0);
        for (int n = 1; n <= rows; n++)
        {
            float y1 = Mix(top, low, (float)n / rows);
            var e1 = Edge(y1);
            m.Quad(new(e0.L, y0), new(e0.R, y0), new(e1.R, y1), new(e1.L, y1), Mesh.White, Mesh.Window, new(0, (n - 1f) / rows, 1, 1f / rows));
            (y0, e0) = (y1, e1);
        }
    }

    private static void Dust(Mesh m, float u, in Scene s)
    {
        float k = s.Size;
        var win = s.Window;
        Leaving(m, s, u, 0.18f);
        int columns = Math.Clamp((int)MathF.Round(win.W / (12 * k)), 16, 100), rows = Math.Clamp((int)MathF.Round(win.H / (12 * k)), 10, 64);
        float w = win.W / columns, h = win.H / rows;
        Vector2 i = s.Icon.Middle;
        float alpha = m.Alpha;
        for (int y = rows - 1; y >= 0; y--)
            for (int x = 0; x < columns; x++)
            {
                int n = y * columns + x;
                float a = Chance(n), from = 0.4f * y / rows + 0.13f * a, t = Part(u, from, from + 0.46f);
                if (t >= 1) continue;
                var part = new Area((float)x / columns, (float)y / rows, 1f / columns, 1f / rows);
                if (t <= 0) { m.Rect(win.X + x * w, win.Y + y * h, w, h, Mesh.White, Mesh.Window, part); continue; }
                float b = Chance(n + 0.37), cx = win.X + (x + 0.5f) * w, cy = win.Y + (y + 0.5f) * h;
                float e = Mix(Smooth(t), t * t, 0.4f), z = Mix(1, 0.2f, Smooth(t)), out_ = (a - 0.5f) * 190 * k;
                float px = Curve(cx, cx + out_ + 60 * k, Mix(cx, i.X, 0.6f) + (b - 0.5f) * 150 * k, i.X + (b - 0.5f) * s.Icon.W * 0.5f, e);
                float py = Curve(cy, cy - (25 + 70 * b) * k, Mix(cy, i.Y, 0.45f), i.Y, e);
                m.Alpha = alpha * (1 - Smooth(Part(t, 0.86f, 1)));
                m.Rect(px - w * z / 2, py - h * z / 2, w * z, h * z, Mesh.White, Mesh.Window, part);
                m.Alpha = alpha;
            }
    }

    private static void Tv(Mesh m, float u, in Scene s)
    {
        float k = s.Size;
        Vector2 c = s.Window.Middle, i = s.Icon.Middle;
        float flat = InOut(Part(u, 0, 0.4f)), thin = InOut(Part(u, 0.36f, 0.62f)), jump = Smooth(Part(u, 0.6f, 1)), dot = 15 * k;
        float w = Mix(s.Window.W * Mix(1, 1.04f, flat), dot, thin), h = Mix(Mix(s.Window.H, 4 * k, flat), dot, Smooth(Part(u, 0.5f, 0.62f)));
        float x = Mix(c.X, i.X, jump) - w / 2, y = Curve(c.Y, c.Y - 60 * k, Mix(c.Y, i.Y, 0.5f) - 30 * k, i.Y, jump) - h / 2;
        Shadow(m, s, u, x, y, w, h, Math.Min(10 * k, h / 2), 1 - Part(u, 0, 0.25f));
        m.Alpha *= 1 - Smooth(Part(u, 0.93f, 1));
        float r = Math.Min(Mix(s.Flat ? 0 : 8 * k, h / 2, flat), h / 2), light = Part(u, 0.2f, 0.42f);
        if (light > 0) m.Shade(x, y, w, h, r, Mesh.Rgb(0xBFE6FF) * light, 10 * k * light, null);
        m.Box(x, y, w, h, r, Mesh.White);
        if (flat < 1) m.Box(x, y, w, h, r, Mesh.White * (1 - Smooth(Part(u, 0.12f, 0.36f))), Mesh.Window);
    }

    private static void Hole(Mesh m, float u, in Scene s)
    {
        var w = s.Window;
        Vector2 c = w.Middle, i = s.Icon.Middle;
        float far = MathF.Sqrt(w.W * w.W + w.H * w.H) / 2;
        Leaving(m, s, u, 0.15f);
        var at = new Vector2(Mix(c.X, i.X, Smooth(Part(u, 0.15f, 0.95f))), Mix(c.Y, i.Y, Away(Part(u, 0.22f, 1))));
        float spin = Smooth(Part(u, 0, 0.9f)) * 5.2f * Mix(0.35f, 1, Part(u, 0, 0.6f));
        m.Alpha *= 1 - Smooth(Part(u, 0.9f, 1));
        m.Sheet(56, 36, (a, b) =>
        {
            float x = (a - 0.5f) * w.W, y = (b - 0.5f) * w.H, r = MathF.Sqrt(x * x + y * y) / far;
            float q = Mix(1, 0.03f, Away(Part(u, 0.02f + 0.2f * r, 0.72f + 0.28f * r)));
            var (sin, cos) = MathF.SinCos(spin * (1.25f - r));
            return at + new Vector2(x * cos - y * sin, x * sin + y * cos) * q;
        }, Mesh.White);
    }

    private static void Droplet(Mesh m, float u, in Scene s)
    {
        float k = s.Size;
        Vector2 c = s.Window.Middle, i = s.Icon.Middle;
        var tone = Mesh.Rgb(s.Tone);
        if (u >= 0.84f)
        {
            float t = Part(u, 0.84f, 1);
            foreach (float n in (ReadOnlySpan<float>)[0, 0.28f])
            {
                float q = Part(t, n, 1);
                if (q is > 0 and < 1) Ring(m, i, (14 + 62 * q) * k, (7 + 18 * q) * k, 3 * k * (1 - t), tone * (1 - q));
            }
            for (int n = 0; n < 6; n++)
            {
                float a = (n - 2.5f) * 0.5f, r = 3.4f * k * (1 - t * 0.5f);
                m.Box(i.X + MathF.Sin(a) * 70 * k * t - r, i.Y - (MathF.Sin(t * MathF.PI) * 44 + 4) * k * MathF.Cos(a) - r, r * 2, r * 2, r, tone * (1 - t));
            }
            return;
        }
        float melt = InOut(Part(u, 0, 0.52f)), fall = Part(u, 0.46f, 0.84f), big = 86 * k;
        fall *= fall;
        float w = Mix(s.Window.W, big, melt), h = Mix(s.Window.H, big, InOut(Part(u, 0.03f, 0.52f)));
        float x = Mix(c.X, i.X, Smooth(Part(u, 0.08f, 0.62f))), y = Mix(Mix(c.Y, c.Y - 20 * k, melt), i.Y, fall), round = Mix(s.Flat ? 0 : 8 * k, big / 2, Smooth(Part(u, 0.02f, 0.4f)));
        float stretch = 1 + 0.45f * Part(u, 0.5f, 0.75f), wobble = 1 + 0.05f * MathF.Sin(u * 34) * Part(u, 0.15f, 0.4f) * (1 - Part(u, 0.55f, 0.7f));
        float w2 = w * wobble / (1 + (stretch - 1) * 0.45f), h2 = h * stretch / wobble, tip = Part(u, 0.52f, 0.7f);
        if (melt < 0.5f) Shadow(m, s, u, x - w2 / 2, y - h2 / 2, w2, h2, round, 1 - melt * 2);

        Span<Vector2> edge = stackalloc Vector2[96];
        var middle = new Vector2(x, y);
        if (tip <= 0) RoundEdge(edge, middle, w2, h2, Math.Min(round, Math.Min(w2, h2) / 2));
        else
        {
            // A ball at the bottom, drawn out to a point at the top.
            float r = w2 / 2, by = y + h2 / 2 - r, top = Mix(by - r, y - h2 * 0.78f, tip), a = Mix(0.55f, 0.12f, tip) * r, b = Mix(by - r, by - r * 1.3f, tip);
            middle = new(x, by);
            for (int n = 0; n < 24; n++)
            {
                float t = n / 24f;
                edge[n] = new(Curve(x, x + a, x + r, x + r, t), Curve(top, b, by - r * 0.55f, by, t));
                edge[95 - n] = new(Curve(x, x - a, x - r, x - r, (n + 1) / 24f), Curve(top, b, by - r * 0.55f, by, (n + 1) / 24f));
            }
            for (int n = 24; n < 72; n++) { var (sin, cos) = MathF.SinCos((n - 24) / 48f * MathF.PI); edge[n] = new(x + cos * r, by + sin * r); }
        }
        // The window's colours run into each other.
        m.Blob(middle, edge, 1, p => new((p.X - x + w2 * 0.75f) / (w2 * 1.5f), (p.Y - y + h2 * 1.1f) / (h2 * 2.1f)), _ => Mesh.White, Mesh.Blurred, MathF.Log2(Math.Max(1, s.Window.W / 5)));
        float seen = 1 - Smooth(Part(u, 0.05f, 0.34f));
        if (seen > 0) m.Blob(middle, edge, 1, p => new((p.X - x) / w2 + 0.5f, (p.Y - y) / h2 + 0.5f), _ => Mesh.White * seen, Mesh.Window);
        float shine = Smooth(Part(u, 0.25f, 0.5f));
        if (shine <= 0) return;
        m.Blob(middle, edge, 14, _ => default, p =>
        {
            float d = Vector2.Distance(p, new(x - w2 * 0.12f, y - h2 * 0.06f)) / (w2 * 0.72f);
            return (d < 0.35f ? new Vector4(Mix(0.8f, 0.13f, d / 0.35f)) : d < 0.75f ? Vector4.Lerp(new(0.13f), Black(0.06f), (d - 0.35f) / 0.4f) : Black(Mix(0.06f, 0.44f, Part(d, 0.75f, 1)))) * shine;
        }, Mesh.Plain);
    }

    private static void RoundEdge(Span<Vector2> edge, Vector2 c, float w, float h, float r)
    {
        int each = edge.Length / 4;
        for (int q = 0; q < 4; q++)
        {
            var middle = c + new Vector2((q is 0 or 3 ? 1 : -1) * (w / 2 - r), (q < 2 ? 1 : -1) * (h / 2 - r));
            for (int n = 0; n < each; n++) { var (sin, cos) = MathF.SinCos((q + n / (each - 1f)) * MathF.PI / 2); edge[q * each + n] = middle + new Vector2(cos, sin) * r; }
        }
    }

    private static void Ring(Mesh m, Vector2 c, float rx, float ry, float line, Vector4 color)
    {
        Vector2 At(int n, float by) { var (sin, cos) = MathF.SinCos(n / 48f * MathF.Tau); return c + new Vector2(cos * (rx + by), sin * (ry + by)); }
        for (int n = 0; n < 48; n++) m.Quad(At(n, -line / 2), At(n, line / 2), At(n + 1, line / 2), At(n + 1, -line / 2), color);
    }

    private static void Fold(Mesh m, float u, in Scene s)
    {
        float k = s.Size, hw = s.Window.W / 2, hh = s.Window.H / 2;
        Vector2 c = s.Window.Middle, i = s.Icon.Middle;
        float a = Part(u, 0, 0.32f), b = Part(u, 0.3f, 0.6f), go = Away(Part(u, 0.56f, 1));
        float side = MathF.Cos(Smooth(a) * MathF.PI), up = MathF.Cos(Smooth(b) * MathF.PI), z = Mix(1, s.Icon.W * 0.9f / hw, go);
        Vector2 at = Vector2.Lerp(c, i, go), shift = new(hw / 2 * Smooth(a), hh / 2 * Smooth(b));
        m.Alpha *= 1 - Smooth(Part(u, 0.9f, 1));
        int shade = s.Tone;
        Vector4 paper = Mesh.Rgb(shade, 0.08f), back = Mesh.Rgb(shade, 0.2f);
        Vector2 P(float x, float y) => at + (new Vector2(x, y) + shift) * z;
        void Flap(Vector2 p, Vector2 q, Vector2 r, Vector2 t, Vector4 color, float dark) => m.Quad(p, q, r, t, new(color.X * (1 - dark), color.Y * (1 - dark), color.Z * (1 - dark), 1));

        float right = Math.Max(0, side) * hw, low = Math.Max(0, up) * hh;
        var corner = P(-hw, -hh);
        if (u < 0.32f)
        {
            Shadow(m, s, u, corner.X, corner.Y, (hw + right) * z, hh * 2 * z, 8 * k, 1);
            m.Quad(P(-hw, -hh), P(0, -hh), P(0, hh), P(-hw, hh), Mesh.White, Mesh.Window, new(0, 0, 0.5f, 1));
            if (side > 0) { float lit = 1 - 0.45f * (1 - side); m.Quad(P(0, -hh), P(right, -hh), P(right, hh), P(0, hh), new(lit, lit, lit, 1), Mesh.Window, new(0.5f, 0, 0.5f, 1)); }
            else { float o = 26 * k * (1 + side) * 4 * -side; Flap(P(0, -hh), P(hw * side, -hh - o), P(hw * side, hh + o), P(0, hh), paper, 0.3f * (1 + side)); }
            return;
        }
        Shadow(m, s, u, corner.X, corner.Y, hw * z, (hh + low) * z, 2, 1);
        m.Quad(P(-hw, -hh), P(0, -hh), P(0, 0), P(-hw, 0), paper);
        if (up > 0) { Flap(P(-hw, 0), P(0, 0), P(0, low), P(-hw, low), paper, 0.4f * (1 - up)); return; }
        float open = 26 * k * (1 + up) * 4 * -up;
        Flap(P(-hw, 0), P(-hw - open, hh * up), P(open, hh * up), P(0, 0), back, 0.3f * (1 + up));
        float mark = Math.Min(hw, hh) * 0.5f * Smooth(Part(-up, 0.4f, 1));
        if (mark > 1) m.Quad(P(-hw / 2 - mark / 2, -hh / 2 + mark / 2 * up), P(-hw / 2 + mark / 2, -hh / 2 + mark / 2 * up), P(-hw / 2 + mark / 2, -hh / 2 - mark / 2 * up), P(-hw / 2 - mark / 2, -hh / 2 - mark / 2 * up), Mesh.White, Mesh.Label, new(0, 0, IconShare, 1));
    }

    private static void Plane(Mesh m, float u, in Scene s)
    {
        float k = s.Size, w = s.Window.W, h = s.Window.H;
        Vector2 c = s.Window.Middle, i = s.Icon.Middle;
        float make = InOut(Part(u, 0, 0.36f)), t = Smooth(Part(u, 0.24f, 1)), z = Mix(1, Mix(104 * k / w, 30 * k / w, Smooth(Part(u, 0.6f, 1))), Smooth(Part(u, 0.08f, 0.44f)));
        Vector2 On(float q) => new(Curve(c.X, c.X + 230 * k, i.X + 330 * k, i.X, q), Curve(c.Y, c.Y - 250 * k, i.Y - 210 * k, i.Y, q));
        Vector2 at = On(t), ahead = On(Math.Min(1, t + 0.01f)) - On(Math.Max(0, t - 0.01f));
        var (sin, cos) = MathF.SinCos((MathF.Atan2(ahead.Y, ahead.X) + MathF.PI / 2) * Smooth(Part(u, 0.2f, 0.42f)));
        Leaving(m, s, u, 0.12f);
        float bank = 0.32f * MathF.Sin(Part(u, 0.36f, 1) * MathF.PI * 1.5f);
        // Nose up: the top closes to a point and the middle of the tail moves in. The far wing looks narrower while it banks.
        Vector2 Place(float a, float q)
        {
            float x = (a - 0.5f) * Mix(1, q, make) * Mix(1, 1 + (a > 0.5f ? -bank : bank), make) * w * z;
            float y = ((q - 0.5f) * Mix(h, w * 1.05f, make) - make * (1 - Math.Abs(a - 0.5f) * 2) * q * w * 0.24f) * z;
            return at + new Vector2(x * cos - y * sin, x * sin + y * cos);
        }
        float alpha = m.Alpha * (1 - Smooth(Part(u, 0.95f, 1)));
        m.Alpha = alpha;
        if (u < 0.42f) m.Sheet(32, 24, Place, Mesh.White);
        float seen = Smooth(Part(u, 0.2f, 0.4f));
        if (seen <= 0) return;
        Vector2 nose = Place(0.5f, 0), left = Place(0, 1), right = Place(1, 1), tail = Place(0.5f, 1), in1 = Place(0.36f, 1), in2 = Place(0.64f, 1);
        void All(Vector4 a, Vector4 b, Vector4 e, Vector4 d) { m.Triangle(nose, left, in1, a); m.Triangle(nose, in1, tail, b); m.Triangle(nose, tail, in2, e); m.Triangle(nose, in2, right, d); }
        // A soft shadow under it, from a few larger and larger ones.
        for (int n = 0; n < 6 && u > 0.3f; n++)
        {
            m.Turn = Matrix3x2.CreateScale(0.94f + n * 0.05f, (nose + tail) / 2) * Matrix3x2.CreateTranslation(0, 10 * k);
            m.Alpha = alpha * seen * 0.07f * Part(u, 0.3f, 0.36f);
            All(Black(1), Black(1), Black(1), Black(1));
        }
        m.Turn = Matrix3x2.Identity;
        m.Alpha = alpha * seen;
        All(Mesh.Rgb(0xFFFFFF), Mesh.Rgb(0xC3CCD9), Mesh.Rgb(0xA9B4C4), Mesh.Rgb(0xE6EBF2));
    }

    private static void Throw(Mesh m, float u, in Scene s)
    {
        float k = s.Size;
        Vector2 c = s.Window.Middle, i = s.Icon.Middle;
        float hop = MathF.Sin(Part(u, 0, 0.42f) * MathF.PI / 2), fly = Part(u, 0.3f, 1);
        float z = Mix(Mix(1, 0.86f, hop), s.Icon.W * 0.8f / s.Window.W, Smooth(Part(u, 0.25f, 1))), w = s.Window.W * z, h = s.Window.H * z;
        var at = new Vector2(Mix(c.X, i.X, Smooth(Part(u, 0.12f, 1))), Mix(c.Y - 52 * k * hop, i.Y, fly * fly));
        float angle = -0.09f * MathF.Sin(Part(u, 0, 0.5f) * MathF.PI) + 0.5f * MathF.Sin(Part(u, 0.35f, 1) * MathF.PI) * (i.X < c.X ? -1 : 1);
        m.Turn = Matrix3x2.CreateRotation(angle) * Matrix3x2.CreateTranslation(at);
        m.Alpha *= 1 - Smooth(Part(u, 0.93f, 1));
        Shadow(m, s, u, -w / 2, -h / 2, w, h, 10 * k * z, 1 - Part(u, 0.5f, 0.9f));
        m.Rect(-w / 2, -h / 2, w, h, Mesh.White, Mesh.Window);
        m.Turn = Matrix3x2.Identity;
    }
}

/// <summary>Where a window is between open (0) and in its icon (1). It can turn round at any moment.</summary>
internal sealed class Motion(WindowAnimation style, double start, double goal)
{
    public double At = start, Goal = goal;
    private double _speed;

    public bool Resting => At == Goal && _speed == 0;

    /// <returns>True when it lands in the icon with this step.</returns>
    public bool Step(double seconds)
    {
        if (Resting) return false;
        if (style != WindowAnimation.Spring)
        {
            double by = seconds * 1000 / WindowArt.Milliseconds(style);
            At = Goal == 1 ? Math.Min(1, At + by) : Math.Max(0, At - by);
            return At == 1;
        }
        double f = Goal == 1 ? 19 : 17, z = Goal == 1 ? 0.95 : 0.67, h = seconds / 8;
        for (int n = 0; n < 8; n++) { _speed += (f * f * (Goal - At) - 2 * z * f * _speed) * h; At += _speed * h; }
        if (Goal == 1 && At > 0.985) { (At, _speed) = (1, 0); return true; }
        if (Goal == 0 && Math.Abs(At) < 0.001 && Math.Abs(_speed) < 0.03) At = _speed = 0;
        return false;
    }
}
