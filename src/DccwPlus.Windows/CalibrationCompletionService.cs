using System.Security.Cryptography;
using System.Text.Json;
using DccwPlus.Core.Calibration;
using DccwPlus.Core.Localization;
using DccwPlus.Core.Presets;
using DccwPlus.Core.Storage;

namespace DccwPlus.Windows;

internal sealed class CalibrationCompletionService(string root, IDisplayService displays,
    Func<GammaCalibrationSession, IccAssociationBackup> readAssociation, Func<string, string> readInstalledHash, Action requireLocal)
{
    private readonly GammaCalibrationStore _sessions = new(root);
    private readonly CalibrationBindingStore _bindings = new(root);
    private readonly PresetStore _presets = new(root);

    public CalibrationCompletionService(string root) : this(root, new WindowsGammaCalibrationBackend(root)) { }

    private CalibrationCompletionService(string root, WindowsGammaCalibrationBackend backend)
        : this(root, new WindowsDisplayService(), backend.ReadAssociationBackup, InstalledProfileReader.ReadSha256, WindowsDisplaySession.RequireLocal) { }

    // Called by the worker while it holds the display mutation lock, before committing the ICC.
    public BindingSaveIntent? CaptureIntent(GammaCalibrationSession session)
    {
        if (session.Original.PersistenceKey is not { } key) return null;
        try
        {
            var previous = FindBinding(key);
            return previous is null ? new(null)
                : new(previous.ProfileName, BindingFingerprint(previous, includeRestorePreference: session.UndoOf is not null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { return null; }
    }

    public GammaCalibrationSession Recover(Guid id)
    {
        using var gate = DisplayMutationLock.Acquire();
        var session = _sessions.Load(id);
        if (!session.NeedsBindingCompletion) return session;
        if (_sessions.Sessions().Any(other => other.NeedsRecovery) || new ProfilePreviewStore(root).Incomplete().Count > 0)
            throw new ProfilePreviewException("recovery_required", new LocalizationService()["RecoveryMessage"]);
        using var worker = PreviewWorkerFiles.AcquireForRecovery(_sessions.DirectoryFor(id));
        return CompleteLocked(session, replay: true);
    }

    // Finalizes local metadata only. The caller holds the display mutation lock.
    public GammaCalibrationSession CompleteLocked(GammaCalibrationSession session, bool replay)
    {
        if (!session.NeedsBindingCompletion) return session;
        (string Status, string? Reason) result;
        try
        {
            if (!session.ProfileCommitStarted || !session.CurveReadbackVerified)
                throw new InvalidDataException("The calibration journal does not record a verified commit.");
            result = session.UndoOf is Guid undoOf ? CompleteUndo(session, _sessions.Load(undoOf), replay) : CompleteSave(session, replay);
        }
        catch (ProfilePreviewException ex)
        {
            result = (ex.Code is "display_disconnected" or "display_state_changed" or "display_identity_ambiguous"
                or "profile_device_unavailable" or "profile_state_unavailable" or "profile_file_unavailable"
                or "sdr_path_blocked" or "shared_source_blocked" or "remote_session_blocked" ? "pending" : "failed", ex.Code);
        }
        catch (PresetOperationException ex)
        {
            result = (ex.Code switch { "preset_library_busy" => "pending", "binding_changed" => "unchanged", _ => "failed" }, ex.Code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            result = ("failed", "binding_save_failed");
        }

        var completed = session with { BindingStatus = result.Status, BindingReasonCode = result.Reason };
        _sessions.Save(completed);
        return completed;
    }

    public void RetirePending(Func<GammaCalibrationSession, bool> matches, string reason)
    {
        foreach (var session in _sessions.Sessions().Where(session => session.NeedsBindingCompletion && matches(session)))
            _sessions.Save(session with { BindingStatus = "unchanged", BindingReasonCode = reason });
    }

    private (string Status, string? Reason) CompleteSave(GammaCalibrationSession session, bool replay)
    {
        if (!replay) EnsurePreset(session.Preset);
        string profile = session.InstalledProfile ?? throw new InvalidDataException("A confirmed calibration profile is required.");
        var display = ReadTarget(session, replay);
        if (display.ProfileScope != "current-user" || display.SelectedProfileScope != "current-user"
            || !ProfilePreviewPolicy.EqualName(display.ProfileName, profile))
            throw new ProfilePreviewException("profile_selection_changed", new LocalizationService()["ProfileChangedBeforeSave"]);

        string key = display.PersistenceKey!;
        var previous = FindBinding(key);
        bool alreadySaved = ProfilePreviewPolicy.EqualName(previous?.ProfileName, profile);
        if (!alreadySaved)
        {
            if (replay && session.BindingIntent is null) return ("unchanged", "binding_intent_unavailable");
            if (session.BindingIntent is { } intent && !MatchesBindingIntent(intent, previous, includeRestorePreference: false))
                return ("unchanged", "binding_changed");
        }

        var backup = readAssociation(session);
        string profileDevice = VerifyProfileDevice(display, backup);
        string hash = WindowsGammaCalibrationBackend.VerifyProfileFingerprint(profile, backup.CandidateHash, readInstalledHash);
        RequireStableTarget(session, replay, display);
        if (alreadySaved && (previous!.PresetId != session.Preset.Id || !previous.Ramp.Matches(session.Candidate)
            || !string.Equals(previous.ProfileSha256, hash, StringComparison.OrdinalIgnoreCase)
            || (previous.ProfileDeviceSha256 is { } savedDevice && !string.Equals(savedDevice, profileDevice, StringComparison.OrdinalIgnoreCase))))
            return ("unchanged", "binding_changed");
        RequireUnchangedBinding(key, previous);
        if (replay) EnsurePreset(session.Preset);
        if (alreadySaved)
        {
            if (previous!.ProfileDeviceSha256 is null)
                _bindings.Save(previous with { ProfileDeviceSha256 = profileDevice }, () => RequireUnchangedBinding(key, previous));
            return ("saved", null);
        }

        _bindings.Save(new()
        {
            PersistenceKey = key, IdentityKind = display.PersistenceKind!, DisplayName = display.Name,
            PresetId = session.Preset.Id, ProfileName = profile, ProfileSha256 = hash, ProfileDeviceSha256 = profileDevice,
            Ramp = session.Candidate.Copy(), OriginalRamp = session.Original.Ramp.Copy(),
            RestoreEnabled = previous is { RestoreEnabled: true }
                && string.Equals(ReadBindingProfileDevice(previous), profileDevice, StringComparison.OrdinalIgnoreCase),
            SavedAt = DateTimeOffset.UtcNow
        }, () => RequireUnchangedBinding(key, previous));
        return ("saved", null);
    }

    internal string? ReadBindingProfileDevice(CalibrationBinding binding)
    {
        if (binding.ProfileDeviceSha256 is { } device) return device;

        // Legacy bindings can recover the fingerprint from the verified calibration that created their ICC.
        const string prefix = "DCCWPlus-";
        string stem = Path.GetFileNameWithoutExtension(binding.ProfileName);
        if (!stem.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(stem.AsSpan(prefix.Length), "N", out Guid id)) return null;
        try
        {
            var saved = _sessions.Find(id);
            if (saved is not { Status: "confirmed", IsBindingRestore: false, UndoOf: null, ProfileCommitStarted: true, CurveReadbackVerified: true }
                || saved.Preset.Id != binding.PresetId || !saved.Candidate.Matches(binding.Ramp)
                || !MonitorIdentity.SamePersistentIdentity(saved.Original.PersistenceKey, binding.PersistenceKey)
                || !ProfilePreviewPolicy.EqualName(saved.InstalledProfile, binding.ProfileName)) return null;

            var backup = readAssociation(saved);
            return string.Equals(backup.CandidateHash, binding.ProfileSha256, StringComparison.OrdinalIgnoreCase)
                ? WindowsDisplayService.HashProfileDeviceKey(backup.DeviceKey) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return null; }
    }

    private (string Status, string? Reason) CompleteUndo(GammaCalibrationSession undo, GammaCalibrationSession source, bool replay)
    {
        CalibrationUndoPolicy.VerifySource(source);
        var binding = FindBinding(source.Original.PersistenceKey);
        if (binding is null || !ProfilePreviewPolicy.EqualName(binding.ProfileName, source.InstalledProfile))
            return ("unchanged", null);
        if (!MonitorIdentity.SamePersistentIdentity(source.Original.PersistenceKey, undo.Original.PersistenceKey)
            || !ProfilePreviewPolicy.EqualName(undo.Original.ProfileName, source.InstalledProfile))
            throw new InvalidDataException("The undo record does not match the saved calibration.");

        if ((undo.BindingIntent is { } intent && !MatchesBindingIntent(intent, binding, includeRestorePreference: true))
            || binding.PresetId != source.Preset.Id || !binding.Ramp.Matches(source.Candidate)
            || (binding.OriginalRamp is { } originalRamp && !originalRamp.Matches(source.Original.Ramp)))
            return ("unchanged", "binding_changed");
        var association = readAssociation(source);
        if (association.CandidateHash is { } hash && !string.Equals(binding.ProfileSha256, hash, StringComparison.OrdinalIgnoreCase))
            return ("unchanged", "binding_changed");
        if (binding.ProfileDeviceSha256 is { } device)
        {
            string? sourceDevice = source.Original.ProfileDeviceSha256
                ?? WindowsDisplayService.HashProfileDeviceKey(association.DeviceKey);
            if (!string.Equals(device, sourceDevice, StringComparison.OrdinalIgnoreCase)) return ("unchanged", "binding_changed");
        }
        if (replay)
        {
            var display = ReadTarget(undo, replay: true);
            var previous = source.Original;
            if (!ProfilePreviewPolicy.EqualName(display.ProfileName, previous.ProfileName) || display.ProfileScope != previous.ProfileScope
                || (previous.SelectedProfileScope is not null && display.SelectedProfileScope != previous.SelectedProfileScope)
                || !ProfilePreviewPolicy.EqualName(display.ProfileName, undo.InstalledProfile))
                return ("unchanged", "profile_selection_changed");
            VerifyProfileDevice(display, association);
            if (!ProfilePreviewPolicy.EqualName(association.EffectiveDefault, previous.ProfileName))
                throw new InvalidDataException("The restored profile does not match the saved association.");
            if (previous.ProfileName is { } profile)
                WindowsGammaCalibrationBackend.VerifyProfileFingerprint(profile, association.EffectiveDefaultHash, readInstalledHash);
            RequireStableTarget(undo, replay: true, display);
        }
        try { _bindings.Remove(binding.PersistenceKey, () => RequireUnchangedBinding(binding.PersistenceKey, binding)); }
        catch (KeyNotFoundException) { return ("unchanged", "binding_changed"); }
        return ("removed", null);
    }

    private static string BindingFingerprint(CalibrationBinding binding, bool includeRestorePreference)
    {
        // A save carries the current opt-in forward. An undo removes the binding and must respect any edit to it.
        if (!includeRestorePreference) binding = binding with { RestoreEnabled = false };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(binding, ProfilePreviewStore.Json)));
    }

    private static bool MatchesBindingIntent(BindingSaveIntent intent, CalibrationBinding? binding, bool includeRestorePreference) =>
        ProfilePreviewPolicy.EqualName(intent.PreviousProfileName, binding?.ProfileName)
        && (intent.PreviousBindingSha256 is null || binding is not null
            && string.Equals(intent.PreviousBindingSha256, BindingFingerprint(binding, includeRestorePreference), StringComparison.OrdinalIgnoreCase));

    private void RequireUnchangedBinding(string key, CalibrationBinding? expected)
    {
        string? expectedHash = expected is null ? null : BindingFingerprint(expected, includeRestorePreference: true);
        var intent = new BindingSaveIntent(expected?.ProfileName, expectedHash);
        if (!MatchesBindingIntent(intent, FindBinding(key), includeRestorePreference: true))
            throw new PresetOperationException("binding_changed", "The display binding changed before the calibration record could be updated.");
    }

    private DisplayInfo ReadTarget(GammaCalibrationSession session, bool replay)
    {
        var text = new LocalizationService();
        var original = session.Original;
        if (!MonitorIdentity.IsPersistenceKey(original.PersistenceKey))
            throw new ProfilePreviewException("display_identity_unavailable", text["DisplayUnavailable"]);
        var connected = displays.Enumerate();
        var matches = connected.Where(display => MonitorIdentity.MatchesSavedDisplay(original, display)).ToArray();
        if (matches.Length == 0) throw new ProfilePreviewException("display_disconnected", text["DisplayUnavailable"]);
        if (matches.Length != 1) throw new ProfilePreviewException("display_identity_ambiguous", text["DisplayUnavailable"]);
        requireLocal();
        var display = matches[0];
        if (display.PersistenceKind is null)
            throw new ProfilePreviewException("display_identity_unavailable", text["DisplayUnavailable"]);
        if (WindowsGammaCalibrationBackend.SdrBlockReason(display, connected) is { } blocked)
            throw new ProfilePreviewException(blocked, text[blocked switch
            {
                "sdr_path_blocked" => "SdrRequired",
                "mhc2_profile_blocked" => "Mhc2ProfileBlocked",
                "shared_source_blocked" => "MirroredDisplay",
                "display_identity_unavailable" => "DisplayUnavailable",
                _ => "ProfileStateUnavailable"
            }]);
        if (display.ProfileQueryStatus is not ("read" or "not-found") || display.SelectedProfileScope is not ("current-user" or "system-wide"))
            throw new ProfilePreviewException("profile_state_unavailable", text["ProfileStateUnavailable"]);
        if (WindowsDisplayService.GetUniqueProfileDeviceKey(display, connected) is null)
            throw new ProfilePreviewException("profile_device_unavailable", text["ProfileDeviceUnavailable"]);
        if (!replay && (display.Id != original.DisplayId || display.DeviceName != original.DeviceName || display.TargetKey != original.TargetKey
            || (original.SourceId is not null && display.SourceId != original.SourceId)
            || WindowsGammaCalibrationBackend.ReadTopologyFingerprint(connected) != original.TopologyFingerprint
            || (original.ActiveTopologySha256 is { } activeTopology && WindowsDisplayService.ComputeTopologyHash(display.Topology, connected) != activeTopology)))
            throw new ProfilePreviewException("display_state_changed", text["DisplayUnavailable"]);
        return display;
    }

    private void RequireStableTarget(GammaCalibrationSession session, bool replay, DisplayInfo display)
    {
        if (display != ReadTarget(session, replay))
            throw new ProfilePreviewException("display_state_changed", new LocalizationService()["DisplayUnavailable"]);
    }

    private static string VerifyProfileDevice(DisplayInfo display, IccAssociationBackup backup)
    {
        if (!string.Equals(display.ProfileDeviceKey, backup.DeviceKey, StringComparison.OrdinalIgnoreCase)
            || WindowsDisplayService.HashProfileDeviceKey(backup.DeviceKey) is not { } device)
            throw new ProfilePreviewException("profile_device_unavailable", new LocalizationService()["ProfileDeviceUnavailable"]);
        return device;
    }

    private CalibrationBinding? FindBinding(string? key) => key is null ? null : _bindings.Find(key);

    private void EnsurePreset(CalibrationPreset preset)
    {
        try { _ = _presets.Get(preset.Id); }
        catch (FileNotFoundException) { _presets.Add(preset); }
        catch (DirectoryNotFoundException) { _presets.Add(preset); }
    }
}
