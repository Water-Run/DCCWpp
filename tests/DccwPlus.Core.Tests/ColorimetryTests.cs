using DccwPlus.Core.Colorimetry;
using Xunit;

namespace DccwPlus.Core.Tests;

public sealed class ColorimetryTests
{
    [Theory]
    [InlineData(380, 0.1741, 0.0050)]
    [InlineData(480, 0.0913, 0.1327)]
    [InlineData(520, 0.0743, 0.8338)]
    [InlineData(555, 0.3374, 0.6588)]
    [InlineData(600, 0.6270, 0.3725)]
    [InlineData(700, 0.7347, 0.2653)]
    public void SpectralLocusMatchesTheStandardObserver(int wavelength, double x, double y)
    {
        var locus = Cie1931.Locus(wavelength);
        Assert.Equal(x, locus.X, 3);
        Assert.Equal(y, locus.Y, 3);
    }

    [Fact]
    public void EqualEnergyWhiteIsNeutral()
    {
        var (x, y, z) = Cie1931.Integrate(_ => 1);
        var white = ColorMath.FromXyz(x, y, z);
        Assert.Equal(1.0 / 3, white.X, 3);
        Assert.Equal(1.0 / 3, white.Y, 3);
    }

    [Fact]
    public void PrimariesOnTheSpectrumLimitStayValid()
    {
        // A wide-gamut red at (0.680, 0.320) lands exactly on x + y = 1 once EDID stores it in steps of 1/1024.
        Assert.True(new Chromaticity(696 / 1024.0, 328 / 1024.0).IsValid);
        Assert.True(Cie1931.Locus(700).IsValid);
        Assert.False(new Chromaticity(0.7, 0.4).IsValid);
        Assert.False(new Chromaticity(0, 0.3).IsValid);
        Assert.False(default(Chromaticity).IsValid);
    }

    [Fact]
    public void ReferenceGamutAreasMatchPublishedValues()
    {
        Assert.Equal(0.11205, ColorMath.GamutArea(ColorStandards.Srgb.Primaries), 1e-5);
        Assert.Equal(0.15115, ColorMath.GamutArea(ColorStandards.AdobeRgb.Primaries), 1e-5);
        Assert.Equal(0.15200, ColorMath.GamutArea(ColorStandards.DciP3.Primaries), 1e-5);
        Assert.Equal(0.15820, ColorMath.GamutArea(ColorStandards.Ntsc.Primaries), 1e-5);
        Assert.Equal(0.21187, ColorMath.GamutArea(ColorStandards.Rec2020.Primaries), 1e-5);
    }

    [Fact]
    public void CoverageIsTheSharedAreaOverTheReferenceArea()
    {
        var srgb = ColorStandards.Srgb.Primaries;
        var adobe = ColorStandards.AdobeRgb.Primaries;
        var p3 = ColorStandards.DciP3.Primaries;
        var rec2020 = ColorStandards.Rec2020.Primaries;
        // A wider gamut covers a narrower one completely; the narrower one covers only the area ratio.
        Assert.Equal(1, ColorMath.Coverage(srgb, srgb), 1e-9);
        Assert.Equal(1, ColorMath.Coverage(adobe, srgb), 1e-9);
        Assert.Equal(1, ColorMath.Coverage(p3, srgb), 1e-9);
        Assert.Equal(1, ColorMath.Coverage(rec2020, srgb), 1e-9);
        Assert.Equal(0.11205 / 0.15115, ColorMath.Coverage(srgb, adobe), 1e-6);
        Assert.Equal(0.11205 / 0.15200, ColorMath.Coverage(srgb, p3), 1e-6);
        // The sRGB blue primary sits below the NTSC blue-to-red edge, so a sliver of sRGB falls outside NTSC:
        // 0.11205 - 0.00375 = 0.10830 shared, over the 0.15820 NTSC area.
        Assert.InRange(ColorMath.Coverage(srgb, ColorStandards.Ntsc.Primaries), 0.68, 0.69);
    }

    [Fact]
    public void CoverageHandlesDisjointAndPartialGamuts()
    {
        var left = new ColorPrimaries(new(0.05, 0.05), new(0.10, 0.05), new(0.05, 0.10), new(1.0 / 3, 1.0 / 3));
        var right = new ColorPrimaries(new(0.60, 0.05), new(0.70, 0.05), new(0.60, 0.10), new(1.0 / 3, 1.0 / 3));
        var half = new ColorPrimaries(new(0.05, 0.05), new(0.20, 0.05), new(0.05, 0.10), new(1.0 / 3, 1.0 / 3));
        Assert.Equal(0, ColorMath.Coverage(left, right), 1e-9);
        Assert.Equal(1, ColorMath.Coverage(half, left), 1e-9);
        Assert.Equal(1.0 / 3, ColorMath.Coverage(left, half), 1e-9);
        Assert.Equal(0, ColorMath.Coverage(left, left with { Red = new(0.05, 0.05), Green = new(0.05, 0.05), Blue = new(0.05, 0.05) }), 1e-9);
    }

    [Fact]
    public void PlanckianLocusMatchesKnownPoints()
    {
        var a = ColorMath.Planckian(2856);
        Assert.Equal(0.4476, a.X, 2e-4);
        Assert.Equal(0.4074, a.Y, 2e-4);
        var d65 = ColorMath.Planckian(6504);
        Assert.Equal(0.3135, d65.X, 2e-4);
        Assert.Equal(0.3237, d65.Y, 2e-4);
    }

    [Fact]
    public void CorrelatedColorTemperatureFollowsTheLocus()
    {
        var d65 = ColorMath.CorrelatedColorTemperature(ColorStandards.D65);
        Assert.InRange(d65.Kelvin, 6480, 6530);
        Assert.InRange(d65.Duv, 0.0028, 0.0036);
        Assert.True(d65.InRange);

        var a = ColorMath.CorrelatedColorTemperature(ColorStandards.Illuminants.Single(i => i.Id == "A").Chromaticity);
        Assert.InRange(a.Kelvin, 2845, 2870);
        Assert.InRange(Math.Abs(a.Duv), 0, 0.0006);

        var magenta = ColorMath.CorrelatedColorTemperature(new(0.30, 0.25));
        Assert.True(magenta.Duv < 0);
        var green = ColorMath.CorrelatedColorTemperature(new(0.30, 0.38));
        Assert.True(green.Duv > 0);

        Assert.False(ColorMath.CorrelatedColorTemperature(default).InRange);
        Assert.True(double.IsNaN(ColorMath.CorrelatedColorTemperature(default).Kelvin));
    }

    [Fact]
    public void BradfordAdaptationMovesOneWhiteToAnother()
    {
        var matrix = ColorMath.AdaptationMatrix(ColorStandards.D65, ColorStandards.D50);
        var adapted = ColorMath.Transform(matrix, ColorMath.ToXyz(ColorStandards.D65));
        var d50 = ColorMath.ToXyz(ColorStandards.D50);
        Assert.Equal(d50.X, adapted.X, 4);
        Assert.Equal(1, adapted.Y, 6);
        Assert.Equal(d50.Z, adapted.Z, 4);
        Assert.True(ColorMath.TryInvert(matrix, out var inverse));
        var round = ColorMath.Multiply(matrix, inverse);
        Assert.Equal(1, round[0], 9);
        Assert.Equal(0, round[1], 9);
        Assert.Equal(1, round[8], 9);
        Assert.False(ColorMath.TryInvert([0, 0, 0, 0, 0, 0, 0, 0, 0], out _));
        Assert.Throws<InvalidOperationException>(() => ColorMath.Invert([1, 1, 1, 1, 1, 1, 1, 1, 1]));
    }

    [Fact]
    public void GamutReportCoversEveryReferenceAndDescribesTheWhite()
    {
        var report = GamutAnalysis.Analyze("edid", ColorStandards.Srgb.Primaries);
        Assert.Equal("edid", report.Source);
        Assert.Equal(["srgb", "adobe-rgb", "dci-p3", "ntsc", "rec2020"], report.Coverage.Select(entry => entry.Standard));
        Assert.Equal(1, report.Coverage[0].Coverage, 6);
        Assert.Equal(1, report.Coverage[0].AreaRatio, 6);
        Assert.InRange(report.Coverage[3].AreaRatio, 0.70, 0.72);
        Assert.Equal("D65", report.White.NearestIlluminant);
        Assert.Equal(0, report.White.DeltaUvToNearest, 9);
        Assert.Equal(0, report.White.DeltaUvToD65, 6);
        Assert.Throws<ArgumentException>(() => GamutAnalysis.Analyze("edid", new(new(0, 0), new(0.3, 0.6), new(0.15, 0.06), ColorStandards.D65)));
        Assert.Throws<ArgumentException>(() => GamutAnalysis.Analyze(" ", ColorStandards.Srgb.Primaries));
    }

    [Fact]
    public void ChromaticityDiagramFillsTheLocusAndLeavesTheOutsideTransparent()
    {
        const int width = 80, height = 90;
        var pixels = CieDiagram.Render(width, height);
        Assert.Equal(width * height * 4, pixels.Length);

        (byte B, byte G, byte R, byte A) At(Chromaticity chromaticity)
        {
            var (x, y) = CieDiagram.ToPixel(chromaticity, width, height);
            int offset = ((int)y * width + (int)x) * 4;
            return (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
        }

        var white = At(ColorStandards.D65);
        Assert.Equal(255, white.A);
        Assert.True(white.R > 235 && white.G > 235 && white.B > 235);

        var red = At(ColorStandards.Srgb.Primaries.Red);
        Assert.Equal(255, red.A);
        Assert.True(red.R > 200 && red.R > red.G && red.R > red.B);

        var green = At(ColorStandards.Srgb.Primaries.Green);
        Assert.True(green.G > 200 && green.G > green.R && green.G > green.B);

        var blue = At(ColorStandards.Srgb.Primaries.Blue);
        Assert.True(blue.B > 150 && blue.B > blue.R && blue.B > blue.G);

        Assert.Equal(0, At(new(0.76, 0.05)).A);
        Assert.Equal(0, At(new(0.05, 0.85)).A);
        Assert.Equal(0, At(new(0.79, 0.89)).A);

        var back = CieDiagram.FromPixel(CieDiagram.ToPixel(new(0.31, 0.33), width, height).X, CieDiagram.ToPixel(new(0.31, 0.33), width, height).Y, width, height);
        Assert.Equal(0.31, back.X, 9);
        Assert.Equal(0.33, back.Y, 9);

        Assert.Throws<ArgumentOutOfRangeException>(() => CieDiagram.Render(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => CieDiagram.Render(10, 5000));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cie1931.SpectralLocus(300, 700));
    }
}
