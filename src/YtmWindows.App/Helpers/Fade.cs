using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Soft transitions of the YouTube Music look (6E.1):
/// <c>h:Fade.Toggle="True"</c> fades an element in and out when its Visibility changes (hover overlays, 100 ms);
/// <c>h:Fade.Image="True"</c> fades a picture in once it has loaded instead of letting it pop up;
/// <see cref="In"/> fades a freshly shown page in.
/// </summary>
public static class Fade
{
    public static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ImageIn = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan PageIn = TimeSpan.FromMilliseconds(150);

    public static readonly DependencyProperty ToggleProperty = DependencyProperty.RegisterAttached(
        "Toggle", typeof(bool), typeof(Fade), new PropertyMetadata(false, OnToggleChanged));

    public static bool GetToggle(UIElement element) => (bool)element.GetValue(ToggleProperty);
    public static void SetToggle(UIElement element, bool value) => element.SetValue(ToggleProperty, value);

    public static readonly DependencyProperty ImageProperty = DependencyProperty.RegisterAttached(
        "Image", typeof(bool), typeof(Fade), new PropertyMetadata(false, OnImageChanged));

    public static bool GetImage(Image element) => (bool)element.GetValue(ImageProperty);
    public static void SetImage(Image element, bool value) => element.SetValue(ImageProperty, value);

    private static void OnToggleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || e.NewValue is not true) return;
        var compositor = ElementCompositionPreview.GetElementVisual(element).Compositor;
        ElementCompositionPreview.SetImplicitShowAnimation(element, Opacity(compositor, 0, 1, Hover));
        ElementCompositionPreview.SetImplicitHideAnimation(element, Opacity(compositor, 1, 0, Hover));
    }

    private static Microsoft.UI.Composition.ScalarKeyFrameAnimation Opacity(
        Microsoft.UI.Composition.Compositor compositor, float from, float to, TimeSpan duration)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.Target = "Opacity";
        animation.InsertKeyFrame(0, from);
        animation.InsertKeyFrame(1, to);
        animation.Duration = duration;
        return animation;
    }

    private static void OnImageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image || e.NewValue is not true) return;
        image.ImageOpened += (_, _) => Reveal(image);
        image.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => Hide(image));
        Hide(image);
    }

    // A new picture starts invisible (at once, without fading out the old one) unless it is already decoded
    private static void Hide(Image image)
    {
        if (image.Source is BitmapImage { PixelWidth: > 0 } || image.Source is not null and not BitmapImage)
        {
            image.OpacityTransition = null;
            image.Opacity = 1;
            return;
        }
        image.OpacityTransition = null;
        image.Opacity = 0;
    }

    private static void Reveal(Image image)
    {
        if (image.Opacity >= 1) return;
        image.OpacityTransition = new ScalarTransition { Duration = ImageIn };
        image.Opacity = 1;
    }

    /// <summary>Fades a page in that the frame has just shown (instead of the Fluent slide).</summary>
    public static void In(UIElement page)
    {
        page.OpacityTransition = null;
        page.Opacity = 0;
        page.DispatcherQueue.TryEnqueue(() =>
        {
            page.OpacityTransition = new ScalarTransition { Duration = PageIn };
            page.Opacity = 1;
        });
    }
}
