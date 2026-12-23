using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace YtmWindows.App.Helpers;

/// <summary>
/// <c>h:PlayingRow.IsPlaying</c> on the root of a row template fills the whole list row while its song plays, in designs
/// with <c>YtmFillPlayingRow</c>. The list item
/// around the template has corners of its own, which bindings cannot reach.
/// </summary>
public static class PlayingRow
{
    private const double InsetX = 4, InsetY = 2;

    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.RegisterAttached(
        "IsPlaying", typeof(bool), typeof(PlayingRow), new PropertyMetadata(false, OnChanged));

    public static bool GetIsPlaying(FrameworkElement row) => (bool)row.GetValue(IsPlayingProperty);
    public static void SetIsPlaying(FrameworkElement row, bool value) => row.SetValue(IsPlayingProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement row || !Designs.Get<bool>("YtmFillPlayingRow")) return;
        // Also before Loaded: a recycled row can change while it is not loaded, and its Loaded event may never come
        Show(row);
        row.Loaded -= OnLoaded;
        row.Loaded += OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Show((FrameworkElement)sender);

    private static void Show(FrameworkElement row)
    {
        DependencyObject? parent = row;
        while (parent is not (null or ListViewItem)) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not ListViewItem item) return;
        var playing = GetIsPlaying(row);
        // The list item keeps the fill it was made with, so the content, which covers it, takes the colour
        if (Ui.FindDescendant<ListViewItemPresenter>(item) is not { } presenter) return;
        var radius = playing ? new CornerRadius(item.ActualHeight / 2) : Designs.Get<CornerRadius>("YtmRowRadius");
        presenter.CornerRadius = radius;
        if (row is not Grid grid) return;
        grid.CornerRadius = radius;
        // The list draws the fill of a row a little inside the row; the colour keeps to the same edges
        var padding = Designs.Get<Thickness>("YtmRowPadding");
        grid.Margin = playing ? new Thickness(InsetX, InsetY, InsetX, InsetY) : default;
        grid.Padding = playing ? new Thickness(padding.Left - InsetX, 0, padding.Right - InsetX, 0) : padding;
        grid.Background = Ui.AppBrush(playing ? "YtmContainerBrush" : "TransparentBrush");
    }
}
