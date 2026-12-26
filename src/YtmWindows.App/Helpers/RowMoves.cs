using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Rows of a list whose order changes from elsewhere (the phone, a menu, shuffle) glide to their new places instead of jumping
/// there. A row that somebody has moved goes above the others, lifted off them by a fill, and they make room. When many change
/// places at once they would fly across each other, so all fade in where they belong now, like tiles that change their line
/// (<see cref="Reflow"/>).
/// </summary>
public static class RowMoves
{
    /// <summary>More rows than this do not pass the others, they fade.</summary>
    private const int Few = 3;

    /// <param name="change">Changes the items of the list.</param>
    public static void Show(ListView list, Action change)
    {
        if (!Motion.IsOn || !list.IsLoaded || list.ActualHeight <= 0 || list.ItemsPanelRoot is not ItemsStackPanel panel)
        {
            change();
            return;
        }

        var before = Places(list);
        var old = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var item in list.Items) old.TryAdd(item, old.Count);

        // Those of the list itself only know rows that come and go. They stay for dragging
        var transitions = list.ItemContainerTransitions;
        list.ItemContainerTransitions = new TransitionCollection();
        change();
        var items = list.Items.ToList();
        var same = items.Count == old.Count && items.Select((item, i) => old.TryGetValue(item, out var at) && at == i).All(x => x);
        if (!same) list.UpdateLayout();
        list.ItemContainerTransitions = transitions;
        if (same || before.Count == 0 || !items.Exists(old.ContainsKey)) return; // nothing happened, or it is another list

        var moved = ListSync.Moved(items.Where(old.ContainsKey).Select(item => old[item]).ToArray());
        var height = list.ActualHeight;
        var (known, place) = before.First();
        foreach (var (item, now) in Places(list))
        {
            var row = now.Row;
            if (!old.TryGetValue(item, out var index))
            {
                Rest(row);
                if (IsSeen(now.Y)) Fade.In(row);
                continue;
            }
            // A row that was out of sight comes from the edge
            var from = Math.Clamp(before.TryGetValue(item, out var was) ? was.Y + was.Offset : place.Y + (index - old[known]) * row.ActualHeight,
                -row.ActualHeight, height);
            if (was.Row is not null && ReferenceEquals(was.Row, row) && Math.Abs(was.Y - now.Y) < 0.5) continue; // or still on its way there
            var passes = moved.Contains(index);
            Canvas.SetZIndex(row, passes ? 1 : 0);
            if (!IsSeen(now.Y)) Rest(row); // the list does not draw it on the way out; the others close the gap
            else if (moved.Count > Few)
            {
                Rest(row);
                Fade.In(row);
            }
            else
            {
                Motion.Start(MoveOf(row), nameof(TranslateTransform.Y), from - now.Y, 0);
                if (passes) Lift(row);
            }
        }

        bool IsSeen(double y) => y > -place.Row.ActualHeight && y < height;
    }

    /// <summary>A fill below a row on its way, or its text would lie on that of the others.</summary>
    private static void Lift(ListViewItem row)
    {
        if (row.ContentTemplateRoot is not Grid content) return;
        var fill = new SolidColorBrush(((SolidColorBrush)Ui.AppBrush("YtmSurfaceBrush")).Color);
        content.CornerRadius = Designs.Get<CornerRadius>("YtmRowRadius");
        content.Background = fill;
        var fades = new DoubleAnimation
        {
            From = 1,
            To = 0,
            BeginTime = TimeSpan.FromMilliseconds(250),
            Duration = TimeSpan.FromMilliseconds(200),
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(fades, fill);
        Storyboard.SetTargetProperty(fades, nameof(Brush.Opacity));
        var board = new Storyboard { Children = { fades } };
        board.Completed += (_, _) => { if (content.Background == fill) content.Background = Ui.AppBrush("TransparentBrush"); };
        board.Begin();
    }

    /// <summary>For a row that is about to show something else.</summary>
    public static void Rest(UIElement row)
    {
        if (Motion.Offset(row.RenderTransform, nameof(TranslateTransform.Y)) != 0) Motion.Start(row.RenderTransform, nameof(TranslateTransform.Y), 0, 0);
    }

    private static TranslateTransform MoveOf(UIElement row)
    {
        if (row.RenderTransform is not TranslateTransform move) row.RenderTransform = move = new TranslateTransform();
        return move;
    }

    /// <summary>The rows that exist, with their place in the list and how far away from it they are on the way there.</summary>
    private static Dictionary<object, (ListViewItem Row, double Y, double Offset)> Places(ListView list)
    {
        var places = new Dictionary<object, (ListViewItem, double, double)>(ReferenceEqualityComparer.Instance);
        var panel = (Panel)list.ItemsPanelRoot;
        var top = panel.TransformToVisual(list).TransformPoint(default).Y;
        foreach (var child in panel.Children)
            if (child is ListViewItem row && list.ItemFromContainer(row) is { } item)
                places[item] = (row, top + row.ActualOffset.Y, Motion.Offset(row.RenderTransform, nameof(TranslateTransform.Y)));
        return places;
    }
}
