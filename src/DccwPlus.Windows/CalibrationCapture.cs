using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DccwPlus.Core.Calibration;
using DccwPlus.Core.Localization;

namespace DccwPlus.Windows;

internal sealed record DisplayCalibrationEvidence(DisplayInfo Display, DisplayCalibrationCapture Sample, GammaRamp? LogicalRamp);
internal sealed record CalibrationCaptureEvidence(CalibrationCaptureReport Report, IReadOnlyList<DisplayCalibrationEvidence> Displays,
    IReadOnlyList<DisplayInfo> Connected);

public sealed class CalibrationCapture
{
    private readonly Func<DisplayProbe> _probe;
    private readonly Func<string, GammaRamp> _readRamp;
    private readonly Func<string, byte[]> _readProfile;
    private readonly Func<bool> _isRemoteSession;
    private readonly Func<WindowsColorProfileQuery.Luid, uint, int, int, string?>? _readProfileDefault;
    private readonly Func<bool?>? _readLoader;

    public CalibrationCapture() : this(new WindowsDisplayService().Probe,
        WindowsGammaCalibrationBackend.ReadRamp, InstalledProfileReader.ReadBytes, WindowsDisplaySession.IsRemote,
        WindowsColorProfileQuery.ReadDefault, WindowsGammaCalibrationBackend.ReadCalibrationLoader) { }

    internal CalibrationCapture(Func<DisplayProbe> probe, Func<string, GammaRamp> readRamp, Func<string, byte[]> readProfile,
        Func<bool>? isRemoteSession = null,
        Func<WindowsColorProfileQuery.Luid, uint, int, int, string?>? readProfileDefault = null, Func<bool?>? readLoader = null)
    {
        _probe = probe;
        _readRamp = readRamp;
        _readProfile = readProfile;
        _isRemoteSession = isRemoteSession ?? (() => false);
        _readProfileDefault = readProfileDefault;
        _readLoader = readLoader;
    }

    public CalibrationCaptureReport Read(string? displayId = null) => ReadEvidence(displayId, includeProfileDefaults: true).Report;

    internal CalibrationCaptureEvidence ReadEvidence(string? displayId = null) =>
        ReadEvidence(displayId, includeProfileDefaults: false);

    private CalibrationCaptureEvidence ReadEvidence(string? displayId, bool includeProfileDefaults)
    {
        bool remote = _isRemoteSession();
        var readLoader = includeProfileDefaults ? _readLoader : null;
        bool? loader = readLoader?.Invoke();
        var before = _probe();
        if (_isRemoteSession() != remote) throw CaptureStateChanged();
        var displays = before.Displays.OrderBy(display => display.Id, StringComparer.Ordinal).ToArray();
        var selected = Select(displays, displayId);
        if (displayId is not null && selected.Length == 0)
            throw new KeyNotFoundException("The requested display is not connected.");

        var evidence = selected.Select(display => ReadDisplay(display, displays, remote, includeProfileDefaults)).ToArray();
        var samples = evidence.Select(item => item.Sample).ToArray();
        RequireUnchangedDisplayState(before.Topology, displays, remote);
        if (!samples.SequenceEqual(selected.Select(display => ReadDisplay(display, displays, remote, includeProfileDefaults).Sample)))
            throw CaptureStateChanged();
        if (readLoader?.Invoke() != loader) throw CaptureStateChanged();
        // Equal file and ramp samples can still belong to an outdated path or default association.
        RequireUnchangedDisplayState(before.Topology, displays, remote);

        var report = new CalibrationCaptureReport(1, DateTimeOffset.UtcNow, Environment.OSVersion.Version.Build,
            RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(), before.Topology, samples,
            WindowsDisplayService.ComputeTopologyHash(before.Topology, displays), remote, displays.Length, loader);
        return new(report, evidence, displays);
    }

    private void RequireUnchangedDisplayState(string topology, IReadOnlyList<DisplayInfo> displays, bool remote)
    {
        var current = _probe();
        if (topology != current.Topology || !displays.SequenceEqual(current.Displays.OrderBy(display => display.Id, StringComparer.Ordinal))
            || _isRemoteSession() != remote)
            throw CaptureStateChanged();
    }

    private static ProfilePreviewException CaptureStateChanged() =>
        new("capture_state_changed", new LocalizationService()["CaptureStateChanged"]);

    private static DisplayInfo[] Select(DisplayInfo[] displays, string? id) =>
        id is null ? displays : displays.Where(display => display.Id == id).ToArray();

    private DisplayCalibrationEvidence ReadDisplay(DisplayInfo display, IReadOnlyList<DisplayInfo> displays, bool remote,
        bool includeProfileDefaults)
    {
        string? profileHash = display.ProfileName is { } profile ? ReadProfileHash(profile) : null;
        GammaRamp? logicalRamp = null;
        string? rampHash = null;
        string? blocked = remote ? "remote_session_blocked" : WindowsGammaCalibrationBackend.SdrBlockReason(display, displays);
        string curveStatus = blocked ?? "logical_ramp_readable";
        if (blocked is null)
        {
            try
            {
                var ramp = _readRamp(display.DeviceName);
                rampHash = Convert.ToHexString(SHA256.HashData(IccCalibrationWriter.Vcgt(ramp)));
                logicalRamp = ramp;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ProfilePreviewException) { curveStatus = "curve_read_failed"; }
        }
        var defaults = includeProfileDefaults ? ReadProfileDefaults(display, profileHash) : null;
        string? deviceHash = WindowsDisplayService.HashProfileDeviceKey(display.ProfileDeviceKey);
        var device = deviceHash is null ? new CapturedProfileDevice("unavailable")
            : WindowsDisplayService.GetUniqueProfileDeviceKey(display, displays) is null ? new("shared")
            : new("unique", deviceHash);
        var sample = new DisplayCalibrationCapture(display.Id, display.Name, display.IsPrimary, display.ColorState, display.PersistenceKey,
            display.ProfileName, display.ProfileScope, display.SelectedProfileScope, display.ProfileQueryStatus,
            profileHash, curveStatus, rampHash, defaults, device);
        return new(display, sample, logicalRamp);
    }

    private string? ReadProfileHash(string profile)
    {
        try { return Convert.ToHexString(SHA256.HashData(_readProfile(profile))); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    private CapturedProfileDefaults? ReadProfileDefaults(DisplayInfo display, string? effectiveHash)
    {
        if (_readProfileDefault is not { } readDefault) return null;
        if (display.TargetKey is not { } target || display.SourceId is not uint source
            || WindowsColorProfileQuery.ProfileSubtype(display.ColorState) is not int subtype)
            return new(new("unavailable"), new("unavailable"));
        var adapter = WindowsColorProfileQuery.Adapter(target);
        var currentUser = Read(WindowsColorProfileQuery.CurrentUser);
        var systemWide = Read(WindowsColorProfileQuery.SystemWide);

        // The scoped reads must agree with the effective selection observed in the display probe.
        bool usesCurrentUser = display.SelectedProfileScope == "current-user" && currentUser.Status != "not-found";
        var effective = usesCurrentUser ? currentUser : systemWide;
        string? scope = effective.ProfileName is null ? null : usesCurrentUser ? "current-user" : "system-wide";
        if (effective.Status != "unavailable" && display.ProfileQueryStatus is "read" or "not-found"
            && (!ProfilePreviewPolicy.EqualName(display.ProfileName, effective.ProfileName) || display.ProfileScope != scope))
            throw CaptureStateChanged();
        return new(currentUser, systemWide);

        CapturedProfileDefault Read(int scope)
        {
            string? name;
            try { name = readDefault(adapter, source, scope, subtype); }
            catch (ProfilePreviewException) { return new("unavailable"); }
            if (name is null) return new("not-found");
            return new("read", name, ProfilePreviewPolicy.EqualName(name, display.ProfileName) ? effectiveHash : ReadProfileHash(name));
        }
    }
}
