using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Views;

public sealed partial class LibraryPage : Page
{
    private LibrarySection _section;
    public LibraryViewModel VM { get; } = App.Services.GetRequiredService<LibraryViewModel>();

    public LibraryPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled; // "Back" without reloading
        VM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VM.Sorts)) SortMenu.Fill(SortButton, VM.Sorts, sort => _ = VM.LoadAsync(_section, sort));
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is not LibrarySection section) return;
        MarkChip(section);
        if (e.NavigationMode == NavigationMode.Back && section == _section && VM.Items.Count > 0) return;
        _section = section;
        NewPlaylistButton.Visibility = section == LibrarySection.Playlists ? Visibility.Visible : Visibility.Collapsed;
        _ = VM.LoadAsync(section);
    }

    private void MarkChip(LibrarySection section)
    {
        var tag = section.ToString().ToLowerInvariant();
        foreach (var chip in Chips.Children.OfType<Button>())
        {
            var selected = tag.Equals(chip.Tag);
            chip.Background = Ui.ChipBackground(selected);
            chip.Foreground = Ui.ChipForeground(selected);
        }
    }

    // Each chip is its own place in the history, as the side bar entries were before
    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) ShellPage.Current?.Show(tag);
    }

    private void History_Click(object sender, RoutedEventArgs e) => ShellPage.Current?.Show("history");

    private void Grid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryItemViewModel item)
            ShellPage.Current?.OpenPage(new TileItem(item.Item)); // auch gespeicherte Mixe als Liste, wie im Web
    }

    private void Grid_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void NewPlaylist_Click(object sender, RoutedEventArgs e) => _ = ShellPage.Current?.NewPlaylistAsync();

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = VM.LoadAsync(_section);
}
