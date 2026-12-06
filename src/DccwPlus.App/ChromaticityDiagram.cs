using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using DccwPlus.Core.Colorimetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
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
    private const double LeftMargin = 34, RightMargin = 16, TopMargin = 16, BottomMargin = 26;
    private static readonly int[] TickWavelengths = [490, 510, 530, 550, 570, 590, 610];
    private static readonly Color SurfaceColor = Color.FromArgb(255, 16, 16, 22);
    private static readonly Color FrameColor = Color.FromArgb(255, 64, 64, 74);
    private static readonly Color GridColor = Color.FromArgb(30, 255, 255, 255);
    private static readonly Color TickColor = Color.FromArgb(210, 214, 214, 224);
    private static readonly Color CrossColor = Color.FromArgb(150, 255, 255, 255);
    private static readonly Color ShadeColor = Color.FromArgb(225, 0, 0, 0);
    private readonly Border _surface = new()
    {
        Background = new SolidColorBrush(SurfaceColor),
        BorderBrush = new SolidColorBrush(FrameColor),
        BorderThickness = new(1),
        CornerRadius = new(10),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Canvas _plot = new();
    private readonly Canvas _axes = new();
    private readonly Canvas _overlay = new();
    private readonly Line _crossX = new() { Stroke = new SolidColorBrush(CrossColor), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 }, Visibility = Visibility.Collapsed };
    private readonly Line _crossY = new() { Stroke = new SolidColorBrush(CrossColor), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 }, Visibility = Visibility.Collapsed };
    private readonly Ellipse _cursor = new() { Width = 9, Height = 9, Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
    private readonly TextBlock _readoutText = new() { FontSize = 11, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), FontFamily = new FontFamily("Cascadia Mono, Consolas") };
    private readonly Border _readout = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)),
        CornerRadius = new(5),
        Padding = new(8, 3, 8, 4),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new(0, 6, 6, 0),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    private readonly DispatcherQueueTimer _render;
    private XamlRoot? _root;
    private IReadOnlyList<DiagramGamut> _gamuts = [];
    private (int Width, int Height)? _last;
    private double _plotWidth, _plotHeight;
    private bool _reveal;

    public ChromaticityDiagram()
    {
        UseLayoutRounding = true;
        _readout.Child = _readoutText;
        _overlay.Children.Add(_crossX);
        _overlay.Children.Add(_crossY);
        _overlay.Children.Add(_cursor);
        var plot = new Grid { Margin = new(LeftMargin, TopMargin, RightMargin, BottomMargin) };
        plot.Children.Add(_image);
        plot.Children.Add(_plot);
        plot.Children.Add(_overlay);
        plot.Children.Add(_readout);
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
        _surface.PointerMoved += OnPointerMoved;
        _surface.PointerExited += (_, _) => HideCrosshair();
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
        _reveal = true;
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
        _plotWidth = plotWidth;
        _plotHeight = plotHeight;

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

        bool reveal = _reveal;
        _reveal = false;
        _plot.Children.Clear();
        _axes.Children.Clear();
        HideCrosshair();
        DrawGrid(plotWidth, plotHeight);
        foreach (var gamut in _gamuts)
        {
            if (!gamut.Annotate) AddReference(gamut, At);
        }
        DrawLocus(At);
        DrawWavelengths(At, plotWidth, plotHeight);
        bool labelled = false;
        int order = 0;
        foreach (var gamut in _gamuts)
        {
            if (gamut.Annotate) AddDisplay(gamut, At, reveal, order++, ref labelled);
        }
    }

    // Each shape owns its own collection: WinUI rejects a PointCollection that already has a parent.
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
        // A dark underlay keeps the outline readable on any fill.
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

    // Wavelength marks sit on the locus and their labels step outward, away from the middle of the horseshoe.
    private void DrawWavelengths(Func<Chromaticity, Point> at, double plotWidth, double plotHeight)
    {
        double centerX = 0, centerY = 0;
        int count = 0;
        foreach (var chromaticity in Cie1931.SpectralLocus(380, 700, 10))
        {
            var point = at(chromaticity);
            centerX += point.X;
            centerY += point.Y;
            count++;
        }
        centerX /= count;
        centerY /= count;
        foreach (int wavelength in TickWavelengths)
        {
            var point = at(Cie1931.Locus(wavelength));
            var previous = at(Cie1931.Locus(wavelength - 6));
            var next = at(Cie1931.Locus(wavelength + 6));
            double tangentX = next.X - previous.X, tangentY = next.Y - previous.Y;
            double length = Math.Sqrt(tangentX * tangentX + tangentY * tangentY);
            if (length < 1e-6) continue;
            double normalX = tangentY / length, normalY = -tangentX / length;
            if (normalX * (point.X - centerX) + normalY * (point.Y - centerY) < 0) { normalX = -normalX; normalY = -normalY; }
            AddDot(point, 4.5, Color.FromArgb(255, 255, 255, 255), ShadeColor);
            double x = Math.Clamp(point.X + normalX * 17, 13, plotWidth - 13);
            double y = Math.Clamp(point.Y + normalY * 17, 9, plotHeight - 9);
            Place(_plot, Chip(wavelength.ToString(CultureInfo.InvariantCulture), 10), x, y, 0.5, 0.5);
        }
    }

    private void AddReference(DiagramGamut gamut, Func<Chromaticity, Point> at)
    {
        _plot.Children.Add(new Polygon
        {
            Points = Triangle(gamut.Primaries, at),
            Stroke = new SolidColorBrush(gamut.Stroke),
            StrokeThickness = gamut.Thickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeDashArray = new DoubleCollection { 5, 3 },
        });
    }

    private void AddDisplay(DiagramGamut gamut, Func<Chromaticity, Point> at, bool reveal, int order, ref bool labelled)
    {
        var red = at(gamut.Primaries.Red);
        var green = at(gamut.Primaries.Green);
        var blue = at(gamut.Primaries.Blue);
        var center = new Point((red.X + green.X + blue.X) / 3, (red.Y + green.Y + blue.Y) / 3);
        int delay = 90 * order;
        var shapes = new List<Polygon>();
        // Two widening translucent strokes read as a glow without needing a blur effect.
        foreach (var (extra, alpha) in new[] { (9.0, (byte)22), (5.0, (byte)44) })
        {
            var halo = new Polygon
            {
                Points = Triangle(gamut.Primaries, at),
                Stroke = new SolidColorBrush(Color.FromArgb(alpha, gamut.Stroke.R, gamut.Stroke.G, gamut.Stroke.B)),
                StrokeThickness = gamut.Thickness + extra,
                StrokeLineJoin = PenLineJoin.Round,
            };
            shapes.Add(halo);
        }
        shapes.Add(new Polygon
        {
            Points = Triangle(gamut.Primaries, at),
            Stroke = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)),
            StrokeThickness = gamut.Thickness + 1.6,
            StrokeLineJoin = PenLineJoin.Round,
        });
        shapes.Add(new Polygon
        {
            Points = Triangle(gamut.Primaries, at),
            Stroke = new SolidColorBrush(gamut.Stroke),
            StrokeThickness = gamut.Thickness,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = new SolidColorBrush(gamut.Fill),
        });
        foreach (var shape in shapes) _plot.Children.Add(shape);
        if (reveal) foreach (var shape in shapes) Reveal(shape, center, delay);
        foreach (var vertex in new[] { red, green, blue })
        {
            var dot = AddDot(vertex, 6, gamut.Stroke, ShadeColor);
            if (reveal) Motion.Entrance(dot, delay + 180, 0f);
        }
        var white = AddDot(at(gamut.Primaries.White), 10, Microsoft.UI.Colors.White, ShadeColor);
        if (reveal) Motion.Entrance(white, delay + 240, 0f);
        if (labelled) return;
        labelled = true;
        double plotWidth = _plotWidth, plotHeight = _plotHeight;
        AddLabel("R", red, center.X, center.Y, plotWidth, plotHeight);
        AddLabel("G", green, center.X, center.Y, plotWidth, plotHeight);
        AddLabel("B", blue, center.X, center.Y, plotWidth, plotHeight);
    }

    // New data unfolds from the middle of the gamut; a resize never replays it.
    private static void Reveal(UIElement element, Point center, int delayMs)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)center.X, (float)center.Y, 0);
        var compositor = visual.Compositor;
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3(0.93f, 0.93f, 1f));
        scale.InsertKeyFrame(1f, Vector3.One);
        scale.Duration = TimeSpan.FromMilliseconds(460);
        scale.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0f, 0f);
        opacity.InsertKeyFrame(1f, 1f);
        opacity.Duration = TimeSpan.FromMilliseconds(300);
        opacity.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation("Scale", scale);
        visual.StartAnimation("Opacity", opacity);
    }

    private Ellipse AddDot(Point center, double size, Color fill, Color stroke)
    {
        var dot = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(fill), Stroke = new SolidColorBrush(stroke), StrokeThickness = 1.25 };
        Canvas.SetLeft(dot, center.X - size / 2);
        Canvas.SetTop(dot, center.Y - size / 2);
        _plot.Children.Add(dot);
        return dot;
    }

    private void AddLabel(string text, Point vertex, double centerX, double centerY, double plotWidth, double plotHeight)
    {
        double dx = vertex.X - centerX, dy = vertex.Y - centerY;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-6) return;
        double x = Math.Clamp(vertex.X + dx / length * 15, 9, plotWidth - 9);
        double y = Math.Clamp(vertex.Y + dy / length * 15, 9, plotHeight - 9);
        Place(_plot, Chip(text, 10, true), x, y, 0.5, 0.5);
    }

    private static Border Chip(string text, double fontSize, bool strong = false) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(strong ? (byte)200 : (byte)150, 0, 0, 0)),
        CornerRadius = new(3),
        Padding = new(4, 0, 4, 1),
        Child = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = new SolidColorBrush(Color.FromArgb(strong ? (byte)255 : (byte)225, 255, 255, 255)),
        },
    };

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_plotWidth <= 0 || _plotHeight <= 0) return;
        var position = e.GetCurrentPoint(_plot).Position;
        if (position.X < 0 || position.Y < 0 || position.X > _plotWidth || position.Y > _plotHeight)
        {
            HideCrosshair();
            return;
        }
        var chromaticity = new Chromaticity(
            CieDiagram.MinX + position.X / _plotWidth * (CieDiagram.MaxX - CieDiagram.MinX),
            CieDiagram.MaxY - position.Y / _plotHeight * (CieDiagram.MaxY - CieDiagram.MinY));
        _crossX.X1 = _crossX.X2 = position.X;
        _crossX.Y1 = 0;
        _crossX.Y2 = _plotHeight;
        _crossY.Y1 = _crossY.Y2 = position.Y;
        _crossY.X1 = 0;
        _crossY.X2 = _plotWidth;
        Canvas.SetLeft(_cursor, position.X - _cursor.Width / 2);
        Canvas.SetTop(_cursor, position.Y - _cursor.Height / 2);
        _readoutText.Text = string.Create(CultureInfo.InvariantCulture, $"x {chromaticity.X:F4}  y {chromaticity.Y:F4}");
        _crossX.Visibility = _crossY.Visibility = _cursor.Visibility = _readout.Visibility = Visibility.Visible;
    }

    private void HideCrosshair() =>
        _crossX.Visibility = _crossY.Visibility = _cursor.Visibility = _readout.Visibility = Visibility.Collapsed;

    private static TextBlock Tick(string text) => new() { Text = text, FontSize = 10, Foreground = new SolidColorBrush(TickColor) };

    private static void Place(Canvas canvas, FrameworkElement element, double x, double y, double anchorX, double anchorY)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(element, x - element.DesiredSize.Width * anchorX);
        Canvas.SetTop(element, y - element.DesiredSize.Height * anchorY);
        canvas.Children.Add(element);
    }
}
