namespace DccwPlus.Core.Colorimetry;

// What a display declares about its color: the panel EDID and the ICC profile Windows has selected for it.
// Every coordinate is a declared value read from those files, never a measurement of the panel.
public sealed record DisplayColorAnalysis(
    string DisplayId,
    string DisplayName,
    string Basis,
    EdidReport? Edid,
    GamutReport? EdidGamut,
    string? ProfileName,
    IccColorimetryReport? ProfileColorimetry,
    GamutReport? ProfileGamut);

public static class DisplayAnalysis
{
    // Reported coordinates come from EDID and ICC data. No instrument is involved.
    public const string DeclaredBasis = "declared";

    // Edid and profile are the raw bytes Windows stores for the display. Either may be empty.
    public static DisplayColorAnalysis Create(string displayId, string displayName, string? profileName,
        ReadOnlySpan<byte> edid, ReadOnlySpan<byte> profile)
    {
        if (string.IsNullOrWhiteSpace(displayId)) throw new ArgumentException("A display identifier is required.", nameof(displayId));
        string id = displayId.Trim();
        string name = string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim();
        var panel = edid.IsEmpty ? null : EdidReader.Read(edid);
        var icc = profile.IsEmpty ? null : IccColorimetry.Read(profile);
        return new(
            id,
            name,
            DeclaredBasis,
            panel,
            panel?.Primaries is { } panelPrimaries ? GamutAnalysis.Analyze("edid", panelPrimaries) : null,
            string.IsNullOrWhiteSpace(profileName) ? null : profileName,
            icc,
            icc?.Primaries is { } profilePrimaries ? GamutAnalysis.Analyze("icc", profilePrimaries) : null);
    }
}
