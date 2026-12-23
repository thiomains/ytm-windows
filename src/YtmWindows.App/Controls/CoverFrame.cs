using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace YtmWindows.App.Controls;

/// <summary>
/// Inside of a pane that fits its square cover, with title and names (its three children, in this order). The cover has
/// the same distance to the edges on the left, on top and on the right; the texts are below it. In a space that is much
/// wider than high the cover takes the height and the texts are beside it.
/// </summary>
/// <remarks>
/// The texts have the same room in every song. If the cover made way for a second line of the title, it would change its
/// size, and the pane next to it, from song to song.
/// </remarks>
public sealed partial class CoverFrame : Panel
{
    // With this much more room than usual a long title keeps the large font
    private const double RoomForLargeLines = 24;

    private string? _fittedText;
    private double _fittedWidth;
    private double _titleSize;
    private double _cover;
    private bool _band;

    /// <summary>Distance between the cover and the edges of the pane.</summary>
    public double Frame { get; set; }

    /// <summary>Height for title and names below the cover; more only if they do not fit (large text in Windows).</summary>
    public double TextHeight { get; set; }

    /// <summary>Font size of a title that needs two lines below the cover.</summary>
    public double LongTitleSize { get; set; }

    private TextBlock Title => (TextBlock)Children[1];
    private UIElement Names => Children[2];

    private double TextsHeight => Title.DesiredSize.Height + Names.DesiredSize.Height;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width, height = availableSize.Height;
        _band = width > 1.5 * height;
        if (_band)
        {
            _cover = Math.Max(0, height - 2 * Frame);
            MeasureTexts(Math.Max(0, width - _cover - 3 * Frame), shrink: false);
        }
        else
        {
            CoverAbove(TextHeight);
            if (TextsHeight > TextHeight) CoverAbove(Math.Ceiling(TextsHeight));
            width = _cover + 2 * Frame;
        }
        Children[0].Measure(new Size(_cover, _cover));
        return new Size(width, height);

        void CoverAbove(double texts)
        {
            _cover = Math.Max(0, Math.Floor(Math.Min(width - 2 * Frame, height - Frame - texts)));
            MeasureTexts(_cover, shrink: height - Frame - _cover < TextHeight + RoomForLargeLines);
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Children[0].Arrange(new Rect(Frame, Frame, _cover, _cover));
        // The texts are in the middle of the room they have
        var left = _band ? _cover + 2 * Frame : Frame;
        var above = _band ? 0 : _cover + Frame;
        var width = _band ? Math.Max(0, finalSize.Width - left - Frame) : _cover;
        var top = above + Math.Max(0, Math.Round((finalSize.Height - above - TextsHeight) / 2));
        Title.Arrange(new Rect(left, top, width, Title.DesiredSize.Height));
        Names.Arrange(new Rect(left, top + Title.DesiredSize.Height, width, Names.DesiredSize.Height));
        return finalSize;
    }

    private void MeasureTexts(double width, bool shrink)
    {
        FitTitle(shrink ? width : double.PositiveInfinity);
        Title.Measure(new Size(width, double.PositiveInfinity));
        Names.Measure(new Size(width, double.PositiveInfinity));
    }

    // Only for a new text or width: a font size that changes in every pass would ask for the next one
    private void FitTitle(double width)
    {
        if (Title.Text == _fittedText && width == _fittedWidth) return;
        _fittedText = Title.Text;
        _fittedWidth = width;
        if (_titleSize == 0) _titleSize = Title.FontSize;
        Title.FontSize = _titleSize;
        Title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (Title.DesiredSize.Width > width) Title.FontSize = LongTitleSize;
    }
}
