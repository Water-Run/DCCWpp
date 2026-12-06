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

// Read-only display colour analysis, laid out as an instrument read-out: a headline strip, the diagram, the two
// tables a calibrator compares, then the declared detail. Every figure is a value the monitor EDID or the selected
// ICC profile declares; nothing here is measured.
public sealed partial class DisplayAnalysisView : UserControl
{
    private static readonly Color EdidColor = Color.FromArgb(255, 240, 166, 58);
    private static readonly Color IccColor = Color.FromArgb(255, 79, 168, 245);
    private static readonly Color ReferenceColor = Color.FromArgb(150, 255, 255, 255);
    private static readonly Color RedDot = Color.FromArgb(255, 255, 107, 107);
    private static readonly Color GreenDot = Color.FromArgb(255, 95, 214, 138);
    private static readonly Color BlueDot = Color.FromArgb(255, 91, 155, 255);
    private static readonly Color WhiteDot = Color.FromArgb(255, 242, 242, 242);
    private readonly WindowsDisplayAnalysis _analysis = new();
    private DisplayColorAnalysis? _current;
    private string? _selectedId;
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

    public void Refresh(string? displayId = null)
    {
        if (Text is not { } text) return;
        if (displayId is not null) _selectedId = displayId;
        var options = new WindowsDisplayService().Enumerate().Select(display => new DisplayOption(display, DisplayText.Describe(display, text))).ToArray();
        _updating = true;
        try
        {
            DisplayPicker.ItemsSource = options;
            DisplayPicker.SelectedItem = options.FirstOrDefault(option => option.Display.Id == _selectedId) ?? options.FirstOrDefault();
            _selectedId = (DisplayPicker.SelectedItem as DisplayOption)?.Display.Id;
        }
        finally { _updating = false; }
        Show();
    }

    public void UpdateLanguage()
    {
        if (Text is not { } text) return;
        if (DisplayPicker.ItemsSource is DisplayOption[] options)
        {
            var described = options.Select(option => option with { Details = DisplayText.Describe(option.Display, text) }).ToArray();
            _updating = true;
            try
            {
                DisplayPicker.ItemsSource = described;
                DisplayPicker.SelectedItem = described.FirstOrDefault(option => option.Display.Id == _selectedId) ?? described.FirstOrDefault();
            }
            finally { _updating = false; }
        }
        if (_current is { } analysis)
        {
            UpdateNotice(analysis, text);
            if (Visibility == Visibility.Visible) Render(analysis, text);
        }
    }

    private void DisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        _selectedId = (DisplayPicker.SelectedItem as DisplayOption)?.Display.Id;
        Show();
    }

    private void RefreshClicked(object sender, RoutedEventArgs e) => Refresh();

    private void TilesSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int columns = e.NewSize.Width >= 900 ? 4 : e.NewSize.Width >= 460 ? 2 : 1;
        if (columns == _tileColumns) return;
        _tileColumns = columns;
        if (_current is { } analysis && Text is { } text && Visibility == Visibility.Visible)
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
            NoticeBar.IsOpen = false;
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
            NoticeBar.IsOpen = false;
            FailureBar.Message = text["AnalysisFailed"] + " " + ex.Message;
            FailureBar.IsOpen = true;
            return;
        }
        EmptyText.Visibility = Visibility.Collapsed;
        AnalysisContent.Visibility = Visibility.Visible;
        UpdateNotice(_current, text);
        // The tables and the diagram are drawn only while the page is on screen; navigating to it refreshes them.
        if (Visibility == Visibility.Visible) Render(_current, text);
    }

    // Names the declared source that is missing, so an all-empty read-out is never read as a broken page.
    private void UpdateNotice(DisplayColorAnalysis analysis, LocalizationService text)
    {
        var parts = new List<string>();
        if (analysis.Edid is null) parts.Add(text["AnalysisNoticeNoEdid"]);
        else if (analysis.EdidGamut is null) parts.Add(text["AnalysisNoticeEdidNoPrimaries"]);
        if (analysis.ProfileName is null) parts.Add(text["AnalysisNoticeNoProfile"]);
        else if (analysis.ProfileColorimetry is null) parts.Add(text["AnalysisNoticeProfileUnreadable"]);
        if (parts.Count == 0)
        {
            NoticeBar.IsOpen = false;
            return;
        }
        if (WindowsDisplaySession.IsRemote()) parts.Add(text["AnalysisNoticeRemote"]);
        NoticeBar.Message = string.Join(" ", parts);
        NoticeBar.IsOpen = true;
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
            Legend.Items.Add(LegendEntry(EdidColor, null, text["SourceEdid"], 2.5));
        }
        if (icc is not null)
        {
            gamuts.Add(DisplayGamut(icc.Primaries, IccColor));
            Legend.Items.Add(LegendEntry(IccColor, null, text["SourceIcc"], 2.5));
        }
        foreach (var reference in ColorStandards.Gamuts)
        {
            var dash = ReferenceDash(reference.Id);
            gamuts.Add(new DiagramGamut(reference.Primaries, ReferenceColor, Microsoft.UI.Colors.Transparent, 1, dash, false));
            Legend.Items.Add(LegendEntry(ReferenceColor, dash, text["Standard_" + reference.Id], 1.5));
        }
        Diagram.SetGamuts(gamuts);

        BuildTiles(edid, icc, text, culture);
        BuildCoverage(edid, icc, text, culture);
        BuildWhite(edid, icc, text, culture);
        BuildPrimaries(edid, icc, text, culture);
        BuildEdid(analysis.Edid, text, culture);
        BuildIcc(analysis, text, culture);
    }

    // Headline strip: the profile Windows applies comes first, the panel EDID stands in when there is none.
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
        var value = new TextBlock { Style = Resource<Style>("StatValue") };
        if (lead is { } entry) Motion.CountUp(value, entry.Coverage, "P1", culture);
        else value.Text = "—";
        string secondary = text[fromProfile ? "SourceEdid" : "SourceIcc"] + " " + (other is { } second ? second.Coverage.ToString("P1", culture) : "—");
        return Tile(caption, value, secondary, Bar(lead?.Coverage, fromProfile ? Resource<Brush>("IccSeriesBrush") : Resource<Brush>("EdidSeriesBrush"), 120));
    }

    private static FrameworkElement TemperatureTile(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        bool fromProfile = icc is not null;
        var white = (fromProfile ? icc : edid)?.White;
        var value = new TextBlock { Style = Resource<Style>("StatValue") };
        if (white is { InRange: true } report) Motion.CountUp(value, report.Kelvin, "F0", culture);
        else value.Text = "—";
        string secondary = white is { InRange: true } duv
            ? text["Duv"] + " " + duv.Duv.ToString("+0.0000;-0.0000;0.0000", culture) : "—";
        var visual = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (white is { } swatch)
        {
            var (r, g, b) = ColorMath.SrgbPreview(swatch.Chromaticity);
            visual.Children.Add(new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new(3),
                Background = new SolidColorBrush(Color.FromArgb(255, r, g, b)),
                BorderBrush = Resource<Brush>("HairlineStrongBrush"),
                BorderThickness = new(1),
            });
            visual.Children.Add(new TextBlock { Text = Format(swatch.Chromaticity), Style = Resource<Style>("MonoValue"), VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            visual.Children.Add(new TextBlock { Text = "—", Style = Resource<Style>("StatCaption") });
        }
        return Tile(text["ColorTemperature"], value, secondary, visual);
    }

    private static FrameworkElement Tile(string caption, TextBlock value, string secondary, FrameworkElement visual)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = caption, Style = Resource<Style>("Eyebrow") });
        panel.Children.Add(value);
        panel.Children.Add(visual);
        panel.Children.Add(new TextBlock { Text = secondary, Style = Resource<Style>("StatCaption"), Foreground = Resource<Brush>("InkTertiaryBrush") });
        var container = new Grid { Margin = new(0, 0, 20, 0) };
        container.Children.Add(panel);
        container.Children.Add(new Border
        {
            Background = Resource<Brush>("HairlineBrush"),
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new(0, 0, 0, 4),
        });
        return container;
    }

    private void BuildCoverage(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(CoverageTable);
        CoverageTable.ColumnDefinitions.Clear();
        CoverageTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        CoverageTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 72 });
        CoverageTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        CoverageTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 72 });
        CoverageTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

        // Two header rows: a source owns a pair of columns, and the metric row says what each column holds.
        int sources = CoverageTable.RowDefinitions.Count;
        CoverageTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(CoverageTable, SeriesHeader(text["SourceEdid"], Resource<Brush>("EdidSeriesBrush")), sources, 1, 2);
        Put(CoverageTable, SeriesHeader(text["SourceIcc"], Resource<Brush>("IccSeriesBrush")), sources, 3, 2);
        AddRow(CoverageTable, Label(""), MetricHeader(text["Coverage"]), MetricHeader(text["AreaRatio"]), MetricHeader(text["Coverage"]), MetricHeader(text["AreaRatio"]));
        int rule = CoverageTable.RowDefinitions.Count;
        CoverageTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(CoverageTable, new Border { Style = Resource<Style>("Hairline") }, rule, 0, 5);

        int delay = 120;
        foreach (var reference in ColorStandards.Gamuts)
        {
            var panel = Find(edid, reference.Id);
            var profile = Find(icc, reference.Id);
            AddRow(CoverageTable,
                new TextBlock { Text = text["Standard_" + reference.Id], FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap },
                CoverageCell(panel, Resource<Brush>("EdidSeriesBrush"), culture, delay),
                RatioCell(panel, culture),
                CoverageCell(profile, Resource<Brush>("IccSeriesBrush"), culture, delay + 70),
                RatioCell(profile, culture));
            delay += 80;
        }
    }

    private void BuildWhite(GamutReport? edid, GamutReport? icc, LocalizationService text, CultureInfo culture)
    {
        Reset(WhiteTable);
        WhiteTable.ColumnDefinitions.Clear();
        WhiteTable.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        WhiteTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        WhiteTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddRow(WhiteTable, Label(""), Header(text["SourceEdid"]), Header(text["SourceIcc"]));
        AddRow(WhiteTable, Label(text["WhitePoint"]), Coordinate(edid?.Primaries.White, swatch: true), Coordinate(icc?.Primaries.White, swatch: true));
        AddRow(WhiteTable, Label(text["ColorTemperature"]), Temperature(edid?.White, text, culture), Temperature(icc?.White, text, culture));
        AddRow(WhiteTable, Label(text["Duv"]), Duv(edid?.White, culture), Duv(icc?.White, culture));
        AddRow(WhiteTable, Label(text["NearestIlluminant"]), Cell(edid?.White.NearestIlluminant), Cell(icc?.White.NearestIlluminant));
        AddRow(WhiteTable, Label(text["DeltaUvToD65"]), Distance(edid?.White, culture), Distance(icc?.White, culture));
    }

    // One column per channel: the dot names the channel and each source gets its own line of coordinates.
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
        EdidPanel.Children.Add(SectionHeader(text["EdidDetails"]));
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
        IccPanel.Children.Add(SectionHeader(text["IccDetails"]));
        if (analysis.ProfileName is not { } name)
        {
            IccPanel.Children.Add(Muted(text["IccNone"]));
            return;
        }
        Detail(IccPanel, text["IccFile"], name);
        if (analysis.ProfileColorimetry is not { } icc)
        {
            IccPanel.Children.Add(Muted(text["AnalysisNoticeProfileUnreadable"]));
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

    private static DiagramGamut DisplayGamut(ColorPrimaries primaries, Color color) =>
        new(primaries, color, Color.FromArgb(30, color.R, color.G, color.B), 1.75, null, true);

    // Reference gamuts share one neutral stroke and are told apart by their dash pattern.
    private static double[]? ReferenceDash(string id) => id switch
    {
        "srgb" => null,
        "adobe-rgb" => [5, 3],
        "dci-p3" => [9, 3],
        "ntsc" => [2, 2],
        _ => [9, 3, 2, 3],
    };

    private static GamutCoverage? Find(GamutReport? report, string standard) =>
        report?.Coverage.FirstOrDefault(entry => entry.Standard == standard);

    // A track with a fill that grows from the left. Star columns size the fill, so no layout pass is needed to measure it.
    private static FrameworkElement Bar(double? fraction, Brush fill, int delayMs)
    {
        if (fraction is not { } value)
            return new TextBlock { Text = "—", Style = Resource<Style>("DetailValue"), Foreground = Resource<Brush>("InkTertiaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        double clamped = Math.Clamp(value, 0, 1);
        var bar = new Border { CornerRadius = new(2), Background = fill };
        Grid.SetColumn(bar, 0);
        var track = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(clamped, 0.0001), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - clamped, 0.0001), GridUnitType.Star) });
        track.Children.Add(bar);
        var container = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center };
        container.Children.Add(new Border { CornerRadius = new(2), Background = Resource<Brush>("SurfaceRaisedBrush") });
        container.Children.Add(track);
        bar.Loaded += (_, _) => Motion.Grow(bar, Motion.Medium, delayMs);
        return container;
    }

    // Coverage reads as a number over the bar it measures, so the bar grows in without claiming a column of its own.
    private static FrameworkElement CoverageCell(GamutCoverage? entry, Brush fill, CultureInfo culture, int delayMs)
    {
        if (entry is null) return Right(Muted("—"));
        var value = new TextBlock { Style = Resource<Style>("MonoValue"), TextAlignment = TextAlignment.Right };
        Motion.CountUp(value, entry.Coverage, "P1", culture, Motion.Long, delayMs);
        var panel = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(value);
        panel.Children.Add(Bar(entry.Coverage, fill, delayMs));
        return panel;
    }

    private static FrameworkElement RatioCell(GamutCoverage? entry, CultureInfo culture) =>
        entry is null ? Right(Muted("—")) : Right(Mono(entry.AreaRatio.ToString("P0", culture)));

    private static TextBlock Right(TextBlock block)
    {
        block.TextAlignment = TextAlignment.Right;
        block.VerticalAlignment = VerticalAlignment.Center;
        return block;
    }

    private static FrameworkElement Coordinate(Chromaticity? value, bool swatch = false)
    {
        if (value is not { } chromaticity) return Muted("—");
        if (!swatch) return Mono(Format(chromaticity));
        var (r, g, b) = ColorMath.SrgbPreview(chromaticity);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new(3),
            Background = new SolidColorBrush(Color.FromArgb(255, r, g, b)),
            BorderBrush = Resource<Brush>("HairlineStrongBrush"),
            BorderThickness = new(1),
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(Mono(Format(chromaticity)));
        return panel;
    }

    private static FrameworkElement Temperature(WhitePointReport? white, LocalizationService text, CultureInfo culture) => white is { InRange: true }
        ? Mono(string.Format(culture, text["UnitKelvin"], white.Kelvin.ToString("F0", culture))) : Muted("—");
    private static FrameworkElement Duv(WhitePointReport? white, CultureInfo culture) => white is { InRange: true }
        ? Mono(white.Duv.ToString("+0.0000;-0.0000;0.0000", culture)) : Muted("—");
    private static FrameworkElement Distance(WhitePointReport? white, CultureInfo culture) =>
        white is null ? Muted("—") : Mono(white.DeltaUvToD65.ToString("F4", culture));
    private static FrameworkElement Cell(string? value) => value is null ? Muted("—") : Value(value);

    private static string Format(Chromaticity chromaticity) => string.Create(CultureInfo.InvariantCulture, $"({chromaticity.X:F4}, {chromaticity.Y:F4})");
    private static string Luminance(double value, LocalizationService text, CultureInfo culture) =>
        string.Format(culture, text["UnitNits"], value.ToString(value >= 10 ? "F0" : "F2", culture));
    private static string Flag(string id, LocalizationService text) => text["Flag_" + id] is { } name && name != "Flag_" + id ? name : id;

    private static StackPanel LegendEntry(Color color, double[]? dash, string label, double thickness)
    {
        var swatch = new Grid { Width = 26, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        var line = new Line { X1 = 0, Y1 = 4, X2 = 26, Y2 = 4, Stroke = new SolidColorBrush(color), StrokeThickness = thickness };
        if (dash is { Length: > 0 })
        {
            var pattern = new DoubleCollection();
            foreach (var value in dash) pattern.Add(value);
            line.StrokeDashArray = pattern;
        }
        swatch.Children.Add(line);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 0, 16, 8) };
        panel.Children.Add(swatch);
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Resource<Brush>("InkSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private static FrameworkElement SeriesHeader(string label, Brush brush)
    {
        var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(0, 0, 0, 2) };
        item.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = brush, VerticalAlignment = VerticalAlignment.Center });
        item.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Resource<Brush>("InkSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        return item;
    }

    private static FrameworkElement MetricHeader(string label) => new TextBlock
    {
        Text = label,
        FontSize = 11,
        Foreground = Resource<Brush>("InkTertiaryBrush"),
        TextAlignment = TextAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static FrameworkElement PrimaryTile(string name, Color dot, LocalizationService text, Chromaticity? edid, Chromaticity? icc)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 6, Margin = new(0, 0, 20, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 0, 0, 4) };
        header.Children.Add(new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(dot),
            Stroke = Resource<Brush>("HairlineStrongBrush"),
            StrokeThickness = 1,
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumnSpan(header, 2);
        Grid.SetRow(header, 0);
        grid.Children.Add(header);
        var edidLabel = Label(text["SourceEdid"]);
        Grid.SetRow(edidLabel, 1);
        grid.Children.Add(edidLabel);
        var edidValue = Coordinate(edid);
        Grid.SetRow(edidValue, 1);
        Grid.SetColumn(edidValue, 1);
        grid.Children.Add(edidValue);
        var iccLabel = Label(text["SourceIcc"]);
        Grid.SetRow(iccLabel, 2);
        grid.Children.Add(iccLabel);
        var iccValue = Coordinate(icc);
        Grid.SetRow(iccValue, 2);
        Grid.SetColumn(iccValue, 1);
        grid.Children.Add(iccValue);
        return grid;
    }

    private static FrameworkElement SectionHeader(string title)
    {
        var grid = new Grid { ColumnSpacing = 12, Margin = new(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = title, Style = Resource<Style>("Eyebrow") });
        var line = new Border { Style = Resource<Style>("Hairline") };
        Grid.SetColumn(line, 1);
        grid.Children.Add(line);
        return grid;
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

    private static void Put(Grid grid, FrameworkElement element, int row, int column, int span)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, span);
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

    // A definition row: fixed label column, value column, and a hairline that keeps the list readable at any length.
    private static void Detail(StackPanel panel, string label, FrameworkElement content)
    {
        var grid = new Grid { ColumnSpacing = 12, Padding = new(0, 7, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(content, 1);
        grid.Children.Add(Label(label));
        grid.Children.Add(content);
        panel.Children.Add(grid);
        panel.Children.Add(new Border { Style = Resource<Style>("Hairline"), Margin = new(0) });
    }

    private FrameworkElement Chips(IEnumerable<string> values)
    {
        var items = new ItemsControl { ItemsPanel = (ItemsPanelTemplate)Resources["WrapItemsPanel"] };
        foreach (var value in values)
            items.Items.Add(new Border { Style = Resource<Style>("Chip"), Child = new TextBlock { Text = value, Style = Resource<Style>("ChipText") } });
        return items;
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
    private static TextBlock Header(string text) => new() { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Resource<Brush>("InkTertiaryBrush") };
    private static TextBlock Label(string text) => new() { Text = text, Style = Resource<Style>("DetailLabel") };
    private static TextBlock Value(string text) => new() { Text = text, Style = Resource<Style>("DetailValue") };
    private static TextBlock Mono(string text) => new() { Text = text, Style = Resource<Style>("MonoValue") };
    private static TextBlock Muted(string text) => new() { Text = text, Style = Resource<Style>("DetailValue"), Foreground = Resource<Brush>("InkTertiaryBrush") };
}
