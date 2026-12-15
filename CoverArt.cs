using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Turns a song cover or video thumbnail into the colours behind the music page.</summary>
public static class CoverArt
{
    // Small on purpose: it is blurred anyway, and stretching it back up costs nothing.
    private const int W = 56, H = 30;
    /// <summary>Brightest the background may get, so white text always stays readable.</summary>
    private const double MaxBrightness = 0.46;

    public static readonly Color DefaultAccent = Color.FromRgb(0xC8, 0xC8, 0xD0);

    /// <summary>The cover, softly blurred and fading to transparent towards the lower right.</summary>
    public static BitmapSource Backdrop(BitmapSource? art)
    {
        double[] r = new double[W * H], g = new double[W * H], b = new double[W * H];
        if (art is null) Plain(r, g, b);
        else
        {
            var small = Shrink(art);
            for (int i = 0; i < W * H; i++) (b[i], g[i], r[i]) = (small[i * 4], small[i * 4 + 1], small[i * 4 + 2]);
            foreach (var channel in new[] { r, g, b }) Blur(channel);
        }

        // One dimming for the whole picture. Dimming only the bright parts turns yellow into olive.
        double brightest = 0;
        for (int i = 0; i < W * H; i++) brightest = Math.Max(brightest, (0.2126 * r[i] + 0.7152 * g[i] + 0.0722 * b[i]) / 255);
        double dim = Math.Min(1, MaxBrightness / Math.Max(brightest, 0.01));

        var pixels = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                double grey = 0.2126 * r[i] + 0.7152 * g[i] + 0.0722 * b[i];
                double Rich(double c) => Math.Clamp(grey + (c - grey) * 1.45, 0, 255);
                double red = Rich(r[i]), green = Rich(g[i]), blue = Rich(b[i]);
                double alpha = 1 - 0.55 * (0.65 * x / W + 0.35 * y / H);
                pixels[i * 4] = (byte)(blue * dim * alpha);
                pixels[i * 4 + 1] = (byte)(green * dim * alpha);
                pixels[i * 4 + 2] = (byte)(red * dim * alpha);
                pixels[i * 4 + 3] = (byte)(255 * alpha);
            }
        }
        var result = BitmapSource.Create(W, H, 96, 96, PixelFormats.Pbgra32, null, pixels, W * 4);
        result.Freeze();
        return result;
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

    /// <summary>Three box blurs in each direction come very close to a true soft blur.</summary>
    private static void Blur(double[] channel)
    {
        const int reach = 6;
        var copy = new double[channel.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    double sum = 0;
                    for (int k = -reach; k <= reach; k++) sum += channel[y * W + Math.Clamp(x + k, 0, W - 1)];
                    copy[y * W + x] = sum / (reach * 2 + 1);
                }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    double sum = 0;
                    for (int k = -reach; k <= reach; k++) sum += copy[Math.Clamp(y + k, 0, H - 1) * W + x];
                    channel[y * W + x] = sum / (reach * 2 + 1);
                }
        }
    }

    /// <summary>A calm slate blue for players that don't share a picture.</summary>
    private static void Plain(double[] r, double[] g, double[] b)
    {
        for (int i = 0; i < r.Length; i++)
        {
            double across = (double)(i % W) / W;
            (r[i], g[i], b[i]) = (62 - 24 * across, 74 - 26 * across, 104 - 30 * across);
        }
    }
}
