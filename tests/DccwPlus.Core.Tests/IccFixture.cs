using DccwPlus.Core.Colorimetry;

namespace DccwPlus.Core.Tests;

// Matrix/TRC display profile fixtures for the colorimetry tests.
internal static class IccFixture
{
    public static byte[] Profile(bool withChad, byte[]? transfer, bool signature = true, string deviceClass = "mntr", string colorSpace = "RGB ",
        bool matrix = true, bool lut = false, bool zeroMatrix = false, bool luminance = true)
    {
        var builder = new ProfileBuilder();
        var adapted = zeroMatrix ? new double[9] : AdaptedMatrix();
        if (matrix)
        {
            builder.Tag("rXYZ", Xyz(adapted[0], adapted[3], adapted[6]));
            builder.Tag("gXYZ", Xyz(adapted[1], adapted[4], adapted[7]));
            builder.Tag("bXYZ", Xyz(adapted[2], adapted[5], adapted[8]));
        }
        if (lut) builder.Tag("A2B0", new byte[12]);
        if (!zeroMatrix)
        {
            var d65 = ColorMath.ToXyz(ColorStandards.D65);
            builder.Tag("wtpt", Xyz(d65.X, d65.Y, d65.Z));
            if (luminance) builder.Tag("lumi", Xyz(0, 160, 0));
        }
        if (withChad) builder.Tag("chad", Sf32(ColorMath.AdaptationMatrix(ColorStandards.D65, ColorStandards.D50)));
        if (transfer is not null)
        {
            builder.Tag("rTRC", transfer);
            builder.Tag("gTRC", transfer);
            builder.Tag("bTRC", transfer);
        }
        return builder.Build(deviceClass, colorSpace, signature);
    }

    // A single u8Fixed8 entry: 563 encodes gamma 2.199. Zero entries mean an identity curve.
    public static byte[] Curve(int entry)
    {
        var data = new byte[entry == 0 ? 12 : 14];
        WriteFour(data, 0, "curv");
        WriteUInt(data, 8, entry == 0 ? 0u : 1u);
        if (entry != 0) { data[12] = (byte)(entry >> 8); data[13] = (byte)entry; }
        return data;
    }

    public static byte[] CurveTable(double gamma)
    {
        const int count = 256;
        var data = new byte[12 + count * 2];
        WriteFour(data, 0, "curv");
        WriteUInt(data, 8, count);
        for (int index = 0; index < count; index++)
        {
            int value = (int)Math.Round(Math.Pow(index / (count - 1.0), gamma) * 65535);
            data[12 + index * 2] = (byte)(value >> 8);
            data[13 + index * 2] = (byte)value;
        }
        return data;
    }

    // ICC parametric curve type 3 with the sRGB parameters.
    public static byte[] Parametric()
    {
        var data = new byte[12 + 5 * 4];
        WriteFour(data, 0, "para");
        data[8] = 0;
        data[9] = 3;
        double[] parameters = [2.4, 1 / 1.055, 0.055 / 1.055, 0, 0.04045];
        for (int index = 0; index < parameters.Length; index++) WriteFixed(data, 12 + index * 4, parameters[index]);
        return data;
    }

    // sRGB primaries expressed relative to D65, then adapted to the D50 PCS the way a matrix/TRC profile stores them.
    private static double[] AdaptedMatrix()
    {
        double[] luminance = [0.2126, 0.7152, 0.0722];
        Chromaticity[] vertices = [ColorStandards.Srgb.Primaries.Red, ColorStandards.Srgb.Primaries.Green, ColorStandards.Srgb.Primaries.Blue];
        var native = new double[9];
        for (int column = 0; column < 3; column++)
        {
            var xyz = ColorMath.ToXyz(vertices[column], luminance[column]);
            native[column] = xyz.X;
            native[3 + column] = xyz.Y;
            native[6 + column] = xyz.Z;
        }
        return ColorMath.Multiply(ColorMath.AdaptationMatrix(ColorStandards.D65, ColorStandards.D50), native);
    }

    private static byte[] Xyz(double x, double y, double z)
    {
        var data = new byte[20];
        WriteFour(data, 0, "XYZ ");
        WriteFixed(data, 8, x);
        WriteFixed(data, 12, y);
        WriteFixed(data, 16, z);
        return data;
    }

    private static byte[] Sf32(double[] values)
    {
        var data = new byte[8 + values.Length * 4];
        WriteFour(data, 0, "sf32");
        for (int index = 0; index < values.Length; index++) WriteFixed(data, 8 + index * 4, values[index]);
        return data;
    }

    private static void WriteFour(byte[] data, int offset, string text)
    {
        for (int index = 0; index < 4; index++) data[offset + index] = index < text.Length ? (byte)text[index] : (byte)' ';
    }

    private static void WriteUInt(byte[] data, int offset, uint value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }

    private static void WriteFixed(byte[] data, int offset, double value) => WriteUInt(data, offset, unchecked((uint)(int)Math.Round(value * 65536)));

    private sealed class ProfileBuilder
    {
        private readonly List<(string Signature, byte[] Data)> _tags = [];

        public void Tag(string signature, byte[] data) => _tags.Add((signature, data));

        public byte[] Build(string deviceClass, string colorSpace, bool signature)
        {
            int table = 132 + _tags.Count * 12;
            var placed = new List<(byte[] Data, int Offset)>();
            var entries = new List<(int Offset, int Size)>();
            int cursor = table;
            foreach (var (_, data) in _tags)
            {
                int index = placed.FindIndex(candidate => ReferenceEquals(candidate.Data, data));
                if (index < 0)
                {
                    index = placed.Count;
                    placed.Add((data, cursor));
                    cursor += data.Length + data.Length % 4;
                }
                entries.Add((placed[index].Offset, data.Length));
            }
            var profile = new byte[cursor];
            WriteUInt(profile, 0, (uint)cursor);
            profile[8] = 4;
            profile[9] = 0x30;
            WriteFour(profile, 12, deviceClass);
            WriteFour(profile, 16, colorSpace);
            WriteFour(profile, 20, "XYZ ");
            if (signature) WriteFour(profile, 36, "acsp");
            WriteUInt(profile, 128, (uint)_tags.Count);
            for (int index = 0; index < _tags.Count; index++)
            {
                int entry = 132 + index * 12;
                WriteFour(profile, entry, _tags[index].Signature);
                WriteUInt(profile, entry + 4, (uint)entries[index].Offset);
                WriteUInt(profile, entry + 8, (uint)entries[index].Size);
            }
            foreach (var (data, offset) in placed) data.CopyTo(profile, offset);
            return profile;
        }
    }
}
