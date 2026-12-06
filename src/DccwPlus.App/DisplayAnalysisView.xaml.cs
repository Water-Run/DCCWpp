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
    private static readonly Color EdidColor = Color.FromArgb(255, 255, 180, 84);
    private static readonly Color IccColor = Color.FromArgb(255, 63, 216, 224);
    private static readonly Color RedDot = Color.FromArgb(255, 255, 99, 99);
    private static readonly Color GreenDot = Color.FromArgb(255, 84, 214, 132);
    private static readonly Color BlueDot = Color.FromArgb(255, 96, 150, 255);
    private static readonly Color WhiteDot = Color.FromArgb(255, 240, 240, 240);
    private readonly WindowsDisplayAnalysis _analysis = new();
    private DisplayColorAnalysis? _current;
    private bool _updating;
    private int _tileColumns = 4;
    private FrameworkElement[] _primaryCells = [];
    private int _primaryColumns = 4;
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

    private void TilesSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int columns = e.NewSize.Width >= 900 ? 4 : e.NewSize.Width >= 460 ? 2 : 1;
        if (columns == _tileColumns) return;
        _tileColumns = columns;
        if (_current is { } analysis && Text is { } text && Visibility == Microsoft.UI.Xaml.Visibility.Visible)
            BuildTiles(analysis.EdidGamut, analysis.ProfileGamut, text, CultureInfo.GetCultureInfo(text.EffectiveLanguage));
    }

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

        BuildTiles(edid, icc, text, culture);
        BuildCoverage(edid, icc, text, culture);
        BuildWhite(edid, icc, text, culture);
        BuildPrimaries(edid, icc, text, culture);
        BuildEdid(analysis.Edid, text, culture);
        BuildIcc(analysis, text, culture);
    }

    // Headline figures: the profile Windows applies comes first, the panel EDID stands in when there is none.
    private void BuildTiles(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        var tiles = new FrameworkElement[]
        {
            CoverageTile("srgb", edid, icc, text, culture),
            CoverageTile("dci-p3", edid, icc, text, culture),
            CoverageTile("adobe-rgb", edid, icc, text, culture),
            TemperatureTile(edid, icc, text, culture),
        };
        Tiles.Children.Clear();
        Tiles.RowDefinitions.Clear();
        Tiles.ColumnDefinitions.Clear();
        int columns = Math.Clamp(_tileColumns, 1, tiles.Length);
        for (int index = 0; index < columns; index++) Tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int index = 0; index < tiles.Length; index++)
        {
            if (index % columns == 0) Tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(tiles[index], index / columns);
            Grid.SetColumn(tiles[index], index % columns);
            Tiles.Children.Add(tiles[index]);
        }
    }

    private static FrameworkElement CoverageTile(string standard, GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        var profile = Find(icc, standard);
        var panel = Find(edid, standard);
        bool fromProfile = profile is not null;
        var lead = profile ?? panel;
        var other = fromProfile ? panel : profile;
        string caption = string.Format(culture, text["TileCoverageFormat"], text["Standard_" + standard]);
        string value = lead is { } entry ? entry.Coverage.ToString("P1", culture) : "—";
        string secondary = text[fromProfile ? "SourceEdid" : "SourceIcc"] + " " + (other is { } second ? second.Coverage.ToString("P1", culture) : "—");
        return Tile(caption, value, lead is null ? "" : text[fromProfile ? "SourceIcc" : "SourceEdid"], secondary,
            Bar(lead?.Coverage ?? 0, Resource<Brush>(fromProfile ? "IccGradient" : "EdidGradient"), 120));
    }

    private static FrameworkElement TemperatureTile(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        bool fromProfile = icc is not null;
        var white = (fromProfile ? icc : edid)?.White;
        string value = white is { InRange: true } report ? string.Format(culture, text["UnitKelvin"], report.Kelvin.ToString("F0", culture)) : "—";
        string secondary = white is { InRange: true } duv
            ? text["Duv"] + " " + duv.Duv.ToString("+0.0000;-0.0000;0.0000", culture) : "—";
        var visual = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (white is { } swatch)
        {
            var (r, g, b) = ColorMath.SrgbPreview(swatch.Chromaticity);
            visual.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new(6),
                Background = new SolidColorBrush(Color.FromArgb(255, r, g, b)),
                BorderBrush = Resource<Brush>("CardStrokeColorDefaultBrush"),
                BorderThickness = new(1),
            });
            visual.Children.Add(new TextBlock { Text = Format(swatch.Chromaticity), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            visual.Children.Add(new TextBlock { Text = "—", Style = Resource<Style>("StatCaption") });
        }
        return Tile(text["ColorTemperature"], value, white is null ? "" : text[fromProfile ? "SourceIcc" : "SourceEdid"], secondary, visual);
    }

    private static FrameworkElement Tile(string caption, string value, string source, string secondary, FrameworkElement visual)
    {
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = caption, Style = Resource<Style>("StatCaption"), VerticalAlignment = VerticalAlignment.Center });
        if (source.Length > 0)
        {
            var pill = new Border
            {
                Style = Resource<Style>("Pill"),
                Padding = new(8, 2, 8, 3),
                CornerRadius = new(10),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = source, FontSize = 11, Foreground = Resource<Brush>("TextFillColorSecondaryBrush") },
            };
            Grid.SetColumn(pill, 1);
            header.Children.Add(pill);
        }
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(header);
        panel.Children.Add(new TextBlock { Text = value, Style = Resource<Style>("StatValue") });
        panel.Children.Add(visual);
        panel.Children.Add(new TextBlock { Text = secondary, Style = Resource<Style>("StatCaption"), Foreground = Resource<Brush>("TextFillColorTertiaryBrush") });
        return new Border { Style = Resource<Style>("Card"), Padding = new(16, 14, 16, 14), Child = panel };
    }

    private void BuildCoverage(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(CoverageTable);
        AddRow(CoverageTable, Label(""), SeriesLegend(text), Label(""));
        int delay = 120;
        foreach (var reference in ColorStandards.Gamuts)
        {
            var panel = Find(edid, reference.Id);
            var profile = Find(icc, reference.Id);
            int row = CoverageTable.RowDefinitions.Count;
            CoverageTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            CoverageTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            CoverageTable.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            var name = new TextBlock { Text = text["Standard_" + reference.Id], FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(name, row);
            Grid.SetRowSpan(name, 2);
            CoverageTable.Children.Add(name);
            Put(CoverageTable, panel is null ? Blank() : Bar(panel.Coverage, Resource<Brush>("EdidGradient"), delay), row, 1);
            Put(CoverageTable, CoverageValue(panel, text, culture), row, 2);
            Put(CoverageTable, profile is null ? Blank() : Bar(profile.Coverage, Resource<Brush>("IccGradient"), delay + 70), row + 1, 1);
            Put(CoverageTable, CoverageValue(profile, text, culture), row + 1, 2);
            delay += 80;
        }
    }

    private void BuildWhite(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(WhiteTable);
        AddRow(WhiteTable, Label(""), Header(text["SourceEdid"]), Header(text["SourceIcc"]));
        AddRow(WhiteTable, Label(text["WhitePoint"]), Coordinate(edid?.Primaries.White, swatch: true), Coordinate(icc?.Primaries.White, swatch: true));
        AddRow(WhiteTable, Label(text["ColorTemperature"]), Temperature(edid?.White, text, culture), Temperature(icc?.White, text, culture));
        AddRow(WhiteTable, Label(text["Duv"]), Duv(edid?.White, culture), Duv(icc?.White, culture));
        AddRow(WhiteTable, Label(text["NearestIlluminant"]), Cell(edid?.White.NearestIlluminant), Cell(icc?.White.NearestIlluminant));
        AddRow(WhiteTable, Label(text["DeltaUvToD65"]), Distance(edid?.White, culture), Distance(icc?.White, culture));
    }

    // One tile per channel: the swatch names the channel and each source gets its own line of coordinates.
    private void BuildPrimaries(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        _primaryCells =
        [
            PrimaryTile(text["PrimaryRed"], RedDot, text, edid?.Primaries.Red, icc?.Primaries.Red),
            PrimaryTile(text["PrimaryGreen"], GreenDot, text, edid?.Primaries.Green, icc?.Primaries.Green),
            PrimaryTile(text["PrimaryBlue"], BlueDot, text, edid?.Primaries.Blue, icc?.Primaries.Blue),
            PrimaryTile(text["PrimaryWhite"], WhiteDot, text, edid?.Primaries.White, icc?.Primaries.White),
        ];
        LayoutPrimaries();
        PrimaryArea.Text = text["GamutArea"] + "   ·   " + string.Join("   ·   ", new[]
        {
            text["SourceEdid"] + " " + Area(edid, culture),
            text["SourceIcc"] + " " + Area(icc, culture),
        });
    }

    private void PrimaryTilesSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int columns = e.NewSize.Width >= 900 ? 4 : e.NewSize.Width >= 460 ? 2 : 1;
        if (columns == _primaryColumns) return;
        _primaryColumns = columns;
        LayoutPrimaries();
    }

    private void LayoutPrimaries()
    {
        PrimaryTiles.Children.Clear();
        PrimaryTiles.RowDefinitions.Clear();
        PrimaryTiles.ColumnDefinitions.Clear();
        int columns = Math.Clamp(_primaryColumns, 1, Math.Max(1, _primaryCells.Length));
        for (int index = 0; index < columns; index++) PrimaryTiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int index = 0; index < _primaryCells.Length; index++)
        {
            if (index % columns == 0) PrimaryTiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put(PrimaryTiles, _primaryCells[index], index / columns, index % columns);
        }
    }

    private static string Area(GamutReport? report, CultureInfo culture) => report is null ? "—" : report.Area.ToString("F4", culture);

    private void BuildEdid(EdidReport? edid, LocalizationService text, CultureInfo culture)
    {
        EdidPanel.Children.Clear();
        EdidPanel.Children.Add(CardHeader("\uE7F4", text["EdidDetails"]));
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
        IccPanel.Children.Add(CardHeader("\uE8B7", text["IccDetails"]));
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
        new(primaries, color, Color.FromArgb(48, color.R, color.G, color.B), 2, false, true);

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

    // A track with a fill that grows from the left. Star columns size the fill, so no layout pass is needed to measure it.
    private static FrameworkElement Bar(double fraction, Brush fill, int delayMs)
    {
        double clamped = Math.Clamp(fraction, 0, 1);
        var bar = new Border { CornerRadius = new(3), Background = fill, Margin = new(0, 0, 2, 0) };
        Grid.SetColumn(bar, 0);
        var track = new Grid { Height = 6 };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(clamped, 0.0001), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - clamped, 0.0001), GridUnitType.Star) });
        track.Children.Add(bar);
        var container = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        container.Children.Add(new Border { CornerRadius = new(3), Background = Resource<Brush>("SubtleFillColorSecondaryBrush") });
        container.Children.Add(track);
        bar.Loaded += (_, _) => Motion.Grow(bar, 520, delayMs);
        return container;
    }

    private static FrameworkElement CoverageValue(GamutCoverage? entry, LocalizationService text, CultureInfo culture)
    {
        if (entry is null) return Muted("—");
        var panel = new StackPanel { Spacing = 0 };
        panel.Children.Add(new TextBlock { Text = entry.Coverage.ToString("P1", culture), FontWeight = FontWeights.SemiBold, FontSize = 13, TextAlignment = TextAlignment.Right });
        panel.Children.Add(new TextBlock
        {
            Text = string.Format(culture, text["CoverageAreaFormat"], entry.AreaRatio.ToString("P0", culture)),
            FontSize = 11,
            TextAlignment = TextAlignment.Right,
            Foreground = Resource<Brush>("TextFillColorTertiaryBrush"),
        });
        return panel;
    }

    private static FrameworkElement Coordinate(Chromaticity? value, bool swatch = false)
    {
        if (value is not { } chromaticity) return Muted("—");
        if (!swatch) return Value(Format(chromaticity));
        var (r, g, b) = ColorMath.SrgbPreview(chromaticity);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new(5),
            Background = new SolidColorBrush(Color.FromArgb(255, r, g, b)),
            BorderBrush = Resource<Brush>("CardStrokeColorDefaultBrush"),
            BorderThickness = new(1),
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(Value(Format(chromaticity)));
        return panel;
    }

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

    private static StackPanel SeriesLegend(LocalizationService text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        panel.Children.Add(Series(text["SourceEdid"], Resource<Brush>("EdidSeriesBrush")));
        panel.Children.Add(Series(text["SourceIcc"], Resource<Brush>("IccSeriesBrush")));
        return panel;

        static StackPanel Series(string label, Brush brush)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            item.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = brush, VerticalAlignment = VerticalAlignment.Center });
            item.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            return item;
        }
    }

    private static FrameworkElement PrimaryTile(string name, Color dot, LocalizationService text, Chromaticity? edid, Chromaticity? icc)
    {
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 0, 0, 4) };
        header.Children.Add(new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = new SolidColorBrush(dot),
            Stroke = Resource<Brush>("CardStrokeColorDefaultBrush"),
            StrokeThickness = 1,
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumnSpan(header, 2);
        grid.Children.Add(header);
        AddRow(grid, Label(text["SourceEdid"]), Coordinate(edid));
        AddRow(grid, Label(text["SourceIcc"]), Coordinate(icc));
        return new Border
        {
            Background = Resource<Brush>("CardBackgroundFillColorSecondaryBrush"),
            BorderBrush = Resource<Brush>("CardStrokeColorDefaultBrush"),
            BorderThickness = new(1),
            CornerRadius = new(10),
            Padding = new(14, 12, 14, 12),
            Child = grid,
        };
    }

    private static FrameworkElement CardHeader(string glyph, string title)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new(0, 0, 0, 6) };
        panel.Children.Add(new Border
        {
            Style = Resource<Style>("IconTile"),
            Child = new FontIcon { Glyph = glyph, FontSize = 18, Foreground = Resource<Brush>("AccentFillColorDefaultBrush") },
        });
        panel.Children.Add(new TextBlock { Text = title, Style = Resource<Style>("SectionTitle"), VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private static void Reset(Grid grid)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
    }

    private static void Put(Grid grid, FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static void AddRow(Grid grid, params FrameworkElement[] cells)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int column = 0; column < cells.Length; column++) Put(grid, cells[column], row, column);
    }

    private static void Detail(StackPanel panel, string label, string? value)
    {
        if (value is not null) Detail(panel, label, Value(value));
    }

    private static void Detail(StackPanel panel, string label, FrameworkElement content)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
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
            items.Items.Add(new Border { Style = Resource<Style>("Chip"), Child = new TextBlock { Text = value, Style = Resource<Style>("ChipText") } });
        return items;
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
    private static TextBlock Header(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Resource<Brush>("TextFillColorSecondaryBrush") };
    private static TextBlock Label(string text) => new() { Text = text, Style = Resource<Style>("DetailLabel") };
    private static TextBlock Value(string text) => new() { Text = text, Style = Resource<Style>("DetailValue") };
    private static TextBlock Muted(string text) => new() { Text = text, Style = Resource<Style>("DetailValue"), Foreground = Resource<Brush>("TextFillColorSecondaryBrush") };
    private static TextBlock Blank() => new() { Text = "—", Style = Resource<Style>("DetailValue"), Foreground = Resource<Brush>("TextFillColorTertiaryBrush") };
}
