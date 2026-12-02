using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DccwPlus.Core.Calibration;

namespace DccwPlus.Core.Storage;

public sealed record CalibrationBinding
{
    public int SchemaVersion { get; init; } = 1;
    public required string PersistenceKey { get; init; }
    public required string IdentityKind { get; init; }
    public required string DisplayName { get; init; }
    public required Guid PresetId { get; init; }
    public required string ProfileName { get; init; }
    public required string ProfileSha256 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProfileDeviceSha256 { get; init; }
    public required GammaRamp Ramp { get; init; }
    public GammaRamp? OriginalRamp { get; init; }
    public bool RestoreEnabled { get; init; }
    public required DateTimeOffset SavedAt { get; init; }
}

public sealed record CalibrationBindingLibrary(IReadOnlyList<CalibrationBinding> Bindings, IReadOnlyList<string> InvalidFiles);

public sealed class CalibrationBindingStore(string root)
{
    private readonly string _directory = Path.Combine(Path.GetFullPath(root), "display-bindings");
    private string FileFor(string key) => Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".json");
    public void Save(CalibrationBinding binding, Action? beforePublish = null)
    {
        Validate(binding);
        AtomicFile.Write(FileFor(binding.PersistenceKey), JsonSerializer.SerializeToUtf8Bytes(binding, ProfilePreviewStore.Json),
            beforePublish: beforePublish);
    }
    public CalibrationBinding Remove(string persistenceKey, Action? beforeRemove = null)
    {
        var binding = Find(persistenceKey)
            ?? throw new KeyNotFoundException("No saved calibration is bound to that display.");
        beforeRemove?.Invoke();
        File.Delete(FileFor(binding.PersistenceKey));
        return binding;
    }

    public CalibrationBinding? Find(string persistenceKey)
    {
        if (!MonitorIdentity.IsPersistenceKey(persistenceKey)) return null;
        try
        {
            var binding = ReadBinding(FileFor(persistenceKey));
            if (binding.PersistenceKey != persistenceKey) throw new InvalidDataException("The binding ID does not match the requested display.");
            return binding;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    // Keep enumeration strict for callers that must prove a preset is no longer referenced.
    public IReadOnlyList<CalibrationBinding> List() => BindingPaths().Select(ReadBinding).ToArray();

    public CalibrationBindingLibrary Inspect()
    {
        var candidates = new List<(CalibrationBinding Binding, string FileName)>();
        var invalid = new List<string>();
        foreach (string path in BindingPaths())
        {
            string name = Path.GetFileName(path);
            try { candidates.Add((ReadBinding(path), name)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { invalid.Add(name); }
        }

        var bindings = new List<CalibrationBinding>();
        foreach (var identity in candidates.GroupBy(candidate => candidate.Binding.PersistenceKey, StringComparer.OrdinalIgnoreCase))
        {
            if (identity.Count() == 1) bindings.Add(identity.Single().Binding);
            else invalid.AddRange(identity.Select(candidate => candidate.FileName));
        }
        return new(bindings, invalid.Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private string[] BindingPaths()
    {
        try { return Directory.GetFiles(_directory, "*.json"); }
        catch (DirectoryNotFoundException) { return []; }
    }

    private CalibrationBinding ReadBinding(string path)
    {
        var binding = ProfilePreviewStore.Read<CalibrationBinding>(path);
        Validate(binding);
        if (!string.Equals(Path.GetFullPath(path), FileFor(binding.PersistenceKey), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Binding file name does not match the display identity.");
        return binding;
    }

    public static void Validate(CalibrationBinding binding)
    {
        if (binding.SchemaVersion != 1 || !MonitorIdentity.IsPersistenceKey(binding.PersistenceKey)
            || binding.IdentityKind != (binding.PersistenceKey.StartsWith("edid:", StringComparison.Ordinal) ? "edid-serial" : "device-path")
            || binding.PresetId == Guid.Empty || string.IsNullOrWhiteSpace(binding.DisplayName) || binding.DisplayName.Length > 128
            || (binding.ProfileDeviceSha256 is { } profileDevice && !ProfilePreviewPolicy.IsHash(profileDevice))
            || !ProfilePreviewPolicy.IsHash(binding.ProfileSha256) || binding.Ramp is null || binding.SavedAt.Year is < 2020 or > 2100)
            throw new InvalidDataException("Invalid display calibration binding.");
        IccProfileInspector.ValidateFileName(binding.ProfileName);
        if (!binding.ProfileName.StartsWith("DCCWPlus-", StringComparison.Ordinal)) throw new InvalidDataException("Only DCCW++ calibration profiles can be restored automatically.");
        binding.Ramp.Validate();
        binding.OriginalRamp?.Validate();
    }
}
