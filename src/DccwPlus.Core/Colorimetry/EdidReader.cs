using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace DccwPlus.Core.Colorimetry;

public sealed record EdidHdrMetadata(
    bool SdrGamma,
    bool TraditionalHdrGamma,
    bool St2084,
    bool Hlg,
    bool StaticMetadataType1,
    double? MaxLuminance,
    double? MaxFrameAverageLuminance,
    double? MinLuminance);

// Status: read, truncated or invalid. Fields the monitor does not report stay null.
public sealed record EdidReport(
    string Status,
    string? Manufacturer = null,
    int? ProductCode = null,
    string? SerialNumber = null,
    string? ModelName = null,
    int? ManufactureYear = null,
    int? ManufactureWeek = null,
    string? Version = null,
    bool DigitalInput = false,
    double? DiagonalInches = null,
    double? Gamma = null,
    ColorPrimaries? Primaries = null,
    int? PreferredWidth = null,
    int? PreferredHeight = null,
    double? PreferredRefreshHz = null,
    int? MinVerticalHz = null,
    int? MaxVerticalHz = null,
    int? MaxPixelClockMegahertz = null,
    int ExtensionCount = 0,
    IReadOnlyList<string>? Colorimetry = null,
    EdidHdrMetadata? Hdr = null);

// Parses what a monitor reports about itself: the EDID base block and CTA-861 extensions. It never talks to the monitor.
public static class EdidReader
{
    public const int BaseLength = 128;
    public const int MaxExtensions = 8;
    public static readonly string[] Statuses = ["read", "truncated", "invalid"];
    private static ReadOnlySpan<byte> Header => [0, 255, 255, 255, 255, 255, 255, 0];
    // CTA-861 colorimetry data block. The first payload byte carries eight flags; the second only ICtCp (bit 6) and DCI-P3 (bit 7).
    private static readonly string[] ColorimetryFlags = ["xvycc601", "xvycc709", "sycc601", "opycc601", "oprgb", "bt2020-cycc", "bt2020-ycc", "bt2020-rgb"];
    private static readonly (int Bit, string Name)[] ExtendedColorimetryFlags = [(6, "ictcp"), (7, "dci-p3")];

    public static EdidReport Read(ReadOnlySpan<byte> edid)
    {
        if (edid.Length < BaseLength) return new("truncated");
        if (!edid[..8].SequenceEqual(Header) || Sum(edid[..BaseLength]) % 256 != 0) return new("invalid");

        string? modelName = null, serialText = null;
        int? preferredWidth = null, preferredHeight = null, minVertical = null, maxVertical = null, maxClock = null;
        double? preferredRefresh = null;
        for (int offset = 54; offset <= 108; offset += 18)
        {
            var descriptor = edid.Slice(offset, 18);
            int pixelClock = descriptor[0] | (descriptor[1] << 8);
            if (pixelClock == 0)
            {
                if (descriptor[2] != 0) continue;
                switch (descriptor[3])
                {
                    case 0xFF:
                        serialText = Text(descriptor[5..]);
                        break;
                    case 0xFC:
                        modelName = Text(descriptor[5..]);
                        break;
                    case 0xFD:
                        int flags = descriptor[4];
                        int minimum = descriptor[5] + ((flags & 1) != 0 ? 255 : 0);
                        int maximum = descriptor[6] + ((flags & 2) != 0 ? 255 : 0);
                        int clock = descriptor[9] * 10 + ((flags & 0x10) != 0 ? 2550 : 0);
                        if (minimum > 0) minVertical = minimum;
                        if (maximum > 0) maxVertical = maximum;
                        if (clock > 0) maxClock = clock;
                        break;
                }
                continue;
            }
            if (preferredWidth is not null) continue;
            int hActive = descriptor[2] + ((descriptor[4] & 0xF0) << 4), hBlank = descriptor[3] + ((descriptor[4] & 0x0F) << 8);
            int vActive = descriptor[5] + ((descriptor[7] & 0xF0) << 4), vBlank = descriptor[6] + ((descriptor[7] & 0x0F) << 8);
            long total = (long)(hActive + hBlank) * (vActive + vBlank);
            if (hActive > 0 && vActive > 0 && total > 0)
            {
                preferredWidth = hActive;
                preferredHeight = vActive;
                preferredRefresh = pixelClock * 10000.0 / total;
            }
        }

        uint serial = BinaryPrimitives.ReadUInt32LittleEndian(edid[12..]);
        var primaries = new ColorPrimaries(
            Coordinate(edid[25] >> 6, (edid[25] >> 4) & 3, edid[27], edid[28]),
            Coordinate((edid[25] >> 2) & 3, edid[25] & 3, edid[29], edid[30]),
            Coordinate(edid[26] >> 6, (edid[26] >> 4) & 3, edid[31], edid[32]),
            Coordinate((edid[26] >> 2) & 3, edid[26] & 3, edid[33], edid[34]));

        var colorimetry = new List<string>();
        EdidHdrMetadata? hdr = null;
        int extensions = edid[126];
        for (int index = 0; index < Math.Min(extensions, MaxExtensions) && edid.Length >= BaseLength * (index + 2); index++)
        {
            var block = edid.Slice(BaseLength * (index + 1), BaseLength);
            if (block[0] != 2 || Sum(block) % 256 != 0) continue;
            int limit = block[2];
            if (limit is < 4 or > 127) continue;
            for (int position = 4; position < limit;)
            {
                int header = block[position], length = header & 31;
                if (position + 1 + length > limit) break;
                var payload = block.Slice(position + 1, length);
                if ((header >> 5) == 7 && length >= 1)
                {
                    if (payload[0] == 5 && length >= 3) AddColorimetry(colorimetry, payload[1], payload[2]);
                    else if (payload[0] == 6 && length >= 6) hdr = ReadHdr(payload);
                }
                position += 1 + length;
            }
        }

        return new(
            "read",
            Manufacturer(edid),
            edid[10] | (edid[11] << 8),
            serialText ?? (serial is not (0 or uint.MaxValue) ? serial.ToString(CultureInfo.InvariantCulture) : null),
            modelName,
            edid[17] == 0 ? null : 1990 + edid[17],
            edid[16] is >= 1 and <= 54 ? edid[16] : null,
            edid[18] == 0 ? null : FormattableString.Invariant($"{edid[18]}.{edid[19]}"),
            (edid[20] & 0x80) != 0,
            edid[21] > 0 && edid[22] > 0 ? Math.Sqrt(edid[21] * edid[21] + edid[22] * edid[22]) / 2.54 : null,
            edid[23] == 0xFF ? null : (edid[23] + 100) / 100.0,
            primaries.IsValid ? primaries : null,
            preferredWidth,
            preferredHeight,
            preferredRefresh,
            minVertical,
            maxVertical,
            maxClock,
            extensions,
            colorimetry,
            hdr);
    }

    // Each coordinate is a 10-bit value: two low bits and eight high bits, in units of 1/1024.
    private static Chromaticity Coordinate(int lowX, int lowY, byte highX, byte highY) =>
        new(((highX << 2) | lowX) / 1024.0, ((highY << 2) | lowY) / 1024.0);

    private static string? Manufacturer(ReadOnlySpan<byte> edid)
    {
        int id = (edid[8] << 8) | edid[9];
        int first = (id >> 10) & 31, second = (id >> 5) & 31, third = id & 31;
        return first is >= 1 and <= 26 && second is >= 1 and <= 26 && third is >= 1 and <= 26
            ? new string([(char)('A' + first - 1), (char)('A' + second - 1), (char)('A' + third - 1)])
            : null;
    }

    private static string? Text(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.IndexOfAny((byte)0, (byte)10);
        if (length < 0) length = bytes.Length;
        if (length == 0) return null;
        foreach (byte value in bytes[..length]) if (value is < 0x20 or > 0x7E) return null;
        string text = Encoding.ASCII.GetString(bytes[..length]).Trim();
        return text.Length == 0 ? null : text;
    }

    private static void AddColorimetry(List<string> flags, byte first, byte second)
    {
        for (int bit = 0; bit < ColorimetryFlags.Length; bit++)
            if ((first & (1 << bit)) != 0 && !flags.Contains(ColorimetryFlags[bit])) flags.Add(ColorimetryFlags[bit]);
        foreach (var (bit, name) in ExtendedColorimetryFlags)
            if ((second & (1 << bit)) != 0 && !flags.Contains(name)) flags.Add(name);
    }

    private static EdidHdrMetadata ReadHdr(ReadOnlySpan<byte> payload)
    {
        int eotf = payload[1], metadata = payload[2];
        double? peak = Luminance(payload[3]);
        return new(
            (eotf & 1) != 0,
            (eotf & 2) != 0,
            (eotf & 4) != 0,
            (eotf & 8) != 0,
            (metadata & 1) != 0,
            peak,
            Luminance(payload[4]),
            peak is double maximum && payload[5] != 0 ? maximum * Math.Pow(payload[5] / 255.0, 2) / 100 : null);
    }

    // CTA-861 code value: 50 * 2^(cv/32) cd/m2.
    private static double? Luminance(byte code) => code == 0 ? null : 50 * Math.Pow(2, code / 32.0);

    private static int Sum(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        foreach (byte value in bytes) sum += value;
        return sum;
    }
}
