using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>
/// Some programs only come with a small icon. Asked for a large one, Windows then puts the small one in the middle
/// of a thin frame, or of empty space. Here that is noticed and put right.
/// </summary>
internal static class AppPictures
{
    /// <summary>A picture that fills less than this of its place is enlarged.</summary>
    private const double Least = 0.7;

    /// <summary>
    /// Whether the colours still have their full strength where the picture is half see-through. Windows gives icons like that
    /// and other pictures the other way, without saying which. Taken for the wrong one, every soft edge gets a bright, jagged rim.
    /// </summary>
    public static bool Straight(byte[] pixels)
    {
        for (int i = 0; i + 3 < pixels.Length; i += 4)
            if (pixels[i + 3] is > 0 and var a && (pixels[i] > a + 1 || pixels[i + 1] > a + 1 || pixels[i + 2] > a + 1)) return true;
        return false;
    }

    private static byte[] Pixels(BitmapSource picture)
    {
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>A see-through line all the way around, with a small picture inside: Windows' frame, not the app's own art.</summary>
    public static bool Framed(BitmapSource picture)
    {
        int w = picture.PixelWidth, h = picture.PixelHeight, line = 0, all = 0;
        if (w < 40 || h < 40) return false;
        var pixels = Pixels(picture);
        byte A(int x, int y) => pixels[(y * w + x) * 4 + 3];
        for (int i = 2; i < w - 2; i++) { all += 2; line += Faint(A(i, 0)) + Faint(A(i, h - 1)); }
        for (int i = 2; i < h - 2; i++) { all += 2; line += Faint(A(0, i)) + Faint(A(w - 1, i)); }
        if (line < all * 0.96) return false;
        // Between the frame and the picture there is nothing.
        int solid = 0, ring = 0, near = w / 8;
        for (int y = 3; y < h - 3; y++)
            for (int x = 3; x < w - 3; x++)
                if (x < near || y < near || x >= w - near || y >= h - near) { ring++; if (A(x, y) > 128) solid++; }
        return solid < ring * 0.02;

        static int Faint(byte alpha) => alpha is > 8 and < 200 ? 1 : 0;
    }

    /// <summary>Without the empty space around it, if there is a lot of that. Otherwise as it was.</summary>
    public static BitmapSource Filled(BitmapSource picture)
    {
        int w = picture.PixelWidth, h = picture.PixelHeight, left = w, top = h, right = -1, bottom = -1;
        var pixels = Pixels(picture);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (pixels[(y * w + x) * 4 + 3] > 24)
                {
                    (left, right) = (Math.Min(left, x), Math.Max(right, x));
                    (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
                }
        if (right < 0) return picture;
        int wide = right - left + 1, high = bottom - top + 1, side = Math.Max(wide, high);
        if (side >= Math.Max(w, h) * Least || side < 8) return picture;
        side = Math.Min(Math.Min(w, h), side + Math.Max(2, side / 12)); // A little air, like other icons have.
        int x0 = Math.Clamp((left + right + 1 - side) / 2, 0, w - side), y0 = Math.Clamp((top + bottom + 1 - side) / 2, 0, h - side);
        var cut = new WriteableBitmap(new CroppedBitmap(picture, new Int32Rect(x0, y0, side, side)));
        cut.Freeze();
        return cut;
    }
}
