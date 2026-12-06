using System.Text.Json.Serialization;

namespace DccwPlus.Core.Colorimetry;

// CIE 1931 xy chromaticity. z = 1 - x - y is not stored.
public readonly record struct Chromaticity(double X, double Y)
{
    // z may be zero: the spectrum limit and wide-gamut red primaries sit on x + y = 1. The tolerance absorbs rounding from matrix math.
    public const double LimitTolerance = 1e-6;

    [property: JsonIgnore]
    public bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && X > 0 && Y > 0 && X + Y <= 1 + LimitTolerance;

    [property: JsonIgnore]
    public double Z => 1 - X - Y;

    public override string ToString() => FormattableString.Invariant($"({X:F4}, {Y:F4})");
}

public sealed record ColorPrimaries(Chromaticity Red, Chromaticity Green, Chromaticity Blue, Chromaticity White)
{
    [JsonIgnore]
    public bool IsValid => Red.IsValid && Green.IsValid && Blue.IsValid && White.IsValid;
}
