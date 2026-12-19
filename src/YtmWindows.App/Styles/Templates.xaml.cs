using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.ViewModels;

namespace YtmWindows.App.Styles;

/// <summary>Gemeinsame Vorlagen (Kacheln für Mediathek und Regale). Eigene Klasse, damit x:Bind darin geht.</summary>
public sealed partial class Templates : ResourceDictionary
{
    public Templates() => InitializeComponent();
}

/// <summary>Künstler rund, alles andere eckig.</summary>
public sealed partial class TileTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Square { get; set; }
    public DataTemplate? Round { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) =>
        item is TileViewModel { IsArtist: true } ? Round : Square;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
