using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace YtmWindows.App.Helpers;

/// <summary>
/// A part of the page that has another layout at another width: other lines, another number of covers. While the page changes its
/// width it goes from the one it has to the one it is going to have.
/// </summary>
public interface IReflows
{
    /// <summary>Remembers how it looks at the moment, which may be halfway.</summary>
    /// <param name="grows">By how much its room gets wider until the end; negative if it gets narrower.</param>
    void Begin(double grows);

    /// <summary><see cref="Reflow.Way"/> has changed; called before the layout of the new width.</summary>
    void Step();

    void End();
}

/// <summary>
/// Side bar and queue take room from the page or give it back, and the page gets wider or narrower with them, frame by frame. Most
/// of it simply follows. What would jump at a certain width is an <see cref="IReflows"/>, so that nothing changes its size or place
/// from one frame to the next, neither at the beginning nor on the way.
/// </summary>
public static class Reflow
{
    private static readonly List<(FrameworkElement Element, IReflows Part)> Loaded = [];
    private static readonly List<IReflows> Moving = [];
    private static double _marginFrom, _marginTo;
    private static FrameworkElement? _page;

    public static bool IsOn { get; private set; }

    /// <summary>Width of the page at the beginning, at the end and in this frame.</summary>
    public static double From { get; private set; }
    public static double To { get; private set; }
    public static double Width { get; private set; }

    /// <summary>0 at the beginning, 1 at the end; a little more where the design lets things swing.</summary>
    public static double Way => (Width - From) / (To - From);

    public static double Mix(double from, double to) => from + (to - from) * Way;

    /// <summary>Side margin of the page on the way, see <see cref="PageLayout.MarginNow"/>.</summary>
    internal static double Margin => Mix(_marginFrom, _marginTo);

    /// <summary>Takes part whenever the element is on a page whose width changes.</summary>
    public static void Follow(FrameworkElement element, IReflows part)
    {
        element.Loaded += (_, _) =>
        {
            Loaded.RemoveAll(p => p.Part == part); // Loaded can come twice without an Unloaded between
            Loaded.Add((element, part));
            // On a page that was opened on the way: it has nothing to come from, but it has to know when it is over
            if (IsOn && !Moving.Contains(part) && _page is not null && IsIn(element, _page)) Moving.Add(part);
        };
        element.Unloaded += (_, _) =>
        {
            Loaded.RemoveAll(p => p.Part == part);
            if (Moving.Remove(part)) part.End();
        };
    }

    /// <summary>Starts from the layout of this moment, also while another change is still on its way.</summary>
    public static void Begin(FrameworkElement page, double from, double to)
    {
        if (Math.Abs(to - from) < 1)
        {
            End();
            return;
        }
        _page = page;
        var margin = PageLayout.MarginNow(from);
        (_marginFrom, _marginTo) = (margin, PageLayout.SideMargin(to));
        (From, To, Width) = (from, to, from);
        IsOn = true;
        var grows = to - 2 * _marginTo - (from - 2 * _marginFrom);
        var parts = Loaded.Where(p => IsIn(p.Element, page)).Select(p => p.Part).ToList();
        foreach (var gone in Moving.Except(parts)) gone.End();
        Moving.Clear();
        Moving.AddRange(parts);
        foreach (var part in parts) part.Begin(grows);
    }

    public static void Step(double width)
    {
        if (!IsOn) return;
        Width = width;
        foreach (var part in Moving.ToList()) part.Step();
    }

    public static void End()
    {
        if (!IsOn) return;
        IsOn = false;
        var parts = Moving.ToList();
        Moving.Clear();
        foreach (var part in parts) part.End();
    }

    // What stands above may get lower on the way
    private const double Near = 100;

    /// <summary>Whether the element is above (-1) or below (1) what the page shows, or can be seen (0).</summary>
    public static int Side(FrameworkElement element)
    {
        if (_page is null) return 0;
        var top = element.TransformToVisual(_page).TransformPoint(default).Y;
        return top > _page.ActualHeight + Near ? 1 : top + element.ActualHeight < -Near ? -1 : 0;
    }

    private static bool IsIn(DependencyObject? element, FrameworkElement page)
    {
        while (element is not null && element != page) element = VisualTreeHelper.GetParent(element);
        return element is not null;
    }

    // ---------- Tiles in lines ----------

    public static readonly DependencyProperty TilesProperty = DependencyProperty.RegisterAttached(
        "Tiles", typeof(bool), typeof(Reflow), new PropertyMetadata(false, OnTilesChanged));

    public static bool GetTiles(GridView element) => (bool)element.GetValue(TilesProperty);

    /// <summary>For a grid whose tiles break into lines: they go to their new places instead of jumping there.</summary>
    public static void SetTiles(GridView element, bool value) => element.SetValue(TilesProperty, value);

    private static void OnTilesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GridView grid && e.NewValue is true) Follow(grid, new TileLines(grid));
    }

    /// <summary>
    /// The lines break for the width of the end from the first frame on, with a margin that makes up for the difference, and every
    /// tile starts where it was. So the grid is laid out only once. What stays in its line glides; what changes it would fly across
    /// the others, so it fades over instead.
    /// </summary>
    private sealed class TileLines(GridView grid) : IReflows
    {
        private readonly List<(UIElement Tile, TranslateTransform Move, double X, double Y)> _ways = [];
        private double _grows, _height, _heightTo;
        private bool _on;

        // A grid that does not scroll itself has things below it, which must not jump either
        private bool HasBelow => ScrollViewer.GetVerticalScrollMode(grid) == ScrollMode.Disabled;

        public void Begin(double grows)
        {
            if (grid.ItemsPanelRoot is not ItemsWrapGrid { ActualWidth: > 0 } panel || !_on && Side(grid) != 0) return;
            _on = true;
            var before = new Dictionary<UIElement, Windows.Foundation.Point>();
            foreach (var tile in panel.Children) before[tile] = Place(tile);
            _height = grid.ActualHeight;
            Rest();
            _grows = grows;
            grid.Height = double.NaN;
            panel.Margin = new Thickness(0, 0, -grows, 0);
            grid.UpdateLayout();
            _heightTo = grid.ActualHeight;
            var far = Math.Max(_height, _heightTo);
            foreach (var tile in panel.Children)
            {
                if (!before.TryGetValue(tile, out var from)) continue;
                var to = Place(tile);
                double x = from.X - to.X, y = from.Y - to.Y;
                if (Math.Abs(x) < 0.5 && Math.Abs(y) < 0.5) continue;
                // Out of sight all the way
                if (Math.Max(from.Y, to.Y) + tile.ActualSize.Y < 0 || !HasBelow && Math.Min(from.Y, to.Y) > far) continue;
                if (tile.RenderTransform is not TranslateTransform move) tile.RenderTransform = move = new TranslateTransform();
                _ways.Add((tile, move, x, y));
            }
            Step();
        }

        private Windows.Foundation.Point Place(UIElement tile) => tile.TransformToVisual(grid).TransformPoint(default);

        public void Step()
        {
            if (!_on || grid.ItemsPanelRoot is not { } panel) return;
            var left = 1 - Way;
            panel.Margin = new Thickness(0, 0, -_grows * left, 0);
            foreach (var (tile, move, x, y) in _ways)
            {
                var changesLine = Math.Abs(y) > tile.ActualSize.Y / 2;
                var share = !changesLine ? left : Way < 0.5 ? 1 : 0;
                (move.X, move.Y) = (x * share, y * share);
                if (changesLine) tile.Opacity = Math.Min(1, Math.Abs(1 - 2 * Way));
            }
            if (HasBelow && _height != _heightTo) grid.Height = Math.Max(0, Mix(_height, _heightTo));
        }

        public void End()
        {
            if (!_on) return;
            _on = false;
            Rest();
            if (grid.ItemsPanelRoot is { } panel) panel.Margin = default;
            if (HasBelow) grid.Height = double.NaN;
        }

        private void Rest()
        {
            foreach (var (tile, move, _, _) in _ways)
            {
                move.X = move.Y = 0;
                tile.Opacity = 1;
            }
            _ways.Clear();
        }
    }
}
