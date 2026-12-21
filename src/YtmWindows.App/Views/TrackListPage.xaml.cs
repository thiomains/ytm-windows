using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;

namespace YtmWindows.App.Views;

public sealed partial class TrackListPage : Page
{
    private TrackListArgs? _args;
    public TrackListViewModel VM { get; } = App.Services.GetRequiredService<TrackListViewModel>();

    public TrackListPage()
    {
        InitializeComponent();
        VM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VM.Sorts))
                SortMenu.Fill(SortButton, VM.Sorts, sort => { if (_args is not null) _ = VM.LoadAsync(_args, sort); });
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.Attach();
        if (ShellPage.Current is { } shell) shell.PlaylistChanged += OnPlaylistChanged;
        VM.EditFailed += OnEditFailed;
        if (e.Parameter is TrackListArgs args)
        {
            _args = args;
            // Zum Verlauf und zu allen gespeicherten Titeln gibt es keinen Mix
            MixButton.Visibility = args.BrowseId is YouTubeMusicApi.HistoryBrowseId or YouTubeMusicApi.LibraryTitlesBrowseId
                ? Visibility.Collapsed : Visibility.Visible;
            ArtistButton.Visibility = args.BrowseId.StartsWith("MPLA") ? Visibility.Visible : Visibility.Collapsed;
            _ = VM.LoadAsync(args);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        VM.Detach();
        if (ShellPage.Current is { } shell) shell.PlaylistChanged -= OnPlaylistChanged;
        VM.EditFailed -= OnEditFailed;
    }

    private void OnEditFailed(object? sender, string message) => ShellPage.Current?.ShowError(message);

    // Titel wurden über den Dialog hinzugefügt: die gezeigte Playlist neu laden
    private void OnPlaylistChanged(object? sender, string playlistId)
    {
        if (_args is not null && _args.BrowseId == "VL" + playlistId) _ = VM.LoadAsync(_args);
    }

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is TrackItemViewModel item) VM.PlayFrom(item);
    }

    private int _dragFrom = -1;

    private void List_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (!VM.CanReorder || e.Items is not [TrackItemViewModel row]) { e.Cancel = true; return; }
        _dragFrom = VM.Tracks.IndexOf(row);
    }

    // Die ListView hat die Zeile schon verschoben; YouTube zieht nach
    private void List_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items is [TrackItemViewModel row] && _dragFrom >= 0) _ = VM.MoveAsync(row, _dragFrom);
        _dragFrom = -1;
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && List.SelectedItem is TrackItemViewModel item)
        {
            VM.PlayFrom(item);
            e.Handled = true;
        }
        // Entf entfernt in eigenen Playlists den markierten Titel (wie im Warteschlangen-Panel)
        else if (e.Key == VirtualKey.Delete && List.SelectedItem is TrackItemViewModel { RemoveFromPlaylist: { } remove })
        {
            remove();
            e.Handled = true;
        }
    }

    private void Row_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) item.IsHovered = true;
    }

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) item.IsHovered = false;
    }

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) VM.ToggleLike(item);
    }

    private void Dislike_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) ContextMenus.Dislike(item.Track.VideoId);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item)
            ContextMenus.ForRow(item).ShowAt((FrameworkElement)sender);
    }

    // Doppelklick auf einen Knopf der Zeile soll den Titel nicht abspielen
    private void Like_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;

    private void Mix_Click(object sender, RoutedEventArgs e)
    {
        if (_args is not null) _ = ShellPage.Current?.StartMixAsync(_args.BrowseId);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Save is not { } save || ShellPage.Current is not { } shell) return;
        var saved = !VM.IsSaved;
        VM.IsSaved = saved;
        if (!await shell.SetSavedAsync(save.PlaylistId, saved) && VM.Save == save) VM.IsSaved = !saved;
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Edit is not { } edit || ShellPage.Current is not { } shell) return;
        if (await shell.EditPlaylistAsync(edit) is not { } changed || VM.Edit != edit) return;
        VM.ApplyEdit(changed);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Edit is { } edit && ShellPage.Current is { } shell) await shell.DeletePlaylistAsync(edit);
    }

    private void Artist_Click(object sender, RoutedEventArgs e)
    {
        if (_args is not null) ShellPage.Current?.OpenArtist(_args.BrowseId[4..], VM.Title);
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_args is not null) _ = VM.LoadAsync(_args);
    }
}
