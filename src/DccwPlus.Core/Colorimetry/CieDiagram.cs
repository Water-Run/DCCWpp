namespace DccwPlus.Core.Colorimetry;

// Illustrative CIE 1931 chromaticity diagram. The fill is an sRGB approximation for orientation, not a colorimetric rendering.
public static class CieDiagram
{
    public const double MinX = 0, MaxX = 0.8, MinY = 0, MaxY = 0.9;
    public const int MaxDimension = 4096;

    public static (double X, double Y) ToPixel(Chromaticity chromaticity, int width, int height) =>
        ((chromaticity.X - MinX) / (MaxX - MinX) * width, (MaxY - chromaticity.Y) / (MaxY - MinY) * height);

    public static Chromaticity FromPixel(double x, double y, int width, int height) =>
        new(MinX + x / width * (MaxX - MinX), MaxY - y / height * (MaxY - MinY));

    // BGRA8 pixels. Pixels outside the spectral locus are transparent.
    public static byte[] Render(int width, int height)
    {
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(width), "The chromaticity diagram must fit within 4096 by 4096 pixels.");
        var pixels = new byte[width * height * 4];
        var locus = Cie1931.SpectralLocus(380, 700);
        Span<double> crossings = stackalloc double[16];
        for (int row = 0; row < height; row++)
        {
            double y = MaxY - (row + 0.5) / height * (MaxY - MinY);
            crossings.Clear();
            int count = 0;
            for (int index = 0; index < locus.Length; index++)
            {
                var a = locus[index];
                var b = locus[(index + 1) % locus.Length];
                if ((a.Y <= y) == (b.Y <= y)) continue;
                if (count < crossings.Length) crossings[count++] = a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X);
            }
            if (count < 2 || count % 2 != 0) continue;
            crossings[..count].Sort();
            for (int pair = 0; pair < count; pair += 2)
            {
                int first = Math.Max(0, (int)Math.Ceiling((crossings[pair] - MinX) / (MaxX - MinX) * width - 0.5));
                int last = Math.Min(width - 1, (int)Math.Floor((crossings[pair + 1] - MinX) / (MaxX - MinX) * width - 0.5));
                for (int column = first; column <= last; column++)
                    Fill(pixels.AsSpan((row * width + column) * 4, 4), FromPixel(column + 0.5, row + 0.5, width, height));
            }
        }
        return pixels;
    }

    private static void Fill(Span<byte> pixel, Chromaticity chromaticity)
    {
        var (r, g, b) = ColorMath.SrgbPreview(chromaticity);
        if (r == 0 && g == 0 && b == 0) return;
        pixel[0] = b;
        pixel[1] = g;
        pixel[2] = r;
        pixel[3] = 255;
    }
}
