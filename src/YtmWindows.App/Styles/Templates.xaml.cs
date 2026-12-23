using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Styles;

/// <summary>Gemeinsame Vorlagen (Kacheln für Mediathek und Regale). Eigene Klasse, damit x:Bind darin geht.</summary>
public sealed partial class Templates : TemplateHandlers
{
    public Templates() => InitializeComponent();
}

/// <summary>What the templates do on hover and clicks, for <see cref="Templates"/> and the templates of single designs.</summary>
public partial class TemplateHandlers : ResourceDictionary
{
    private static LikeService Likes => App.Services.GetRequiredService<LikeService>();

    private static TileViewModel? TileOf(object sender) => (sender as FrameworkElement)?.DataContext as TileViewModel;

    // Hover on a cover or row shows its play button and menu (6C.3, 6C.5)
    protected void Hover_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (TileOf(sender) is { } tile) tile.IsHovered = true;
    }

    protected void Hover_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (TileOf(sender) is { } tile) tile.IsHovered = false;
    }

    // Song rows also pick up the current like status for their thumbs
    protected void Row_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (TileOf(sender) is not { } tile) return;
        if (tile is ShelfItemViewModel { VideoId: { } id } song) song.Like = Likes.Get(id) ?? LikeStatus.Indifferent;
        tile.IsHovered = true;
    }

    protected void Play_Click(object sender, RoutedEventArgs e) => ContextMenus.Play(TileOf(sender));

    protected void More_Click(object sender, RoutedEventArgs e)
    {
        if (ContextMenus.For(TileOf(sender)) is { } menu) menu.ShowAt((FrameworkElement)sender);
    }

    protected void Like_Click(object sender, RoutedEventArgs e)
    {
        if (TileOf(sender) is not ShelfItemViewModel { VideoId: { } id } song) return;
        song.Like = song.IsLiked ? LikeStatus.Indifferent : LikeStatus.Like;
        _ = Likes.ToggleLikeAsync(id);
    }

    protected void Dislike_Click(object sender, RoutedEventArgs e)
    {
        if (TileOf(sender) is not ShelfItemViewModel { VideoId: { } id } song) return;
        song.Like = song.IsDisliked ? LikeStatus.Indifferent : LikeStatus.Dislike;
        ContextMenus.Dislike(id);
    }
}

/// <summary>Künstler rund, Stimmungen und Genres als Knöpfe, alles andere eckig.</summary>
public sealed partial class TileTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Square { get; set; }
    public DataTemplate? Round { get; set; }
    public DataTemplate? Genre { get; set; }
    public DataTemplate? Entry { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        ShelfItemViewModel { IsEntry: true } => Entry,
        ShelfItemViewModel { IsGenre: true } => Genre,
        TileViewModel { IsArtist: true } => Round,
        _ => Square,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
