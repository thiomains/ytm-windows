using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Things that belong together look like one piece that was cut: each part keeps the corners of its own style at the ends
/// and has small ones (<c>YtmCutRadius</c>) at the cuts. <c>h:Connected.Buttons="True"</c> on a panel does that for its
/// buttons from left to right, <c>h:Connected.Rows="True"</c> for menu entries or cards from top to bottom, both in designs
/// with <c>YtmConnectedButtons</c>; elsewhere they do nothing.
/// </summary>
public static class Connected
{
    public static bool IsOn => Designs.Get<bool>("YtmConnectedButtons");

    public static readonly DependencyProperty ButtonsProperty = DependencyProperty.RegisterAttached(
        "Buttons", typeof(bool), typeof(Connected), new PropertyMetadata(false, (d, _) => Watch(d, ShapeButtons)));

    public static bool GetButtons(Panel panel) => (bool)panel.GetValue(ButtonsProperty);
    public static void SetButtons(Panel panel, bool value) => panel.SetValue(ButtonsProperty, value);

    /// <summary>Anything but a control or a border between the rows ends a block, and so does a separator.</summary>
    public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached(
        "Rows", typeof(bool), typeof(Connected), new PropertyMetadata(false, (d, _) => Watch(d, ShapeRows)));

    public static bool GetRows(Panel panel) => (bool)panel.GetValue(RowsProperty);
    public static void SetRows(Panel panel, bool value) => panel.SetValue(RowsProperty, value);

    /// <summary>A selected button, or the main one of its row, stands out: it has the corners of its style on both sides.</summary>
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.RegisterAttached(
        "IsSelected", typeof(bool), typeof(Connected), new PropertyMetadata(false, (d, _) => Shape((Control)d)));

    public static bool GetIsSelected(Control button) => (bool)button.GetValue(IsSelectedProperty);
    public static void SetIsSelected(Control button, bool value) => button.SetValue(IsSelectedProperty, value);

    /// <summary>Which ends of its row a button is at, for the case that it is selected later.</summary>
    private static readonly DependencyProperty EndsProperty = DependencyProperty.RegisterAttached(
        "Ends", typeof(int), typeof(Connected), new PropertyMetadata(-1));
    private const int First = 1, Last = 2;

    /// <summary>The corners a part has from its style, before it was cut.</summary>
    private static readonly DependencyProperty OwnProperty = DependencyProperty.RegisterAttached(
        "Own", typeof(double), typeof(Connected), new PropertyMetadata(-1.0));

    private static void Watch(DependencyObject d, Action<Panel> shape)
    {
        if (d is not Panel panel || !IsOn) return;
        // Shown and hidden parts change the size of the panel
        panel.Loaded += (_, _) => shape(panel);
        panel.SizeChanged += (_, _) => shape(panel);
    }

    private static void ShapeRows(Panel panel)
    {
        var rows = panel.Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            if (!IsRow(i)) continue;
            double own = Own(rows[i]), cut = Cut(own);
            double top = IsRow(i - 1) ? cut : own, bottom = IsRow(i + 1) ? cut : own;
            SetCorners(rows[i], new CornerRadius(top, top, bottom, bottom));
        }

        bool IsRow(int i) => i >= 0 && i < rows.Count && rows[i] is Border or (Control and not MenuFlyoutSeparator);
    }

    private static void ShapeButtons(Panel panel)
    {
        var buttons = panel.Children.Where(c => c.Visibility == Visibility.Visible)
            .Select(ButtonOf).OfType<Control>().OrderBy(b => Grid.GetColumn(b)).ToList();
        for (var i = 0; i < buttons.Count; i++) Shape(buttons[i], i == 0, i == buttons.Count - 1);
    }

    /// <summary>The button of a cell: the cell itself or the first button inside it.</summary>
    public static Control? ButtonOf(DependencyObject cell) => cell as ButtonBase ?? Ui.FindDescendant<ButtonBase>(cell);

    public static void Shape(Control button, bool first, bool last)
    {
        if (button is ToggleButton tab && (int)tab.GetValue(EndsProperty) < 0)
        {
            SetIsSelected(tab, tab.IsChecked == true);
            tab.Checked += (_, _) => SetIsSelected(tab, true);
            tab.Unchecked += (_, _) => SetIsSelected(tab, false);
        }
        button.SetValue(EndsProperty, (first ? First : 0) | (last ? Last : 0));
        Shape(button);
    }

    private static void Shape(Control button)
    {
        var ends = (int)button.GetValue(EndsProperty);
        if (ends < 0) return; // not in a row, or not yet
        var own = Own(button);
        if (button.ActualWidth > 0) own = Math.Min(own, button.ActualWidth / 2);
        // Tall buttons get larger cuts, which would look sharp next to those of a chip otherwise; but no narrow one may turn
        // into a pill, because that is how a selected one looks
        var cut = GetIsSelected(button) ? own
            : Math.Max(Cut(own), Math.Min(own, Math.Round(Math.Min(button.ActualHeight / 4, button.ActualWidth / 3))));
        double left = (ends & First) != 0 ? own : cut, right = (ends & Last) != 0 ? own : cut;
        SetCorners(button, new CornerRadius(left, right, right, left));
    }

    private static double Cut(double own) => Math.Min(own, Designs.Get<double>("YtmCutRadius"));

    private static double Own(UIElement part)
    {
        var own = (double)part.GetValue(OwnProperty);
        if (own >= 0) return own;
        own = (part is Border border ? border.CornerRadius : ((Control)part).CornerRadius).TopLeft;
        part.SetValue(OwnProperty, own);
        return own;
    }

    private static void SetCorners(UIElement part, CornerRadius corners)
    {
        if (part is Border border) border.CornerRadius = corners;
        else if (part is Control control && control.CornerRadius != corners) control.CornerRadius = corners;
    }
}
