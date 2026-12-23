using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace YtmWindows.App.Controls;

/// <summary>A wave as wide as the space it gets: the played part of the progress line. Asks for no width itself.</summary>
public sealed partial class WavyLine : Panel
{
    private const double Amplitude = 4, Length = 40, Step = 2;

    private readonly Polyline _line = new()
    {
        StrokeThickness = 5,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    private double _drawn = -1;

    public WavyLine() => Children.Add(_line);

    public Brush Stroke
    {
        get => _line.Stroke;
        set => _line.Stroke = value;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _line.Measure(availableSize);
        return new Size(0, 2 * Amplitude + _line.StrokeThickness);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Whole steps only: the position moves several times a second, mostly by less than that
        var width = Math.Floor(finalSize.Width / Step) * Step;
        if (width != _drawn)
        {
            _drawn = width;
            var points = new PointCollection();
            var middle = finalSize.Height / 2;
            for (var x = _line.StrokeThickness / 2; x <= width - _line.StrokeThickness / 2; x += Step)
                points.Add(new Point(x, middle + Amplitude * Math.Sin(x / Length * 2 * Math.PI)));
            _line.Points = points;
        }
        _line.Arrange(new Rect(new Point(), finalSize));
        return finalSize;
    }
}
