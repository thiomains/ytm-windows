using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace YtmWindows.App.Controls;

/// <summary>
/// One row of covers that get narrower towards the right and always fill the width. Moving on lets the next cover grow
/// into the first place; at the end the order turns round, so the last cover is a wide one, too.
/// </summary>
public sealed partial class HeroPanel : Panel
{
    // A few covers do not have to fill the width: none gets wider than Widest
    private const double Gap = 8, Wide = 372, Widest = 440;
    private static readonly double[] Large = [Wide, 250, 190, 120, 80], Small = [330, 215, 90, 60];

    public static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(HeroPanel), new PropertyMetadata(0.0, (d, _) => ((HeroPanel)d).InvalidateMeasure()));

    private double[] _slots = [];
    private Storyboard? _move;
    private int _target;

    /// <summary>Number of covers that have left on the left side; in between while it moves.</summary>
    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public bool CanGoBack => _target > 0;
    public bool CanGoOn => _target < Last;

    /// <summary>The arrows may have to change (other place, width or number of covers).</summary>
    public event Action? Changed;

    private int Last => Math.Max(0, Children.Count - _slots.Length);

    public void Move(int direction)
    {
        // Two covers have room for their title in every width, so nothing is skipped unread
        _target = Math.Clamp(_target + 2 * direction, 0, Last);
        var from = Offset;
        _move?.Stop();
        Offset = _target;
        var animation = new DoubleAnimation
        {
            From = from,
            To = _target,
            Duration = TimeSpan.FromMilliseconds(350),
            EnableDependentAnimation = true,
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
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
        var slots = Slots(width, Children.Count);
        if (slots.Length != _slots.Length)
        {
            _slots = slots;
            if (_target > Last) { _move?.Stop(); _target = Last; Offset = _target; }
            DispatcherQueue.TryEnqueue(() => Changed?.Invoke());
        }
        _slots = slots;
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
            if (width > 0) x += width + Gap * Math.Min(1, width / _slots.Min());
        }
    }

    private static double[] Slots(double width, int count)
    {
        double[] slots = width < 760 ? Small : Large;
        var free = width - slots.Sum() - Gap * (slots.Length - 1);
        if (free > 0) slots = [.. Enumerable.Repeat(Wide, (int)(free / (Wide + Gap))), .. slots];
        slots = slots[..Math.Min(count, slots.Length)];
        var scale = (width - Gap * (slots.Length - 1)) / Math.Max(1, slots.Sum());
        return [.. slots.Select(s => Math.Min(s * scale, Widest))];
    }

    private double WidthOf(int index)
    {
        // Towards the last place the widths turn round
        var turn = Last == 0 ? 0 : Math.Clamp(Offset - (Last - 1), 0, 1);
        var place = index - Offset;
        var left = (int)Math.Floor(place);
        var part = place - left;
        return Math.Max(0, At(left) * (1 - part) + At(left + 1) * part);

        double At(int slot) => slot < 0 || slot >= _slots.Length ? 0 : _slots[slot] * (1 - turn) + _slots[^(slot + 1)] * turn;
    }
}
