using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Styles;

/// <summary>Styles and templates that only the Islands design has; same keys as the shared ones they replace.</summary>
public sealed partial class IslandsStyles : TemplateHandlers
{
    private const double CaptionFrom = 150;

    public IslandsStyles() => InitializeComponent();

    // The caption leaves while its cover is too narrow for a title
    private void Hero_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid tile && tile.Children.OfType<StackPanel>().FirstOrDefault() is { } caption)
            caption.Visibility = Ui.Visible(e.NewSize.Width >= CaptionFrom);
    }
}
