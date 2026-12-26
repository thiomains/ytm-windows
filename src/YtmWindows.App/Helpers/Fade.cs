using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Soft transitions of the YouTube Music look (6E.1):
/// <c>h:Fade.Shown</c> takes the place of Visibility for what comes and goes with the pointer (such an element starts with
/// <c>Visibility="Collapsed"</c>); <c>h:Fade.Seen</c> is the same for what keeps its room and its clicks. Both take 100 ms, but less
/// or no time at all when the pointer leaves again soon (<see cref="Leave"/>);
/// <c>h:Fade.Toggle="True"</c> fades an element in when somebody else makes it visible;
/// <c>h:Fade.Loading</c> fades content in once it has loaded, instead of putting it in the place of the skeleton at once;
/// <c>h:Fade.Late="True"</c> is for the symbol in the place of a picture, which only shows when that takes a while or is missing;
/// <c>h:Fade.Image="True"</c> keeps a picture invisible while it loads and fades it in then, instead of letting it pop up, and
/// with <c>h:Fade.KeepLast="True"</c> the last picture stays below it until then;
/// <see cref="In"/> fades a freshly shown page in; <see cref="To"/> fades an element that stays in the tree in or out.
/// </summary>
/// <remarks>
/// Without the animation effects of Windows everything is there or gone at once.
/// All fades are storyboards. Composition handoff visuals (<c>ElementCompositionPreview</c>) and
/// <c>OpacityTransition</c> together crashed WinUI in 0.2.0 (access violation in FacadeAnimationHelper when a
/// button under a faded overlay changed its hover state), so neither is used here.
/// </remarks>
public static class Fade
{
    private static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan RushedPast = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ImageIn = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan PageIn = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan LateBy = TimeSpan.FromMilliseconds(500);

    public static readonly DependencyProperty ToggleProperty = DependencyProperty.RegisterAttached(
        "Toggle", typeof(bool), typeof(Fade), new PropertyMetadata(false, OnToggleChanged));

    public static bool GetToggle(UIElement element) => (bool)element.GetValue(ToggleProperty);
    public static void SetToggle(UIElement element, bool value) => element.SetValue(ToggleProperty, value);

    public static readonly DependencyProperty ImageProperty = DependencyProperty.RegisterAttached(
        "Image", typeof(bool), typeof(Fade), new PropertyMetadata(false, OnImageChanged));

    public static bool GetImage(Image element) => (bool)element.GetValue(ImageProperty);
    public static void SetImage(Image element, bool value) => element.SetValue(ImageProperty, value);

    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached(
        "Shown", typeof(bool), typeof(Fade), new PropertyMetadata(false, OnShownChanged));

    public static bool GetShown(UIElement element) => (bool)element.GetValue(ShownProperty);
    public static void SetShown(UIElement element, bool value) => element.SetValue(ShownProperty, value);

    public static readonly DependencyProperty LoadingProperty = DependencyProperty.RegisterAttached(
        "Loading", typeof(bool), typeof(Fade), new PropertyMetadata(false, OnLoadingChanged));

    public static bool GetLoading(UIElement element) => (bool)element.GetValue(LoadingProperty);
    public static void SetLoading(UIElement element, bool value) => element.SetValue(LoadingProperty, value);

    public static readonly DependencyProperty KeepLastProperty = DependencyProperty.RegisterAttached(
        "KeepLast", typeof(bool), typeof(Fade), new PropertyMetadata(false));

    public static bool GetKeepLast(Image element) => (bool)element.GetValue(KeepLastProperty);
    public static void SetKeepLast(Image element, bool value) => element.SetValue(KeepLastProperty, value);

    public static readonly DependencyProperty LateProperty = DependencyProperty.RegisterAttached(
        "Late", typeof(bool), typeof(Fade), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement element || e.NewValue is not true) return;
            element.Opacity = 0;
            element.Loaded += (_, _) => { if (element.Opacity == 0 && !HasPicture(element)) Run(element, 0, ImageIn, delay: LateBy); };
        }));

    public static bool GetLate(UIElement element) => (bool)element.GetValue(LateProperty);
    public static void SetLate(UIElement element, bool value) => element.SetValue(LateProperty, value);

    public static readonly DependencyProperty SeenProperty = DependencyProperty.RegisterAttached(
        "Seen", typeof(bool), typeof(Fade), new PropertyMetadata(true, (d, e) =>
        {
            if (d is not FrameworkElement element) return;
            var opacity = e.NewValue is true ? 1 : 0;
            var time = _leaving ?? Hover;
            if (element.IsLoaded) To(element, opacity, time, opacity > 0 && GetAfter(element) ? time : default);
            else element.Opacity = opacity;
        }));

    public static bool GetSeen(UIElement element) => (bool)element.GetValue(SeenProperty);
    public static void SetSeen(UIElement element, bool value) => element.SetValue(SeenProperty, value);

    /// <summary>With <c>h:Fade.Seen</c>: comes in only when what was in its place has faded out.</summary>
    public static readonly DependencyProperty AfterProperty = DependencyProperty.RegisterAttached(
        "After", typeof(bool), typeof(Fade), new PropertyMetadata(false));

    public static bool GetAfter(UIElement element) => (bool)element.GetValue(AfterProperty);
    public static void SetAfter(UIElement element, bool value) => element.SetValue(AfterProperty, value);

    // How long the fades take that start right now, while the pointer leaves something
    private static TimeSpan? _leaving;

    /// <summary>
    /// For what changes when the pointer leaves a row or tile: the longer it was there, the softer the fade. Rows that the pointer
    /// only rushed past are back at once; fading out one after the other they would draw a trail behind it.
    /// </summary>
    /// <param name="stay">How long the pointer was there.</param>
    public static void Leave(TimeSpan stay, Action change)
    {
        _leaving = TimeSpan.FromTicks(Math.Clamp((stay - RushedPast).Ticks, 0, Hover.Ticks));
        try { change(); }
        finally { _leaving = null; }
    }

    // Below a picture that is there the symbol goes: it would shine through while the page with both of them fades
    private static void ShowStandIn(Image image, bool show)
    {
        if (image.Parent is not Panel panel) return;
        foreach (var symbol in panel.Children)
        {
            if (!GetLate(symbol)) continue;
            if (!show)
            {
                Stop(symbol);
                symbol.Opacity = 0;
            }
            else if (symbol.Opacity == 0) Run(symbol, 0, ImageIn, delay: LateBy);
        }
    }

    private static bool HasPicture(FrameworkElement symbol) =>
        symbol.Parent is Panel panel && panel.Children.OfType<Image>().Any(image => GetImage(image) && image.Opacity > 0 && IsThere(image));

    private static bool IsThere(Image image) => image.Source is not (null or BitmapImage { PixelWidth: 0 });

    private static void OnShownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        var shown = e.NewValue is true;
        // A row that is only being built has nothing to come from
        if (!element.IsLoaded)
        {
            Stop(element);
            element.Opacity = 1;
            element.Visibility = Ui.Visible(shown);
            return;
        }
        var from = element.Visibility == Visibility.Visible ? element.Opacity : 0;
        element.Visibility = Visibility.Visible;
        Run(element, from, _leaving ?? Hover, shown ? 1 : 0, () =>
        {
            if (GetShown(element)) return;
            element.Visibility = Visibility.Collapsed;
            element.Opacity = 1;
        });
    }

    private static void OnLoadingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true || d is not UIElement element) return;
        // Of a list only the entries: its head was there before
        In(element is ListViewBase { ItemsPanelRoot: { } entries } ? entries : element);
    }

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
        var last = image.Source;
        image.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) =>
        {
            if (GetKeepLast(image)) Keep(image, last);
            last = image.Source;
            Prepare(image, bare);
        });
        image.ImageOpened += (_, _) => Reveal(image, bare);
        Prepare(image, bare);
    }

    // The picture is on screen before ImageOpened comes: a new one has to be invisible from the start, or it flashes up
    // before it fades in. One that is loaded already shows at once.
    private static void Prepare(Image image, bool bare)
    {
        if (bare) GiveFillBack(image);
        Stop(image);
        var loaded = IsThere(image);
        image.Opacity = loaded ? 1 : 0;
        ShowStandIn(image, !loaded);
        if (loaded && bare) TakeFill(image);
    }

    private static void Reveal(Image image, bool bare)
    {
        // Comes again for a picture that is shown already, for example when its page is back on screen
        if (image.Opacity > 0 || image.GetValue(RunningProperty) is Storyboard) return;
        var source = image.Source;
        Run(image, 0, ImageIn, done: () =>
        {
            // Lists reuse their rows: by now the image may be waiting for the next picture
            if (image.Source != source) return;
            if (bare) TakeFill(image);
            ShowStandIn(image, false);
            DropLast(image);
        });
    }

    // ---------- The last picture stays until the next one is there ----------

    private static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(600);

    private static readonly DependencyProperty LastProperty = DependencyProperty.RegisterAttached(
        "Last", typeof(Image), typeof(Fade), new PropertyMetadata(null));

    private static void Keep(Image image, ImageSource? source)
    {
        // Two changes in a row: the picture that can be seen is the one below
        if (image.GetValue(LastProperty) is Image && image.Opacity < 1 && image.Source is not null) return;
        DropLast(image);
        if (source is null || image.Source is null || image.Opacity < 1 || !image.IsLoaded || image.Parent is not Panel panel) return;
        var last = new Image
        {
            Source = source,
            Stretch = image.Stretch,
            Margin = image.Margin,
            HorizontalAlignment = image.HorizontalAlignment,
            VerticalAlignment = image.VerticalAlignment,
        };
        image.SetValue(LastProperty, last);
        panel.Children.Insert(panel.Children.IndexOf(image), last);
        // But not for long: it is the cover of another song
        Run(last, 1, PageIn, 0, () => { if (ReferenceEquals(image.GetValue(LastProperty), last)) DropLast(image); }, LongestWait);
    }

    private static void DropLast(Image image)
    {
        if (image.GetValue(LastProperty) is not Image last) return;
        image.ClearValue(LastProperty);
        Stop(last);
        (last.Parent as Panel)?.Children.Remove(last);
    }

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

    /// <summary>Fades something in that has just been put on screen (a page instead of the Fluent slide).</summary>
    public static void In(UIElement element) => Run(element, 0, PageIn);

    /// <summary>Fades from the current opacity, so it can turn round halfway.</summary>
    /// <param name="delay">To let something else go first.</param>
    public static void To(UIElement element, double opacity, TimeSpan? duration = null, TimeSpan delay = default, Action? done = null) =>
        Run(element, element.Opacity, duration ?? PageIn, opacity, done, delay);

    /// <summary>From one opacity to another, whatever it has at the moment.</summary>
    public static void From(UIElement element, double from, double to, TimeSpan duration, Action? done = null) => Run(element, from, duration, to, done);

    // The fade that runs on an element; a new one takes its place
    private static readonly DependencyProperty RunningProperty = DependencyProperty.RegisterAttached(
        "Running", typeof(Storyboard), typeof(Fade), new PropertyMetadata(null));

    private static void Stop(UIElement element)
    {
        if (element.GetValue(RunningProperty) is not Storyboard running) return;
        element.ClearValue(RunningProperty);
        running.Stop();
    }

    /// <summary>Ends a fade that runs, for somebody who sets the opacity frame by frame.</summary>
    public static void Halt(UIElement element) => Stop(element);

    private static void Run(UIElement element, double from, TimeSpan duration, double to = 1, Action? done = null, TimeSpan delay = default)
    {
        Stop(element);
        element.Opacity = to; // what stays when the animation is over; until then it lies over this value
        if (!Motion.IsOn || duration + delay <= TimeSpan.Zero)
        {
            done?.Invoke();
            return;
        }
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        frames.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        if (delay > TimeSpan.Zero) frames.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = delay, Value = from });
        frames.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = delay + duration, Value = to });
        Storyboard.SetTarget(frames, element);
        Storyboard.SetTargetProperty(frames, "Opacity");
        var board = new Storyboard();
        board.Children.Add(frames);
        board.Completed += (_, _) =>
        {
            if (!ReferenceEquals(element.GetValue(RunningProperty), board)) return;
            element.ClearValue(RunningProperty);
            done?.Invoke();
        };
        element.SetValue(RunningProperty, board);
        board.Begin();
    }
}
