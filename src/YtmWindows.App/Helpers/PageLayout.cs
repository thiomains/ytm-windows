using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Shared content width of all pages, as on music.youtube.com: the content is centred and at most
/// <see cref="MaxWidth"/> wide, with a side margin that grows with the window. The margin goes into the
/// element's padding, so scroll bars stay at the window edge. Set <c>h:PageLayout.Centered="True"</c> on the
/// scrolling content (StackPanel inside a ScrollViewer, or a ListView/GridView); top and bottom padding stay.
/// </summary>
public static class PageLayout
{
    public const double MaxWidth = 1480;

    /// <summary>Tiles, shelf heads and page titles sit this far in from the content edge (the tiles' margin).</summary>
    public const double ItemInset = 6;
    private const double WideMargin = 48, NarrowMargin = 24, WideFrom = 1100;

    public static readonly DependencyProperty CenteredProperty = DependencyProperty.RegisterAttached(
        "Centered", typeof(bool), typeof(PageLayout), new PropertyMetadata(false, OnCenteredChanged));

    public static bool GetCentered(FrameworkElement element) => (bool)element.GetValue(CenteredProperty);
    public static void SetCentered(FrameworkElement element, bool value) => element.SetValue(CenteredProperty, value);

    /// <summary>Side margin for a page of the given width.</summary>
    public static double SideMargin(double width)
    {
        var margin = width >= WideFrom ? WideMargin : NarrowMargin;
        return Math.Max(margin, (width - MaxWidth) / 2);
    }

    /// <summary>The same, but without the jump at <see cref="WideFrom"/> while the page is changing its width.</summary>
    public static double MarginNow(double width) => Reflow.IsOn ? Reflow.Margin : SideMargin(width);

    private static void OnCenteredChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.SizeChanged -= OnSizeChanged;
        if (e.NewValue is not true) return;
        element.SizeChanged += OnSizeChanged;
        Reflow.Follow(element, new Centred(element));
        Apply(element, element.ActualWidth);
    }

    // Sets the margin before the layout of a frame; from SizeChanged alone every frame would need a second one
    private sealed class Centred(FrameworkElement element) : IReflows
    {
        public void Begin(double grows) { }
        public void Step() => Pad(element, Reflow.Margin);
        public void End() => Pad(element, SideMargin(Reflow.To));
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.PreviousSize.Width != e.NewSize.Width) Apply((FrameworkElement)sender, e.NewSize.Width);
    }

    private static void Apply(FrameworkElement element, double width)
    {
        if (width > 0) Pad(element, MarginNow(width));
    }

    private static void Pad(FrameworkElement element, double side)
    {
        switch (element)
        {
            case Control control:
                control.Padding = With(control.Padding, side);
                break;
            case StackPanel panel:
                panel.Padding = With(panel.Padding, side);
                break;
            case Grid grid:
                grid.Padding = With(grid.Padding, side);
                break;
        }
    }

    private static Thickness With(Thickness padding, double side) => new(side, padding.Top, side, padding.Bottom);
}
