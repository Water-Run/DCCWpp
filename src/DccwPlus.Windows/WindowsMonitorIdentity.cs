using DccwPlus.Core.Calibration;
using Microsoft.Win32;

namespace DccwPlus.Windows;

internal static class WindowsMonitorIdentity
{
    public static MonitorPersistenceIdentity? Read(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : MonitorIdentity.FromEdid(ReadEdid(path), path);

    // The EDID Windows stored for the monitor. Empty when the path is not a display device path or the value is missing.
    public static byte[] ReadEdid(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return [];
        string[] parts = path.Split('#');
        if (parts.Length < 3 || !parts[0].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase)
            || !Segment(parts[1]) || !Segment(parts[2])) return [];
        try
        {
            string subKey = $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters";
            using var key = Registry.LocalMachine.OpenSubKey(subKey);
            return key?.GetValue("EDID") as byte[] ?? [];
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return []; }
    }

    private static bool Segment(string value) => value.Length is > 0 and <= 256
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '&' or '_' or '-');
}
