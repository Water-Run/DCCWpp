using System.Text.Json;
using DccwPlus.Core.Calibration;
using DccwPlus.Core.Presets;

namespace DccwPlus.Core.Storage;

public sealed class GammaCalibrationStore(string root) : IGammaCalibrationJournal
{
    private readonly string _root = Path.Combine(Path.GetFullPath(root), "calibration-sessions");
    public string DirectoryFor(Guid id) => Path.Combine(_root, id.ToString("N"));
    public void Save(GammaCalibrationSession session, Action? beforePublish = null)
    {
        Validate(session);
        AtomicFile.Write(Path.Combine(DirectoryFor(session.Id), "state.json"),
            JsonSerializer.SerializeToUtf8Bytes(session, ProfilePreviewStore.Json), beforePublish: beforePublish);
    }
    public GammaCalibrationSession Load(Guid id)
    {
        var result = ProfilePreviewStore.Read<GammaCalibrationSession>(Path.Combine(DirectoryFor(id), "state.json"));
        Validate(result);
        if (result.Id != id) throw new InvalidDataException("Calibration journal identity is invalid.");
        return result;
    }
    public GammaCalibrationSession? Find(Guid id)
    {
        try { return Load(id); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    public IReadOnlyList<GammaCalibrationSession> Sessions() =>
        PreviewJournalDirectory.Read(_root, Find).OrderByDescending(session => session.StartedAt).ToArray();

    public PreviewJournalInspection<GammaCalibrationSession> Inspect()
    {
        var unreadable = new List<Guid>();
        var sessions = PreviewJournalDirectory.Read(_root, Find, unreadable).OrderByDescending(session => session.StartedAt).ToArray();
        return new(sessions, unreadable);
    }
    private static void Validate(GammaCalibrationSession session)
    {
        if (session.SchemaVersion != 1 || session.Id == Guid.Empty || session.Original is null || session.Preset is null
            || session.Original.Ramp is null || session.Candidate is null || session.LastWritten is null
            || session.ExpiresAt.Year is < 2020 or > 2100 || session.StartedAt.Year is < 2020 or > 2100
            || (session.ProfileRollbackMayResetCurve && (!session.ProfileCommitStarted || session.IsBindingRestore)))
            throw new InvalidDataException("Invalid calibration session.");
        if (session.Status is not ("prepared" or "applying" or "previewing" or "committing" or "recovering"
            or "confirmed" or "reverted" or "superseded" or "recovery-pending")) throw new InvalidDataException("Invalid calibration status.");
        if (session.Original.DisplayId is not { Length: 16 } || !session.Original.DisplayId.All(Uri.IsHexDigit)
            || !ProfilePreviewPolicy.IsHash(session.Original.TopologyFingerprint)
            || (session.Original.ActiveTopologySha256 is { } activeTopology && !ProfilePreviewPolicy.IsHash(activeTopology))
            || (session.Original.ProfileDeviceSha256 is { } profileDevice && !ProfilePreviewPolicy.IsHash(profileDevice))
            || string.IsNullOrWhiteSpace(session.Original.TargetKey) || session.Original.TargetKey.Length > 80)
            throw new InvalidDataException("Invalid calibration display identity.");
        PresetCodec.Validate(session.Preset);
        if (session.Original.SelectedProfileScope is not (null or "current-user" or "system-wide"))
            throw new InvalidDataException("Invalid selected color profile scope.");
        session.Original.Ramp.Validate(); session.Candidate.Validate(); session.LastWritten.Validate();
        session.BeforeWrite?.Validate();
        if (session.UndoOf == Guid.Empty || session.UndoOf == session.Id || (session.UndoOf is not null && session.IsBindingRestore))
            throw new InvalidDataException("Invalid calibration undo session.");
        if (!session.IsBindingRestore && session.UndoOf is null
            && !session.Candidate.Matches(GammaRampMath.Compose(session.Original.Ramp, session.Preset.Calibration)))
            throw new InvalidDataException("The saved candidate does not match its calibration intent.");
        if (session.InstalledProfile is not null) IccProfileInspector.ValidateFileName(session.InstalledProfile);
        if (session.BindingIntent?.PreviousProfileName is { } previousProfile) IccProfileInspector.ValidateFileName(previousProfile);
        if (session.BindingIntent is { PreviousBindingSha256: { } digest } intent
            && (intent.PreviousProfileName is null || !ProfilePreviewPolicy.IsHash(digest)))
            throw new InvalidDataException("Invalid previous binding fingerprint.");
    }
}
