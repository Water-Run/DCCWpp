using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using DccwPlus.Core.Colorimetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace DccwPlus.App;

// One gamut on the diagram. A display gamut uses a translucent fill and vertex markers; a reference uses a thin dashed outline.
public sealed record DiagramGamut(ColorPrimaries Primaries, Color Stroke, Color Fill, double Thickness, bool Dashed, bool Annotate);

// CIE 1931 xy diagram with gamut outlines. Core renders the background; the outlines are vector shapes so they stay sharp at any scale.
public sealed class ChromaticityDiagram : Grid
{
    private const double LeftMargin = 34, RightMargin = 14, TopMargin = 14, BottomMargin = 24;
    private static readonly Color SurfaceColor = Color.FromArgb(255, 18, 18, 22);
    private static readonly Color FrameColor = Color.FromArgb(255, 64, 64, 72);
    private static readonly Color GridColor = Color.FromArgb(34, 255, 255, 255);
    private static readonly Color TickColor = Color.FromArgb(210, 214, 214, 224);
    private readonly Border _surface = new()
    {
        Background = new SolidColorBrush(SurfaceColor),
        BorderBrush = new SolidColorBrush(FrameColor),
        BorderThickness = new(1),
        CornerRadius = new(8),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Canvas _plot = new();
    private readonly Canvas _axes = new();
    private readonly DispatcherQueueTimer _render;
    private XamlRoot? _root;
    private IReadOnlyList<DiagramGamut> _gamuts = [];
    private (int Width, int Height)? _last;

    public ChromaticityDiagram()
    {
        UseLayoutRounding = true;
        var plot = new Grid { Margin = new(LeftMargin, TopMargin, RightMargin, BottomMargin) };
        plot.Children.Add(_image);
        plot.Children.Add(_plot);
        var layers = new Grid();
        layers.Children.Add(plot);
        layers.Children.Add(_axes);
        _surface.Child = layers;
        Children.Add(_surface);

        _render = DispatcherQueue.CreateTimer();
        _render.IsRepeating = false;
        _render.Interval = TimeSpan.FromMilliseconds(90);
        _render.Tick += (_, _) => Render();
        SizeChanged += (_, _) => ScheduleRender();
        Loaded += (_, _) =>
        {
            _root = XamlRoot;
            if (_root is not null) _root.Changed += RootChanged;
            ScheduleRender();
        };
        Unloaded += (_, _) =>
        {
            if (_root is not null) _root.Changed -= RootChanged;
            _root = null;
            _render.Stop();
            _image.Source = null;
            _last = null;
        };
    }

    // The plot keeps an 8:9 aspect, so the control asks for the height its width allows. MaxHeight caps it on very wide layouts.
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsFinite(availableSize.Width) || availableSize.Width <= 0) return base.MeasureOverride(availableSize);
        double plotWidth = Math.Max(0, availableSize.Width - LeftMargin - RightMargin);
        double height = plotWidth * 9 / 8 + TopMargin + BottomMargin;
        if (double.IsFinite(MaxHeight) && height > MaxHeight) height = MaxHeight;
        var size = new Size(availableSize.Width, height);
        base.MeasureOverride(size);
        return size;
    }

    public void SetGamuts(IReadOnlyList<DiagramGamut> gamuts)
    {
        _gamuts = gamuts;
        ScheduleRender();
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ScheduleRender();

    private void ScheduleRender()
    {
        if (_root is null) return;
        _render.Stop();
        _render.Start();
    }

    private void Render()
    {
        if (_root is null || ActualWidth < 1 || ActualHeight < 1) return;
        double scale = _root.RasterizationScale;
        // Equal scales on both axes: the plot is 0.8 wide by 0.9 high, so the surface keeps an 8:9 plot.
        double plotHeight = Math.Min(ActualHeight - TopMargin - BottomMargin, (ActualWidth - LeftMargin - RightMargin) * 9 / 8);
        double plotWidth = plotHeight * 8 / 9;
        if (plotWidth < 32 || plotHeight < 32) return;
        _surface.Width = plotWidth + LeftMargin + RightMargin;
        _surface.Height = plotHeight + TopMargin + BottomMargin;

        int width = Math.Clamp((int)Math.Round(plotWidth * scale), 1, CieDiagram.MaxDimension);
        int height = Math.Clamp((int)Math.Round(plotHeight * scale), 1, CieDiagram.MaxDimension);
        if (_last != (width, height))
        {
            var bitmap = new WriteableBitmap(width, height);
            using (var stream = bitmap.PixelBuffer.AsStream())
                stream.Write(CieDiagram.Render(width, height));
            bitmap.Invalidate();
            _image.Source = bitmap;
            _last = (width, height);
        }

        Point At(Chromaticity chromaticity)
        {
            var (x, y) = CieDiagram.ToPixel(chromaticity, width, height);
            return new(x / scale, y / scale);
        }

        _plot.Children.Clear();
        _axes.Children.Clear();
        DrawGrid(plotWidth, plotHeight);

        var annotated = new List<DiagramGamut>();
        foreach (var gamut in _gamuts)
        {
            _plot.Children.Add(new Polygon
            {
                Points = Triangle(gamut.Primaries, At),
                Stroke = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)),
                StrokeThickness = gamut.Thickness + 1.6,
                StrokeLineJoin = PenLineJoin.Round,
            });
            var outline = new Polygon
            {
                Points = Triangle(gamut.Primaries, At),
                Stroke = new SolidColorBrush(gamut.Stroke),
                StrokeThickness = gamut.Thickness,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = new SolidColorBrush(gamut.Fill),
            };
            if (gamut.Dashed) outline.StrokeDashArray = new DoubleCollection { 5, 3 };
            _plot.Children.Add(outline);
            if (gamut.Annotate) annotated.Add(gamut);
        }

        DrawLocus(At);

        bool labelled = false;
        foreach (var gamut in annotated) Annotate(gamut, At, plotWidth, plotHeight, ref labelled);
    }

    private static PointCollection Triangle(ColorPrimaries primaries, Func<Chromaticity, Point> at) =>
        new() { at(primaries.Red), at(primaries.Green), at(primaries.Blue) };

    private void DrawGrid(double plotWidth, double plotHeight)
    {
        var grid = new SolidColorBrush(GridColor);
        for (int step = 1; step <= 7; step++)
        {
            double x = step / 10.0 / CieDiagram.MaxX * plotWidth;
            _plot.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = plotHeight, Stroke = grid, StrokeThickness = 1 });
            Place(_axes, Tick((step / 10.0).ToString("0.0", CultureInfo.InvariantCulture)), LeftMargin + x, TopMargin + plotHeight + 5, 0.5, 0);
        }
        for (int step = 1; step <= 8; step++)
        {
            double y = (1 - step / 10.0 / CieDiagram.MaxY) * plotHeight;
            _plot.Children.Add(new Line { X1 = 0, Y1 = y, X2 = plotWidth, Y2 = y, Stroke = grid, StrokeThickness = 1 });
            Place(_axes, Tick((step / 10.0).ToString("0.0", CultureInfo.InvariantCulture)), LeftMargin - 6, TopMargin + y, 1, 0.5);
        }
        Place(_axes, Tick("x"), LeftMargin + plotWidth, TopMargin + plotHeight + 5, 1, 0);
        Place(_axes, Tick("y"), LeftMargin - 6, TopMargin + plotHeight - 2, 1, 0.5);
    }

    private void DrawLocus(Func<Chromaticity, Point> at)
    {
        var locus = Cie1931.SpectralLocus(380, 700);
        // A dark underlay keeps the outline readable on any fill. Each shape owns its own collection: WinUI rejects a shared PointCollection.
        var underlay = new PointCollection();
        var outline = new PointCollection();
        foreach (var chromaticity in locus)
        {
            var point = at(chromaticity);
            underlay.Add(point);
            outline.Add(point);
        }
        var closing = at(locus[0]);
        underlay.Add(closing);
        outline.Add(closing);
        _plot.Children.Add(new Polyline { Points = underlay, Stroke = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round });
        _plot.Children.Add(new Polyline { Points = outline, Stroke = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), StrokeThickness = 1.25, StrokeLineJoin = PenLineJoin.Round });
    }

    private void Annotate(DiagramGamut gamut, Func<Chromaticity, Point> at, double plotWidth, double plotHeight, ref bool labelled)
    {
        var red = at(gamut.Primaries.Red);
        var green = at(gamut.Primaries.Green);
        var blue = at(gamut.Primaries.Blue);
        var shade = Color.FromArgb(225, 0, 0, 0);
        foreach (var vertex in new[] { red, green, blue }) AddDot(vertex, 6, gamut.Stroke, shade);
        AddDot(at(gamut.Primaries.White), 10, Microsoft.UI.Colors.White, shade);
        if (labelled) return;
        labelled = true;
        double centerX = (red.X + green.X + blue.X) / 3, centerY = (red.Y + green.Y + blue.Y) / 3;
        AddLabel("R", red, centerX, centerY, plotWidth, plotHeight);
        AddLabel("G", green, centerX, centerY, plotWidth, plotHeight);
        AddLabel("B", blue, centerX, centerY, plotWidth, plotHeight);
    }

    private void AddDot(Point center, double size, Color fill, Color stroke)
    {
        var dot = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(fill), Stroke = new SolidColorBrush(stroke), StrokeThickness = 1.25 };
        Canvas.SetLeft(dot, center.X - size / 2);
        Canvas.SetTop(dot, center.Y - size / 2);
        _plot.Children.Add(dot);
    }

    private void AddLabel(string text, Point vertex, double centerX, double centerY, double plotWidth, double plotHeight)
    {
        double dx = vertex.X - centerX, dy = vertex.Y - centerY;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-6) return;
        double x = Math.Clamp(vertex.X + dx / length * 15, 9, plotWidth - 9);
        double y = Math.Clamp(vertex.Y + dy / length * 15, 9, plotHeight - 9);
        var label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
            CornerRadius = new(3),
            Padding = new(4, 0, 4, 1),
            Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) },
        };
        Place(_plot, label, x, y, 0.5, 0.5);
    }

    private static TextBlock Tick(string text) => new() { Text = text, FontSize = 10, Foreground = new SolidColorBrush(TickColor) };

    private static void Place(Canvas canvas, FrameworkElement element, double x, double y, double anchorX, double anchorY)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(element, x - element.DesiredSize.Width * anchorX);
        Canvas.SetTop(element, y - element.DesiredSize.Height * anchorY);
        canvas.Children.Add(element);
    }
}
