namespace DccwPlus.Core.Calibration;

public sealed record DisplayCaptureDifference(string DisplayId, string Status, string? ProfileStatus, string? LogicalRampStatus,
    DisplayCalibrationCapture? Before, DisplayCalibrationCapture? After,
    string? CurrentUserDefaultStatus = null, string? SystemWideDefaultStatus = null, string? ProfileDeviceStatus = null);

public sealed record CaptureComparisonResult(int SchemaVersion, string Status, string TopologyStatus,
    bool SameOsBuildAndArchitecture, DateTimeOffset BeforeCapturedAt, DateTimeOffset AfterCapturedAt,
    IReadOnlyList<DisplayCaptureDifference> Displays, bool? SameSessionType = null, bool? FullDesktopCoverage = null,
    bool? SameCalibrationLoaderState = null, IReadOnlyList<DisplayCaptureDifference>? RelocatedDisplays = null)
{
    public bool ColorAccuracyVerified => false;
}

public static class CalibrationCaptureComparison
{
    private const string Matched = "matched";
    private const string Changed = "changed";
    private const string Inconclusive = "inconclusive";

    public static CaptureComparisonResult Compare(CalibrationCaptureReport before, CalibrationCaptureReport after)
    {
        CalibrationCaptureCodec.Validate(before);
        CalibrationCaptureCodec.Validate(after);
        bool? sameSessionType = before.IsRemoteSession.HasValue && after.IsRemoteSession.HasValue
            ? before.IsRemoteSession == after.IsRemoteSession : null;
        var oldDisplays = before.Displays.ToDictionary(display => display.DisplayId, StringComparer.Ordinal);
        var newDisplays = after.Displays.ToDictionary(display => display.DisplayId, StringComparer.Ordinal);
        var displays = oldDisplays.Keys.Union(newDisplays.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(id => CompareDisplay(id, oldDisplays.GetValueOrDefault(id), newDisplays.GetValueOrDefault(id), sameSessionType != false)).ToArray();
        string topologyStatus = sameSessionType == false || before.Topology == "unknown" || after.Topology == "unknown" ? Inconclusive
            : before.Topology != after.Topology ? Changed : CompareHashes(before.TopologySha256, after.TopologySha256);
        bool sameOs = before.WindowsBuild == after.WindowsBuild && before.OsArchitecture == after.OsArchitecture;
        bool? sameLoaderState = sameSessionType != false && before.WindowsCalibrationLoaderEnabled is bool beforeLoader
            && after.WindowsCalibrationLoaderEnabled is bool afterLoader ? beforeLoader == afterLoader : null;
        string status = topologyStatus == Changed || sameLoaderState == false
            || displays.Any(display => display.Status is Changed or "identity-changed") ? Changed
            : topologyStatus == Matched && sameOs && displays.Length > 0 && displays.All(display => display.Status == Matched)
                ? Matched : Inconclusive;
        bool? fullDesktopCoverage = CoversDesktop(before) & CoversDesktop(after);
        DisplayCaptureDifference[] relocated = fullDesktopCoverage == true && before.IsRemoteSession == false && after.IsRemoteSession == false
            ? CompareRelocatedDisplays(before.Displays, after.Displays) : [];
        return new(1, status, topologyStatus, sameOs, before.CapturedAt, after.CapturedAt, displays, sameSessionType,
            fullDesktopCoverage, sameLoaderState, relocated);
    }

    private static bool? CoversDesktop(CalibrationCaptureReport report) => report.ActiveDisplayCount is int count
        ? count > 0 && count == report.Displays.Count : null;

    private static DisplayCaptureDifference[] CompareRelocatedDisplays(IReadOnlyList<DisplayCalibrationCapture> before,
        IReadOnlyList<DisplayCalibrationCapture> after)
    {
        var oldIdentities = UniqueIdentities(before);
        var newIdentities = UniqueIdentities(after);
        var oldDevices = UniqueDevices(before);
        var newDevices = UniqueDevices(after);
        var relocated = new List<DisplayCaptureDifference>();
        foreach (var (identity, oldDisplay) in oldIdentities)
        {
            if (!newIdentities.TryGetValue(identity, out var newDisplay) || oldDisplay.DisplayId == newDisplay.DisplayId
                || oldDisplay.ProfileDevice?.Sha256 is not { } oldDevice
                || !oldDevices.Contains(oldDevice) || !newDevices.Contains(oldDevice)
                || !MonitorIdentity.SameProfileDevice(identity, newDisplay.PersistenceKey, oldDevice, newDisplay.ProfileDevice?.Sha256))
                continue;
            relocated.Add(CompareDisplay(newDisplay.DisplayId, oldDisplay, newDisplay, canCompareSessionTypes: true));
        }
        return relocated.OrderBy(display => display.DisplayId, StringComparer.Ordinal).ToArray();
    }

    private static Dictionary<string, DisplayCalibrationCapture> UniqueIdentities(IReadOnlyList<DisplayCalibrationCapture> displays) =>
        displays.Where(display => MonitorIdentity.IsPersistenceKey(display.PersistenceKey))
            .GroupBy(display => display.PersistenceKey!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> UniqueDevices(IReadOnlyList<DisplayCalibrationCapture> displays) =>
        displays.Select(display => display.ProfileDevice?.Sha256).OfType<string>()
            .GroupBy(hash => hash, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static DisplayCaptureDifference CompareDisplay(string id, DisplayCalibrationCapture? before, DisplayCalibrationCapture? after,
        bool canCompareSessionTypes)
    {
        if (before is null) return new(id, "after-only", null, null, null, after);
        if (after is null) return new(id, "before-only", null, null, before, null);
        if (!canCompareSessionTypes) return new(id, Inconclusive, null, null, before, after);
        if (before.PersistenceKey is not null && after.PersistenceKey is not null
            && !string.Equals(before.PersistenceKey, after.PersistenceKey, StringComparison.OrdinalIgnoreCase))
            return new(id, "identity-changed", null, null, before, after);
        if (before.ColorState != after.ColorState) return new(id, Changed, null, null, before, after);

        string profile = CompareProfile(before, after);
        string curve = CompareHashes(before.LogicalRampSha256, after.LogicalRampSha256);
        string? currentUser = CompareProfileDefault(before.ProfileDefaults?.CurrentUser, after.ProfileDefaults?.CurrentUser);
        string? systemWide = CompareProfileDefault(before.ProfileDefaults?.SystemWide, after.ProfileDefaults?.SystemWide);
        string? device = CompareProfileDevice(before.ProfileDevice, after.ProfileDevice);
        string status = before.IsPrimary != after.IsPrimary || profile == Changed || curve == Changed
            || currentUser == Changed || systemWide == Changed || device == Changed ? Changed
            : profile == Matched && curve == Matched && currentUser != Inconclusive && systemWide != Inconclusive
                && device != Inconclusive ? Matched : Inconclusive;
        return new(id, status, profile, curve, before, after, currentUser, systemWide, device);
    }

    private static string? CompareProfileDevice(CapturedProfileDevice? before, CapturedProfileDevice? after)
    {
        if (before is null || after is null) return null;
        if (before.Status == "unavailable" || after.Status == "unavailable") return Inconclusive;
        if (before.Status != after.Status) return Changed;
        return CompareHashes(before.Sha256, after.Sha256);
    }

    private static string? CompareProfileDefault(CapturedProfileDefault? before, CapturedProfileDefault? after)
    {
        if (before is null || after is null) return null;
        if (before.Status == "unavailable" || after.Status == "unavailable") return Inconclusive;
        return CompareProfileFiles(before.ProfileName, before.ProfileSha256, after.ProfileName, after.ProfileSha256);
    }

    private static string CompareProfile(DisplayCalibrationCapture before, DisplayCalibrationCapture after)
    {
        if (before.ProfileQueryStatus is not ("read" or "not-found") || after.ProfileQueryStatus is not ("read" or "not-found"))
            return Inconclusive;
        if (before.ProfileScope != after.ProfileScope || before.SelectedProfileScope != after.SelectedProfileScope) return Changed;
        return CompareProfileFiles(before.ProfileName, before.ProfileSha256, after.ProfileName, after.ProfileSha256);
    }

    private static string CompareProfileFiles(string? beforeName, string? beforeHash, string? afterName, string? afterHash)
    {
        if (!ProfilePreviewPolicy.EqualName(beforeName, afterName)) return Changed;
        return beforeName is null ? Matched : CompareHashes(beforeHash, afterHash);
    }

    private static string CompareHashes(string? before, string? after) => before is null || after is null ? Inconclusive
        : string.Equals(before, after, StringComparison.OrdinalIgnoreCase) ? Matched : Changed;
}
