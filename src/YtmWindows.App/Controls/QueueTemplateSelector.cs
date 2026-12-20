using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.ViewModels;

namespace YtmWindows.App.Controls;

/// <summary>Titelzeile oder Autoplay-Trennzeile im Warteschlangen-Panel.</summary>
public sealed partial class QueueTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Row { get; set; }
    public DataTemplate? Autoplay { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is AutoplayHeaderViewModel ? Autoplay : Row;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
