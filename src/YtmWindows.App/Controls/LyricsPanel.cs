using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.Core;

namespace YtmWindows.App.Controls;

/// <summary>
/// Lines of lyrics below each other, each in the middle of its place at rest (<see cref="LyricsRows"/>). Every line is laid out in
/// the size it is sung in; <see cref="LyricsView"/> makes the others smaller and moves them with transforms.
/// </summary>
public sealed partial class LyricsPanel : Panel
{
    private LyricsRows.Spacing _spacing;

    public LyricsRows.Spacing Spacing
    {
        get => _spacing;
        set
        {
            if (_spacing == value) return;
            _spacing = value;
            InvalidateMeasure();
        }
    }

    /// <summary>The places, known after the layout.</summary>
    public LyricsRows Rows { get; private set; } = new([], default);

    /// <summary>Marks a child as an instrumental part, whose height comes from <see cref="Spacing"/>.</summary>
    public const string Break = "break";

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        Rows = new(Children.Select(child => ((FrameworkElement)child).Tag is Break ? (double?)null : child.DesiredSize.Height), _spacing);
        return new Size(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, Rows.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < Children.Count; i++)
        {
            // A line of several rows may be higher than its place, because it is smaller there
            var height = Math.Max(Children[i].DesiredSize.Height, Rows.RestHeight(i));
            Children[i].Arrange(new Rect(0, Rows.RestCenter(i) - height / 2, finalSize.Width, height));
        }
        return finalSize;
    }
}
