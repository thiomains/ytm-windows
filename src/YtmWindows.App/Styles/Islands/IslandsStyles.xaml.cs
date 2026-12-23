using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Styles;

/// <summary>Styles and templates that only the Islands design has; same keys as the shared ones they replace.</summary>
public sealed partial class IslandsStyles : TemplateHandlers
{
    private const double CaptionFrom = 120, ButtonMargins = 24;

    public IslandsStyles() => InitializeComponent();

    // The caption leaves while its cover is too narrow for a title, and the buttons shrink with the narrowest covers
    private void Hero_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var tile = (FrameworkElement)sender;
        var (before, now) = (e.PreviousSize.Width, e.NewSize.Width);
        if (before >= CaptionFrom != now >= CaptionFrom && tile.FindName("Caption") is UIElement caption)
            Fade.To(caption, now >= CaptionFrom ? 1 : 0);
        if (tile.FindName("Buttons") is not Panel buttons) return;
        foreach (var button in buttons.Children.OfType<Button>()) button.MaxWidth = Math.Max(0, now - ButtonMargins);
    }
}
