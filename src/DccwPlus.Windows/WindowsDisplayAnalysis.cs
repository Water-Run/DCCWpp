using DccwPlus.Core.Calibration;
using DccwPlus.Core.Colorimetry;

namespace DccwPlus.Windows;

// Read-only color analysis: the EDID Windows stored for a monitor and the ICC profile selected for the display.
// It reads the registry and installed profile files only. It never changes a display, a profile association or a gamma table.
public sealed class WindowsDisplayAnalysis
{
    public IReadOnlyList<DisplayColorAnalysis> Read(IEnumerable<DisplayInfo> displays)
    {
        ArgumentNullException.ThrowIfNull(displays);
        var paths = DisplayConfigurationQuery.ReadMonitorPaths();
        return displays.Select(display => Read(display, paths)).ToArray();
    }

    public DisplayColorAnalysis Read(DisplayInfo display)
    {
        ArgumentNullException.ThrowIfNull(display);
        return Read(display, DisplayConfigurationQuery.ReadMonitorPaths());
    }

    private static DisplayColorAnalysis Read(DisplayInfo display, IReadOnlyDictionary<string, string> paths)
    {
        string? monitorPath = display.TargetKey is { } key && paths.TryGetValue(key, out var path) ? path : null;
        return DisplayAnalysis.Create(display.Id, display.Name, display.ProfileName,
            WindowsMonitorIdentity.ReadEdid(monitorPath), ReadProfile(display.ProfileName));
    }

    private static byte[] ReadProfile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return [];
        try { return InstalledProfileReader.ReadBytes(fileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return []; }
    }
}
