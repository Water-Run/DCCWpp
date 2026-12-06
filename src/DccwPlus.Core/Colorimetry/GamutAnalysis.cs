namespace DccwPlus.Core.Colorimetry;

// Coverage is the fraction of the reference gamut inside the display gamut; AreaRatio is the display area over the reference area.
public sealed record GamutCoverage(string Standard, double Coverage, double AreaRatio);

public sealed record WhitePointReport(
    Chromaticity Chromaticity,
    double Kelvin,
    double Duv,
    bool InRange,
    string NearestIlluminant,
    double DeltaUvToNearest,
    double DeltaUvToD65);

public sealed record GamutReport(
    string Source,
    ColorPrimaries Primaries,
    double Area,
    IReadOnlyList<GamutCoverage> Coverage,
    WhitePointReport White);

public static class GamutAnalysis
{
    // Source is "edid" or "icc". The result is derived from declared coordinates, not from a measurement.
    public static GamutReport Analyze(string source, ColorPrimaries primaries)
    {
        if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("A source is required.", nameof(source));
        if (!primaries.IsValid) throw new ArgumentException("Primaries must be valid chromaticities.", nameof(primaries));
        double area = ColorMath.GamutArea(primaries);
        var coverage = ColorStandards.Gamuts
            .Select(gamut => new GamutCoverage(gamut.Id, ColorMath.Coverage(primaries, gamut.Primaries), area / ColorMath.GamutArea(gamut.Primaries)))
            .ToArray();
        var temperature = ColorMath.CorrelatedColorTemperature(primaries.White);
        var nearest = ColorStandards.Illuminants
            .Select(illuminant => (illuminant.Id, Distance: ColorMath.DeltaUv(primaries.White, illuminant.Chromaticity)))
            .OrderBy(candidate => candidate.Distance)
            .First();
        var white = new WhitePointReport(primaries.White, temperature.Kelvin, temperature.Duv, temperature.InRange, nearest.Id, nearest.Distance,
            ColorMath.DeltaUv(primaries.White, ColorStandards.D65));
        return new(source, primaries, area, coverage, white);
    }
}
