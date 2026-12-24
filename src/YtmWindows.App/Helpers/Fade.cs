using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Soft transitions of the YouTube Music look (6E.1):
/// <c>h:Fade.Toggle="True"</c> fades an element in when it becomes visible (hover overlays, 100 ms);
/// <c>h:Fade.Image="True"</c> keeps a picture invisible while it loads and fades it in then, instead of letting it pop up;
/// <see cref="In"/> fades a freshly shown page in; <see cref="To"/> fades an element that stays in the tree in or out.
/// </summary>
/// <remarks>
/// All fades are storyboards. Composition handoff visuals (<c>ElementCompositionPreview</c>) and
/// <c>OpacityTransition</c> together crashed WinUI in 0.2.0 (access violation in FacadeAnimationHelper when a
/// button under a faded overlay changed its hover state), so neither is used here.
/// </remarks>
public static class Fade
{
    private static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(100);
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

    // Shown: fade in; hidden: at once (a fade-out would need the element to stay visible)
    private static void OnToggleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || e.NewValue is not true) return;
        element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
        {
            if (element.Visibility == Visibility.Visible) Run(element, 0, Hover);
        });
    }

    private static void OnImageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image || e.NewValue is not true) return;
        var bare = Designs.Get<bool>("YtmBareCovers");
        image.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => Prepare(image, bare));
        image.ImageOpened += (_, _) => Reveal(image, bare);
        Prepare(image, bare);
    }

    // The picture is on screen before ImageOpened comes: a new one has to be invisible from the start, or it flashes up
    // before it fades in. One that is loaded already shows at once.
    private static void Prepare(Image image, bool bare)
    {
        if (bare) GiveFillBack(image);
        (image.GetValue(FadeInProperty) as Storyboard)?.Stop();
        image.ClearValue(FadeInProperty);
        var loaded = image.Source is not (null or BitmapImage { PixelWidth: 0 });
        image.Opacity = loaded ? 1 : 0;
        if (loaded && bare) TakeFill(image);
    }

    private static void Reveal(Image image, bool bare)
    {
        // Comes again for a picture that is shown already, for example when its page is back on screen
        if (image.Opacity > 0 || image.GetValue(FadeInProperty) is Storyboard) return;
        var source = image.Source;
        image.SetValue(FadeInProperty, Run(image, 0, ImageIn, done: () =>
        {
            // Lists reuse their rows: by now the image may be waiting for the next picture
            if (bare && image.Source == source) TakeFill(image);
        }));
    }

    // The fade of an image. It holds the opacity at its last value until it is stopped.
    private static readonly DependencyProperty FadeInProperty = DependencyProperty.RegisterAttached(
        "FadeIn", typeof(Storyboard), typeof(Fade), new PropertyMetadata(null));

    // The fill of the box around an image stands in for the picture while it loads. Behind the finished picture it would
    // shine through at round corners: WinUI cuts every layer on its own, so pixels on the curve show a bit of each.
    private static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(Brush), typeof(Fade), new PropertyMetadata(null));

    private static void TakeFill(Image image)
    {
        if (BoxFill(image) is not { } fill) return;
        image.SetValue(FillProperty, fill);
        SetBoxFill(image, null);
    }

    private static void GiveFillBack(Image image)
    {
        if (image.GetValue(FillProperty) is not Brush fill) return;
        image.ClearValue(FillProperty);
        SetBoxFill(image, fill);
    }

    private static Brush? BoxFill(Image image) => image.Parent switch
    {
        Panel panel => panel.Background,
        Border border => border.Background,
        _ => null,
    };

    private static void SetBoxFill(Image image, Brush? fill)
    {
        if (image.Parent is Panel panel) panel.Background = fill;
        else if (image.Parent is Border border) border.Background = fill;
    }

    /// <summary>Fades a page in that the frame has just shown (instead of the Fluent slide).</summary>
    public static void In(UIElement page) => Run(page, 0, PageIn);

    /// <summary>Fades from the current opacity, so it can turn round halfway.</summary>
    public static void To(UIElement element, double opacity, TimeSpan? duration = null) => Run(element, element.Opacity, duration ?? PageIn, opacity);

    private static Storyboard Run(UIElement element, double from, TimeSpan duration, double to = 1, Action? done = null)
    {
        var animation = new DoubleAnimation { From = from, To = to, Duration = duration };
        Storyboard.SetTarget(animation, element);
        Storyboard.SetTargetProperty(animation, "Opacity");
        var board = new Storyboard();
        board.Children.Add(animation);
        if (done is not null) board.Completed += (_, _) => done();
        board.Begin();
        return board;
    }
}
