namespace DccwPlus.Core.Colorimetry;

// CIE 1931 2-degree standard observer colour-matching functions at 5 nm from 360 to 830 nm.
// Source: CIE 2019, Colour-matching functions of CIE 1931 standard colorimetric observer,
// (c) CIE, International Commission on Illumination, DOI 10.25039/CIE.DS.xvudnb9b, CC BY-SA 4.0.
// See THIRD_PARTY_NOTICES.md. The table is data, not code, and is kept separate from the math.
public static class Cie1931
{
    public const int MinWavelength = 360;
    public const int MaxWavelength = 830;
    public const int Step = 5;
    private const int Rows = (MaxWavelength - MinWavelength) / Step + 1;

    // x-bar, y-bar, z-bar per row.
    private static readonly double[] Data =
    [
        0.0001299, 0.000003917, 0.0006061,
        0.0002321, 0.000006965, 0.001086,
        0.0004149, 0.00001239, 0.001946,
        0.0007416, 0.00002202, 0.003486,
        0.001368, 0.000039, 0.00645,
        0.002236, 0.000064, 0.01055,
        0.004243, 0.00012, 0.02005,
        0.00765, 0.000217, 0.03621,
        0.01431, 0.000396, 0.06785,
        0.02319, 0.00064, 0.1102,
        0.04351, 0.00121, 0.2074,
        0.07763, 0.00218, 0.3713,
        0.13438, 0.004, 0.6456,
        0.21477, 0.0073, 1.03905,
        0.2839, 0.0116, 1.3856,
        0.3285, 0.01684, 1.62296,
        0.34828, 0.023, 1.74706,
        0.34806, 0.0298, 1.7826,
        0.3362, 0.038, 1.77211,
        0.3187, 0.048, 1.7441,
        0.2908, 0.06, 1.6692,
        0.2511, 0.0739, 1.5281,
        0.19536, 0.09098, 1.28764,
        0.1421, 0.1126, 1.0419,
        0.09564, 0.13902, 0.81295,
        0.05795, 0.1693, 0.6162,
        0.03201, 0.20802, 0.46518,
        0.0147, 0.2586, 0.3533,
        0.0049, 0.323, 0.272,
        0.0024, 0.4073, 0.2123,
        0.0093, 0.503, 0.1582,
        0.0291, 0.6082, 0.1117,
        0.06327, 0.71, 0.07825,
        0.1096, 0.7932, 0.05725,
        0.1655, 0.862, 0.04216,
        0.22575, 0.91485, 0.02984,
        0.2904, 0.954, 0.0203,
        0.3597, 0.9803, 0.0134,
        0.43345, 0.99495, 0.00875,
        0.51205, 1, 0.00575,
        0.5945, 0.995, 0.0039,
        0.6784, 0.9786, 0.00275,
        0.7621, 0.952, 0.0021,
        0.8425, 0.9154, 0.0018,
        0.9163, 0.87, 0.00165,
        0.9786, 0.8163, 0.0014,
        1.0263, 0.757, 0.0011,
        1.0567, 0.6949, 0.001,
        1.0622, 0.631, 0.0008,
        1.0456, 0.5668, 0.0006,
        1.0026, 0.503, 0.00034,
        0.9384, 0.4412, 0.00024,
        0.85445, 0.381, 0.00019,
        0.7514, 0.321, 0.0001,
        0.6424, 0.265, 0.00005,
        0.5419, 0.217, 0.00003,
        0.4479, 0.175, 0.00002,
        0.3608, 0.1382, 0.00001,
        0.2835, 0.107, 0,
        0.2187, 0.0816, 0,
        0.1649, 0.061, 0,
        0.1212, 0.04458, 0,
        0.0874, 0.032, 0,
        0.0636, 0.0232, 0,
        0.04677, 0.017, 0,
        0.0329, 0.01192, 0,
        0.0227, 0.00821, 0,
        0.01584, 0.005723, 0,
        0.01135916, 0.004102, 0,
        0.008110916, 0.002929, 0,
        0.005790346, 0.002091, 0,
        0.004109457, 0.001484, 0,
        0.002899327, 0.001047, 0,
        0.00204919, 0.00074, 0,
        0.001439971, 0.00052, 0,
        0.0009999493, 0.0003611, 0,
        0.0006900786, 0.0002492, 0,
        0.0004760213, 0.0001719, 0,
        0.0003323011, 0.00012, 0,
        0.0002348261, 0.0000848, 0,
        0.0001661505, 0.00006, 0,
        0.000117413, 0.0000424, 0,
        0.00008307527, 0.00003, 0,
        0.00005870652, 0.0000212, 0,
        0.00004150994, 0.00001499, 0,
        0.00002935326, 0.0000106, 0,
        0.00002067383, 0.0000074657, 0,
        0.00001455977, 0.0000052578, 0,
        0.00001025398, 0.0000037029, 0,
        0.000007221456, 0.0000026078, 0,
        0.000005085868, 0.0000018366, 0,
        0.000003581652, 0.0000012934, 0,
        0.000002522525, 0.00000091093, 0,
        0.000001776509, 0.00000064153, 0,
        0.000001251141, 0.00000045181, 0,
    ];

    private static readonly double[] OneNanometer = BuildOneNanometer();

    public static (double X, double Y, double Z) ColorMatching(double wavelength)
    {
        double position = (Math.Clamp(wavelength, MinWavelength, MaxWavelength) - MinWavelength) / Step;
        int index = Math.Min((int)position, Rows - 2);
        double t = position - index;
        int offset = index * 3;
        return (Lerp(Data[offset], Data[offset + 3], t), Lerp(Data[offset + 1], Data[offset + 4], t), Lerp(Data[offset + 2], Data[offset + 5], t));
    }

    // Chromaticity of monochromatic light of the given wavelength.
    public static Chromaticity Locus(double wavelength)
    {
        var (x, y, z) = ColorMatching(wavelength);
        return ColorMath.FromXyz(x, y, z);
    }

    public static Chromaticity[] SpectralLocus(int start = 380, int end = 700, int step = 1)
    {
        if (start < MinWavelength || end > MaxWavelength || start >= end || step < 1)
            throw new ArgumentOutOfRangeException(nameof(start), "The spectral locus range is outside 360-830 nm.");
        int count = (end - start) / step + 1;
        var locus = new Chromaticity[count];
        for (int index = 0; index < count; index++) locus[index] = Locus(start + index * step);
        return locus;
    }

    // Trapezoidal integration of a relative spectral power distribution against the observer at 1 nm.
    public static (double X, double Y, double Z) Integrate(Func<double, double> power)
    {
        double x = 0, y = 0, z = 0;
        int last = OneNanometer.Length / 3 - 1;
        for (int index = 0; index <= last; index++)
        {
            double weight = power(MinWavelength + index) * (index == 0 || index == last ? 0.5 : 1);
            x += weight * OneNanometer[index * 3];
            y += weight * OneNanometer[index * 3 + 1];
            z += weight * OneNanometer[index * 3 + 2];
        }
        return (x, y, z);
    }

    private static double[] BuildOneNanometer()
    {
        var values = new double[(MaxWavelength - MinWavelength + 1) * 3];
        for (int wavelength = MinWavelength; wavelength <= MaxWavelength; wavelength++)
        {
            var (x, y, z) = ColorMatching(wavelength);
            int offset = (wavelength - MinWavelength) * 3;
            values[offset] = x;
            values[offset + 1] = y;
            values[offset + 2] = z;
        }
        return values;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
