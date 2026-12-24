using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Views;

/// <summary>
/// Startseite (FEmusic_home): Chips, Regale über <see cref="Controls.ShelfView"/>, Nachladen beim Scrollen.
/// Die Seite bleibt im Frame zwischengespeichert (Zurück lädt nicht neu); „Aktualisieren“ lädt neu.
/// </summary>
public sealed partial class HomePage : Page
{
    public HomeViewModel VM { get; } = App.Services.GetRequiredService<HomeViewModel>();

    /// <summary>The pointer must stay on an entry this long before the colour wash follows, so crossing the page changes nothing.</summary>
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(120);

    private string? _firstCover;
    private int _hover;

    public HomePage()
    {
        InitializeComponent();
        // Eine Instanz je Shell: Zurück und erneuter Klick in der Seitenleiste laden nicht neu
        NavigationCacheMode = NavigationCacheMode.Required;
        // A wash behind the window belongs to albums and the player page; the start page stays plain
        if (Designs.Get<bool>("YtmCoverWash") && !Designs.Get<bool>("YtmWindowWash")) AddWash();
        if (Designs.Get<bool>("YtmPageHeadings")) FindName(nameof(Heading));
    }

    /// <summary>Creates the colour wash. A design without one never gets the element, so no covers are loaded for it either.</summary>
    private void AddWash()
    {
        FindName(nameof(Backdrop));
        Backdrop.Fallback = Designs.Get<Windows.UI.Color>("YtmHomeWashColor");
        VM.Shelves.CollectionChanged += (_, _) =>
        {
            // Shelves added while scrolling leave the colour alone, only a new feed starts over
            var cover = FirstCover();
            if (cover == _firstCover) return;
            _firstCover = cover;
            _hover++;
            Backdrop.Url = cover;
        };
    }

    /// <summary>The colour wash blends over to the cover under the pointer and keeps its colour afterwards.</summary>
    private async void Shelf_ItemHovered(object? sender, ShelfItemViewModel entry)
    {
        if (Backdrop is null) return;
        var hover = ++_hover;
        await Task.Delay(HoverDelay);
        if (hover == _hover && entry.IsHovered && SmallCover(entry.Item) is { } url) Backdrop.Url = url;
    }

    /// <summary>Small cover of the first item in the feed (normally the quick picks), for the colour wash.</summary>
    private string? FirstCover()
    {
        foreach (var shelf in VM.Shelves)
            foreach (var item in shelf.Items)
                if (SmallCover(item) is { } url) return url;
        return null;
    }

    private static string? SmallCover(ShelfItem item) => Thumbnails.Best(item switch
    {
        SongItem song => song.Track.Thumbnails,
        TileItem tile => tile.Item.Thumbnails,
        _ => null,
    }, 60);

    /// <summary>So nah am Ende (in Pixeln) werden die nächsten Regale geladen.</summary>
    private const double LoadMoreDistance = 800;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.LoadMoreFailed += OnLoadMoreFailed;
        if (!VM.HasContent && !VM.IsLoading) _ = LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => VM.LoadMoreFailed -= OnLoadMoreFailed;

    private static void OnLoadMoreFailed(object? sender, string message) => ShellPage.Current?.ShowError(message);

    private async Task LoadAsync()
    {
        await VM.LoadAsync();
        LoadMoreIfNearEnd();
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => LoadMoreIfNearEnd();

    // Auch wenn die Regale den Bildschirm noch nicht füllen (großes Fenster) oder gerade welche dazukamen
    private void Content_SizeChanged(object sender, SizeChangedEventArgs e) => LoadMoreIfNearEnd();

    private void LoadMoreIfNearEnd()
    {
        if (!VM.HasMore || VM.IsLoadingMore || VM.IsLoading) return;
        if (Scroller.ScrollableHeight - Scroller.VerticalOffset < LoadMoreDistance) _ = VM.LoadMoreAsync();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        Scroller.ChangeView(null, 0, null, true);
        _ = LoadAsync();
    }

    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Chip chip) return;
        Scroller.ChangeView(null, 0, null, true);
        _ = SelectChipAsync(chip);
    }

    private async Task SelectChipAsync(Chip chip)
    {
        await VM.SelectChipAsync(chip);
        LoadMoreIfNearEnd();
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();
}
