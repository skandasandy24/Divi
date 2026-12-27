using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Divi;

/// <summary>The main colour of the user's wallpaper, for the bar. Read on this PC, nothing is kept.</summary>
internal static class Wallpaper
{
    private const int W = 48, H = 27;
    private static (string Path, DateTime Written)? _of;
    private static Color _vivid = Color.FromRgb(0x8A, 0x92, 0xA8);

    /// <summary>For tests: this colour instead of the wallpaper's.</summary>
    internal static Color? Pretend { get; set; }

    /// <summary>As bright as it goes. Asked for often, so the picture is only read again when it changed.</summary>
    public static Color Vivid
    {
        get
        {
            if (Pretend is { } pretend) return pretend;
            try
            {
                // Windows' own copy of the picture that shows now, also with a slideshow.
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
                using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
                if (desktop?.GetValue("WallPaper") is not string { Length: > 0 } || !File.Exists(path)) path = "";
                var now = (path, path == "" ? default : File.GetLastWriteTimeUtc(path));
                if (now == _of) return _vivid;
                _of = now;
                _vivid = path == "" ? Plain() : Strongest(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or System.Security.SecurityException or System.Runtime.InteropServices.COMException) { /* The last colour stays. */ }
            return _vivid;
        }
    }

    /// <summary>A desktop of one colour, without a picture.</summary>
    private static Color Plain()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
        var parts = (key?.GetValue("Background") as string ?? "").Split(' ').Select(p => byte.TryParse(p, out byte b) ? b : (byte)0).ToArray();
        return parts.Length == 3 ? Brighten(parts[0], parts[1], parts[2]) : _vivid;
    }

    private static Color Strongest(string path)
    {
        var small = new BitmapImage();
        using (var file = File.OpenRead(path))
        {
            small.BeginInit();
            small.CacheOption = BitmapCacheOption.OnLoad;
            (small.DecodePixelWidth, small.DecodePixelHeight) = (W, H);
            small.StreamSource = file;
            small.EndInit();
        }
        var pixels = new byte[W * H * 4];
        new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, W * 4, 0);
        return Strongest(pixels);
    }

    /// <summary>One colour out of the most common family of colours. An average over all of them would only be mud.</summary>
    internal static Color Strongest(byte[] pixels)
    {
        const int families = 18;
        var sum = new (double R, double G, double B, double Weight)[families];
        (double R, double G, double B) all = default;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double b = pixels[i], g = pixels[i + 1], r = pixels[i + 2], high = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b)), span = high - low;
            all = (all.R + r, all.G + g, all.B + b);
            if (span < 14) continue;
            double hue = high == r ? (g - b) / span + 6 : high == g ? (b - r) / span + 2 : (r - g) / span + 4;
            double weight = span / 255 * (0.3 + high / 255);
            int family = (int)(hue % 6 / 6 * families) % families;
            var was = sum[family];
            sum[family] = (was.R + r * weight, was.G + g * weight, was.B + b * weight, was.Weight + weight);
        }
        // Neighbours count too: one colour often lies across two families.
        int best = Enumerable.Range(0, families).MaxBy(k => sum[k].Weight + 0.5 * (sum[(k + 1) % families].Weight + sum[(k + families - 1) % families].Weight));
        double count = pixels.Length / 4.0;
        if (sum[best].Weight < count * 0.006) return Brighten(all.R / count, all.G / count, all.B / count); // Nearly grey.
        return Brighten(sum[best].R / sum[best].Weight, sum[best].G / sum[best].Weight, sum[best].B / sum[best].Weight);
    }

    private static Color Brighten(double r, double g, double b)
    {
        double high = Math.Max(r, Math.Max(g, b));
        if (high < 8) return Color.FromRgb(0x8A, 0x92, 0xA8);
        double scale = 240 / high;
        return Color.FromRgb((byte)(r * scale), (byte)(g * scale), (byte)(b * scale));
    }
}

/// <summary>
/// The colour that the Transparency slider gives the bar: solid black at 0, and glass in the wallpaper's colour at the
/// end. Everything goes smoothly from one to the other.
/// </summary>
internal static class BarPaint
{
    /// <summary>The bar's own colour, without how see-through it is.</summary>
    /// <param name="plain">What it is without any wallpaper in it.</param>
    public static Color Base(double clear, Color plain)
    {
        double x = Math.Clamp(clear / Settings.MaxTransparency, 0, 1);
        return Mix(plain, Wallpaper.Vivid, x * x * (3 - 2 * x));
    }

    /// <summary>With half the brightness of the second colour, so white words stay readable on it.</summary>
    private static Color Mix(Color a, Color b, double part)
    {
        byte Of(byte x, byte y) => (byte)Math.Round(x + ((byte)(y * 0.5) - x) * part);
        return Color.FromRgb(Of(a.R, b.R), Of(a.G, b.G), Of(a.B, b.B));
    }

    public static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);
}
