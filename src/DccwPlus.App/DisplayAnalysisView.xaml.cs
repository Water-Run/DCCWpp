using System.Globalization;
using DccwPlus.Core.Calibration;
using DccwPlus.Core.Colorimetry;
using DccwPlus.Core.Localization;
using DccwPlus.Windows;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace DccwPlus.App;

// Read-only display color analysis. Every figure is a value the monitor EDID or the selected ICC profile declares.
public sealed partial class DisplayAnalysisView : UserControl
{
    private static readonly Color EdidColor = Color.FromArgb(255, 76, 154, 255);
    private static readonly Color IccColor = Color.FromArgb(255, 38, 198, 160);
    private readonly WindowsDisplayAnalysis _analysis = new();
    private DisplayColorAnalysis? _current;
    private bool _updating;
    private LocalizationService? Text => (DataContext as MainViewModel)?.Text;

    public DisplayAnalysisView()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        if (Text is not { } text) return;
        string? selectedId = (DisplayPicker.SelectedItem as DisplayOption)?.Display.Id;
        var options = new WindowsDisplayService().Enumerate().Select(display => new DisplayOption(display, Describe(display, text))).ToArray();
        _updating = true;
        try
        {
            DisplayPicker.ItemsSource = options;
            DisplayPicker.SelectedItem = options.FirstOrDefault(option => option.Display.Id == selectedId) ?? options.FirstOrDefault();
        }
        finally { _updating = false; }
        Show();
    }

    public void UpdateLanguage()
    {
        if (Text is not { } text) return;
        string? selectedId = (DisplayPicker.SelectedItem as DisplayOption)?.Display.Id;
        if (DisplayPicker.ItemsSource is DisplayOption[] options)
        {
            var described = options.Select(option => option with { Details = Describe(option.Display, text) }).ToArray();
            _updating = true;
            try
            {
                DisplayPicker.ItemsSource = described;
                DisplayPicker.SelectedItem = described.FirstOrDefault(option => option.Display.Id == selectedId) ?? described.FirstOrDefault();
            }
            finally { _updating = false; }
        }
        if (_current is { } analysis && Visibility == Microsoft.UI.Xaml.Visibility.Visible) Render(analysis, text);
    }

    private void DisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating) Show();
    }

    private void RefreshClicked(object sender, RoutedEventArgs e) => Refresh();

    private void Show()
    {
        if (Text is not { } text) return;
        FailureBar.IsOpen = false;
        if (DisplayPicker.SelectedItem is not DisplayOption option)
        {
            _current = null;
            AnalysisContent.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Visible;
            Diagram.SetGamuts([]);
            return;
        }
        try
        {
            _current = _analysis.Read(option.Display);
        }
        catch (Exception ex)
        {
            _current = null;
            AnalysisContent.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Collapsed;
            FailureBar.Message = text["AnalysisFailed"] + " " + ex.Message;
            FailureBar.IsOpen = true;
            return;
        }
        EmptyText.Visibility = Visibility.Collapsed;
        AnalysisContent.Visibility = Visibility.Visible;
        // The tables and the diagram are drawn only while the page is on screen; navigating to it refreshes them.
        if (Visibility == Microsoft.UI.Xaml.Visibility.Visible) Render(_current, text);
    }

    private void Render(DisplayColorAnalysis analysis, LocalizationService text)
    {
        var culture = CultureInfo.GetCultureInfo(text.EffectiveLanguage);
        var edid = analysis.EdidGamut;
        var icc = analysis.ProfileGamut;

        Legend.Items.Clear();
        var gamuts = new List<DiagramGamut>();
        if (edid is not null)
        {
            gamuts.Add(DisplayGamut(edid.Primaries, EdidColor));
            Legend.Items.Add(LegendEntry(EdidColor, false, text["SourceEdid"]));
        }
        if (icc is not null)
        {
            gamuts.Add(DisplayGamut(icc.Primaries, IccColor));
            Legend.Items.Add(LegendEntry(IccColor, false, text["SourceIcc"]));
        }
        foreach (var reference in ColorStandards.Gamuts)
        {
            var color = ReferenceColor(reference.Id);
            gamuts.Add(new DiagramGamut(reference.Primaries, color, Microsoft.UI.Colors.Transparent, 1.25, true, false));
            Legend.Items.Add(LegendEntry(color, true, text["Standard_" + reference.Id]));
        }
        Diagram.SetGamuts(gamuts);

        BuildCoverage(edid, icc, text, culture);
        BuildWhite(edid, icc, text, culture);
        BuildPrimaries(edid, icc, text, culture);
        BuildEdid(analysis.Edid, text, culture);
        BuildIcc(analysis, text, culture);
    }

    private void BuildCoverage(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(CoverageTable);
        AddRow(CoverageTable, Label(""), Header(text["SourceEdid"]), Header(text["SourceIcc"]));
        foreach (var reference in ColorStandards.Gamuts)
        {
            AddRow(CoverageTable, Body(text["Standard_" + reference.Id]),
                CoverageCell(Find(edid, reference.Id), text, culture), CoverageCell(Find(icc, reference.Id), text, culture));
        }
    }

    private void BuildWhite(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(WhiteTable);
        AddRow(WhiteTable, Label(""), Header(text["SourceEdid"]), Header(text["SourceIcc"]));
        AddRow(WhiteTable, Label(text["WhitePoint"]), Coordinate(edid?.Primaries.White), Coordinate(icc?.Primaries.White));
        AddRow(WhiteTable, Label(text["ColorTemperature"]), Temperature(edid?.White, text, culture), Temperature(icc?.White, text, culture));
        AddRow(WhiteTable, Label(text["Duv"]), Duv(edid?.White, culture), Duv(icc?.White, culture));
        AddRow(WhiteTable, Label(text["NearestIlluminant"]), Cell(edid?.White.NearestIlluminant), Cell(icc?.White.NearestIlluminant));
        AddRow(WhiteTable, Label(text["DeltaUvToD65"]), Distance(edid?.White, culture), Distance(icc?.White, culture));
    }

    private void BuildPrimaries(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(PrimaryTable);
        AddRow(PrimaryTable, Label(""), Header(text["SourceEdid"]), Header(text["SourceIcc"]));
        AddRow(PrimaryTable, Label(text["PrimaryRed"]), Coordinate(edid?.Primaries.Red), Coordinate(icc?.Primaries.Red));
        AddRow(PrimaryTable, Label(text["PrimaryGreen"]), Coordinate(edid?.Primaries.Green), Coordinate(icc?.Primaries.Green));
        AddRow(PrimaryTable, Label(text["PrimaryBlue"]), Coordinate(edid?.Primaries.Blue), Coordinate(icc?.Primaries.Blue));
        AddRow(PrimaryTable, Label(text["PrimaryWhite"]), Coordinate(edid?.Primaries.White), Coordinate(icc?.Primaries.White));
        AddRow(PrimaryTable, Label(text["GamutArea"]), Cell(edid?.Area.ToString("F4", culture)), Cell(icc?.Area.ToString("F4", culture)));
    }

    private void BuildEdid(EdidReport? edid, LocalizationService text, CultureInfo culture)
    {
        EdidPanel.Children.Clear();
        EdidPanel.Children.Add(Title(text["EdidDetails"]));
        if (edid is null)
        {
            EdidPanel.Children.Add(Muted(text["NotReported"]));
            return;
        }
        if (edid.Status != "read") EdidPanel.Children.Add(Muted(text["Status_" + edid.Status]));
        Detail(EdidPanel, text["EdidManufacturer"], edid.Manufacturer);
        Detail(EdidPanel, text["EdidModel"], edid.ModelName);
        Detail(EdidPanel, text["EdidSerial"], edid.SerialNumber);
        if (edid.ManufactureYear is int year)
            Detail(EdidPanel, text["EdidManufactured"], edid.ManufactureWeek is int week
                ? string.Format(culture, text["EdidManufacturedValue"], year, week) : year.ToString(culture));
        if (edid.DiagonalInches is double inches)
            Detail(EdidPanel, text["EdidSize"], string.Format(culture, text["UnitInches"], inches.ToString("F1", culture)));
        if (edid.Gamma is double gamma) Detail(EdidPanel, text["EdidGamma"], gamma.ToString("F2", culture));
        if (edid.PreferredWidth is int width && edid.PreferredHeight is int height)
            Detail(EdidPanel, text["EdidNativeMode"], width + " × " + height + (edid.PreferredRefreshHz is double hz
                ? " · " + string.Format(culture, text["UnitHz"], hz.ToString("F1", culture)) : ""));
        if (edid.MinVerticalHz is int minimum && edid.MaxVerticalHz is int maximum)
            Detail(EdidPanel, text["EdidVerticalRange"], string.Format(culture, text["UnitHzRange"], minimum, maximum));
        if (edid.MaxPixelClockMegahertz is int clock)
            Detail(EdidPanel, text["EdidPixelClock"], string.Format(culture, text["UnitMegahertz"], clock));
        Detail(EdidPanel, text["EdidVersion"], edid.Version);
        if (edid.Colorimetry is { Count: > 0 } flags)
            Detail(EdidPanel, text["EdidColorimetry"], Chips(flags.Select(flag => Flag(flag, text))));
        if (edid.Hdr is { } hdr)
        {
            var eotf = new List<string>();
            if (hdr.SdrGamma) eotf.Add(text["EotfSdrGamma"]);
            if (hdr.TraditionalHdrGamma) eotf.Add(text["EotfTraditionalHdrGamma"]);
            if (hdr.St2084) eotf.Add(text["EotfSt2084"]);
            if (hdr.Hlg) eotf.Add(text["EotfHlg"]);
            if (eotf.Count > 0) Detail(EdidPanel, text["EdidHdr"], Chips(eotf));
            if (hdr.MaxLuminance is double peak) Detail(EdidPanel, text["HdrMaxLuminance"], Luminance(peak, text, culture));
            if (hdr.MaxFrameAverageLuminance is double average) Detail(EdidPanel, text["HdrMaxFrameAverage"], Luminance(average, text, culture));
            if (hdr.MinLuminance is double lowest) Detail(EdidPanel, text["HdrMinLuminance"], Luminance(lowest, text, culture));
        }
    }

    private void BuildIcc(DisplayColorAnalysis analysis, LocalizationService text, CultureInfo culture)
    {
        IccPanel.Children.Clear();
        IccPanel.Children.Add(Title(text["IccDetails"]));
        if (analysis.ProfileName is not { } name)
        {
            IccPanel.Children.Add(Muted(text["IccNone"]));
            return;
        }
        Detail(IccPanel, text["IccFile"], name);
        if (analysis.ProfileColorimetry is not { } icc)
        {
            IccPanel.Children.Add(Muted(text["AnalysisFailed"]));
            return;
        }
        Detail(IccPanel, text["IccStatus"], text["Status_" + icc.Status]);
        if (icc.Adaptation is { } adaptation) Detail(IccPanel, text["IccAdaptation"], text["IccAdaptation_" + adaptation]);
        if (icc.MediaWhite is { } white) Detail(IccPanel, text["IccMediaWhite"], Format(white));
        if (icc.Luminance is double luminance) Detail(IccPanel, text["IccLuminance"], Luminance(luminance, text, culture));
        Detail(IccPanel, text["IccTransferCurve"], icc.TransferCurve);
        if (icc.GammaRed is double red && icc.GammaGreen is double green && icc.GammaBlue is double blue)
            Detail(IccPanel, text["IccEffectiveGamma"], string.Create(culture, $"{red:F2} / {green:F2} / {blue:F2}"));
    }

    private static string Describe(DisplayInfo display, LocalizationService text)
    {
        string mode = display.ColorState switch
        {
            "hdr" => "DisplayModeHdr",
            "advanced-color" or "wcg" => "DisplayModeAdvanced",
            "sdr" when CalibrationService.IsExplicitSdr(display) => "DisplayModeSdr",
            _ => "DisplayModeUnknown"
        };
        string details = text[mode];
        if (display.Width is int width && display.Height is int height) details += $" · {width} × {height}";
        return details;
    }

    private static DiagramGamut DisplayGamut(ColorPrimaries primaries, Color color) =>
        new(primaries, color, Color.FromArgb(52, color.R, color.G, color.B), 2, false, true);

    private static Color ReferenceColor(string id) => id switch
    {
        "srgb" => Color.FromArgb(235, 255, 255, 255),
        "adobe-rgb" => Color.FromArgb(255, 255, 110, 130),
        "dci-p3" => Color.FromArgb(255, 255, 196, 70),
        "ntsc" => Color.FromArgb(255, 130, 220, 120),
        _ => Color.FromArgb(255, 196, 140, 255)
    };

    private static GamutCoverage? Find(GamutReport? report, string standard) =>
        report?.Coverage.FirstOrDefault(entry => entry.Standard == standard);

    private static FrameworkElement CoverageCell(GamutCoverage? entry, LocalizationService text, CultureInfo culture)
    {
        if (entry is null) return Muted("—");
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = entry.Coverage * 100, Height = 6, Margin = new(0, 4, 0, 2) });
        panel.Children.Add(new TextBlock { Text = entry.Coverage.ToString("P1", culture), FontWeight = FontWeights.SemiBold });
        panel.Children.Add(Label(string.Format(culture, text["CoverageAreaFormat"], entry.AreaRatio.ToString("P1", culture))));
        return panel;
    }

    private static FrameworkElement Coordinate(Chromaticity? value) => value is { } chromaticity ? Value(Format(chromaticity)) : Muted("—");
    private static FrameworkElement Temperature(WhitePointReport? white, LocalizationService text, CultureInfo culture) => white is { InRange: true }
        ? Value(string.Format(culture, text["UnitKelvin"], white.Kelvin.ToString("F0", culture))) : Muted("—");
    private static FrameworkElement Duv(WhitePointReport? white, CultureInfo culture) => white is { InRange: true }
        ? Value(white.Duv.ToString("+0.0000;-0.0000;0.0000", culture)) : Muted("—");
    private static FrameworkElement Distance(WhitePointReport? white, CultureInfo culture) =>
        white is null ? Muted("—") : Value(white.DeltaUvToD65.ToString("F4", culture));
    private static FrameworkElement Cell(string? value) => value is null ? Muted("—") : Value(value);

    private static string Format(Chromaticity chromaticity) => string.Create(CultureInfo.InvariantCulture, $"({chromaticity.X:F4}, {chromaticity.Y:F4})");
    private static string Luminance(double value, LocalizationService text, CultureInfo culture) =>
        string.Format(culture, text["UnitNits"], value.ToString(value >= 10 ? "F0" : "F2", culture));
    private static string Flag(string id, LocalizationService text) => text["Flag_" + id] is { } name && name != "Flag_" + id ? name : id;

    private static StackPanel LegendEntry(Color color, bool dashed, string label)
    {
        var swatch = new Grid { Width = 22, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        var line = new Line { X1 = 0, Y1 = 4, X2 = 22, Y2 = 4, Stroke = new SolidColorBrush(color), StrokeThickness = dashed ? 2 : 3 };
        if (dashed) line.StrokeDashArray = new DoubleCollection { 4, 3 };
        swatch.Children.Add(line);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(0, 0, 16, 6) };
        panel.Children.Add(swatch);
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private static void Reset(Grid grid)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
    }

    private static void AddRow(Grid grid, params FrameworkElement[] cells)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int column = 0; column < cells.Length; column++)
        {
            Grid.SetRow(cells[column], row);
            Grid.SetColumn(cells[column], column);
            grid.Children.Add(cells[column]);
        }
    }

    private static void Detail(StackPanel panel, string label, string? value)
    {
        if (value is not null) Detail(panel, label, Value(value));
    }

    private static void Detail(StackPanel panel, string label, FrameworkElement content)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(content, 1);
        grid.Children.Add(Label(label));
        grid.Children.Add(content);
        panel.Children.Add(grid);
    }

    private FrameworkElement Chips(IEnumerable<string> values)
    {
        var items = new ItemsControl { ItemsPanel = (ItemsPanelTemplate)Resources["WrapItemsPanel"] };
        foreach (var value in values)
            items.Items.Add(new Border { Style = Resource("Chip"), Child = new TextBlock { Text = value, Style = Resource("ChipText") } });
        return items;
    }

    private static Style Resource(string key) => (Style)Application.Current.Resources[key];
    private static TextBlock Title(string text) => new() { Text = text, Style = Resource("SectionTitle") };
    private static TextBlock Header(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
    private static TextBlock Label(string text) => new() { Text = text, Style = Resource("DetailLabel") };
    private static TextBlock Body(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock Value(string text) => new() { Text = text, Style = Resource("DetailValue") };
    private static TextBlock Muted(string text) => new() { Text = text, Style = Resource("DetailValue"), Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
}
