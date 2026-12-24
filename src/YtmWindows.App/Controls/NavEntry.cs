using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Content of an entry of the side bar: a symbol and its name, beside each other in the wide side bar and below each other in
/// the narrow strip. <see cref="Open"/>, from 0 (strip) to 1, takes the symbol from one place to the other, while the
/// name goes out on the first half of the way and comes back in its other size on the second one, as in the navigation rail
/// of Material 3.
/// </summary>
public sealed partial class NavEntry : Panel
{
    private const double StripTop = 14, StripGap = 6, StripBottom = 12, StripFontSize = 10;

    private readonly double _gap = Designs.Get<double>("YtmNavSpacing");
    private readonly double _fontSize = Designs.Get<double>("YtmNavFontSize");
    private readonly double _left = Designs.Get<Thickness>("YtmNavPadding").Left;
    private double _open = 1;

    public IconElement Icon => (IconElement)Children[0];
    public TextBlock Text => (TextBlock)Children[1];

    /// <summary>Height of the entry in the wide side bar; in the strip it is as high as its content.</summary>
    public double WideHeight { get; set; }

    /// <summary>Width of the entry in the strip. The symbol starts from its place there, also while the entry gets wider.</summary>
    public double StripWidth { get; set; }

    /// <summary>1 in the wide side bar, 0 in the narrow strip.</summary>
    public double Open
    {
        get => _open;
        set
        {
            if (_open == value) return;
            _open = value;
            Text.FontSize = value < 0.5 ? StripFontSize : _fontSize;
            Text.Opacity = Seen(value);
            InvalidateMeasure();
        }
    }

    /// <summary>Opacity of what changes its form halfway: gone in the middle, there at both ends.</summary>
    public static double Seen(double open) => Math.Clamp(4 * (open - 0.5) * (open - 0.5), 0, 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        var room = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Icon.Measure(room);
        Text.Measure(_open < 0.5 ? room : new Size(Math.Max(0, availableSize.Width - TextLeft), double.PositiveInfinity));
        var strip = StripTop + Icon.DesiredSize.Height + StripGap + Text.DesiredSize.Height + StripBottom;
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, Between(Math.Max(strip, WideHeight), WideHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (icon, text) = (Icon.DesiredSize, Text.DesiredSize);
        Icon.Arrange(new Rect(new Point(
            Between((StripWidth - icon.Width) / 2, _left),
            Between(StripTop, (finalSize.Height - icon.Height) / 2)), icon));
        var place = _open < 0.5
            ? new Point((StripWidth - text.Width) / 2, finalSize.Height - StripBottom - text.Height)
            : new Point(TextLeft, (finalSize.Height - Math.Max(icon.Height, text.Height)) / 2);
        Text.Arrange(new Rect(place, text));
        return finalSize;
    }

    private double TextLeft => _left + Icon.DesiredSize.Width + _gap;

    private double Between(double strip, double wide) => strip + (wide - strip) * _open;
}
