using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using YtmWindows.App.Controls;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.App.Views;
using YtmWindows.Core;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.Helpers;

/// <summary>Context menus as on the web (2G): right click or menu key on songs and tiles.</summary>
public static class ContextMenus
{
    private static PlaybackService Playback => App.Services.GetRequiredService<PlaybackService>();
    private static LikeService Likes => App.Services.GetRequiredService<LikeService>();

    /// <summary>Handler for ContextRequested on lists and cards: menu for the item under the pointer.</summary>
    public static void Handle(ContextRequestedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement target) return;
        var item = ItemAt(target);
        if (For(item) is not { } menu) return;
        if (item is HoverViewModel row) Mark(menu, row);
        if (e.TryGetPosition(target, out var point)) menu.ShowAt(target, point);
        else menu.ShowAt(target);
        e.Handled = true;
    }

    /// <summary>Opens a menu at its button, which looks switched on until the menu is closed.</summary>
    public static void ShowAtButton(MenuFlyout menu, object sender)
    {
        var button = (Button)sender;
        if (button.DataContext is HoverViewModel row)
        {
            // The button goes with the menu, and the focus would jump from it to the top of the window
            menu.Closed += (_, _) =>
            {
                if (button.XamlRoot is { } root && ReferenceEquals(FocusManager.GetFocusedElement(root), button))
                    ContainerOf(button)?.Focus(button.FocusState);
            };
            Mark(menu, row);
        }
        else
        {
            menu.Opening += (_, _) => MenuButton.SetIsOpen(button, true);
            menu.Closed += (_, _) => MenuButton.SetIsOpen(button, false);
        }
        menu.ShowAt(button);
    }

    /// <summary>The row or tile keeps its buttons while the menu is open, and its menu button looks switched on
    /// (<see cref="MenuButton"/>), so that one can see what the menu belongs to.</summary>
    private static void Mark(MenuFlyout menu, HoverViewModel row)
    {
        menu.Opening += (_, _) =>
        {
            ReadLike(row);
            row.IsMenuOpen = true;
        };
        menu.Closed += (_, _) => row.IsMenuOpen = false;
    }

    /// <summary>Song rows of shelves pick up the current like status when their thumbs appear.</summary>
    public static void ReadLike(HoverViewModel row)
    {
        if (row is ShelfItemViewModel { VideoId: { } id } song) song.Like = Likes.Get(id) ?? LikeStatus.Indifferent;
    }

    /// <summary>Menu for an item of a list; null if there is none.</summary>
    public static MenuFlyout? For(object? item) => item switch
    {
        TrackItemViewModel row => ForRow(row),
        QueueRowViewModel queued => ForQueued(queued.Entry),
        ShelfItemViewModel entry => WithFeedback(For(entry.Item), entry),
        LibraryItemViewModel saved => ForTile(new TileItem(saved.Item)),
        LibraryItem playlist => ForTile(new TileItem(playlist)), // side bar
        SearchSuggestionViewModel { Hit: { } hit } => For(hit),
        SongItem song => ForTrack(song.Track),
        TileItem tile => ForTile(tile),
        Track track => ForTrack(track),
        _ => null,
    };

    // Row or tile: content of the surrounding container, otherwise (cards) the DataContext
    private static object? ItemAt(FrameworkElement source) =>
        ContainerOf(source) is { } container ? container.Content : source.DataContext;

    private static SelectorItem? ContainerOf(DependencyObject source)
    {
        for (DependencyObject? e = source; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is SelectorItem container) return container;
        return null;
    }

    /// <summary>
    /// Play button on a tile or row (6C.3): songs play with a mix behind them, personal mixes play directly,
    /// albums and playlists play from the start, artists start their shuffle mix.
    /// </summary>
    public static void Play(object? item)
    {
        switch (item)
        {
            case ShelfItemViewModel entry:
                Play(entry.Item);
                break;
            case LibraryItemViewModel saved:
                Play(new TileItem(saved.Item));
                break;
            case SongItem or TileItem { MixPlaylistId: not null }:
                ShellPage.Current?.Open((ShelfItem)item);
                break;
            case TileItem { Item: { Kind: LibraryItemKind.Artist } artist }:
                var channel = artist.BrowseId.StartsWith("MPLA") ? artist.BrowseId[4..] : artist.BrowseId;
                Run(() => ShuffleArtistAsync(channel));
                break;
            case TileItem tile:
                var playlistId = tile.PlayPlaylistId ?? (tile.Item.BrowseId.StartsWith("VL") ? tile.Item.BrowseId[2..] : null);
                Run(() => PlayPageAsync(tile.Item.BrowseId, playlistId, shuffle: false));
                break;
        }
    }

    /// <summary>Song menu (2G.1), also behind the "⋯" of the player bar.</summary>
    public static MenuFlyout ForTrack(Track track)
    {
        var id = track.VideoId;
        var playable = track.IsAvailable;
        var like = Likes.Get(id);
        var menu = new MenuFlyout();

        menu.Items.Add(Item(Loc.Get("Menu.StartMix"), "\uE93E", () => Playback.PlayWithMix(track), playable));
        menu.Items.Add(Item(Loc.Get("Menu.PlayNext"), "\uE893", () => Playback.PlayNext(new[] { track }), playable));
        menu.Items.Add(Item(Loc.Get("Menu.AddToQueue"), "\uE710", () => Playback.AddToQueue(new[] { track }), playable));
        menu.Items.Add(Item(Loc.Get("Menu.AddToPlaylist"), "\uECC8", () => _ = ShellPage.Current?.AddToPlaylistAsync(new[] { track }), playable));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item(like == LikeStatus.Like ? Loc.Get("Menu.RemoveLike") : Loc.Get("Menu.Like"), null,
            () => _ = Likes.ToggleLikeAsync(id), playable, ThumbIcon.Create(down: false, like == LikeStatus.Like)));
        menu.Items.Add(Item(like == LikeStatus.Dislike ? Loc.Get("Menu.RemoveDislike") : Loc.Get("Menu.Dislike"), null,
            () => Dislike(id), playable, ThumbIcon.Create(down: true, like == LikeStatus.Dislike)));

        var pages = new List<MenuFlyoutItemBase>();
        if (track.Album is { BrowseId: { } albumId } album && ShellPage.CanOpenPage(albumId))
            pages.Add(Item(Loc.Get("Menu.ShowAlbum"), "\uE93C", () => ShellPage.Current?.OpenName(albumId, album.Name)));
        var artists = track.Artists.Where(a => a.BrowseId is { } b && ShellPage.CanOpenPage(b)).ToList();
        if (artists is [var only])
            pages.Add(Item(Loc.Get("Menu.ShowArtist"), "\uE77B", () => ShellPage.Current?.OpenName(only.BrowseId!, only.Name)));
        else if (artists.Count > 1)
        {
            var sub = new MenuFlyoutSubItem { Text = Loc.Get("Menu.ShowArtist"), Icon = new FontIcon { Glyph = "\uE77B" } };
            foreach (var artist in artists)
                sub.Items.Add(Item(artist.Name, null, () => ShellPage.Current?.OpenName(artist.BrowseId!, artist.Name)));
            pages.Add(sub);
        }
        Group(menu, pages);
        Group(menu, [Share(MusicLinks.ForTrack(id))]);
        return menu;
    }

    /// <summary>Song menu of a song row; in own playlists also "Remove from playlist" (3B.3), in the history "Remove from history" (3C.4).</summary>
    public static MenuFlyout ForRow(TrackItemViewModel row)
    {
        var menu = ForTrack(row.Track);
        // After "Add to playlist", before the first separator
        var at = menu.Items.IndexOf(menu.Items.OfType<MenuFlyoutSeparator>().First());
        if (row.RemoveFromPlaylist is { } remove) menu.Items.Insert(at, Item(Loc.Get("Menu.RemoveFromPlaylist"), "\uE74D", remove));
        if (row.RemoveFromHistory is { } forget) menu.Items.Insert(at, Item(Loc.Get("Menu.RemoveFromHistory"), "\uE74D", forget));
        return menu;
    }

    /// <summary>Song menu of a row in the queue panel: also "Remove from queue".</summary>
    public static MenuFlyout ForQueued(QueueEntry entry)
    {
        var menu = ForTrack(entry.Track);
        if (ReferenceEquals(entry, Playback.CurrentEntry)) return menu; // the current song stays
        menu.Items.Insert(0, Item(Loc.Get("Menu.RemoveFromQueue"), "\uE74D", () => Playback.Remove(entry)));
        menu.Items.Insert(1, new MenuFlyoutSeparator());
        return menu;
    }

    /// <summary>Tile menu (2G.2) for an album, playlist or artist; what does not apply is left out.</summary>
    public static MenuFlyout ForTile(TileItem tile)
    {
        var (browseId, title) = (tile.Item.BrowseId, tile.Item.Title);
        var menu = new MenuFlyout();
        if (tile.Item.Kind == LibraryItemKind.Artist)
        {
            var channel = browseId.StartsWith("MPLA") ? browseId[4..] : browseId;
            // Profiles of users have no mixes
            if (tile.Item.Subtitle?.StartsWith("Profil") != true)
            {
                menu.Items.Add(Item(Loc.Get("Menu.ShuffleMix"), "\uE8B1", () => Run(() => ShuffleArtistAsync(channel))));
                menu.Items.Add(Item(Loc.Get("Menu.StartMix"), "\uE93E", () => _ = ShellPage.Current?.StartMixAsync(browseId)));
            }
            Group(menu, [Item(Loc.Get("Menu.ShowArtist"), "\uE77B", () => ShellPage.Current?.OpenArtist(channel, title))]);
            Group(menu, [Share(MusicLinks.ForPage(channel))]);
            return menu;
        }

        var playlistId = tile.PlayPlaylistId ?? (browseId.StartsWith("VL") ? browseId[2..] : null);
        menu.Items.Add(Item(Loc.Get("Menu.Play"), "\uF5B0", () => Run(() => PlayPageAsync(browseId, playlistId, shuffle: false))));
        menu.Items.Add(Item(Loc.Get("Menu.Shuffle"), "\uE8B1", () => Run(() => PlayPageAsync(browseId, playlistId, shuffle: true))));
        menu.Items.Add(Item(Loc.Get("Menu.StartMix"), "\uE93E", () => _ = ShellPage.Current?.StartMixAsync(browseId, tile.PlayPlaylistId)));
        Group(menu,
        [
            Item(Loc.Get("Menu.PlayNext"), "\uE893", () => Run(async () => Playback.PlayNext(await PlayableAsync(browseId)))),
            Item(Loc.Get("Menu.AddToQueue"), "\uE710", () => Run(async () => Playback.AddToQueue(await PlayableAsync(browseId)))),
            SaveItem(menu, browseId), // in the same group: if it is left out, no double separator remains
        ]);
        if (tile.MixPlaylistId is not null)
            Group(menu, [Item(Loc.Get("Menu.OpenAsList"), "\uEA37", () => ShellPage.Current?.OpenPage(tile))]);
        Group(menu, [Share(MusicLinks.ForPage(browseId, playlistId))]);
        return menu;
    }

    // Start page (3B.6): pin to or remove from speed dial and "Not interested", as the web offers them
    private static MenuFlyout? WithFeedback(MenuFlyout? menu, ShelfItemViewModel entry)
    {
        if (menu is null || entry.Item.Feedback is not { } feedback) return menu;
        var items = new List<MenuFlyoutItemBase>();
        if (feedback.CanPin)
            items.Add(Item(Loc.Get(entry.IsPinned ? "Menu.Unpin" : "Menu.Pin"),
                entry.IsPinned ? "\uE77A" : "\uE718", () => Run(() => TogglePinAsync(entry, feedback))));
        if (feedback.NotInterestedToken is { } token)
            items.Add(Item(Loc.Get("Menu.NotInterested"), "\uE733", () => Run(() => NotInterestedAsync(entry, feedback, token))));
        Group(menu, items);
        return menu;
    }

    private static YouTubeMusicApi Api => App.Services.GetRequiredService<YouTubeMusicApi>();

    private static async Task TogglePinAsync(ShelfItemViewModel entry, ItemFeedback feedback)
    {
        var pin = !entry.IsPinned;
        if (!await Api.SendFeedbackAsync(pin ? feedback.PinToken! : feedback.UnpinToken!))
        {
            ShellPage.Current?.ShowError(Loc.Get("Error.SpeedDialRejected"));
            return;
        }
        entry.IsPinned = pin;
        // The speed dial only gets its new order the next time the start page loads
        ShellPage.Current?.ShowInfo(Loc.Get(pin ? "Info.Pinned" : "Info.Unpinned"));
    }

    private static async Task NotInterestedAsync(ShelfItemViewModel entry, ItemFeedback feedback, string token)
    {
        var restore = entry.Hide?.Invoke();
        bool done;
        try { done = await Api.SendFeedbackAsync(token); }
        catch
        {
            restore?.Invoke();
            throw;
        }
        if (!done)
        {
            restore?.Invoke();
            ShellPage.Current?.ShowError(Loc.Get("Error.FeedbackRejected"));
            return;
        }
        var message = feedback.NotInterestedMessage ?? Loc.Get("Info.RemovedFromHome");
        if (feedback.UndoToken is not { } undo)
        {
            ShellPage.Current?.ShowInfo(message);
            return;
        }
        ShellPage.Current?.ShowInfo(message, Loc.Get("Action.Undo"), () => Run(async () =>
        {
            if (await Api.SendFeedbackAsync(undo)) restore?.Invoke();
            else ShellPage.Current?.ShowError(Loc.Get("Error.UndoFailed"));
        }));
    }

    // Whether it is already saved is only in the header of the page: fetch it on opening, greyed out until then
    private static MenuFlyoutItem SaveItem(MenuFlyout menu, string browseId)
    {
        LibrarySave? state = null;
        var item = Item(Loc.Get("Menu.SaveToLibrary"), "\uE710", () =>
        {
            if (state is { } s) _ = ShellPage.Current?.SetSavedAsync(s.PlaylistId, !s.IsSaved);
        }, enabled: false);
        var asked = false;
        menu.Opening += (_, _) =>
        {
            if (asked) return;
            asked = true;
            Run(async () =>
            {
                var page = await App.Services.GetRequiredService<YouTubeMusicApi>().GetTrackListAsync(browseId);
                state = page.Header?.Save;
                if (state is null || browseId == YouTubeMusicApi.LikedMusicBrowseId)
                {
                    item.Visibility = Visibility.Collapsed;
                    return;
                }
                if (state.IsSaved)
                {
                    item.Text = Loc.Get("Menu.RemoveFromLibrary");
                    item.Icon = new FontIcon { Glyph = "\uE74D" };
                }
                item.IsEnabled = true;
            });
        };
        return item;
    }

    // Like the play button on the web through next; without a playlist (rare for albums) from the song list
    private static async Task PlayPageAsync(string browseId, string? playlistId, bool shuffle)
    {
        if (playlistId is not null)
            await Playback.PlayMixAsync(new MixEndpoint(playlistId, Params: shuffle ? MixIds.ShuffleParams : null));
        else
            Playback.PlayList(await PlayableAsync(browseId), shuffle ? -1 : 0, shuffle);
    }

    private static async Task ShuffleArtistAsync(string channelId)
    {
        var artist = await App.Services.GetRequiredService<YouTubeMusicApi>().GetArtistAsync(channelId);
        if (artist.Header?.Shuffle is { } shuffle) await Playback.PlayMixAsync(shuffle);
        else ShellPage.Current?.ShowError(Loc.Get("Error.NoMix"));
    }

    private static async Task<IReadOnlyList<Track>> PlayableAsync(string browseId)
    {
        var tracks = await App.Services.GetRequiredService<YouTubeMusicApi>().GetAllTracksAsync(browseId);
        return tracks.Where(t => t.IsAvailable).ToList();
    }

    private static async void Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error("Menu action failed", ex);
            ShellPage.Current?.ShowError(Loc.Get("Error.ActionFailed", Ui.ErrorText(ex)));
        }
    }

    // Thumbs down on the current song skips ahead, as in the player bar
    /// <summary>Thumbs down in a row or the player: toggles the dislike and skips the track if it is playing.</summary>
    public static void Dislike(string videoId)
    {
        var wasDisliked = Likes.Get(videoId) == LikeStatus.Dislike;
        _ = Likes.ToggleDislikeAsync(videoId);
        if (!wasDisliked && Playback.Current?.VideoId == videoId) Playback.Next();
    }

    public static MenuFlyoutItem Share(string url) => Item(Loc.Get("Menu.Share"), "\uE72D", () =>
    {
        var data = new DataPackage();
        data.SetText(url);
        Clipboard.SetContent(data);
        ShellPage.Current?.ShowInfo(Loc.Get("Info_LinkCopied"));
    });

    private static void Group(MenuFlyout menu, List<MenuFlyoutItemBase> items)
    {
        if (items.Count == 0) return;
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var item in items) menu.Items.Add(item);
    }

    private static MenuFlyoutItem Item(string text, string? glyph, Action action, bool enabled = true,
        IconElement? icon = null)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
        if (icon is not null) item.Icon = icon;
        else if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
        item.Click += (_, _) => action();
        return item;
    }
}
