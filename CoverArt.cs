using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Turns a song cover or video thumbnail into the colours behind the music page.</summary>
public static class CoverArt
{
    // Small on purpose: it is only about the colours.
    private const int W = 56, H = 30;
    /// <summary>Brightest the background may get, so white text always stays readable.</summary>
    private const double MaxBrightness = 0.42;
    public const int Colors = 5;

    /// <summary>Slate blues for players that don't share a picture.</summary>
    private static readonly Color[] Calm =
        [Color.FromRgb(44, 54, 80), Color.FromRgb(62, 74, 104), Color.FromRgb(30, 38, 62), Color.FromRgb(58, 62, 96), Color.FromRgb(36, 56, 78)];

    public static readonly Color DefaultAccent = Color.FromRgb(0xC8, 0xC8, 0xD0);

    /// <summary>The cover's main colours, the most common first, dark enough for white text on top.</summary>
    public static Color[] Palette(BitmapSource? art)
    {
        if (art is null) return Calm;
        var pixels = Shrink(art);
        var colors = new (double R, double G, double B)[W * H];
        for (int i = 0; i < colors.Length; i++) colors[i] = (pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4]);

        // Starts from colours that are far apart, then moves each to the middle of the pixels nearest to it.
        var main = new (double R, double G, double B)[Colors];
        main[0] = (colors.Average(c => c.R), colors.Average(c => c.G), colors.Average(c => c.B));
        for (int k = 1; k < Colors; k++) main[k] = colors.MaxBy(c => main.Take(k).Min(m => Apart(c, m)));
        var count = new int[Colors];
        for (int turn = 0; turn < 8; turn++)
        {
            var sum = new (double R, double G, double B)[Colors];
            Array.Clear(count);
            foreach (var c in colors)
            {
                int near = 0;
                for (int k = 1; k < Colors; k++) if (Apart(c, main[k]) < Apart(c, main[near])) near = k;
                sum[near] = (sum[near].R + c.R, sum[near].G + c.G, sum[near].B + c.B);
                count[near]++;
            }
            for (int k = 0; k < Colors; k++) if (count[k] > 0) main[k] = (sum[k].R / count[k], sum[k].G / count[k], sum[k].B / count[k]);
        }

        // A colour of a few pixels only is not one of the cover's colours.
        var found = main.Select((c, k) => (Color: c, Count: count[k])).Where(m => m.Count > W * H / 60).OrderByDescending(m => m.Count).Select(m => m.Color).ToList();
        double brightest = found.Max(Light);
        double dim = Math.Min(1, MaxBrightness * 255 / Math.Max(brightest, 1));
        return [.. Enumerable.Range(0, Colors).Select(k => Deep(found[k % found.Count], dim))];
    }

    private static double Apart((double R, double G, double B) a, (double R, double G, double B) b) =>
        (a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B);

    private static double Light((double R, double G, double B) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    /// <summary>Darker and richer. Dark yellow looks olive, so yellow also turns a little to orange.</summary>
    private static Color Deep((double R, double G, double B) c, double dim)
    {
        double grey = Light(c), red = Rich(c.R), green = Rich(c.G), blue = Rich(c.B);
        if (red >= green && green > blue) green = blue + (green - blue) * (1 - 0.8 * (1 - dim) * (green - blue) / (red - blue));
        return Color.FromRgb((byte)(red * dim), (byte)(green * dim), (byte)(blue * dim));

        double Rich(double part) => Math.Clamp(grey + (part - grey) * 1.3, 0, 255);
    }

    /// <summary>The cover's strongest colour, brightened enough to read on black.</summary>
    public static Color Accent(BitmapSource? art)
    {
        if (art is null) return DefaultAccent;
        var pixels = Shrink(art);
        double r = 0, g = 0, b = 0, total = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double high = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
            double low = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
            // Colourful pixels count for much more than grey ones.
            double weight = 0.02 + Math.Pow((high - low) / 255, 2);
            b += pixels[i] * weight;
            g += pixels[i + 1] * weight;
            r += pixels[i + 2] * weight;
            total += weight;
        }
        double max = Math.Max(r, Math.Max(g, b)) / total;
        if (max < 12) return DefaultAccent;
        double scale = 240 / max / total;
        return Color.FromRgb((byte)(r * scale), (byte)(g * scale), (byte)(b * scale));
    }

    /// <summary>The cover filling its place, smoothly scaled: a 1000 pixel cover in a small spot stays clean.</summary>
    public static ImageBrush Brush(BitmapSource art)
    {
        var brush = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    private static byte[] Shrink(BitmapSource art)
    {
        var picture = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        using (var dc = picture.RenderOpen())
            dc.DrawRectangle(new ImageBrush(art) { Stretch = Stretch.UniformToFill }, null, new Rect(0, 0, W, H));
        var small = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        small.Render(picture);
        var pixels = new byte[W * H * 4];
        small.CopyPixels(pixels, W * 4, 0);
        return pixels;
    }
}
