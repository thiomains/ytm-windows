using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace YtmWindows.App.Helpers;

/// <summary>
/// <c>h:MenuButton.IsOpen</c> on a button with three dots: it looks switched on while its menu is open. The design sets the
/// colours (<c>MenuOpenBrush</c>, <c>MenuOpenIconBrush</c>). Set by <see cref="ContextMenus"/>, in rows and tiles through
/// their view model.
/// </summary>
public static class MenuButton
{
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.RegisterAttached(
        "IsOpen", typeof(bool), typeof(MenuButton), new PropertyMetadata(false, (d, e) => Show((Button)d, (bool)e.NewValue)));

    public static bool GetIsOpen(Button button) => (bool)button.GetValue(IsOpenProperty);
    public static void SetIsOpen(Button button, bool value) => button.SetValue(IsOpenProperty, value);

    private static void Show(Button button, bool open)
    {
        if (open)
        {
            button.Background = Ui.AppBrush("MenuOpenBrush");
            button.Foreground = Ui.AppBrush("MenuOpenIconBrush");
            return;
        }
        // Back to what the style says
        button.ClearValue(Control.BackgroundProperty);
        button.ClearValue(Control.ForegroundProperty);
    }
}
