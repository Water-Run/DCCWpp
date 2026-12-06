using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace DccwPlus.App;

// One motion vocabulary for the whole app. Every curve is non-linear and comes from the same four bezier
// definitions, so entrances, hover, selection and data reveal read as one system:
//
//   Entrance   (0.16, 1.00, 0.30, 1.00)  expo-out: fast arrival, long settle
//   Standard   (0.20, 0.00, 0.00, 1.00)  Fluent standard: state changes
//   Overshoot  (0.34, 1.56, 0.64, 1.00)  back-out: springs past the target and settles
//   InOut      (0.65, 0.00, 0.35, 1.00)  symmetric: strokes that draw on
//
// Durations come from a fixed scale. Nothing here animates a layout-owned property: translation rides on
// RenderTransform and scale rides on the element visual, so an element always ends where layout put it.
// A storyboard cannot resolve a property path on an element that is not in the visual tree yet, so every
// storyboard-driven motion waits for Loaded.
internal static class Motion
{
    public const int Micro = 140, Short = 240, Medium = 380, Long = 620;

    private static readonly Vector2 EntranceP1 = new(0.16f, 1f), EntranceP2 = new(0.3f, 1f);
    private static readonly Vector2 StandardP1 = new(0.2f, 0f), StandardP2 = new(0f, 1f);
    private static readonly Vector2 OvershootP1 = new(0.34f, 1.56f), OvershootP2 = new(0.64f, 1f);

    private static readonly ConditionalWeakTable<TextBlock, DispatcherQueueTimer> Counters = new();

    public static void Center(UIElement element)
    {
        var size = element.ActualSize;
        if (size.X <= 0 || size.Y <= 0) return;
        ElementCompositionPreview.GetElementVisual(element).CenterPoint = new Vector3(size.X / 2, size.Y / 2, 0);
    }

    // Fade in while rising into place.
    public static void Entrance(FrameworkElement element, int delayMs = 0, float rise = 16f, int durationMs = Medium) =>
        Enter(element, delayMs, 0f, rise, durationMs);

    // Fade in while sliding along an axis. Drill-down enters from the right, going back enters from the left.
    public static void Enter(FrameworkElement element, int delayMs, float fromX, float fromY, int durationMs = Medium)
    {
        if (!element.IsLoaded)
        {
            // The element is still being built. Hold it invisible until it is in the tree, then play.
            element.Opacity = 0;
            void OnLoaded(object sender, RoutedEventArgs args)
            {
                element.Loaded -= OnLoaded;
                Enter(element, delayMs, fromX, fromY, durationMs);
            }
            element.Loaded += OnLoaded;
            return;
        }
        var storyboard = new Storyboard();
        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new ExponentialEase { Exponent = 4.5, EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        storyboard.Children.Add(fade);
        if (fromX != 0 || fromY != 0)
        {
            // The transform itself is the animation target. A path such as RenderTransform.(TranslateTransform.Y)
            // cannot be resolved by a WinUI storyboard, so the animation addresses the transform directly.
            var transform = new TranslateTransform { X = fromX, Y = fromY };
            element.RenderTransform = transform;
            if (fromX != 0)
            {
                var moveX = new DoubleAnimation
                {
                    From = fromX,
                    To = 0,
                    Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
                    BeginTime = TimeSpan.FromMilliseconds(delayMs),
                    EasingFunction = new ExponentialEase { Exponent = 4.5, EasingMode = EasingMode.EaseOut },
                };
                Storyboard.SetTarget(moveX, transform);
                Storyboard.SetTargetProperty(moveX, "X");
                storyboard.Children.Add(moveX);
            }
            if (fromY != 0)
            {
                var moveY = new DoubleAnimation
                {
                    From = fromY,
                    To = 0,
                    Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
                    BeginTime = TimeSpan.FromMilliseconds(delayMs),
                    EasingFunction = new ExponentialEase { Exponent = 4.5, EasingMode = EasingMode.EaseOut },
                };
                Storyboard.SetTarget(moveY, transform);
                Storyboard.SetTargetProperty(moveY, "Y");
                storyboard.Children.Add(moveY);
            }
        }
        try
        {
            storyboard.Begin();
        }
        catch (Exception)
        {
            // A failed entrance must never leave the element invisible or displaced.
            element.Opacity = 1;
            element.RenderTransform = null;
        }
    }

    // Scale to a target. The overshoot curve passes the target and settles, which reads as a spring.
    public static void Scale(UIElement element, float to, int durationMs = Short, int delayMs = 0, bool overshoot = true)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, visual.Scale);
        animation.InsertKeyFrame(1f, new Vector3(to, to, 1f), compositor.CreateCubicBezierEasingFunction(
            overshoot ? OvershootP1 : StandardP1, overshoot ? OvershootP2 : StandardP2));
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation("Scale", animation);
    }

    // A small positional lean on the standard curve. The element keeps its layout slot; only the render transform moves.
    public static void Shift(FrameworkElement element, float x, float y, int durationMs = Micro)
    {
        if (!element.IsLoaded) return;
        if (element.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }
        var storyboard = new Storyboard();
        var moveX = new DoubleAnimation
        {
            To = x,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(moveX, transform);
        Storyboard.SetTargetProperty(moveX, "X");
        storyboard.Children.Add(moveX);
        var moveY = new DoubleAnimation
        {
            To = y,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(moveY, transform);
        Storyboard.SetTargetProperty(moveY, "Y");
        storyboard.Children.Add(moveY);
        storyboard.Begin();
    }

    // A shape that springs out of its own centre: it starts slightly small and transparent, passes its final size and settles.
    public static void Spring(UIElement element, Vector3 centerPoint, float fromScale = 0.9f, int delayMs = 0)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = centerPoint;
        var compositor = visual.Compositor;
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3(fromScale, fromScale, 1f));
        scale.InsertKeyFrame(1f, Vector3.One, compositor.CreateCubicBezierEasingFunction(OvershootP1, OvershootP2));
        scale.Duration = TimeSpan.FromMilliseconds(Medium);
        scale.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0f, 0f);
        opacity.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(StandardP1, StandardP2));
        opacity.Duration = TimeSpan.FromMilliseconds(Short);
        opacity.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation("Scale", scale);
        visual.StartAnimation("Opacity", opacity);
    }

    public static void Fade(UIElement element, float to, int durationMs = Short, int delayMs = 0)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, visual.Opacity);
        animation.InsertKeyFrame(1f, to, compositor.CreateCubicBezierEasingFunction(StandardP1, StandardP2));
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation("Opacity", animation);
    }

    // A stroke that draws itself from its first point. The dash pattern is one dash as long as the stroke, and the
    // offset walks it back to zero on the symmetric curve.
    public static void DrawOn(Shape shape, double length, int durationMs = Long, int delayMs = 0)
    {
        if (length <= 0) return;
        shape.StrokeDashArray = new DoubleCollection { length, length };
        shape.StrokeDashOffset = length;
        if (!shape.IsLoaded)
        {
            void OnLoaded(object sender, RoutedEventArgs args)
            {
                shape.Loaded -= OnLoaded;
                DrawOn(shape, length, durationMs, delayMs);
            }
            shape.Loaded += OnLoaded;
            return;
        }
        var animation = new DoubleAnimation
        {
            From = length,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, shape);
        Storyboard.SetTargetProperty(animation, "StrokeDashOffset");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }

    // A bar that grows from its left edge on the standard curve. The anchor is the left edge, so the fill never slides.
    public static void Grow(UIElement element, int durationMs = Medium, int delayMs = 0)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var size = element.ActualSize;
        visual.CenterPoint = new Vector3(0, size.Y / 2, 0);
        var compositor = visual.Compositor;
        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, new Vector3(0f, 1f, 1f));
        animation.InsertKeyFrame(1f, Vector3.One, compositor.CreateCubicBezierEasingFunction(StandardP1, StandardP2));
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation("Scale", animation);
    }

    // A value that rolls up to its final reading on a quartic ease-out. Digits change together with the bars.
    public static void CountUp(TextBlock target, double to, string format, CultureInfo culture, int durationMs = Long, int delayMs = 0)
    {
        if (Counters.TryGetValue(target, out var previous)) previous.Stop();
        if (to == 0 || !double.IsFinite(to))
        {
            target.Text = to.ToString(format, culture);
            return;
        }
        var timer = target.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        long start = Environment.TickCount64 + delayMs;
        timer.Tick += (_, _) =>
        {
            long elapsed = Environment.TickCount64 - start;
            if (elapsed < 0) return;
            double progress = Math.Clamp(elapsed / (double)durationMs, 0, 1);
            double eased = 1 - Math.Pow(1 - progress, 4);
            target.Text = (to * eased).ToString(format, culture);
            if (progress < 1) return;
            target.Text = to.ToString(format, culture);
            timer.Stop();
            Counters.Remove(target);
        };
        Counters.AddOrUpdate(target, timer);
        timer.Start();
    }

    // Staggered delays keep a group reading as one gesture: the first item leads, the rest follow in a short tail.
    public static int Stagger(int index, int stepMs = 45, int maximumMs = 360) => Math.Min(index * stepMs, maximumMs);
}
