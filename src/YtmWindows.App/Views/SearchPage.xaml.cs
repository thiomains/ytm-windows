using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Services;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Views;

/// <summary>
/// Suchergebnis (2E): Top-Ergebnis-Karte und Regale aus der Antwort, Klicks über <see cref="ShellPage.Open"/>.
/// Die Seite bleibt zwischengespeichert: Zurück zur selben Anfrage lädt nicht neu und behält die Scrollposition.
/// </summary>
public sealed partial class SearchPage : Page
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    public SearchViewModel VM { get; } = App.Services.GetRequiredService<SearchViewModel>();

    public SearchPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
    }

    /// <summary>So nah am Ende (in Pixeln) werden weitere Treffer geladen.</summary>
    private const double LoadMoreDistance = 800;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.LoadMoreFailed += OnLoadMoreFailed;
        if (e.Parameter is not SearchArgs args) return;
        if (args == VM.Args && (VM.HasContent || VM.IsLoading)) return;
        Scroller.ChangeView(null, 0, null, true);
        _ = LoadAsync(args);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => VM.LoadMoreFailed -= OnLoadMoreFailed;

    private static void OnLoadMoreFailed(object? sender, string message) => ShellPage.Current?.ShowError(message);

    private async Task LoadAsync(SearchArgs args)
    {
        await VM.LoadAsync(args);
        LoadMoreIfNearEnd();
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => LoadMoreIfNearEnd();

    // Auch wenn die ersten Treffer das Fenster noch nicht füllen oder gerade welche dazukamen
    private void Content_SizeChanged(object sender, SizeChangedEventArgs e) => LoadMoreIfNearEnd();

    private void LoadMoreIfNearEnd()
    {
        if (!VM.HasMore || VM.IsLoadingMore || VM.IsLoading) return;
        if (Scroller.ScrollableHeight - Scroller.VerticalOffset < LoadMoreDistance) _ = VM.LoadMoreAsync();
    }

    /// <summary>Filter wechseln ersetzt den Eintrag im Verlauf, „Zurück“ führt also nicht durch alle Filter.</summary>
    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Chip chip) ShellPage.Current?.OpenSearch(VM.SelectChip(chip), replace: true);
    }

    /// <summary>„Meintest du“ sucht nach dem Vorschlag, „Stattdessen suchen nach“ nach der ursprünglichen Anfrage.</summary>
    private void Correction_Click(object sender, RoutedEventArgs e)
    {
        if (VM.CorrectionTarget is { } args) ShellPage.Current?.OpenSearch(args);
    }

    private void TopTarget_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Top is { } top) ShellPage.Current?.Open(top.Top.Target);
    }

    /// <summary>
    /// „Wiedergeben“ bei einem Titel spielt ihn wie jeden Titel mit Mix dahinter; Album/Playlist, Zufallsmix und Mix
    /// laufen über next mit dem Ziel des Knopfs.
    /// </summary>
    private void TopButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TopResultButtonViewModel { Button: var button } || VM.Top is not { } top) return;
        if (button.Action == TopResultAction.Play && top.Top.Target is SongItem song)
            ShellPage.Current?.Open(song);
        else
            _ = _playback.PlayMixAsync(button.Endpoint);
    }

    private void TopCard_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement target || ContextMenus.For(VM.Top?.Top.Target) is not { } menu) return;
        if (e.TryGetPosition(target, out var point)) menu.ShowAt(target, point);
        else menu.ShowAt(target);
        e.Handled = true;
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Args is { } args) _ = LoadAsync(args);
    }
}
