using System.Text;
using System.Text.Json;
using DccwPlus.Core.Calibration;
using Xunit;

namespace DccwPlus.Core.Tests;

public sealed class CalibrationCaptureComparisonTests
{
    private const string Id = "0123456789abcdef";
    private const string ReconnectedId = "fedcba9876543210";
    private static readonly string Hash = new('A', 64);
    private static readonly string OtherHash = new('B', 64);
    private static readonly DisplayCalibrationCapture Sample = new(Id, "Display", true, "sdr", "edid:" + Hash,
        "profile.icc", "current-user", "current-user", "read", Hash, "logical_ramp_readable", Hash);

    [Fact]
    public void SameRecordedStateMatchesWithoutMakingAnOpticalClaim()
    {
        var same = Sample with { ProfileName = "PROFILE.ICC", ProfileSha256 = Hash.ToLowerInvariant() };
        var result = CalibrationCaptureComparison.Compare(Report(Sample), Report(same));
        Assert.Equal("matched", result.Status);
        Assert.Equal("matched", result.TopologyStatus);
        Assert.False(result.ColorAccuracyVerified);
        Assert.Equal("matched", Assert.Single(result.Displays).LogicalRampStatus);
    }

    [Fact]
    public void CurveAndProfileDifferencesAreReportedSeparately()
    {
        var result = CalibrationCaptureComparison.Compare(Report(Sample),
            Report(Sample with { ProfileSha256 = OtherHash }));
        Assert.Equal("changed", result.Status);
        var difference = Assert.Single(result.Displays);
        Assert.Equal("changed", difference.ProfileStatus);
        Assert.Equal("matched", difference.LogicalRampStatus);
    }

    [Theory]
    [InlineData("unique", true, "matched")]
    [InlineData("unique", false, "changed")]
    [InlineData("shared", false, "changed")]
    [InlineData("unavailable", false, "inconclusive")]
    public void ProfileDeviceEvidenceCanDisagreeEvenWhenTheCurveAndIccMatch(string deviceStatus, bool sameDevice, string expected)
    {
        var before = Sample with { ProfileDevice = new("unique", Hash) };
        var after = Sample with { ProfileDevice = new(deviceStatus, deviceStatus == "unique" ? sameDevice ? Hash : OtherHash : null) };

        var result = CalibrationCaptureComparison.Compare(Report(before), Report(after));
        Assert.Equal(expected, result.Status);
        var display = Assert.Single(result.Displays);
        Assert.Equal(expected, display.ProfileDeviceStatus);
        Assert.Equal("matched", display.ProfileStatus);
        Assert.Equal("matched", display.LogicalRampStatus);
        Assert.Null(Assert.Single(CalibrationCaptureComparison.Compare(Report(Sample), Report(after)).Displays).ProfileDeviceStatus);
    }

    [Fact]
    public void ASharedDeviceCannotConfirmIdentityAcrossCaptures()
    {
        var sample = Report(Sample with { ProfileDevice = new("shared") });
        Assert.Equal("inconclusive", CalibrationCaptureComparison.Compare(sample, sample).Status);
        var invalid = Report(Sample with { ProfileDevice = new("shared", Hash) });
        Assert.Throws<InvalidDataException>(() => CalibrationCaptureComparison.Compare(invalid, sample));
    }

    [Fact]
    public void WindowsCalibrationLoaderChangeIsReportedSeparatelyFromDisplayEvidence()
    {
        var report = Report(Sample) with { WindowsCalibrationLoaderEnabled = true };
        var result = CalibrationCaptureComparison.Compare(report, report with { WindowsCalibrationLoaderEnabled = false });
        Assert.Equal("changed", result.Status);
        Assert.False(result.SameCalibrationLoaderState);
        Assert.Equal("matched", Assert.Single(result.Displays).Status);
        Assert.Null(CalibrationCaptureComparison.Compare(report, Report(Sample)).SameCalibrationLoaderState);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangedInactiveDefaultIsReportedEvenWhenTheEffectiveStateMatches(bool useSystemWide)
    {
        var active = new CapturedProfileDefault("read", Sample.ProfileName, Hash);
        var inactive = new CapturedProfileDefault("read", "inactive.icc", Hash);
        var replaced = inactive with { ProfileSha256 = OtherHash };
        var before = useSystemWide
            ? Sample with { ProfileScope = "system-wide", SelectedProfileScope = "system-wide", ProfileDefaults = new(inactive, active) }
            : Sample with { ProfileDefaults = new(active, inactive) };
        var after = before with { ProfileDefaults = useSystemWide ? new(replaced, active) : new(active, replaced) };

        var result = CalibrationCaptureComparison.Compare(Report(before), Report(after));
        Assert.Equal("changed", result.Status);
        var difference = Assert.Single(result.Displays);
        Assert.Equal("matched", difference.ProfileStatus);
        Assert.Equal("matched", difference.LogicalRampStatus);
        Assert.Equal(useSystemWide ? "changed" : "matched", difference.CurrentUserDefaultStatus);
        Assert.Equal(useSystemWide ? "matched" : "changed", difference.SystemWideDefaultStatus);
    }

    [Theory]
    [InlineData("not-found", null, "matched")]
    [InlineData("unavailable", null, "inconclusive")]
    [InlineData("read", "unreadable.icc", "inconclusive")]
    public void ScopedDefaultComparisonDistinguishesMissingAndUnreadableEvidence(string queryStatus, string? fileName,
        string expected)
    {
        var sample = Sample with { ProfileDefaults = new(new("read", Sample.ProfileName, Hash), new(queryStatus, fileName)) };
        var result = CalibrationCaptureComparison.Compare(Report(sample), Report(sample));

        Assert.Equal(expected, result.Status);
        Assert.Equal(expected, Assert.Single(result.Displays).SystemWideDefaultStatus);
        var legacy = CalibrationCaptureComparison.Compare(Report(Sample), Report(sample));
        Assert.Equal("matched", legacy.Status);
        Assert.Null(Assert.Single(legacy.Displays).SystemWideDefaultStatus);
    }

    [Theory]
    [InlineData("read", "../outside.icc", null)]
    [InlineData("read", "profile.icc", "bad-hash")]
    [InlineData("not-found", "profile.icc", null)]
    [InlineData("unknown", null, null)]
    public void ScopedDefaultsAreValidated(string queryStatus, string? name, string? hash)
    {
        var malformed = Sample with { ProfileDefaults = new(new(queryStatus, name, hash), new("not-found")) };
        Assert.Throws<InvalidDataException>(() => CalibrationCaptureComparison.Compare(Report(malformed), Report(Sample)));
    }

    [Fact]
    public void FullCaptureWithLongLocalizedNamesCanBeReadFromUtf16()
    {
        string active = new string('中', 251) + ".icc";
        string inactive = new string('色', 251) + ".icc";
        var displays = Enumerable.Range(0, 64).Select(index => Sample with
        {
            DisplayId = index.ToString("x16"),
            Name = new string('屏', 128),
            ProfileName = active,
            ProfileDefaults = new(new("read", active, Hash), new("read", inactive, Hash))
        }).ToArray();
        var report = Report(Sample) with { Displays = displays, ActiveDisplayCount = displays.Length };
        string json = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(json)).ToArray();

        Assert.Equal(displays, CalibrationCaptureCodec.Decode(bytes).Displays);
    }

    [Fact]
    public void AnExplicitlyAbsentDefaultCanMatchButAnUnreadableCurveCannot()
    {
        var absent = Sample with { ProfileName = null, ProfileScope = null, ProfileQueryStatus = "not-found", ProfileSha256 = null };
        var unavailable = absent with { CurveStatus = "curve_read_failed", LogicalRampSha256 = null };
        var result = CalibrationCaptureComparison.Compare(Report(unavailable), Report(unavailable));
        Assert.Equal("inconclusive", result.Status);
        Assert.Equal("matched", Assert.Single(result.Displays).ProfileStatus);
        Assert.Equal("inconclusive", Assert.Single(result.Displays).LogicalRampStatus);

        var scopeChanged = CalibrationCaptureComparison.Compare(Report(absent), Report(absent with { SelectedProfileScope = "system-wide" }));
        Assert.Equal("changed", Assert.Single(scopeChanged.Displays).ProfileStatus);
    }

    [Fact]
    public void MissingSamplesAndLegacyTopologyDoNotProveACompleteMatch()
    {
        var original = Report(Sample);
        var legacy = original with { TopologySha256 = null };
        var result = CalibrationCaptureComparison.Compare(legacy, legacy);
        Assert.Equal("inconclusive", result.TopologyStatus);
        Assert.Equal("matched", Assert.Single(result.Displays).Status);
        Assert.Equal("inconclusive", result.Status);

        result = CalibrationCaptureComparison.Compare(original, original with { Displays = [] });
        Assert.Equal("before-only", Assert.Single(result.Displays).Status);
        Assert.Equal("inconclusive", result.Status);
    }

    [Fact]
    public void NewDisplayPathOrColorModeIsNeverReportedAsARestoredCurve()
    {
        var original = Report(Sample);
        var swapped = Report(Sample with { PersistenceKey = "edid:" + OtherHash });
        var result = CalibrationCaptureComparison.Compare(original, swapped);
        Assert.Equal("identity-changed", Assert.Single(result.Displays).Status);
        Assert.Null(Assert.Single(result.Displays).LogicalRampStatus);

        var hdr = Report(Sample with { ColorState = "hdr", CurveStatus = "sdr_path_blocked", LogicalRampSha256 = null });
        result = CalibrationCaptureComparison.Compare(original, hdr with { TopologySha256 = OtherHash });
        Assert.Equal("changed", result.TopologyStatus);
        Assert.Null(Assert.Single(result.Displays).ProfileStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReconnectedDisplayEvidenceCanBeComparedEvenIfTheOriginalIdWasReused(bool reuseId)
    {
        var previous = Sample with { ProfileDevice = new("unique", Hash) };
        var reconnected = previous with { DisplayId = ReconnectedId, ProfileDevice = new("unique", Hash.ToLowerInvariant()) };
        var replacement = Sample with { PersistenceKey = "edid:" + OtherHash, ProfileDevice = new("unique", OtherHash) };
        var after = DesktopReport(reuseId ? [reconnected, replacement] : [reconnected]) with { TopologySha256 = OtherHash };

        var result = CalibrationCaptureComparison.Compare(DesktopReport(previous), after);

        Assert.Equal("changed", result.Status);
        Assert.Equal("changed", result.TopologyStatus);
        Assert.Contains(result.Displays, row => row.DisplayId == Id && row.Status == (reuseId ? "identity-changed" : "before-only"));
        var relocated = Assert.Single(result.RelocatedDisplays!);
        Assert.Equal(Id, relocated.Before!.DisplayId);
        Assert.Equal(ReconnectedId, relocated.After!.DisplayId);
        Assert.Equal("matched", relocated.Status);
        Assert.Equal("matched", relocated.LogicalRampStatus);
        Assert.False(result.ColorAccuracyVerified);
    }

    [Fact]
    public void ReconnectedDisplayCanReportAChangedCurveWithTheSameIcc()
    {
        var previous = Sample with { ProfileDevice = new("unique", Hash) };
        var next = previous with { DisplayId = ReconnectedId, LogicalRampSha256 = OtherHash };

        var result = CalibrationCaptureComparison.Compare(DesktopReport(previous), DesktopReport(next));

        var relocated = Assert.Single(result.RelocatedDisplays!);
        Assert.Equal("changed", relocated.Status);
        Assert.Equal("matched", relocated.ProfileStatus);
        Assert.Equal("changed", relocated.LogicalRampStatus);
    }

    [Theory]
    [InlineData("duplicate-original-identity")]
    [InlineData("duplicate-current-identity")]
    [InlineData("duplicate-device")]
    [InlineData("different-device")]
    [InlineData("shared-device")]
    [InlineData("missing-legacy-device")]
    [InlineData("partial-desktop")]
    [InlineData("unknown-session")]
    [InlineData("remote-session")]
    public void RelocationRequiresStrongUnambiguousLocalEvidence(string missing)
    {
        var previous = Sample with { ProfileDevice = new("unique", Hash) };
        var current = previous with { DisplayId = ReconnectedId };
        const string OtherId = "1111111111111111";
        var other = Sample with { DisplayId = OtherId, ProfileDevice = new("unique", OtherHash) };
        var before = missing == "duplicate-original-identity" ? DesktopReport(previous, other) : DesktopReport(previous);
        var after = missing switch
        {
            "duplicate-current-identity" => DesktopReport(current, other),
            "duplicate-device" => DesktopReport(current, other with { PersistenceKey = "edid:" + OtherHash, ProfileDevice = current.ProfileDevice }),
            "different-device" => DesktopReport(current with { ProfileDevice = new("unique", OtherHash) }),
            "shared-device" => DesktopReport(current with { ProfileDevice = new("shared") }),
            "missing-legacy-device" => DesktopReport(current with { ProfileDevice = null }),
            "partial-desktop" => DesktopReport(current) with { ActiveDisplayCount = 2 },
            "unknown-session" => DesktopReport(current) with { IsRemoteSession = null },
            "remote-session" => DesktopReport(current with { CurveStatus = "remote_session_blocked", LogicalRampSha256 = null })
                with { IsRemoteSession = true },
            _ => DesktopReport(current)
        };

        var result = CalibrationCaptureComparison.Compare(before, after);

        Assert.Empty(result.RelocatedDisplays!);
    }

    [Fact]
    public void LocalAndRemoteEvidenceRemainInconclusiveEvenWhenAPathIdMatches()
    {
        var local = Report(Sample) with { IsRemoteSession = false };
        var remote = Report(Sample with { CurveStatus = "remote_session_blocked", LogicalRampSha256 = null,
            ProfileSha256 = OtherHash }) with { TopologySha256 = OtherHash, IsRemoteSession = true };

        var result = CalibrationCaptureComparison.Compare(local, remote);
        Assert.False(result.SameSessionType);
        Assert.Equal("inconclusive", result.TopologyStatus);
        Assert.Equal("inconclusive", result.Status);
        Assert.Null(Assert.Single(result.Displays).ProfileStatus);

        var same = CalibrationCaptureComparison.Compare(remote, remote);
        Assert.True(same.SameSessionType);
        Assert.Equal("inconclusive", same.Status);
        Assert.Equal("matched", Assert.Single(same.Displays).ProfileStatus);
        Assert.Throws<InvalidDataException>(() => CalibrationCaptureComparison.Compare(local, local with { IsRemoteSession = true }));
    }

    private static CalibrationCaptureReport Report(DisplayCalibrationCapture sample) =>
        new(1, new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.Zero), 26100, "x64", "extend", [sample], Hash);

    private static CalibrationCaptureReport DesktopReport(params DisplayCalibrationCapture[] samples) =>
        Report(Sample) with { Displays = samples, IsRemoteSession = false, ActiveDisplayCount = samples.Length };
}
