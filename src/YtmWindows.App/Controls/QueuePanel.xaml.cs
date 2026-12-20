using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.Controls;

/// <summary>
/// „Nächster Titel“ rechts neben der Seite (3A): die ganze Warteschlange, der laufende Titel markiert. Die Liste
/// folgt jeder Änderung, baut sich dabei aber nicht neu auf (<see cref="ListSync"/>). Unsichtbar tut sie nichts.
/// </summary>
public sealed partial class QueuePanel : UserControl
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly ObservableCollection<QueueRowViewModel> _rows = [];
    private QueueEntry? _shownCurrent;
    private bool _syncQueued;
    private bool _open;

    public QueuePanel()
    {
        InitializeComponent();
        List.ItemsSource = _rows;
        Loaded += (_, _) => { _playback.QueueChanged += QueueSync; QueueSync(); };
        Unloaded += (_, _) => _playback.QueueChanged -= QueueSync;
    }

    public bool IsOpen
    {
        get => _open;
        set
        {
            _open = value;
            Visibility = Ui.Visible(value);
            if (!value) return;
            _shownCurrent = null; // beim Öffnen zum laufenden Titel scrollen
            QueueSync();
        }
    }

    // Mehrere Änderungen in einem Zug (neue Liste, dann Mix-Stand) nur einmal zeigen
    private void QueueSync()
    {
        if (!_open || _syncQueued) return;
        _syncQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, Sync);
    }

    private void Sync()
    {
        _syncQueued = false;
        ListSync.Apply(_rows, _playback.QueueEntries, r => r.Entry, e => new QueueRowViewModel(e));
        var current = _playback.CurrentEntry;
        QueueRowViewModel? row = null;
        foreach (var r in _rows)
            if (r.IsCurrent = ReferenceEquals(r.Entry, current)) row = r;
        EmptyText.Visibility = Ui.Visible(_rows.Count == 0);

        if (ReferenceEquals(current, _shownCurrent) || row is null) return;
        _shownCurrent = current;
        // Erst nach dem Layout kennt die Liste neue Zeilen
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_rows.Contains(row)) List.ScrollIntoView(row, ScrollIntoViewAlignment.Leading);
        });
    }

    private static QueueRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as QueueRowViewModel;

    private void List_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is QueueRowViewModel row) _playback.JumpTo(row.Entry);
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete || List.SelectedItem is not QueueRowViewModel row) return;
        e.Handled = true;
        _playback.Remove(row.Entry);
    }

    private void Row_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) row.IsHovered = true;
    }

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) row.IsHovered = false;
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) ContextMenus.ForQueued(row.Entry).ShowAt((FrameworkElement)sender);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _playback.Remove(row.Entry);
    }
}
