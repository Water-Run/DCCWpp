using DccwPlus.Core.Colorimetry;

namespace DccwPlus.Core.Tests;

internal static class EdidFixture
{
    // A 128-byte base block that reports the given chromaticities and nothing else.
    public static byte[] Base(ColorPrimaries primaries)
    {
        var edid = new byte[128];
        new byte[] { 0, 255, 255, 255, 255, 255, 255, 0 }.CopyTo(edid, 0);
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
        byte sum = 0;
        for (int index = 0; index < 127; index++) sum += edid[index];
        edid[127] = unchecked((byte)(0 - sum));
        return edid;
    }
}
