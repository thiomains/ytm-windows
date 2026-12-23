using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Buttons that belong together look like one long button cut into pieces: round at both ends, nearly square in between.
/// <c>h:Connected.Outer="24"</c> on a panel does that for its visible buttons, in designs with <c>YtmConnectedButtons</c>;
/// elsewhere it does nothing. A button marked with <c>h:Connected.IsSelected</c> is round on both sides.
/// </summary>
public static class Connected
{
    public const double Inner = 10;
    private const double InnerRow = 6;

    public static bool IsOn => Designs.Get<bool>("YtmConnectedButtons");

    public static readonly DependencyProperty OuterProperty = DependencyProperty.RegisterAttached(
        "Outer", typeof(double), typeof(Connected), new PropertyMetadata(0.0, OnOuterChanged));

    public static double GetOuter(Panel panel) => (double)panel.GetValue(OuterProperty);
    public static void SetOuter(Panel panel, double value) => panel.SetValue(OuterProperty, value);

    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.RegisterAttached(
        "IsSelected", typeof(bool), typeof(Connected), new PropertyMetadata(false));

    public static bool GetIsSelected(Control button) => (bool)button.GetValue(IsSelectedProperty);
    public static void SetIsSelected(Control button, bool value) => button.SetValue(IsSelectedProperty, value);

    private static void OnOuterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel panel || !IsOn) return;
        // Shown and hidden buttons change the size of the panel
        panel.Loaded += (_, _) => Shape(panel);
        panel.SizeChanged += (_, _) => Shape(panel);
    }

    /// <summary>
    /// The same from top to bottom, for the entries of a menu or a list that opens: <c>h:Connected.Rows="14"</c> on their
    /// panel. A separator ends a block.
    /// </summary>
    public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached(
        "Rows", typeof(double), typeof(Connected), new PropertyMetadata(0.0, OnRowsChanged));

    public static double GetRows(Panel panel) => (double)panel.GetValue(RowsProperty);
    public static void SetRows(Panel panel, double value) => panel.SetValue(RowsProperty, value);

    private static void OnRowsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel panel) return;
        // An entry can also vanish or come back while the menu is open
        panel.Loaded += (_, _) => ShapeRows(panel);
        panel.SizeChanged += (_, _) => ShapeRows(panel);
    }

    private static void ShapeRows(Panel panel)
    {
        var rows = panel.Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not Control row) continue;
            var top = i == 0 || rows[i - 1] is MenuFlyoutSeparator ? GetRows(panel) : InnerRow;
            var bottom = i == rows.Count - 1 || rows[i + 1] is MenuFlyoutSeparator ? GetRows(panel) : InnerRow;
            row.CornerRadius = new CornerRadius(top, top, bottom, bottom);
        }
    }

    private static void Shape(Panel panel)
    {
        var buttons = panel.Children.Where(c => c.Visibility == Visibility.Visible)
            .Select(ButtonOf).OfType<Control>().OrderBy(b => Grid.GetColumn(b)).ToList();
        for (var i = 0; i < buttons.Count; i++) Shape(buttons[i], i == 0, i == buttons.Count - 1, GetOuter(panel));
    }

    /// <summary>The button of a cell: the cell itself or the first button inside it.</summary>
    public static Control? ButtonOf(DependencyObject cell) => cell as ButtonBase ?? Ui.FindDescendant<ButtonBase>(cell);

    public static void Shape(Control button, bool first, bool last, double outer)
    {
        if (GetIsSelected(button)) first = last = true;
        double left = first ? outer : Inner, right = last ? outer : Inner;
        var radius = new CornerRadius(left, right, right, left);
        if (button.CornerRadius != radius) button.CornerRadius = radius;
    }
}
