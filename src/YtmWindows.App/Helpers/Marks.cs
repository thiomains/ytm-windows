using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace YtmWindows.App.Helpers;

/// <summary>
/// How the mark of what is chosen gets from one place to the next, for the templates of buttons and tabs:
/// <c>h:Marks.Fill</c> on the border behind a button blends to a new fill instead of changing it at once, with
/// <c>h:Marks.Grows="True"</c> it opens from the middle, as the places of the navigation rail of Material 3 do;
/// <c>h:Marks.Slides="True"</c> on the mark of a tab lets it come from the tab that was chosen before,
/// <c>h:Marks.Chosen</c> lets it fade in and out in its place.
/// </summary>
/// <remarks>
/// No BrushTransition: it does not follow brushes whose colour changes (<see cref="LivePalette"/>).
/// </remarks>
public static class Marks
{
    private static readonly TimeSpan Blend = TimeSpan.FromMilliseconds(120);

    // ---------- Fill of a button ----------

    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(Brush), typeof(Marks), new PropertyMetadata(null, OnFillChanged));

    public static Brush? GetFill(Border border) => (Brush?)border.GetValue(FillProperty);
    public static void SetFill(Border border, Brush? value) => border.SetValue(FillProperty, value);

    public static readonly DependencyProperty GrowsProperty = DependencyProperty.RegisterAttached(
        "Grows", typeof(bool), typeof(Marks), new PropertyMetadata(false));

    public static bool GetGrows(Border border) => (bool)border.GetValue(GrowsProperty);
    public static void SetGrows(Border border, bool value) => border.SetValue(GrowsProperty, value);

    private static readonly DependencyProperty GrowthProperty = DependencyProperty.RegisterAttached(
        "Growth", typeof(LayoutMove), typeof(Marks), new PropertyMetadata(null));

    private static void OnFillChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border) return;
        var (last, next) = (e.OldValue as Brush, e.NewValue as Brush);
        border.Background = next;
        if (!Motion.IsOn || !border.IsLoaded || last is null || next is null || border.Parent is not Grid panel) return;
        if (IsClear(last))
        {
            Fade.From(border, 0, 1, Blend);
            if (GetGrows(border)) Grow(border);
            return;
        }
        // The old fill goes away on top of the new one, so that nothing below shows through on the way
        var old = new Border { Background = last };
        panel.Children.Insert(panel.Children.IndexOf(border) + 1, old);
        Fade.From(old, 1, 0, Blend, () => panel.Children.Remove(old));
    }

    private static bool IsClear(Brush brush) => brush is SolidColorBrush { Color.A: 0 };

    private static void Grow(Border border)
    {
        if (border.GetValue(GrowthProperty) is not LayoutMove growth)
        {
            growth = new LayoutMove(1, open =>
            {
                var side = Math.Max(0, border.Parent is FrameworkElement room ? room.ActualWidth * (1 - open) / 2 : 0);
                border.Margin = new Thickness(side, 0, side, 0);
            });
            border.SetValue(GrowthProperty, growth);
        }
        // Its ends stay round on the way
        if (VisualTreeHelper.GetParent(border.Parent) is Control button) border.CornerRadius = button.CornerRadius;
        growth.Set(0.4);
        growth.Go(1);
    }

    // ---------- Mark of a tab ----------

    /// <summary>For a template: the element shows while its button is on. The value is <c>IsChecked</c>.</summary>
    public static readonly DependencyProperty ChosenProperty = DependencyProperty.RegisterAttached(
        "Chosen", typeof(object), typeof(Marks), new PropertyMetadata(null, (d, e) => Fade.SetSeen((UIElement)d, e.NewValue is true)));

    public static object? GetChosen(FrameworkElement mark) => mark.GetValue(ChosenProperty);
    public static void SetChosen(FrameworkElement mark, object? value) => mark.SetValue(ChosenProperty, value);

    public static readonly DependencyProperty SlidesProperty = DependencyProperty.RegisterAttached(
        "Slides", typeof(bool), typeof(Marks), new PropertyMetadata(false, OnSlidesChanged));

    public static bool GetSlides(FrameworkElement mark) => (bool)mark.GetValue(SlidesProperty);
    public static void SetSlides(FrameworkElement mark, bool value) => mark.SetValue(SlidesProperty, value);

    /// <summary>On the panel of the tabs: the mark that can be seen.</summary>
    private static readonly DependencyProperty LastProperty = DependencyProperty.RegisterAttached(
        "Last", typeof(FrameworkElement), typeof(Marks), new PropertyMetadata(null));

    private static void OnSlidesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement mark || e.NewValue is not true) return;
        RadioButton? tab = null;
        mark.Loaded += (_, _) =>
        {
            if (tab is not null) return;
            DependencyObject? above = mark;
            while (above is not (null or RadioButton)) above = VisualTreeHelper.GetParent(above);
            tab = above as RadioButton;
            if (tab is null) return;
            tab.Checked += (_, _) => Slide(tab, mark);
            if (tab.IsChecked == true) VisualTreeHelper.GetParent(tab)?.SetValue(LastProperty, mark);
        };
    }

    private static void Slide(RadioButton tab, FrameworkElement mark)
    {
        if (VisualTreeHelper.GetParent(tab) is not Panel tabs) return;
        var last = tabs.GetValue(LastProperty) as FrameworkElement;
        tabs.SetValue(LastProperty, mark);
        if (last is null || last == mark || !Motion.IsOn || !last.IsLoaded || mark.ActualWidth <= 0) return;
        // From wherever the last one is, also when that is still on its way
        var from = last.TransformToVisual((UIElement)mark.Parent).TransformBounds(new(0, 0, last.ActualWidth, last.ActualHeight));
        if (mark.RenderTransform is not CompositeTransform move) mark.RenderTransform = move = new CompositeTransform();
        new SlideMove(move, nameof(move.TranslateX)).Go(from.X, 0);
        new SlideMove(move, nameof(move.ScaleX)).Go(from.Width / mark.ActualWidth, 1, rest: 0.002);
    }
}
