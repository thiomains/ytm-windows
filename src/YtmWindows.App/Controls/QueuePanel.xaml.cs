using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.Controls;

/// <summary>
/// „Nächster Titel“ rechts neben der Seite (3A): die ganze Warteschlange, der laufende Titel markiert. Die Liste
/// folgt jeder Änderung, baut sich dabei aber nicht neu auf (<see cref="ListSync"/>). Unsichtbar tut sie nichts.
/// </summary>
public sealed partial class QueuePanel : UserControl
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly ObservableCollection<object> _rows = []; // Titelzeilen und die Autoplay-Trennzeile
    private static readonly object AutoplayKey = new();
    private readonly AutoplayHeaderViewModel _autoplay;
    private QueueEntry? _shownCurrent;
    private bool _syncQueued;
    private bool _open;
    private bool _dragging;
    private IReadOnlyList<QueueChip> _shownChips = [];

    public QueuePanel()
    {
        InitializeComponent();
        _autoplay = new AutoplayHeaderViewModel(_playback);
        List.ItemsSource = _rows;
        Loaded += (_, _) =>
        {
            _playback.QueueChanged += QueueSync;
            _playback.PropertyChanged += OnPlaybackChanged;
            QueueSync();
        };
        Unloaded += (_, _) =>
        {
            _playback.QueueChanged -= QueueSync;
            _playback.PropertyChanged -= OnPlaybackChanged;
        };
    }

    // Schalter und „Wiederholen“ ändern den Hinweis, auch wenn die Liste gleich bleibt
    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackService.Autoplay) or nameof(PlaybackService.Repeat)) QueueSync();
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
        if (_dragging) return; // die Liste nicht unter dem Zeiger umbauen; DragItemsCompleted holt es nach
        var entries = _playback.QueueEntries;
        var keys = new List<object>(entries.Count + 1);
        keys.AddRange(entries);
        var firstAutoplay = -1;
        for (var i = 0; i < entries.Count && firstAutoplay < 0; i++)
            if (entries[i].IsAutoplay) firstAutoplay = i;
        if (entries.Count > 0) keys.Insert(firstAutoplay < 0 ? entries.Count : firstAutoplay, AutoplayKey);
        ListSync.Apply(_rows, keys, r => r is QueueRowViewModel q ? q.Entry : AutoplayKey,
            k => k is QueueEntry entry ? new QueueRowViewModel(entry) : _autoplay);

        var current = _playback.CurrentEntry;
        QueueRowViewModel? row = null;
        foreach (var r in _rows.OfType<QueueRowViewModel>())
            if (r.IsCurrent = ReferenceEquals(r.Entry, current)) row = r;
        EmptyText.Visibility = Ui.Visible(_rows.Count == 0);
        _autoplay.Hint = !_playback.Autoplay ? "Es werden keine ähnlichen Titel angehängt."
            : firstAutoplay >= 0 ? "Ähnliche Titel, passend zu deiner Liste"
            : _playback.Repeat != RepeatMode.Off ? "Bei „Wiederholen“ läuft die Liste erneut."
            : "Ähnliche Titel folgen, wenn die Liste zu Ende geht.";

        var chips = _playback.QueueChips;
        if (!chips.SequenceEqual(_shownChips))
        {
            Chips.ItemsSource = _shownChips = chips;
            ChipBar.Visibility = Ui.Visible(chips.Count > 0);
        }

        if (ReferenceEquals(current, _shownCurrent) || row is null) return;
        _shownCurrent = current;
        // Erst nach dem Layout kennt die Liste neue Zeilen
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_rows.Contains(row)) List.ScrollIntoView(row, ScrollIntoViewAlignment.Leading);
        });
    }

    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is QueueChip { IsSelected: false } chip)
            _ = _playback.SelectChipAsync(chip);
    }

    private void List_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items is not [QueueRowViewModel]) e.Cancel = true; // die Trennzeile bleibt, wo sie ist
        else _dragging = true;
    }

    // Die ListView hat die Zeile schon verschoben; die Warteschlange zieht nach
    private void List_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        _dragging = false;
        if (args.Items is [QueueRowViewModel row])
        {
            var at = _rows.IndexOf(row);
            var header = _rows.IndexOf(_autoplay);
            var below = header >= 0 && header < at;
            _playback.Move(row.Entry, below ? at - 1 : at, below);
        }
        QueueSync();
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
