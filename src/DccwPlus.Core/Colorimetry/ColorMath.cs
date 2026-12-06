namespace DccwPlus.Core.Colorimetry;

public readonly record struct CorrelatedColorTemperature(double Kelvin, double Duv, bool InRange);

// Colorimetry helpers. Nothing here reads or changes a display; every result is derived from the supplied coordinates.
public static class ColorMath
{
    public const double SecondRadiationConstantNanometers = 1.4388e7;
    public const double MinimumTemperature = 1000;
    public const double MaximumTemperature = 30000;

    private static readonly double[] Bradford = [0.8951, 0.2664, -0.1614, -0.7502, 1.7135, 0.0367, 0.0389, -0.0685, 1.0296];
    private static readonly double[] BradfordInverse = Invert(Bradford);
    private static readonly double[] SrgbFromXyz = [3.2404542, -1.5371385, -0.4985314, -0.9692660, 1.8760108, 0.0415560, 0.0556434, -0.2040259, 1.0572252];
    private static readonly double[] Identity = [1, 0, 0, 0, 1, 0, 0, 0, 1];

    public static Chromaticity FromXyz(double x, double y, double z)
    {
        double sum = x + y + z;
        return sum > 0 && double.IsFinite(sum) ? new(x / sum, y / sum) : default;
    }

    public static (double X, double Y, double Z) ToXyz(Chromaticity chromaticity, double luminance = 1) =>
        (chromaticity.X / chromaticity.Y * luminance, luminance, chromaticity.Z / chromaticity.Y * luminance);

    public static double TriangleArea(Chromaticity a, Chromaticity b, Chromaticity c) =>
        Math.Abs(a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y)) / 2;

    public static double GamutArea(ColorPrimaries primaries) => TriangleArea(primaries.Red, primaries.Green, primaries.Blue);

    // Fraction of the reference gamut that the display gamut covers in the xy plane.
    public static double Coverage(ColorPrimaries display, ColorPrimaries reference)
    {
        double referenceArea = GamutArea(reference);
        if (!(referenceArea > 1e-9)) return 0;
        var subject = Orient(display.Red, display.Green, display.Blue);
        var clip = Orient(reference.Red, reference.Green, reference.Blue);
        for (int index = 0; index < 3; index++) subject = ClipEdge(subject, clip[index], clip[(index + 1) % 3]);
        return Math.Clamp(PolygonArea(subject) / referenceArea, 0, 1);
    }

    // CIE 1976 u'v' coordinates.
    public static (double U, double V) ToUv(Chromaticity chromaticity)
    {
        double denominator = -2 * chromaticity.X + 12 * chromaticity.Y + 3;
        return (4 * chromaticity.X / denominator, 9 * chromaticity.Y / denominator);
    }

    // CIE 1960 UCS (u, v) coordinates. CCT and Duv are defined by distance in this diagram.
    public static (double U, double V) ToUv1960(Chromaticity chromaticity)
    {
        double denominator = -2 * chromaticity.X + 12 * chromaticity.Y + 3;
        return (4 * chromaticity.X / denominator, 6 * chromaticity.Y / denominator);
    }

    // Distance in CIE 1976 u'v', used to compare a white with a reference illuminant.
    public static double DeltaUv(Chromaticity a, Chromaticity b)
    {
        var (ua, va) = ToUv(a);
        var (ub, vb) = ToUv(b);
        return Math.Sqrt((ua - ub) * (ua - ub) + (va - vb) * (va - vb));
    }

    // Planckian locus from Planck's law integrated against the CIE 1931 observer.
    public static Chromaticity Planckian(double kelvin)
    {
        if (!(kelvin > 0) || !double.IsFinite(kelvin)) throw new ArgumentOutOfRangeException(nameof(kelvin));
        var (x, y, z) = Cie1931.Integrate(wavelength =>
            Math.Pow(wavelength, -5) / (Math.Exp(SecondRadiationConstantNanometers / (wavelength * kelvin)) - 1));
        return FromXyz(x, y, z);
    }

    // Closest point on the Planckian locus in the CIE 1960 UCS. Positive Duv is above the locus (greener), negative is below (more magenta).
    public static CorrelatedColorTemperature CorrelatedColorTemperature(Chromaticity white)
    {
        if (!white.IsValid) return new(double.NaN, double.NaN, false);
        var (u, v) = ToUv1960(white);
        double Distance(double kelvin)
        {
            var (lu, lv) = ToUv1960(Planckian(kelvin));
            return (lu - u) * (lu - u) + (lv - v) * (lv - v);
        }

        const double step = 50;
        double best = MinimumTemperature, bestDistance = double.MaxValue;
        for (double kelvin = MinimumTemperature; kelvin <= MaximumTemperature; kelvin += step)
        {
            double distance = Distance(kelvin);
            if (distance < bestDistance) { bestDistance = distance; best = kelvin; }
        }
        double low = Math.Max(MinimumTemperature, best - step), high = Math.Min(MaximumTemperature, best + step);
        for (int iteration = 0; iteration < 40; iteration++)
        {
            double left = low + (high - low) / 3, right = high - (high - low) / 3;
            if (Distance(left) < Distance(right)) high = right; else low = left;
        }
        double temperature = (low + high) / 2;
        var (pu, pv) = ToUv1960(Planckian(temperature));
        var (qu, qv) = ToUv1960(Planckian(temperature + 1));
        double side = (u - pu) * (qv - pv) - (v - pv) * (qu - pu);
        double duv = Math.Sqrt((u - pu) * (u - pu) + (v - pv) * (v - pv));
        bool inRange = temperature > MinimumTemperature + 1 && temperature < MaximumTemperature - 1;
        return new(temperature, side >= 0 ? duv : -duv, inRange);
    }

    public static (double X, double Y, double Z) Transform(double[] matrix, (double X, double Y, double Z) value) =>
        (matrix[0] * value.X + matrix[1] * value.Y + matrix[2] * value.Z,
         matrix[3] * value.X + matrix[4] * value.Y + matrix[5] * value.Z,
         matrix[6] * value.X + matrix[7] * value.Y + matrix[8] * value.Z);

    public static double[] Multiply(double[] a, double[] b)
    {
        var result = new double[9];
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                result[row * 3 + column] = a[row * 3] * b[column] + a[row * 3 + 1] * b[3 + column] + a[row * 3 + 2] * b[6 + column];
        return result;
    }

    public static double[] Invert(double[] matrix) =>
        TryInvert(matrix, out var inverse) ? inverse : throw new InvalidOperationException("The matrix is singular.");

    public static bool TryInvert(double[] m, out double[] inverse)
    {
        double c00 = m[4] * m[8] - m[5] * m[7], c01 = m[5] * m[6] - m[3] * m[8], c02 = m[3] * m[7] - m[4] * m[6];
        double determinant = m[0] * c00 + m[1] * c01 + m[2] * c02;
        if (Math.Abs(determinant) < 1e-12 || !double.IsFinite(determinant)) { inverse = []; return false; }
        inverse =
        [
            c00 / determinant, (m[2] * m[7] - m[1] * m[8]) / determinant, (m[1] * m[5] - m[2] * m[4]) / determinant,
            c01 / determinant, (m[0] * m[8] - m[2] * m[6]) / determinant, (m[2] * m[3] - m[0] * m[5]) / determinant,
            c02 / determinant, (m[1] * m[6] - m[0] * m[7]) / determinant, (m[0] * m[4] - m[1] * m[3]) / determinant,
        ];
        return true;
    }

    // Bradford chromatic adaptation from the source white to the target white.
    public static double[] AdaptationMatrix(Chromaticity source, Chromaticity target)
    {
        var coneSource = Transform(Bradford, ToXyz(source));
        var coneTarget = Transform(Bradford, ToXyz(target));
        double[] scale = [coneTarget.X / coneSource.X, 0, 0, 0, coneTarget.Y / coneSource.Y, 0, 0, 0, coneTarget.Z / coneSource.Z];
        return Multiply(Multiply(BradfordInverse, scale), Bradford);
    }

    public static (double R, double G, double B) LinearSrgb((double X, double Y, double Z) xyz) => Transform(SrgbFromXyz, xyz);

    // An sRGB preview of a chromaticity at full brightness, for orientation only. The channels are normalised to the brightest one.
    public static (byte R, byte G, byte B) SrgbPreview(Chromaticity chromaticity)
    {
        var (r, g, b) = LinearSrgb(ToXyz(chromaticity));
        double minimum = Math.Min(r, Math.Min(g, b));
        if (minimum < 0) { r -= minimum; g -= minimum; b -= minimum; }
        double maximum = Math.Max(r, Math.Max(g, b));
        if (!(maximum > 0) || !double.IsFinite(maximum)) return (0, 0, 0);
        return (Encode(r / maximum), Encode(g / maximum), Encode(b / maximum));
    }

    private static byte Encode(double linear) =>
        (byte)Math.Clamp(Math.Round(255 * (linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055)), 0, 255);

    public static double[] IdentityMatrix => Identity;

    private static List<(double X, double Y)> Orient(Chromaticity a, Chromaticity b, Chromaticity c)
    {
        var polygon = new List<(double X, double Y)> { (a.X, a.Y), (b.X, b.Y), (c.X, c.Y) };
        double signed = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (signed < 0) polygon.Reverse();
        return polygon;
    }

    // Sutherland-Hodgman clip of a convex polygon against one edge of a counter-clockwise clip polygon.
    private static List<(double X, double Y)> ClipEdge(List<(double X, double Y)> subject, (double X, double Y) a, (double X, double Y) b)
    {
        var result = new List<(double X, double Y)>(subject.Count + 1);
        for (int index = 0; index < subject.Count; index++)
        {
            var current = subject[index];
            var previous = subject[(index + subject.Count - 1) % subject.Count];
            double currentSide = Side(a, b, current), previousSide = Side(a, b, previous);
            if (currentSide >= 0)
            {
                if (previousSide < 0) result.Add(Crossing(previous, current, previousSide, currentSide));
                result.Add(current);
            }
            else if (previousSide >= 0) result.Add(Crossing(previous, current, previousSide, currentSide));
        }
        return result;
    }

    private static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) p) =>
        (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    private static (double X, double Y) Crossing((double X, double Y) from, (double X, double Y) to, double fromSide, double toSide)
    {
        double t = fromSide / (fromSide - toSide);
        return (from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
    }

    private static double PolygonArea(List<(double X, double Y)> polygon)
    {
        double sum = 0;
        for (int index = 0; index < polygon.Count; index++)
        {
            var a = polygon[index];
            var b = polygon[(index + 1) % polygon.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }
}
