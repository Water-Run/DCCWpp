using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace DccwPlus.App;

// Motion shared by the shell and the pages. Everything here runs off the UI thread's layout work, so it stays smooth while the UI is busy.
internal static class Motion
{
    public static void Center(UIElement element)
    {
        var size = element.ActualSize;
        if (size.X <= 0 || size.Y <= 0) return;
        ElementCompositionPreview.GetElementVisual(element).CenterPoint = new Vector3(size.X / 2, size.Y / 2, 0);
    }

    // Fade in while rising into place. The offset rides on RenderTransform, never on the layout-owned Offset of the
    // element visual, so the element ends exactly where layout put it.
    public static void Entrance(UIElement element, int delayMs = 0, float rise = 20f)
    {
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var storyboard = new Storyboard();
        element.Opacity = 0;
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(300)), BeginTime = begin };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        storyboard.Children.Add(fade);
        if (rise != 0 && element.RenderTransform is null)
        {
            element.RenderTransform = new TranslateTransform { Y = rise };
            var move = new DoubleAnimation
            {
                From = rise,
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(380)),
                BeginTime = begin,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(move, element);
            Storyboard.SetTargetProperty(move, "RenderTransform.(TranslateTransform.Y)");
            storyboard.Children.Add(move);
        }
        storyboard.Begin();
    }

    public static void Scale(UIElement element, float scale, int durationMs = 180)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(1f, new Vector3(scale, scale, 1f));
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation("Scale", animation);
    }

    // A bar that grows from its left edge. The anchor is the left edge so the fill does not slide while it animates.
    public static void Grow(UIElement element, int durationMs = 520, int delayMs = 0)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var size = element.ActualSize;
        visual.CenterPoint = new Vector3(0, size.Y / 2, 0);
        var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, new Vector3(0f, 1f, 1f));
        animation.InsertKeyFrame(1f, new Vector3(1f, 1f, 1f));
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation("Scale", animation);
    }
}
