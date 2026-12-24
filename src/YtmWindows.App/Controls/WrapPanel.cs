using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>Ordnet Elemente nebeneinander an und bricht um, wenn die Zeile voll ist (z. B. Stimmungs-Chips).</summary>
public sealed partial class WrapPanel : Panel, IReflows
{
    public double HorizontalSpacing { get; set; } = Designs.Get<double>("YtmChipSpacing");
    public double VerticalSpacing { get; set; } = Designs.Get<double>("YtmChipSpacing");

    // While the page changes its width: a line that comes or goes opens and closes, and what changes the line fades over
    private Point[] _places = [], _placesFrom = [];
    private double _height, _heightFrom, _width, _widthTo;
    private bool _reflows;

    public WrapPanel() => Reflow.Follow(this, this);

    void IReflows.Begin(double grows)
    {
        if (_places.Length == 0) return;
        (_placesFrom, _heightFrom, _widthTo) = (_places, _height, _width + grows);
        _reflows = true;
        InvalidateMeasure();
    }

    void IReflows.Step()
    {
        InvalidateMeasure();
        InvalidateArrange();
    }

    void IReflows.End()
    {
        _reflows = false;
        foreach (var child in Children) child.Opacity = 1;
        InvalidateMeasure();
        InvalidateArrange();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        _width = availableSize.Width;
        var (places, size) = Break(_reflows ? _widthTo : _width);
        _places = places;
        _height = _reflows ? Math.Max(0, Reflow.Mix(_heightFrom, size.Height)) : size.Height;
        return new Size(Math.Min(size.Width, _width), _height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < Children.Count && i < _places.Length; i++)
        {
            var (child, place) = (Children[i], _places[i]);
            if (_reflows && i < _placesFrom.Length)
            {
                var moves = _placesFrom[i].Y != place.Y;
                child.Opacity = moves ? Math.Min(1, Math.Abs(2 * Reflow.Way - 1)) : 1;
                if (moves && Reflow.Way < 0.5) place = _placesFrom[i];
            }
            child.Arrange(new Rect(place, child.DesiredSize));
        }
        return finalSize;
    }

    private (Point[] Places, Size Size) Break(double room)
    {
        var places = new Point[Children.Count];
        double x = 0, y = 0, rowHeight = 0, width = 0;
        for (var i = 0; i < places.Length; i++)
        {
            var size = Children[i].DesiredSize;
            if (x > 0 && x + size.Width > room)
            {
                y += rowHeight + VerticalSpacing;
                x = rowHeight = 0;
            }
            places[i] = new Point(x, y);
            x += size.Width + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, size.Height);
            width = Math.Max(width, x - HorizontalSpacing);
        }
        return (places, new Size(width, y + rowHeight));
    }
}
