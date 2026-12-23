using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// The player page: first child is the cover with its texts, second one queue and lyrics. Either queue and lyrics get a
/// share of the width and the cover the rest, or (share 0) the cover is as large as the height allows and they get the
/// rest. A panel and no grid, so that the cover decides in the same layout pass and no column is changed afterwards.
/// </summary>
public sealed partial class NowPlayingPanel : Panel
{
    // Queue and lyrics stay readable
    private const double SmallestRest = 392;

    // How much higher than wide the room for a cover and its texts is
    private const double BelowCover = 100;

    private readonly double _share = Designs.Get<double>("YtmNowPanelShare");
    private readonly double _gap = Designs.Get<Thickness>("YtmPageMargin").Left;
    private Rect _cover, _rest;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width, height = availableSize.Height;
        if (_share > 0)
        {
            // A third of large windows, so that lyrics get room
            var right = Math.Clamp(Math.Round(width * _share), 420, 680);
            Split(Math.Max(0, width - right));
            Children[0].Measure(new Size(_cover.Width, height));
        }
        else if (height > 620 && height * 0.85 > width - SmallestRest + BelowCover)
        {
            // Narrow for its height (half a screen): there would be a hole below the cover, so it goes above the queue
            var band = Math.Round(Math.Min(height * 0.38, width * 0.48));
            _cover = new Rect(0, 0, width, band);
            _rest = new Rect(_gap, band, Math.Max(0, width - _gap), height - band);
            Children[0].Measure(new Size(width, band));
        }
        else
        {
            // No wider than high: more would mean a band to the cover (CoverFrame)
            Children[0].Measure(new Size(Math.Max(0, Math.Min(width - SmallestRest, height)), height));
            Split(Children[0].DesiredSize.Width);
        }
        Children[1].Measure(new Size(_rest.Width, _rest.Height));
        return availableSize;

        void Split(double left)
        {
            _cover = new Rect(0, 0, left, height);
            _rest = new Rect(left, 0, Math.Max(0, width - left), height);
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Children[0].Arrange(_cover);
        Children[1].Arrange(_rest);
        return finalSize;
    }
}
