using DccwPlus.Core.Localization;
using DccwPlus.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DccwPlus.App;

// The launch page: a grid of entry cards. Selecting a card drills into that page; the shell owns the back navigation.
public sealed partial class HomeView : UserControl
{
    public event Action<string>? Navigated;

    private sealed record HomeEntry(string Page, string Glyph, string TitleKey, string DescriptionKey, bool Lead);

    private static readonly HomeEntry[] Catalog =
    [
        new("calibration", "\uE7F4", "CalibrationTitle", "CalibrationCardDescription", true),
        new("analysis", "\uE790", "Analysis", "AnalysisCardDescription", true),
        new("presets", "\uE8B7", "Presets", "PresetsCardDescription", false),
        new("references", "\uEB9F", "References", "ReferencesCardDescription", false),
        new("settings", "\uE713", "Settings", "SettingsCardDescription", false),
    ];

    private LocalizationService? Text => (DataContext as MainViewModel)?.Text;
    private readonly List<Button> _cards = [];
    private int _columns = 3;
    private long _loadedAt;

    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _loadedAt = Environment.TickCount64;
            Rebuild();
            AnimateIn();
        };
        // The panel takes the viewport width, capped for very wide windows. Without an explicit width a centred panel
        // shrinks to its widest child, and the grid then lays out for that narrower width.
        Scroller.SizeChanged += (_, args) => Root.Width = Math.Max(0, Math.Min(args.NewSize.Width - 80, 1180));
        Entries.SizeChanged += (_, args) =>
        {
            int columns = Columns(args.NewSize.Width);
            if (columns == _columns) return;
            _columns = columns;
            Rebuild();
            // The first layout can arrive after Loaded; replay the entrance so the cards never pop in.
            if (Environment.TickCount64 - _loadedAt < 800) AnimateIn();
        };
    }

    public void Refresh() => Rebuild();

    public void UpdateLanguage() => Rebuild();

    // Focus lands on the scroll region after a page swap, so the next Tab stays on the page that just opened.
    public void FocusContent() => Scroller.Focus(FocusState.Programmatic);

    private static int Columns(double width) => width >= 1040 ? 3 : width >= 620 ? 2 : 1;

    private void Rebuild()
    {
        if (Text is not { } text) return;
        StatusRow.Children.Clear();
        BuildStatus(text);
        Entries.Content = BuildGrid(text);
    }

    private void BuildStatus(LocalizationService text)
    {
        try
        {
            var displays = new WindowsDisplayService().Enumerate();
            StatusRow.Children.Add(Pill(string.Format(text["HomeDisplays"], displays.Count)));
            var primary = displays.FirstOrDefault(display => display.IsPrimary) ?? displays.FirstOrDefault();
            if (primary is null) return;
            StatusRow.Children.Add(Pill(primary.ProfileName is { Length: > 0 } profile
                ? string.Format(text["HomeProfile"], profile) : text["HomeNoProfile"]));
        }
        catch (Exception)
        {
            // The launch page stays usable when the display query fails; the pages it opens report their own errors.
        }
    }

    private static Border Pill(string content) => new()
    {
        Style = Resource<Style>("Pill"),
        Child = new TextBlock { Text = content, Style = Resource<Style>("PillText"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 },
    };

    private Grid BuildGrid(LocalizationService text)
    {
        int columns = Math.Max(1, _columns);
        _cards.Clear();
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 16 };
        for (int index = 0; index < columns; index++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0, column = 0, height = 0;
        void CloseRow()
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height > 0 ? height : 124) });
            row++;
            column = 0;
            height = 0;
        }
        foreach (var entry in Catalog)
        {
            bool lead = entry.Lead && (columns == 3 || entry.Page == "calibration");
            int span = entry.Page == "calibration" && columns >= 2 ? 2 : 1;
            if (column + span > columns) CloseRow();
            var card = Card(entry, text, lead);
            Grid.SetRow(card, row);
            Grid.SetColumn(card, column);
            Grid.SetColumnSpan(card, span);
            grid.Children.Add(card);
            _cards.Add(card);
            column += span;
            height = Math.Max(height, lead ? 168 : 124);
        }
        CloseRow();
        return grid;
    }

    private Button Card(HomeEntry entry, LocalizationService text, bool lead)
    {
        var icon = new Border
        {
            Width = lead ? 56 : 40,
            Height = lead ? 56 : 40,
            CornerRadius = new(lead ? 16 : 12),
            Background = lead ? Resource<Brush>("AccentGradient") : Resource<Brush>("AccentTintBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = entry.Glyph,
                FontSize = lead ? 24 : 18,
                Foreground = lead ? new SolidColorBrush(Microsoft.UI.Colors.White) : Resource<Brush>("AccentFillColorDefaultBrush"),
            },
        };
        var body = new StackPanel { Spacing = lead ? 6 : 3, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new TextBlock
        {
            Text = text[entry.TitleKey],
            Style = Resource<Style>("BodyStrongTextBlockStyle"),
            FontSize = lead ? 19 : 15,
        });
        body.Children.Add(new TextBlock
        {
            Text = text[entry.DescriptionKey],
            Style = Resource<Style>("CaptionTextBlockStyle"),
            FontSize = lead ? 13 : 12,
            Foreground = Resource<Brush>("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = lead ? 3 : 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var chevron = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = lead ? 14 : 12,
            Foreground = Resource<Brush>("TextFillColorTertiaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var content = new Grid { ColumnSpacing = lead ? 18 : 14 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(body, 1);
        Grid.SetColumn(chevron, 2);
        content.Children.Add(icon);
        content.Children.Add(body);
        content.Children.Add(chevron);
        if (lead)
        {
            // A faint diagonal wash that reaches under the card padding without leaving the card.
            var layer = new Grid();
            layer.Children.Add(new Border
            {
                Background = Resource<Brush>("CardGlow"),
                CornerRadius = new(14),
                Margin = new(-20, -18, -20, -18),
                IsHitTestVisible = false,
            });
            layer.Children.Add(content);
            content = layer;
        }

        var button = new Button
        {
            Style = Resource<Style>("HomeCardButton"),
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Tag = entry.Page,
        };
        AutomationProperties.SetName(button, text[entry.TitleKey]);
        AutomationProperties.SetAutomationId(button, "HomeCard_" + entry.Page);
        button.Click += (_, _) => Navigated?.Invoke(entry.Page);
        button.SizeChanged += (_, _) => Motion.Center(button);
        button.PointerEntered += (_, _) => Motion.Scale(button, 1.02f);
        button.PointerExited += (_, _) => Motion.Scale(button, 1f);
        return button;
    }

    private void AnimateIn()
    {
        Motion.Entrance(Hero, 0, 14f);
        int index = 0;
        foreach (var card in _cards)
        {
            Motion.Center(card);
            Motion.Entrance(card, 90 + 60 * index++, 18f);
        }
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
