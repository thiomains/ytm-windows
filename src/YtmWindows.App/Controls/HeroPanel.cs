using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace YtmWindows.App.Controls;

/// <summary>
/// One row of square covers of the same size that fills the width. What is left over shows a piece of the next cover, so there
/// is one narrow cover at most, on the side where the row goes on: right, and left once the end is reached. The template of
/// the entries calls its picture <c>Cover</c>; the panel sets the height of that, so that nothing of a cover is cut off.
/// </summary>
public sealed partial class HeroPanel : Panel, Helpers.IReflows
{
    private readonly double _gap = Helpers.Designs.Get<double>("YtmHeroGap");
    private const double Usual = 220, Smallest = 190, Largest = 250;

    /// <summary>The piece of the next cover: enough to recognize it, but clearly narrower than a whole one.</summary>
    private const double NarrowestPiece = 56, WidestPiece = 130;

    public static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(HeroPanel), new PropertyMetadata(0.0, (d, _) => ((HeroPanel)d).InvalidateMeasure()));

    private int _full = 1; // number of covers in full size
    private double _cover = Usual, _piece;
    private readonly Helpers.LayoutMove _move;
    private int _target, _count = -1;

    public HeroPanel()
    {
        // It answers a click, so it is quick at once, and another click takes it on from where it is
        _move = new Helpers.LayoutMove(0, offset => Offset = offset, spring: (from, to) => Helpers.Motion.Way(from, to, swings: false));
        Unloaded += (_, _) => _move.Set(_target);
        Helpers.Reflow.Follow(this, this);
    }

    // ---------- While the page changes its width ----------

    // Each cover goes from the width it has to the one it is going to have, so none of them jumps when another number has room
    private double[] _widths = [], _gaps = []; // of the last layout
    private double[] _widthsFrom = [], _gapsFrom = [];
    private double _coverNow = Usual, _coverFrom, _below, _width, _widthTo;
    private bool _reflows;

    void Helpers.IReflows.Begin(double grows)
    {
        if (_widths.Length == 0) return;
        // Turned round halfway the end is where it came from, whatever width it has at the moment
        (_widthsFrom, _gapsFrom, _coverFrom, _widthTo) = (_widths, _gaps, _coverNow, _width + grows);
        _reflows = true;
        InvalidateMeasure();
    }

    void Helpers.IReflows.Step() => InvalidateMeasure();

    void Helpers.IReflows.End()
    {
        _reflows = false;
        InvalidateMeasure();
    }

    /// <summary>Number of covers in full size that have left on the left side; in between while it moves.</summary>
    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public bool CanGoBack => _target > 0;
    public bool CanGoOn => _target < Last;

    /// <summary>The arrows may have to change (other place, width or number of covers).</summary>
    public event Action? Changed;

    private int Last => Math.Max(0, Children.Count - _full);

    /// <summary>Goes on by as many covers as are there in full size, so the narrow one comes first.</summary>
    public void Move(int direction)
    {
        _target = Math.Clamp(_target + _full * direction, 0, Last);
        _move.Go(_target);
        Changed?.Invoke();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1000;
        var (full, count) = (_full, Children.Count);
        _width = width;
        Fit(_reflows ? _widthTo : width, count);
        if (full != _full || count != _count)
        {
            _count = count;
            if (_target > Last) { _target = Last; _move.Set(_target); }
            DispatcherQueue.TryEnqueue(() => Changed?.Invoke());
        }
        Spread();
        // The height comes from all covers, also from those out of sight, so it stays the same while the row moves
        double height = _reflows ? _coverNow + _below : 0;
        foreach (var (child, _, childWidth) in Places())
        {
            if (_reflows && childWidth == 0) continue; // gets its size at the end
            var room = new Size(childWidth, double.PositiveInfinity);
            child.Measure(room); // makes the content of a new entry
            if (child is ContentControl { ContentTemplateRoot: FrameworkElement tile }
                && tile.FindName("Cover") is FrameworkElement cover && cover.Height != _coverNow)
            {
                cover.Height = _coverNow;
                child.Measure(room);
            }
            if (!_reflows) height = Math.Max(height, child.DesiredSize.Height);
        }
        if (!_reflows) _below = height - _coverNow;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (child, left, width) in Places())
        {
            child.Opacity = width < 8 ? 0 : 1;
            child.Arrange(new Rect(left, 0, width, finalSize.Height));
        }
        return finalSize;
    }

    /// <summary>The width of every cover and the gap after it.</summary>
    private void Spread()
    {
        double[] widths = new double[Children.Count], gaps = new double[Children.Count];
        for (var i = 0; i < widths.Length; i++)
        {
            widths[i] = WidthOf(i);
            gaps[i] = widths[i] > 0 ? _gap * Math.Min(1, widths[i] / Math.Max(1, _piece)) : 0;
            if (!_reflows || i >= _widthsFrom.Length) continue;
            widths[i] = Math.Max(0, Helpers.Reflow.Mix(_widthsFrom[i], widths[i]));
            gaps[i] = Math.Max(0, Helpers.Reflow.Mix(_gapsFrom[i], gaps[i]));
        }
        (_widths, _gaps) = (widths, gaps);
        _coverNow = _reflows ? OnPixels(Helpers.Reflow.Mix(_coverFrom, _cover)) : _cover;
    }

    // Both edges on whole pixels, otherwise a cover ends in a pale column
    private IEnumerable<(UIElement Child, double Left, double Width)> Places()
    {
        var scale = XamlRoot?.RasterizationScale ?? 1;
        double x = 0;
        for (var i = 0; i < _widths.Length; i++)
        {
            var width = _widths[i];
            var left = Math.Round(x * scale) / scale;
            yield return (Children[i], left, Math.Round((x + width) * scale) / scale - left);
            x += width + _gaps[i];
        }
    }

    /// <summary>How many covers have room, and how large they and the piece of the next one are.</summary>
    private void Fit(double width, int count)
    {
        var all = (width - _gap * (count - 1)) / Math.Max(1, count);
        if (count <= 1 || all >= Smallest)
        {
            // All of them have room: nothing to go on to, so no narrow one either
            (_full, _cover, _piece) = (Math.Max(1, count), OnPixels(Math.Min(all, Largest)), 0);
            return;
        }
        // The piece takes what is left over; beyond its limits the covers get a little larger or smaller
        _full = Enumerable.Range(1, count - 1).MinBy(covers => Math.Abs(Cover(covers) - Usual));
        _cover = OnPixels(Math.Max(1, Cover(_full)));
        _piece = Math.Max(0, width - _full * (_cover + _gap));

        double Cover(int covers) =>
            (width - Math.Clamp(width - covers * (Usual + _gap), NarrowestPiece, WidestPiece)) / covers - _gap;
    }

    private double OnPixels(double size)
    {
        var scale = XamlRoot?.RasterizationScale ?? 1;
        return Math.Floor(size * scale) / scale;
    }

    private double WidthOf(int index)
    {
        // The last step moves no cover out: the narrow one on the right grows, and the first one gets narrow instead
        var shift = Math.Min(Offset, Math.Max(0, Last - 1));
        var turn = Last == 0 ? 0 : Math.Clamp(Offset - (Last - 1), 0, 1);
        var place = index - shift;
        var left = (int)Math.Floor(place);
        var part = place - left;
        return At(left) * (1 - part) + At(left + 1) * part;

        double At(int slot) => slot < 0 || slot > _full ? 0
            : slot == _full ? _piece + (_cover - _piece) * turn
            : slot == 0 ? _cover + (_piece - _cover) * turn
            : _cover;
    }
}
