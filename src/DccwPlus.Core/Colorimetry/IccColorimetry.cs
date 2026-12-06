using System.Buffers.Binary;

namespace DccwPlus.Core.Colorimetry;

// Status: read, matrix-missing, lut-profile, not-display, truncated or invalid.
// Adaptation: chad (the profile's own matrix), bradford-assumed (D50 to media white) or none.
public sealed record IccColorimetryReport(
    string Status,
    ColorPrimaries? Primaries = null,
    string? Adaptation = null,
    Chromaticity? MediaWhite = null,
    double? Luminance = null,
    string? TransferCurve = null,
    double? GammaRed = null,
    double? GammaGreen = null,
    double? GammaBlue = null);

// Reads the colorimetry a matrix/TRC display profile declares. A profile's coordinates are not a measurement of the panel.
public static class IccColorimetry
{
    public const int MaxBytes = 8 * 1024 * 1024;
    public static readonly string[] Statuses = ["read", "matrix-missing", "lut-profile", "not-display", "truncated", "invalid"];
    private static readonly int[] ParametricLengths = [4, 4, 5, 5, 7];

    public static IccColorimetryReport Read(ReadOnlySpan<byte> data)
    {
        if (data.Length is < 132 or > MaxBytes) return new("truncated");
        uint declared = ReadUInt(data, 0);
        if (declared < 132 || declared > (uint)data.Length) return new("truncated");
        if (data[36] != (byte)'a' || data[37] != (byte)'c' || data[38] != (byte)'s' || data[39] != (byte)'p') return new("invalid");
        if (FourCc(data, 12) != "mntr" || FourCc(data, 16) != "RGB") return new("not-display");
        if (!TryReadTags(data, (int)declared, out var tags)) return new("invalid");
        if (!TryReadXyz(data, tags, "rXYZ", out var red) || !TryReadXyz(data, tags, "gXYZ", out var green) || !TryReadXyz(data, tags, "bXYZ", out var blue))
            return new(tags.ContainsKey("A2B0") ? "lut-profile" : "matrix-missing");

        // The matrix columns are adapted to the D50 PCS. Undo that adaptation to describe the profile in its own white.
        var adapted = new[] { red.X, green.X, blue.X, red.Y, green.Y, blue.Y, red.Z, green.Z, blue.Z };
        bool hasWhite = TryReadXyz(data, tags, "wtpt", out var white) && ColorMath.FromXyz(white.X, white.Y, white.Z).IsValid;
        ColorPrimaries? primaries = null;
        string adaptation = "none";
        if (TryReadChad(data, tags, out var chad) && ColorMath.TryInvert(chad, out var inverse))
        {
            primaries = Describe(inverse, adapted);
            adaptation = "chad";
        }
        if (primaries is null)
        {
            var source = hasWhite
                ? ColorMath.FromXyz(white.X, white.Y, white.Z)
                : ColorMath.FromXyz(red.X + green.X + blue.X, red.Y + green.Y + blue.Y, red.Z + green.Z + blue.Z);
            if (ColorMath.TryInvert(ColorMath.AdaptationMatrix(source, ColorStandards.D50), out inverse))
            {
                primaries = Describe(inverse, adapted);
                adaptation = "bradford-assumed";
            }
        }
        primaries ??= Describe(ColorMath.IdentityMatrix, adapted);
        if (!primaries.IsValid) return new("invalid");

        var redCurve = ReadTransfer(data, tags, "rTRC");
        var greenCurve = ReadTransfer(data, tags, "gTRC");
        var blueCurve = ReadTransfer(data, tags, "bTRC");
        double? luminance = TryReadXyz(data, tags, "lumi", out var lumi) && lumi.Y > 0 ? lumi.Y : null;
        return new("read", primaries, adaptation, hasWhite ? ColorMath.FromXyz(white.X, white.Y, white.Z) : null, luminance,
            redCurve.Curve, redCurve.Gamma, greenCurve.Gamma, blueCurve.Gamma);
    }

    private static ColorPrimaries Describe(double[] inverse, double[] adapted)
    {
        var red = ColorMath.Transform(inverse, (adapted[0], adapted[3], adapted[6]));
        var green = ColorMath.Transform(inverse, (adapted[1], adapted[4], adapted[7]));
        var blue = ColorMath.Transform(inverse, (adapted[2], adapted[5], adapted[8]));
        return new(ColorMath.FromXyz(red.X, red.Y, red.Z), ColorMath.FromXyz(green.X, green.Y, green.Z), ColorMath.FromXyz(blue.X, blue.Y, blue.Z),
            ColorMath.FromXyz(red.X + green.X + blue.X, red.Y + green.Y + blue.Y, red.Z + green.Z + blue.Z));
    }

    private static bool TryReadTags(ReadOnlySpan<byte> data, int limit, out Dictionary<string, (int Offset, int Size)> tags)
    {
        tags = new(StringComparer.Ordinal);
        uint count = ReadUInt(data, 128);
        if (count > 4096 || 132L + count * 12L > limit) return false;
        for (int index = 0; index < count; index++)
        {
            int entry = 132 + index * 12;
            uint offset = ReadUInt(data, entry + 4), size = ReadUInt(data, entry + 8);
            if (offset > (uint)limit || size > (uint)limit - offset) return false;
            if (size < 4) continue;
            tags.TryAdd(FourCc(data, entry), ((int)offset, (int)size));
        }
        return true;
    }

    private static bool TryReadXyz(ReadOnlySpan<byte> data, Dictionary<string, (int Offset, int Size)> tags, string signature,
        out (double X, double Y, double Z) xyz)
    {
        xyz = default;
        if (!tags.TryGetValue(signature, out var tag) || tag.Size < 20 || FourCc(data, tag.Offset) != "XYZ") return false;
        xyz = (ReadFixed(data, tag.Offset + 8), ReadFixed(data, tag.Offset + 12), ReadFixed(data, tag.Offset + 16));
        return double.IsFinite(xyz.X) && double.IsFinite(xyz.Y) && double.IsFinite(xyz.Z);
    }

    private static bool TryReadChad(ReadOnlySpan<byte> data, Dictionary<string, (int Offset, int Size)> tags, out double[] matrix)
    {
        matrix = [];
        if (!tags.TryGetValue("chad", out var tag) || tag.Size < 44 || FourCc(data, tag.Offset) != "sf32") return false;
        var values = new double[9];
        for (int index = 0; index < 9; index++) values[index] = ReadFixed(data, tag.Offset + 8 + index * 4);
        matrix = values;
        return true;
    }

    private static (string Curve, double? Gamma) ReadTransfer(ReadOnlySpan<byte> data, Dictionary<string, (int Offset, int Size)> tags, string signature)
    {
        if (!tags.TryGetValue(signature, out var tag) || tag.Size < 12) return ("none", null);
        var body = data.Slice(tag.Offset, tag.Size);
        string type = FourCc(body, 0);
        if (type == "curv")
        {
            uint count = ReadUInt(body, 8);
            if (count == 0) return ("curv", 1.0);
            if (count == 1) return ("curv", body.Length >= 14 ? BinaryPrimitives.ReadUInt16BigEndian(body[12..]) / 256.0 : null);
            if (count > 65536 || 12L + count * 2L > body.Length) return ("curv", null);
            var table = new double[count];
            for (int index = 0; index < count; index++) table[index] = BinaryPrimitives.ReadUInt16BigEndian(body[(12 + index * 2)..]) / 65535.0;
            return ("curv", FitGamma(input => Sample(table, input)));
        }
        if (type == "para")
        {
            int function = BinaryPrimitives.ReadUInt16BigEndian(body[8..]);
            if (function is < 0 or > 4) return ("para", null);
            int length = ParametricLengths[function];
            if (12 + length * 4 > body.Length) return ("para", null);
            var parameters = new double[length];
            for (int index = 0; index < length; index++) parameters[index] = ReadFixed(body, 12 + index * 4);
            return ("para", FitGamma(input => Evaluate(function, parameters, input)));
        }
        return ("none", null);
    }

    private static double Sample(double[] table, double input)
    {
        double position = Math.Clamp(input, 0, 1) * (table.Length - 1);
        int index = Math.Min((int)position, table.Length - 2);
        double t = position - index;
        return table[index] + (table[index + 1] - table[index]) * t;
    }

    private static double Evaluate(int function, double[] p, double x)
    {
        double g = p[0], a = p[1], b = p[2], c = p[3];
        double Power(double value) => value > 0 ? Math.Pow(value, g) : 0;
        switch (function)
        {
            case 0: return x >= (a != 0 ? -b / a : 0) ? Power(a * x + b) : 0;
            case 1: return x >= (a != 0 ? -b / a : 0) ? Power(a * x + b) + c : c;
            case 2: return x >= p[4] ? Power(a * x + b) + c : c;
            case 3: return x >= p[4] ? Power(a * x + b) : c;
            default: return x >= p[4] ? Power(a * x + b) + p[5] : c * x + p[6];
        }
    }

    // Effective display gamma from the mid-tones: the exponent of the best power-law fit over 20-80% signal.
    private static double? FitGamma(Func<double, double> curve)
    {
        double numerator = 0, denominator = 0;
        for (int step = 4; step <= 16; step++)
        {
            double input = step / 20.0;
            double output = curve(input);
            if (!(output > 0) || output > 1.5 || !double.IsFinite(output)) return null;
            double logInput = Math.Log(input), logOutput = Math.Log(output);
            numerator += logInput * logOutput;
            denominator += logInput * logInput;
        }
        double gamma = numerator / denominator;
        return gamma is > 0.1 and < 10 ? gamma : null;
    }

    private static string FourCc(ReadOnlySpan<byte> data, int offset)
    {
        Span<char> chars = stackalloc char[4];
        for (int index = 0; index < 4; index++) chars[index] = (char)data[offset + index];
        return new string(chars).Trim();
    }

    private static uint ReadUInt(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    private static double ReadFixed(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32BigEndian(data[offset..]) / 65536.0;
}
