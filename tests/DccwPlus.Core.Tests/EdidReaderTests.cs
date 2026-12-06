using System.Text;
using DccwPlus.Core.Colorimetry;
using Xunit;

namespace DccwPlus.Core.Tests;

public sealed class EdidReaderTests
{
    [Fact]
    public void BaseBlockAndCtaExtensionAreReported()
    {
        var report = EdidReader.Read(Edid(ColorStandards.Srgb.Primaries, CtaExtension()));
        Assert.Equal("read", report.Status);
        Assert.Equal("DEL", report.Manufacturer);
        Assert.Equal(0x1234, report.ProductCode);
        Assert.Equal("SN-12345", report.SerialNumber);
        Assert.Equal("DCCW Test", report.ModelName);
        Assert.Equal(2023, report.ManufactureYear);
        Assert.Equal(10, report.ManufactureWeek);
        Assert.Equal("1.4", report.Version);
        Assert.True(report.DigitalInput);
        Assert.Equal(27.15, report.DiagonalInches!.Value, 2);
        Assert.Equal(2.2, report.Gamma);
        Assert.Equal(1920, report.PreferredWidth);
        Assert.Equal(1080, report.PreferredHeight);
        Assert.Equal(60, report.PreferredRefreshHz!.Value, 3);
        Assert.Equal(50, report.MinVerticalHz);
        Assert.Equal(75, report.MaxVerticalHz);
        Assert.Equal(150, report.MaxPixelClockMegahertz);
        Assert.Equal(1, report.ExtensionCount);
        Assert.Equal(["bt2020-ycc", "bt2020-rgb", "ictcp", "dci-p3"], report.Colorimetry);

        // EDID stores each coordinate in 10 bits, in units of 1/1024, so the decoded value is within one step of the source.
        const double step = 1.0 / 1024;
        var srgb = ColorStandards.Srgb.Primaries;
        Assert.Equal(srgb.Red.X, report.Primaries!.Red.X, step);
        Assert.Equal(srgb.Red.Y, report.Primaries.Red.Y, step);
        Assert.Equal(srgb.Green.X, report.Primaries.Green.X, step);
        Assert.Equal(srgb.Green.Y, report.Primaries.Green.Y, step);
        Assert.Equal(srgb.Blue.X, report.Primaries.Blue.X, step);
        Assert.Equal(srgb.Blue.Y, report.Primaries.Blue.Y, step);
        Assert.Equal(srgb.White.X, report.Primaries.White.X, step);
        Assert.Equal(srgb.White.Y, report.Primaries.White.Y, step);

        Assert.NotNull(report.Hdr);
        Assert.True(report.Hdr!.SdrGamma && report.Hdr.TraditionalHdrGamma && report.Hdr.St2084 && report.Hdr.Hlg && report.Hdr.StaticMetadataType1);
        Assert.Equal(50 * Math.Pow(2, 138 / 32.0), report.Hdr.MaxLuminance!.Value, 3);
        Assert.Equal(50 * Math.Pow(2, 100 / 32.0), report.Hdr.MaxFrameAverageLuminance!.Value, 3);
        Assert.Equal(50 * Math.Pow(2, 138 / 32.0) * Math.Pow(50 / 255.0, 2) / 100, report.Hdr.MinLuminance!.Value, 6);
    }

    [Fact]
    public void UnreportedFieldsStayEmpty()
    {
        var report = EdidReader.Read(Edid(ColorStandards.Srgb.Primaries, descriptors: false));
        Assert.Equal("read", report.Status);
        Assert.Null(report.ModelName);
        Assert.Equal("48879", report.SerialNumber);
        Assert.Equal(0, report.ExtensionCount);
        Assert.Empty(report.Colorimetry!);
        Assert.Null(report.Hdr);
    }

    [Fact]
    public void DamagedOrShortDataIsNotParsed()
    {
        var edid = Edid(ColorStandards.Srgb.Primaries, CtaExtension());
        edid[30] ^= 0xFF;
        Assert.Equal("invalid", EdidReader.Read(edid).Status);
        Assert.Equal("truncated", EdidReader.Read(edid[..100]).Status);
        Assert.Equal("truncated", EdidReader.Read([]).Status);
        var cta = Edid(ColorStandards.Srgb.Primaries, CtaExtension());
        cta[128] = 0x02;
        cta[128 + 127] = 0;
        var report = EdidReader.Read(cta);
        Assert.Equal("read", report.Status);
        Assert.Null(report.Hdr);
    }

    private static byte[] Edid(ColorPrimaries primaries, byte[]? cta = null, bool descriptors = true)
    {
        var edid = new byte[cta is null ? 128 : 256];
        new byte[] { 0, 255, 255, 255, 255, 255, 255, 0 }.CopyTo(edid, 0);
        edid[8] = 0x10;
        edid[9] = 0xAC;
        edid[10] = 0x34;
        edid[11] = 0x12;
        edid[12] = 0xEF;
        edid[13] = 0xBE;
        edid[16] = 10;
        edid[17] = 33;
        edid[18] = 1;
        edid[19] = 4;
        edid[20] = 0x80;
        edid[21] = 60;
        edid[22] = 34;
        edid[23] = 120;
        SetChromaticity(edid, primaries);
        new byte[] { 0x02, 0x3A, 0x80, 0x18, 0x71, 0x38, 0x2D, 0x40, 88, 44, 4, 5, 0x55, 0x50, 0x21, 0, 0, 0x0E }.CopyTo(edid, 54);
        if (descriptors)
        {
            Descriptor(edid, 72, 0xFC, "DCCW Test");
            Descriptor(edid, 90, 0xFF, "SN-12345");
        }
        edid[111] = 0xFD;
        edid[113] = 50;
        edid[114] = 75;
        edid[115] = 30;
        edid[116] = 83;
        edid[117] = 15;
        edid[118] = 1;
        edid[119] = 0x0A;
        edid[120] = 0x0A;
        for (int index = 121; index < 126; index++) edid[index] = 0x20;
        edid[126] = (byte)(cta is null ? 0 : 1);
        Checksum(edid.AsSpan(0, 128));
        if (cta is not null)
        {
            cta.CopyTo(edid, 128);
            Checksum(edid.AsSpan(128, 128));
        }
        return edid;
    }

    private static byte[] CtaExtension()
    {
        var block = new byte[128];
        block[0] = 0x02;
        block[1] = 0x03;
        block[2] = 15;
        block[4] = 0xE3;
        block[5] = 0x05;
        block[6] = 0xC0;
        block[7] = 0xC0;
        block[8] = 0xE6;
        block[9] = 0x06;
        block[10] = 0x0F;
        block[11] = 0x01;
        block[12] = 138;
        block[13] = 100;
        block[14] = 50;
        return block;
    }

    private static void Descriptor(byte[] edid, int offset, byte tag, string text)
    {
        edid[offset + 3] = tag;
        var bytes = Encoding.ASCII.GetBytes(text);
        bytes.CopyTo(edid, offset + 5);
        for (int index = bytes.Length; index < 13; index++) edid[offset + 5 + index] = index == bytes.Length ? (byte)0x0A : (byte)0x20;
    }

    private static void SetChromaticity(byte[] edid, ColorPrimaries primaries)
    {
        (int Low, int High) Split(double value)
        {
            int scaled = (int)Math.Round(value * 1024);
            return (scaled & 3, scaled >> 2);
        }
        var rx = Split(primaries.Red.X);
        var ry = Split(primaries.Red.Y);
        var gx = Split(primaries.Green.X);
        var gy = Split(primaries.Green.Y);
        var bx = Split(primaries.Blue.X);
        var by = Split(primaries.Blue.Y);
        var wx = Split(primaries.White.X);
        var wy = Split(primaries.White.Y);
        edid[25] = (byte)((rx.Low << 6) | (ry.Low << 4) | (gx.Low << 2) | gy.Low);
        edid[26] = (byte)((bx.Low << 6) | (by.Low << 4) | (wx.Low << 2) | wy.Low);
        edid[27] = (byte)rx.High;
        edid[28] = (byte)ry.High;
        edid[29] = (byte)gx.High;
        edid[30] = (byte)gy.High;
        edid[31] = (byte)bx.High;
        edid[32] = (byte)by.High;
        edid[33] = (byte)wx.High;
        edid[34] = (byte)wy.High;
    }

    private static void Checksum(Span<byte> block)
    {
        byte sum = 0;
        for (int index = 0; index < block.Length - 1; index++) sum += block[index];
        block[^1] = unchecked((byte)(0 - sum));
    }
}
