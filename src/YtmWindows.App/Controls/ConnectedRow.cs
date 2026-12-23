using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Buttons in one line that look like one long button (<see cref="Connected"/>). With enough room they share the line, so
/// it is filled; otherwise the row is longer than the line and the <see cref="ChipLine"/> around it scrolls.
/// </summary>
public sealed partial class ConnectedRow : Panel
{
    /// <summary>Width a button gets on top of its own: at most in a line with much room, and at least in one that scrolls.</summary>
    private const double MostExtra = 72, LeastScrollExtra = 8;

    /// <summary>A line that scrolls is faded out halfway this far from its end (arrow, gap, half of the <see cref="EdgeFade"/>).</summary>
    private const double Cut = 44 + 4 + 20;

    private readonly double _spacing = Designs.Get<double>("YtmChipSpacing");

    /// <summary>Visible width. The row itself is measured without a limit, because it may scroll.</summary>
    public double LineWidth
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateMeasure();
        }
    } = double.PositiveInfinity;

    private double Needed => Children.Sum(c => c.DesiredSize.Width) + _spacing * Math.Max(0, Children.Count - 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        var width = Needed;
        return new Size(width <= LineWidth ? width : width + ScrollExtra() * Children.Count, height);
    }

    /// <summary>
    /// Makes the buttons as wide as it takes to cut the line in the middle of one of them: a cut between two would look
    /// like the end.
    /// </summary>
    private double ScrollExtra()
    {
        double extra = LeastScrollExtra, left = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var width = Children[i].DesiredSize.Width;
            var cutHere = (LineWidth - Cut - left - width / 2) / (i + 0.5);
            if (cutHere < LeastScrollExtra) break;
            extra = cutHere;
            left += width + _spacing;
        }
        return extra;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var extra = Math.Clamp((finalSize.Width - Needed) / Math.Max(1, Children.Count), 0, MostExtra);
        double x = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var (child, width) = (Children[i], Children[i].DesiredSize.Width + extra);
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + _spacing;
            if (Connected.ButtonOf(child) is { } button) Connected.Shape(button, i == 0, i == Children.Count - 1, finalSize.Height / 2);
        }
        return finalSize;
    }
}
