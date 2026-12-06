using DccwPlus.Core.Colorimetry;
using Xunit;
using static DccwPlus.Core.Tests.IccFixture;

namespace DccwPlus.Core.Tests;

public sealed class IccColorimetryTests
{
    [Fact]
    public void MatrixProfileWithChadReportsItsOwnPrimariesAndWhite()
    {
        var report = IccColorimetry.Read(Profile(withChad: true, transfer: Parametric()));
        Assert.Equal("read", report.Status);
        Assert.Equal("chad", report.Adaptation);
        AssertPrimaries(report.Primaries!);
        Assert.Equal(ColorStandards.D65.X, report.Primaries!.White.X, 3);
        Assert.Equal(ColorStandards.D65.Y, report.Primaries.White.Y, 3);
        Assert.Equal(ColorStandards.D65.X, report.MediaWhite!.Value.X, 3);
        Assert.Equal(160, report.Luminance);
        Assert.Equal("para", report.TransferCurve);
        Assert.InRange(report.GammaRed!.Value, 2.15, 2.30);
        Assert.Equal(report.GammaRed, report.GammaGreen);
        Assert.Equal(report.GammaRed, report.GammaBlue);
    }

    [Fact]
    public void MatrixProfileWithoutChadUsesBradfordFromTheMediaWhite()
    {
        var report = IccColorimetry.Read(Profile(withChad: false, transfer: Curve(563), luminance: false));
        Assert.Equal("read", report.Status);
        Assert.Equal("bradford-assumed", report.Adaptation);
        AssertPrimaries(report.Primaries!);
        Assert.Equal("curv", report.TransferCurve);
        Assert.Equal(563 / 256.0, report.GammaRed);
        Assert.Null(report.Luminance);
    }

    [Fact]
    public void TransferCurvesReportTheirEffectiveGamma()
    {
        Assert.Equal(1.0, IccColorimetry.Read(Profile(withChad: true, transfer: Curve(0))).GammaRed);
        Assert.InRange(IccColorimetry.Read(Profile(withChad: true, transfer: CurveTable(2.4))).GammaRed!.Value, 2.39, 2.41);
        Assert.InRange(IccColorimetry.Read(Profile(withChad: true, transfer: Parametric())).GammaRed!.Value, 2.15, 2.30);
        Assert.Null(IccColorimetry.Read(Profile(withChad: true, transfer: null)).GammaRed);
        Assert.Equal("none", IccColorimetry.Read(Profile(withChad: true, transfer: null)).TransferCurve);
    }

    [Fact]
    public void UnsupportedProfilesReportAStableStatus()
    {
        Assert.Equal("truncated", IccColorimetry.Read(new byte[100]).Status);
        Assert.Equal("truncated", IccColorimetry.Read(new byte[140]).Status);
        Assert.Equal("invalid", IccColorimetry.Read(Profile(withChad: true, transfer: Parametric(), signature: false)).Status);
        Assert.Equal("not-display", IccColorimetry.Read(Profile(withChad: true, transfer: Parametric(), deviceClass: "prtr")).Status);
        Assert.Equal("not-display", IccColorimetry.Read(Profile(withChad: true, transfer: Parametric(), colorSpace: "CMYK")).Status);
        Assert.Equal("matrix-missing", IccColorimetry.Read(Profile(withChad: true, transfer: Parametric(), matrix: false)).Status);
        Assert.Equal("lut-profile", IccColorimetry.Read(Profile(withChad: true, transfer: Parametric(), matrix: false, lut: true)).Status);
        Assert.Equal("invalid", IccColorimetry.Read(Profile(withChad: false, transfer: Parametric(), zeroMatrix: true)).Status);
        Assert.All(new[] { "read", "matrix-missing", "lut-profile", "not-display", "truncated", "invalid" },
            status => Assert.Contains(status, IccColorimetry.Statuses));
    }

    private static void AssertPrimaries(ColorPrimaries primaries)
    {
        var srgb = ColorStandards.Srgb.Primaries;
        Assert.Equal(srgb.Red.X, primaries.Red.X, 3);
        Assert.Equal(srgb.Red.Y, primaries.Red.Y, 3);
        Assert.Equal(srgb.Green.X, primaries.Green.X, 3);
        Assert.Equal(srgb.Green.Y, primaries.Green.Y, 3);
        Assert.Equal(srgb.Blue.X, primaries.Blue.X, 3);
        Assert.Equal(srgb.Blue.Y, primaries.Blue.Y, 3);
    }
}
