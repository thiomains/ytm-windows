using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Buttons in one line that look like one long button (<see cref="Connected"/>). With enough room they share the line, so
/// it is filled; otherwise the row is longer than the line and the <see cref="ChipLine"/> around it scrolls.
/// </summary>
public sealed partial class ConnectedRow : Panel, IReflows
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

    // While the page changes its width the buttons go from the width they have to the one they are going to have
    private double _extra, _extraFrom, _lineTo;
    private bool _reflows;

    public ConnectedRow() => Reflow.Follow(this, this);

    void IReflows.Begin(double grows)
    {
        if (!double.IsFinite(LineWidth) || Children.Count == 0) return;
        (_extraFrom, _lineTo) = (_extra, LineWidth + grows);
        _reflows = true;
        InvalidateMeasure();
    }

    void IReflows.Step() => InvalidateMeasure();

    void IReflows.End()
    {
        _reflows = false;
        InvalidateMeasure();
    }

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
        if (_reflows)
        {
            var extra = width <= _lineTo ? SharedExtra(_lineTo) : ScrollExtra(_lineTo);
            return new Size(width + Math.Max(0, Reflow.Mix(_extraFrom, extra)) * Children.Count, height);
        }
        return new Size(width <= LineWidth ? width : width + ScrollExtra(LineWidth) * Children.Count, height);
    }

    /// <summary>
    /// Makes the buttons as wide as it takes to cut the line in the middle of one of them: a cut between two would look
    /// like the end.
    /// </summary>
    private double ScrollExtra(double line)
    {
        double extra = LeastScrollExtra, left = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var width = Children[i].DesiredSize.Width;
            var cutHere = (line - Cut - left - width / 2) / (i + 0.5);
            if (cutHere < LeastScrollExtra) break;
            extra = cutHere;
            left += width + _spacing;
        }
        return extra;
    }

    /// <summary>What each button gets of the room that is left in a line.</summary>
    private double SharedExtra(double line) => Math.Clamp((line - Needed) / Math.Max(1, Children.Count), 0, MostExtra);

    protected override Size ArrangeOverride(Size finalSize)
    {
        // On the way the row is as wide as it asked for, and the line around it may be wider
        var extra = _extra = SharedExtra(_reflows ? DesiredSize.Width : finalSize.Width);
        double x = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var (child, width) = (Children[i], Children[i].DesiredSize.Width + extra);
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + _spacing;
            if (Connected.ButtonOf(child) is { } button) Connected.Shape(button, i == 0, i == Children.Count - 1);
        }
        return finalSize;
    }
}
