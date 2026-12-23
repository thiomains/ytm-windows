using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>Ordnet Elemente nebeneinander an und bricht um, wenn die Zeile voll ist (z. B. Stimmungs-Chips).</summary>
public sealed partial class WrapPanel : Panel
{
    /// <summary>Connected buttons (see <see cref="Connected"/>) fill the line, as one long button.</summary>
    private readonly bool _connected = Connected.IsOn;

    public double HorizontalSpacing { get; set; } = Designs.Get<double>("YtmChipSpacing");
    public double VerticalSpacing { get; set; } = Designs.Get<double>("YtmChipSpacing");

    protected override Size MeasureOverride(Size availableSize)
    {
        double x = 0, y = 0, rowHeight = 0, width = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > availableSize.Width)
            {
                y += rowHeight + VerticalSpacing;
                x = rowHeight = 0;
            }
            x += size.Width + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, size.Height);
            width = Math.Max(width, x - HorizontalSpacing);
        }
        return new Size(width, y + rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_connected) return ArrangeConnected(finalSize);
        double x = 0, y = 0, rowHeight = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > finalSize.Width)
            {
                y += rowHeight + VerticalSpacing;
                x = rowHeight = 0;
            }
            child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }
        return finalSize;
    }

    private Size ArrangeConnected(Size finalSize)
    {
        double y = 0;
        for (var start = 0; start < Children.Count;)
        {
            double used = 0;
            var end = start;
            while (end < Children.Count && (end == start || used + Children[end].DesiredSize.Width <= finalSize.Width))
                used += Children[end++].DesiredSize.Width + HorizontalSpacing;
            // Every button gets the same share of the rest; a short last line stays short
            var more = Math.Min((finalSize.Width - used + HorizontalSpacing) / (end - start), 48);
            double x = 0, height = 0;
            for (var i = start; i < end; i++)
            {
                var size = Children[i].DesiredSize;
                Children[i].Arrange(new Rect(x, y, Math.Max(0, size.Width + more), size.Height));
                x += size.Width + more + HorizontalSpacing;
                height = Math.Max(height, size.Height);
                if (Connected.ButtonOf(Children[i]) is { } button) Connected.Shape(button, i == start, i == end - 1, size.Height / 2);
            }
            y += height + VerticalSpacing;
            start = end;
        }
        return finalSize;
    }
}
