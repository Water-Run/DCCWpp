using DccwPlus.Core.Calibration;
using DccwPlus.Core.Presets;
using DccwPlus.Core.Storage;
using Xunit;

namespace DccwPlus.Windows.Tests;

[Collection("Desktop mutation lock")]
public sealed class CalibrationBindingServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dccwpp-binding-service-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true, "planned")]
    [InlineData(false, "restored")]
    public void UnreadableBindingDoesNotBlockAHealthyDisplay(bool dryRun, string expectedStatus)
    {
        string broken = WriteUnreadableBinding();
        var preset = CalibrationPreset.Create("Restore fixture", new() { Gamma = 2.35 });
        const string displayId = "0123456789abcdef", target = "00000000:00000001:1";
        string identity = "path:" + new string('A', 64);
        string hash = new('B', 64);
        var desired = GammaRampMath.Compose(GammaRamp.Identity(), preset.Calibration);
        var binding = new CalibrationBinding
        {
            PersistenceKey = identity, IdentityKind = "device-path", DisplayName = "Test display",
            PresetId = preset.Id, ProfileName = "DCCWPlus-test.icc", ProfileSha256 = hash,
            Ramp = desired, RestoreEnabled = true, SavedAt = DateTimeOffset.UtcNow
        };
        new CalibrationBindingStore(_root).Save(binding);
        var displays = new StubDisplayService(new(displayId, "Test display", "DISPLAY", true, "sdr", TargetKey: target,
            SourceId: 1, PersistenceKey: identity, HdrActive: false, AdvancedColorActive: false));
        var backend = new SimulatedBackend(new(displayId, "DISPLAY", target, hash, true, false, GammaRamp.Identity(),
            binding.ProfileName, "current-user", 1, identity, SelectedProfileScope: "current-user"));
        var journal = new GammaCalibrationStore(_root);
        var restorer = new CalibrationBindingRestorer(displays, backend, journal, _ => hash, _ => preset);

        var result = new CalibrationBindingService(_root).Restore(dryRun, getCancellationReason: null, restorer: restorer);

        Assert.Equal(dryRun ? "restore_plan" : "restore_finished", result.Reason);
        Assert.Equal(!dryRun, result.Applied);
        Assert.Equal(expectedStatus, Assert.Single(result.Bindings).Status);
        Assert.Equal(Path.GetFileName(broken), Assert.Single(result.InvalidBindingFiles!));
        Assert.Equal(dryRun, backend.Writes == 0);
        Assert.Equal(!dryRun, backend.State.Ramp.Matches(desired));
        Assert.Equal("{", File.ReadAllText(broken));
    }

    [Fact]
    public void StartupReportsInvalidBindingFilesEvenWhenNoDisplayCanBeRestored()
    {
        string broken = WriteUnreadableBinding();
        var service = new CalibrationBindingService(_root);

        var result = service.RunStartup("sign_in", () => null);

        Assert.Equal("restore_data_unavailable", result.Reason);
        Assert.False(result.Applied);
        Assert.Empty(result.Bindings);
        Assert.Equal(Path.GetFileName(broken), Assert.Single(result.InvalidBindingFiles!));
        Assert.Equal(Path.GetFileName(broken), Assert.Single(service.LastStartupReport()!.InvalidBindingFiles!));
        Assert.Equal("{", File.ReadAllText(broken));
    }

    private string WriteUnreadableBinding()
    {
        string directory = Path.Combine(_root, "display-bindings");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "unreadable.json");
        File.WriteAllText(path, "{");
        return path;
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }

    private sealed class StubDisplayService(DisplayInfo display) : IDisplayService
    {
        public IReadOnlyList<DisplayInfo> Enumerate() => [display];
    }

    private sealed class SimulatedBackend(GammaDeviceState state) : IGammaCalibrationBackend
    {
        public GammaDeviceState State { get; private set; } = state;
        public int Writes { get; private set; }
        public GammaDeviceState Read(string displayId) => State;
        public bool TryWrite(GammaDeviceState expected, GammaRamp ramp, Func<bool>? canWrite = null)
        {
            if (canWrite?.Invoke() == false) return false;
            State = State with { Ramp = ramp.Copy() };
            Writes++;
            return true;
        }
        public GammaProfileSelection Commit(GammaCalibrationSession session, AuthorizeCalibrationCommit authorize) =>
            throw new InvalidOperationException("A binding restore cannot install a profile.");
        public bool RestoreProfile(GammaCalibrationSession session, GammaDeviceState expected, Action? beforeSelectionRestore = null) =>
            throw new InvalidOperationException("A binding restore cannot change the ICC selection.");
    }
}
