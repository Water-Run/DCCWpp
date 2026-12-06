using DccwPlus.Core.Calibration;
using DccwPlus.Core.Colorimetry;
using DccwPlus.Core.Localization;
using DccwPlus.Windows;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DccwPlus.App;

// The launch page: the connected displays with the gamuts they declare, then the tools. Selecting a display opens
// the analysis page for that display; selecting a tool drills into that page. The shell owns the back navigation.
public sealed partial class HomeView : UserControl
{
    public event Action<string, string?>? Navigated;

    private sealed record HomeEntry(string Page, string Glyph, string TitleKey, string DescriptionKey);

    private static readonly HomeEntry[] Catalog =
    [
        new("calibration", "\uE7F4", "CalibrationTitle", "CalibrationCardDescription"),
        new("analysis", "\uE790", "Analysis", "AnalysisCardDescription"),
        new("presets", "\uE8B7", "Presets", "PresetsCardDescription"),
        new("references", "\uEB9F", "References", "ReferencesCardDescription"),
        new("settings", "\uE713", "Settings", "SettingsCardDescription"),
    ];

    private static readonly Color ReferenceStroke = Color.FromArgb(130, 255, 255, 255);
    private static readonly Color EdidStroke = Color.FromArgb(255, 240, 166, 58);
    private static readonly Color IccStroke = Color.FromArgb(255, 79, 168, 245);

    private LocalizationService? Text => (DataContext as MainViewModel)?.Text;
    private readonly List<FrameworkElement> _tiles = [];
    private readonly List<FrameworkElement> _rows = [];
    private bool _entered;

    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Rebuild();
            if (_entered) return;
            _entered = true;
            AnimateIn();
        };
        // The column takes the viewport width, capped for very wide windows. Without an explicit width a centred
        // column shrinks to its widest child and the wrap grid then lays out for that narrower width.
        Scroller.SizeChanged += (_, args) => Root.Width = Math.Max(0, Math.Min(args.NewSize.Width - 80, 1080));
    }

    public void Refresh() => Rebuild();

    public void UpdateLanguage() => Rebuild();

    // Focus lands on the scroll region after a page swap, so the next Tab stays on the page that just opened.
    public void FocusContent() => Scroller.Focus(FocusState.Programmatic);

    private void Rebuild()
    {
        if (Text is not { } text) return;
        _tiles.Clear();
        _rows.Clear();
        DisplayStrip.Items.Clear();
        BuildDisplays(text);
        ToolList.Items.Clear();
        BuildTools(text);
    }

    private void BuildDisplays(LocalizationService text)
    {
        DisplayInfo[] displays;
        try { displays = new WindowsDisplayService().Enumerate().ToArray(); }
        catch (Exception)
        {
            // The launch page stays usable when the display query fails; the pages it opens report their own errors.
            displays = [];
        }
        DisplaysEmpty.Visibility = displays.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        DisplaysEmpty.Text = text["HomeNoDisplays"];
        if (displays.Length == 0) return;
        DisplayColorAnalysis[] reports;
        try { reports = new WindowsDisplayAnalysis().Read(displays).ToArray(); }
        catch (Exception) { reports = []; }
        foreach (var display in displays)
        {
            var tile = DisplayTile(display, reports.FirstOrDefault(report => report.DisplayId == display.Id), text);
            DisplayStrip.Items.Add(tile);
            _tiles.Add(tile);
        }
    }

    private Button DisplayTile(DisplayInfo display, DisplayColorAnalysis? report, LocalizationService text)
    {
        var diagram = new ChromaticityDiagram { Compact = true, Width = 84, VerticalAlignment = VerticalAlignment.Center };
        var gamuts = new List<DiagramGamut>
        {
            new(ColorStandards.Srgb.Primaries, ReferenceStroke, Microsoft.UI.Colors.Transparent, 1, null, false),
        };
        if (report?.EdidGamut is { } edid)
            gamuts.Add(new DiagramGamut(edid.Primaries, EdidStroke, Color.FromArgb(36, EdidStroke.R, EdidStroke.G, EdidStroke.B), 1.5, null, true));
        if (report?.ProfileGamut is { } icc)
            gamuts.Add(new DiagramGamut(icc.Primaries, IccStroke, Color.FromArgb(36, IccStroke.R, IccStroke.G, IccStroke.B), 1.5, null, true));
        diagram.SetGamuts(gamuts);

        var body = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new TextBlock
        {
            Text = display.Name,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Resource<Brush>("InkBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        body.Children.Add(new TextBlock
        {
            Text = DisplayText.Describe(display, text),
            FontSize = 12,
            Foreground = Resource<Brush>("InkSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        string profile = display.ProfileName is { Length: > 0 } name ? name : text["HomeNoProfile"];
        if (display.IsPrimary) profile += " · " + text["PrimaryDisplay"];
        body.Children.Add(new TextBlock
        {
            Text = profile,
            FontSize = 11,
            Foreground = Resource<Brush>("InkTertiaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var content = new Grid { ColumnSpacing = 14 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(body, 1);
        content.Children.Add(diagram);
        content.Children.Add(body);

        var button = new Button
        {
            Style = Resource<Style>("HomeCardButton"),
            Content = content,
            Margin = new(0, 0, 12, 12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Tag = display.Id,
        };
        AutomationProperties.SetName(button, display.Name);
        AutomationProperties.SetAutomationId(button, "HomeDisplay_" + display.Id);
        button.Click += (_, _) => Navigated?.Invoke("analysis", display.Id);
        return button;
    }

    private void BuildTools(LocalizationService text)
    {
        for (int index = 0; index < Catalog.Length; index++)
        {
            if (index > 0) ToolList.Items.Add(new Border { Style = Resource<Style>("Hairline"), Margin = new(14, 0, 14, 0) });
            var row = ToolRow(Catalog[index], text);
            ToolList.Items.Add(row);
            _rows.Add(row);
        }
    }

    private Button ToolRow(HomeEntry entry, LocalizationService text)
    {
        var icon = new FontIcon
        {
            Glyph = entry.Glyph,
            FontSize = 16,
            Foreground = Resource<Brush>("InkSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var body = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new TextBlock
        {
            Text = text[entry.TitleKey],
            Style = Resource<Style>("SectionTitle"),
        });
        body.Children.Add(new TextBlock
        {
            Text = text[entry.DescriptionKey],
            Style = Resource<Style>("CaptionText"),
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var chevron = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Foreground = Resource<Brush>("InkTertiaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var content = new Grid { ColumnSpacing = 16 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(body, 1);
        Grid.SetColumn(chevron, 2);
        content.Children.Add(icon);
        content.Children.Add(body);
        content.Children.Add(chevron);

        var button = new Button
        {
            Style = Resource<Style>("ToolRow"),
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Tag = entry.Page,
        };
        AutomationProperties.SetName(button, text[entry.TitleKey]);
        AutomationProperties.SetAutomationId(button, "HomeCard_" + entry.Page);
        button.Click += (_, _) => Navigated?.Invoke(entry.Page, null);
        // The chevron leans into the row as the pointer arrives, and settles back when it leaves.
        button.PointerEntered += (_, _) => Motion.Shift(chevron, 4f, 0f);
        button.PointerExited += (_, _) => Motion.Shift(chevron, 0f, 0f);
        return button;
    }

    private void AnimateIn()
    {
        Motion.Entrance(Masthead, 0, 12f);
        Motion.Entrance(DisplaysHeader, 60, 0f);
        for (int index = 0; index < _tiles.Count; index++) Motion.Entrance(_tiles[index], 90 + Motion.Stagger(index, 55), 14f);
        Motion.Entrance(ToolsHeader, 170, 0f);
        for (int index = 0; index < _rows.Count; index++) Motion.Entrance(_rows[index], 200 + Motion.Stagger(index, 40), 10f);
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
