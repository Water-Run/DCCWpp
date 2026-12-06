using DccwPlus.Core.Colorimetry;
using Xunit;

namespace DccwPlus.Core.Tests;

public sealed class DisplayAnalysisTests
{
    [Fact]
    public void PanelAndProfileGamutsAreReportedSeparately()
    {
        var analysis = DisplayAnalysis.Create(" display-1 ", " Desk ", "panel.icc",
            EdidFixture.Base(ColorStandards.DciP3.Primaries), IccFixture.Profile(withChad: true, transfer: IccFixture.Parametric()));
        Assert.Equal("display-1", analysis.DisplayId);
        Assert.Equal("Desk", analysis.DisplayName);
        Assert.Equal("declared", analysis.Basis);

        Assert.Equal("read", analysis.Edid!.Status);
        Assert.Equal("edid", analysis.EdidGamut!.Source);
        Assert.InRange(analysis.EdidGamut.Coverage.Single(entry => entry.Standard == "dci-p3").Coverage, 0.99, 1.0);

        Assert.Equal("panel.icc", analysis.ProfileName);
        Assert.Equal("read", analysis.ProfileColorimetry!.Status);
        Assert.Equal("icc", analysis.ProfileGamut!.Source);
        // Fixed-point rounding in the profile keeps the coverage a hair under one.
        Assert.Equal(1, analysis.ProfileGamut.Coverage[0].Coverage, 3);
        Assert.Equal("D65", analysis.ProfileGamut.White.NearestIlluminant);
    }

    [Fact]
    public void MissingOrUnusableDataStaysEmpty()
    {
        var none = DisplayAnalysis.Create("id", " ", null, [], []);
        Assert.Equal("id", none.DisplayName);
        Assert.Null(none.Edid);
        Assert.Null(none.EdidGamut);
        Assert.Null(none.ProfileName);
        Assert.Null(none.ProfileColorimetry);
        Assert.Null(none.ProfileGamut);

        var damaged = DisplayAnalysis.Create("id", "name", "x.icc", new byte[128], new byte[140]);
        Assert.Equal("invalid", damaged.Edid!.Status);
        Assert.Null(damaged.EdidGamut);
        Assert.Equal("truncated", damaged.ProfileColorimetry!.Status);
        Assert.Null(damaged.ProfileGamut);

        Assert.Throws<ArgumentException>(() => DisplayAnalysis.Create(" ", "name", null, [], []));
    }
}
