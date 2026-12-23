using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;

namespace YtmWindows.App.Views;

/// <summary>Verlauf (3C.4): Titel nach Gruppen, Entfernen über Menü und Entf.</summary>
public sealed partial class HistoryPage : Page
{
    public HistoryViewModel VM { get; } = App.Services.GetRequiredService<HistoryViewModel>();

    public HistoryPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.Attach();
        VM.RemoveFailed += OnRemoveFailed;
        _ = VM.LoadAsync(); // der Verlauf ändert sich ständig: bei jedem Besuch neu
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        VM.Detach();
        VM.RemoveFailed -= OnRemoveFailed;
    }

    private void OnRemoveFailed(object? sender, string message) => ShellPage.Current?.ShowError(message);

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is TrackItemViewModel item) VM.PlayFrom(item);
    }

    // One click on ▶ (cover or number) plays; the rest of the row needs a double click. The playing row is left alone,
    // so a second click does not start the song again.
    private void Cover_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel { IsPlaying: false } item) VM.PlayFrom(item);
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (List.SelectedItem is not TrackItemViewModel item) return;
        if (e.Key == VirtualKey.Enter) { VM.PlayFrom(item); e.Handled = true; }
        else if (e.Key == VirtualKey.Delete && item.RemoveFromHistory is { } remove) { remove(); e.Handled = true; }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Rows.OfType<TrackItemViewModel>().FirstOrDefault(t => t.Track.IsAvailable) is { } first) VM.PlayFrom(first);
    }

    private void Row_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) item.IsHovered = true;
    }

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) item.IsHovered = false;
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

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) VM.ToggleLike(item);
    }

    private void Like_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = VM.LoadAsync();
}

/// <summary>Überschrift einer Gruppe oder Titelzeile.</summary>
public sealed partial class HistoryTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Header { get; set; }
    public DataTemplate? Track { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is HistoryHeaderRow ? Header : Track;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>Headings have no fill of their own in designs whose song rows have one.</summary>
public sealed partial class HistoryStyleSelector : StyleSelector
{
    public Style? Header { get; set; }
    public Style? Track { get; set; }

    protected override Style? SelectStyleCore(object item, DependencyObject container) => item is HistoryHeaderRow ? Header : Track;
}
