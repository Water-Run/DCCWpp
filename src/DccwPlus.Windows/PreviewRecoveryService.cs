using DccwPlus.Core.Calibration;
using DccwPlus.Core.Localization;
using DccwPlus.Core.Storage;

namespace DccwPlus.Windows;

public sealed record InterruptedPreviewResult(Guid SessionId, string Kind, string Status, string ReasonCode, bool NeedsRecovery);
public sealed record PreviewRecoveryReport(int SchemaVersion, string Reason, IReadOnlyList<InterruptedPreviewResult> Sessions);

public sealed class PreviewRecoveryService(string root)
{
    public const string UnreadableJournalReason = "preview_journal_unreadable";
    private readonly GammaCalibrationStore _gamma = new(root);
    private readonly ProfilePreviewStore _profiles = new(root);

    public IReadOnlyList<InterruptedPreviewResult> List() => List(_gamma.Inspect());

    internal IReadOnlyList<InterruptedPreviewResult> List(PreviewJournalInspection<GammaCalibrationSession> gamma) =>
        Describe(gamma, _profiles.Inspect());

    private static IReadOnlyList<InterruptedPreviewResult> Describe(PreviewJournalInspection<GammaCalibrationSession> gamma,
        PreviewJournalInspection<ProfilePreviewSession> profiles) =>
        gamma.Sessions.Where(session => session.NeedsRecovery).Select(Summarize)
            .Concat(profiles.Sessions.Where(session => session.NeedsRecovery).Select(Summarize))
            .Concat(gamma.Sessions.Where(session => session.NeedsBindingCompletion).Select(SummarizeBinding))
            .Concat(gamma.Unreadable.Select(id => Unreadable(id, "calibration")))
            .Concat(profiles.Unreadable.Select(id => Unreadable(id, "profile"))).ToArray();

    internal void RequireNoInterruptedPreview()
    {
        var gamma = _gamma.Inspect();
        var profiles = _profiles.Inspect();
        RequireReadableJournals(gamma, profiles);
        if (gamma.Sessions.Any(session => session.NeedsRecovery) || profiles.Sessions.Any(session => session.NeedsRecovery))
            throw new ProfilePreviewException("recovery_required", new LocalizationService()["RecoveryMessage"]);
    }

    internal void RequireReadableJournals() => RequireReadableJournals(_gamma.Inspect(), _profiles.Inspect());

    private static void RequireReadableJournals(PreviewJournalInspection<GammaCalibrationSession> gamma,
        PreviewJournalInspection<ProfilePreviewSession> profiles)
    {
        if (gamma.Unreadable.Count == 0 && profiles.Unreadable.Count == 0) return;
        string ids = string.Join(", ", gamma.Unreadable.Concat(profiles.Unreadable).Distinct());
        throw new ProfilePreviewException("recovery_required", string.Format(new LocalizationService()["RecoveryJournalUnreadable"], ids));
    }

    public PreviewRecoveryReport Recover()
    {
        using var gate = DisplayMutationLock.TryAcquire();
        return gate is null ? new(1, "preview_busy", []) : RecoverLocked();
    }

    // The caller holds the display mutation lock on this thread.
    internal PreviewRecoveryReport RecoverLocked() =>
        RecoverLocked(new WindowsGammaCalibrationBackend(root), new WindowsProfileAssociationBackend(), new CalibrationCompletionService(root));

    internal PreviewRecoveryReport RecoverLocked(IGammaCalibrationBackend gammaBackend, IProfileAssociationBackend profileBackend,
        CalibrationCompletionService? completion = null)
    {
        var gamma = _gamma.Inspect();
        var profiles = _profiles.Inspect();
        // A damaged journal might own a curve or an ICC on any active display.
        if (gamma.Unreadable.Count > 0 || profiles.Unreadable.Count > 0)
            return new(1, "recovery_required", Describe(gamma, profiles));

        List<InterruptedPreviewResult> results = [];
        foreach (var session in gamma.Sessions.Where(session => session.NeedsRecovery))
            results.Add(RecoverSession(_gamma.DirectoryFor(session.Id), Summarize(session),
                () => Summarize(new GammaCalibrationTransaction(gammaBackend, _gamma).Recover(session))));
        foreach (var session in profiles.Sessions.Where(session => session.NeedsRecovery))
            results.Add(RecoverSession(_profiles.DirectoryFor(session.Id), Summarize(session),
                () => Summarize(new ProfilePreviewTransaction(profileBackend, _profiles).Recover(session))));
        bool interrupted = results.Any(result => result.NeedsRecovery);
        if (completion is not null)
            foreach (var session in gamma.Sessions.Where(session => session.NeedsBindingCompletion))
                results.Add(interrupted ? SummarizeBinding(session)
                    : RecoverSession(_gamma.DirectoryFor(session.Id), SummarizeBinding(session),
                        () => SummarizeBinding(completion.CompleteLocked(session, replay: true))));
        string reason = results.Count == 0 ? "no_recovery_needed"
            : results.Any(result => result is { NeedsRecovery: true, ReasonCode: "preview_busy" }) ? "preview_busy"
            : results.Any(result => result.NeedsRecovery) ? "recovery_required" : "recovery_finished";
        return new(1, reason, results);
    }

    private static InterruptedPreviewResult RecoverSession(string directory, InterruptedPreviewResult pending,
        Func<InterruptedPreviewResult> recover)
    {
        using var worker = PreviewWorkerFiles.TryLock(directory, "worker");
        return worker is null ? pending with { ReasonCode = "preview_busy" } : recover();
    }

    internal ProfilePreviewSession RecoverProfile(Guid id)
    {
        using var gate = DisplayMutationLock.Acquire();
        var saved = _profiles.Load(id);
        if (!saved.NeedsRecovery) return saved;
        RequireReadableJournals();
        using var worker = PreviewWorkerFiles.AcquireForRecovery(_profiles.DirectoryFor(id));
        return new ProfilePreviewTransaction(new WindowsProfileAssociationBackend(), _profiles).Recover(saved);
    }

    private static InterruptedPreviewResult Summarize(GammaCalibrationSession session) =>
        new(session.Id, "calibration", session.Status, session.ReasonCode, session.NeedsRecovery);
    private static InterruptedPreviewResult Summarize(ProfilePreviewSession session) =>
        new(session.Id, "profile", session.Status, session.ReasonCode, session.NeedsRecovery);

    private static InterruptedPreviewResult SummarizeBinding(GammaCalibrationSession session) =>
        new(session.Id, "binding", session.BindingStatus!, session.BindingReasonCode ?? "binding_" + session.BindingStatus, session.NeedsBindingCompletion);

    private static InterruptedPreviewResult Unreadable(Guid id, string kind) =>
        new(id, kind, "unreadable", UnreadableJournalReason, true);
}
