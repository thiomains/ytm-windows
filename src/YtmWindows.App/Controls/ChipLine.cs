using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// The chips on top of a page. <c>ChipLineStyle</c> says how they lie: wrapped into several lines, or in one line that
/// scrolls sideways when the window has no room for it. That one needs a template with the parts <c>Scroller</c>,
/// <c>Track</c> (its content), <c>BackButton</c> and <c>OnButton</c>. The arrows are either in <c>BackEnd</c> and <c>OnEnd</c>, which
/// cover the ends of the line as long as chips are hidden there, or both in <c>Arrows</c> next to the line, which shows while
/// there is no room for all chips.
/// </summary>
public sealed partial class ChipLine : ItemsControl
{
    private ScrollViewer? _scroller;
    private FrameworkElement? _backEnd, _onEnd, _arrows;
    private Button? _back, _on;

    /// <summary>Where the line is going, while it is still moving.</summary>
    private double? _target;
    private bool _showSelected;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _scroller = GetTemplateChild("Scroller") as ScrollViewer;
        if (_scroller is null) return; // the chips wrap
        var track = (FrameworkElement)GetTemplateChild("Track");
        _backEnd = GetTemplateChild("BackEnd") as FrameworkElement;
        _onEnd = GetTemplateChild("OnEnd") as FrameworkElement;
        _arrows = GetTemplateChild("Arrows") as FrameworkElement;
        _back = (Button)GetTemplateChild("BackButton");
        _on = (Button)GetTemplateChild("OnButton");
        if (Designs.Get<bool>("YtmConnectedButtons"))
        {
            Connected.Shape(_back, true, false);
            Connected.Shape(_on, false, true);
        }
        _back.Click += (_, _) => Page(-1);
        _on.Click += (_, _) => Page(+1);

        _scroller.ViewChanged += (_, e) =>
        {
            if (!e.IsIntermediate) _target = null;
            UpdateEnds();
        };
        _scroller.SizeChanged += (_, _) => UpdateEnds();
        track.SizeChanged += (_, _) => UpdateEnds();
        track.GotFocus += (_, e) =>
        {
            // Not for a click: a chip that moves away under the pressed mouse button would lose it
            if (e.OriginalSource is Control { FocusState: not FocusState.Pointer } chip) Show(chip);
        };
        track.BringIntoViewRequested += Track_BringIntoViewRequested;
        foreach (var part in new[] { track, _backEnd, _onEnd, _arrows })
            if (part is not null) part.PointerWheelChanged += Line_PointerWheelChanged;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (ItemsPanelRoot is null) base.MeasureOverride(availableSize); // makes the panel
        if (ItemsPanelRoot is ConnectedRow row) row.LineWidth = availableSize.Width;
        return base.MeasureOverride(availableSize);
    }

    /// <summary>A new feed brings new chips; the selected one must not be among the hidden ones.</summary>
    protected override void OnItemsChanged(object e)
    {
        base.OnItemsChanged(e);
        if (_showSelected) return;
        _showSelected = true;
        LayoutUpdated += OnLayoutUpdated;
    }

    private void OnLayoutUpdated(object? sender, object e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        _showSelected = false;
        if (_scroller is not null && ItemsPanelRoot is { } row
            && row.Children.FirstOrDefault(c => Connected.ButtonOf(c) is { } button && Connected.GetIsSelected(button)) is { } chip) Show(chip);
    }

    private void UpdateEnds()
    {
        if (_scroller is not { } s) return;
        bool back = s.HorizontalOffset > 1, on = s.HorizontalOffset < s.ScrollableWidth - 1;
        if (_backEnd is not null) _backEnd.Visibility = Ui.Visible(back);
        if (_onEnd is not null) _onEnd.Visibility = Ui.Visible(on);
        if (_arrows is null || _back is null || _on is null) return;
        // Measured against the whole width: the arrows themselves take room from the line
        _arrows.Visibility = Ui.Visible(s.ExtentWidth > ActualWidth - s.Margin.Left - s.Margin.Right + 1);
        _back.IsEnabled = back;
        _on.IsEnabled = on;
    }

    /// <summary>Width at each end where a chip is not clearly visible; without anything on top the room for its focus frame.</summary>
    private double Covered => _onEnd?.Width ?? 4;

    private void ScrollTo(double target, bool jump = false)
    {
        if (_scroller is not { } s) return;
        var at = _target ?? s.HorizontalOffset;
        // The last bit is not worth an arrow, which would hide more than there is to come. Small steps stay as they are.
        if (!jump && target > at && s.ScrollableWidth - target < Covered) target = s.ScrollableWidth;
        if (!jump && target < at && target < Covered) target = 0;
        _target = Math.Clamp(target, 0, s.ScrollableWidth);
        if (!s.ChangeView(_target, null, null, jump)) _target = null; // already there
    }

    /// <summary>Left and right edge of a chip in the scrolled content.</summary>
    private (double Left, double Right) Edges(UIElement chip)
    {
        var left = chip.TransformToVisual((UIElement)_scroller!.Content).TransformPoint(default).X;
        return (left, left + chip.ActualSize.X);
    }

    private void Show(UIElement chip)
    {
        if (_scroller is not { ScrollableWidth: > 0 } s) return;
        var (left, right) = Edges(chip);
        var at = _target ?? s.HorizontalOffset;
        if (left - Covered < at) ScrollTo(left - Covered);
        else if (right + Covered > at + s.ViewportWidth) ScrollTo(right + Covered - s.ViewportWidth);
    }

    /// <summary>Goes on until the first chip that was not clearly visible is the first one of the line (or the last one, on the way back).</summary>
    private void Page(int direction)
    {
        if (_scroller is not { } s || ItemsPanelRoot is not { } row) return;
        var at = _target ?? s.HorizontalOffset;
        var chips = row.Children.Select(Edges).ToList();
        ScrollTo(direction > 0
            ? chips.FirstOrDefault(c => c.Right > at + s.ViewportWidth - Covered, chips[^1]).Left - Covered
            : chips.LastOrDefault(c => c.Left < at + Covered, chips[0]).Right + Covered - s.ViewportWidth);
    }

    private void Line_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(this).Properties;
        // Fingers on a touchpad can go sideways themselves, so down is meant for the page
        if (!wheel.IsHorizontalMouseWheel && e.Pointer.PointerDeviceType == PointerDeviceType.Touchpad) return;
        e.Handled = Roll(wheel.IsHorizontalMouseWheel ? wheel.MouseWheelDelta : -wheel.MouseWheelDelta);
    }

    /// <returns>False if the line is at its end or needs no scrolling; the wheel is then the page's.</returns>
    private bool Roll(double by)
    {
        if (_scroller is not { ScrollableWidth: > 0 } s) return false;
        var at = _target ?? s.HorizontalOffset;
        if (by == 0 || (by < 0 ? at < 1 : at > s.ScrollableWidth - 1)) return false;
        // Touchpads and fine wheels send many small steps, which are smooth without an animation
        ScrollTo(at + by, jump: Math.Abs(by) < 120);
        return true;
    }

    /// <summary>
    /// For a chip with the focus. The line goes there itself (<see cref="Show"/>), as the scroller would leave the chip below
    /// an arrow; it asks the page to show the line.
    /// </summary>
    private void Track_BringIntoViewRequested(UIElement sender, BringIntoViewRequestedEventArgs e)
    {
        e.Handled = true;
        StartBringIntoView(new BringIntoViewOptions { AnimationDesired = e.AnimationDesired });
    }
}
