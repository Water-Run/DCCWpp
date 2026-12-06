using DccwPlus.Core.Calibration;
using DccwPlus.Core.Localization;

namespace DccwPlus.App;

// The one description of a display, so the home tiles, the pickers and the analysis page always agree.
internal static class DisplayText
{
    public static string Mode(DisplayInfo display, LocalizationService text)
    {
        string key = display.ColorState switch
        {
            "hdr" => "DisplayModeHdr",
            "advanced-color" or "wcg" => "DisplayModeAdvanced",
            "sdr" when CalibrationService.IsExplicitSdr(display) => "DisplayModeSdr",
            _ => "DisplayModeUnknown"
        };
        return text[key];
    }

    public static string Describe(DisplayInfo display, LocalizationService text)
    {
        string details = Mode(display, text);
        if (display.Width is int width && display.Height is int height) details += $" · {width} × {height}";
        return details;
    }
}
