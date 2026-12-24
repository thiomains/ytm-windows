using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace YtmWindows.App.Controls;

/// <summary>
/// One row of covers of the same size that fills the width. What is left over shows a piece of the next cover, so there is
/// one narrow cover at most, on the side where the row goes on: right, and left once the end is reached.
/// </summary>
public sealed partial class HeroPanel : Panel
{
    // The covers are 220 high; within these limits they still look square
    private const double Gap = 8, Usual = 220, Narrowest = 200, Widest = 250;

    /// <summary>The piece of the next cover: as it should be, and the least that can be recognized.</summary>
    private const double Piece = 88, LeastPiece = 48;

    public static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(HeroPanel), new PropertyMetadata(0.0, (d, _) => ((HeroPanel)d).InvalidateMeasure()));

    private int _full = 1; // number of covers in full size
    private double _cover = Usual, _piece;
    private Storyboard? _move;
    private int _target, _count = -1;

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
        var from = Offset;
        _move?.Stop();
        Offset = _target;
        var animation = new DoubleAnimation
        {
            From = from,
            To = _target,
            Duration = TimeSpan.FromMilliseconds(450),
            EnableDependentAnimation = true,
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, this);
        Storyboard.SetTargetProperty(animation, nameof(Offset));
        _move = new Storyboard();
        _move.Children.Add(animation);
        _move.Begin();
        Changed?.Invoke();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1000;
        var (full, count) = (_full, Children.Count);
        Fit(width, count);
        if (full != _full || count != _count)
        {
            _count = count;
            if (_target > Last) { _move?.Stop(); _target = Last; Offset = _target; }
            DispatcherQueue.TryEnqueue(() => Changed?.Invoke());
        }
        // The height comes from all covers, also from those out of sight, so it stays the same while the row moves
        double height = 0;
        foreach (var (child, _, childWidth) in Places())
        {
            child.Measure(new Size(childWidth, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }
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

    // Both edges on whole pixels, otherwise a cover ends in a pale column
    private IEnumerable<(UIElement Child, double Left, double Width)> Places()
    {
        var scale = XamlRoot?.RasterizationScale ?? 1;
        double x = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var width = WidthOf(i);
            var left = Math.Round(x * scale) / scale;
            yield return (Children[i], left, Math.Round((x + width) * scale) / scale - left);
            if (width > 0) x += width + Gap * Math.Min(1, width / Math.Max(1, _piece));
        }
    }

    /// <summary>How many covers have room, and how wide they and the piece of the next one are.</summary>
    private void Fit(double width, int count)
    {
        var full = Math.Max(1, (int)Math.Round((width - Piece) / (Usual + Gap)));
        if (full > 1 && Rest(full) < LeastPiece) full--;
        if (count > full)
        {
            (_full, _cover, _piece) = (full, Cover(full), Math.Clamp(Rest(full), 0, Cover(full)));
            return;
        }
        // All of them have room: nothing to go on to, so no narrow one either
        count = Math.Max(1, count);
        (_full, _cover, _piece) = (count, Math.Min(Widest, (width - Gap * (count - 1)) / count), 0);

        double Cover(int covers) => Math.Min(Math.Clamp((width - Piece) / covers - Gap, Narrowest, Widest), width);
        double Rest(int covers) => width - covers * (Cover(covers) + Gap);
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
