using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.App.Views;
using YtmWindows.Core;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;
using VirtualKey = Windows.System.VirtualKey;

namespace YtmWindows.App.Controls;

/// <summary>
/// Rechts neben der Seite (3A), mit Tabs wie die Player-Seite im Web. „Nächster Titel“: die ganze Warteschlange,
/// der laufende Titel markiert; die Liste folgt jeder Änderung, baut sich dabei aber nicht neu auf
/// (<see cref="ListSync"/>). „Songtext“ und „Ähnliche“ gehören zum laufenden Titel und laden erst, wenn ihr Tab
/// sichtbar ist (<see cref="TrackPages"/>).
/// Unsichtbar tut das Panel nichts.
/// </summary>
public sealed partial class QueuePanel : UserControl
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    public PlaybackService Playback => _playback;
    private readonly TrackPages _pages = App.Services.GetRequiredService<TrackPages>();
    private readonly ObservableCollection<object> _rows = []; // Titelzeilen und die Autoplay-Trennzeile
    private static readonly object AutoplayKey = new();
    private readonly AutoplayHeaderViewModel _autoplay;
    private QueueEntry? _shownCurrent;
    private bool _syncQueued;
    private bool _open;
    private bool _dragging;
    private IReadOnlyList<QueueChip> _shownChips = [];
    private string _tab = "queue";
    private string? _lyricsFor; // videoId, dessen Songtext gezeigt wird bzw. gerade lädt
    private string? _relatedFor; // dasselbe für „Ähnliche“

    public QueuePanel()
    {
        InitializeComponent();
        SaveQueueText.Text = Loc.Get("Save");
        Ui.UpperCaseTabs(Tabs);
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
        else if (e.PropertyName == nameof(PlaybackService.Current)) ShowTabContent();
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
            ShowTabContent();
        }
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tab || tab == _tab) return;
        _tab = tab;
        var queue = tab == "queue";
        QueueHead.Visibility = Ui.Visible(queue);
        List.Visibility = Ui.Visible(queue);
        EmptyText.Visibility = Ui.Visible(queue && _rows.Count == 0);
        LyricsView.Visibility = Ui.Visible(tab == "lyrics");
        RelatedView.Visibility = Ui.Visible(tab == "related");
        if (queue)
        {
            _shownCurrent = null; // zurück zum laufenden Titel
            QueueSync();
        }
        ShowTabContent();
    }

    /// <summary>Lädt, was der sichtbare Tab zum laufenden Titel braucht (Warteschlange folgt über QueueSync).</summary>
    private void ShowTabContent()
    {
        if (!_open) return;
        if (_tab == "lyrics") _ = ShowLyricsAsync();
        else if (_tab == "related") _ = ShowRelatedAsync();
    }

    private async Task ShowLyricsAsync()
    {
        var videoId = _playback.Current?.VideoId;
        if (videoId == _lyricsFor && videoId is not null) return;
        _lyricsFor = videoId;
        LyricsText.Text = LyricsSource.Text = "";
        LyricsScroll.ChangeView(null, 0, null, true);
        if (videoId is null)
        {
            ShowLyricsMessage(Loc.Get("Queue_NothingPlaying"));
            return;
        }
        LyricsMessage.Visibility = Visibility.Collapsed;
        LyricsRing.IsActive = true;
        Lyrics? lyrics = null;
        string? error = null;
        try { lyrics = await _pages.GetLyricsAsync(videoId); }
        catch (Exception ex)
        {
            Log.Error($"Could not load lyrics for {videoId}", ex);
            error = Loc.Get("Queue_LyricsFailed", Ui.ErrorText(ex));
        }
        if (_lyricsFor != videoId) return; // inzwischen läuft ein anderer Titel
        LyricsRing.IsActive = false;
        if (error is not null)
        {
            _lyricsFor = null; // beim nächsten Zeigen neu versuchen
            ShowLyricsMessage(error);
        }
        else if (lyrics is null) ShowLyricsMessage(Loc.Get("Queue_NoLyrics"));
        else
        {
            LyricsText.Text = lyrics.Text;
            LyricsSource.Text = lyrics.Source ?? "";
        }
    }

    private async Task ShowRelatedAsync()
    {
        var videoId = _playback.Current?.VideoId;
        if (videoId == _relatedFor && videoId is not null) return;
        _relatedFor = videoId;
        RelatedShelves.ItemsSource = null;
        RelatedScroll.ChangeView(null, 0, null, true);
        RelatedMessage.Visibility = Visibility.Collapsed;
        if (videoId is null)
        {
            ShowMessage(RelatedRing, RelatedMessage, Loc.Get("Queue_NothingPlaying"));
            return;
        }
        RelatedRing.IsActive = true;
        ShelfPage? page = null;
        string? error = null;
        try { page = await _pages.GetRelatedAsync(videoId); }
        catch (Exception ex)
        {
            Log.Error($"Could not load related tracks for {videoId}", ex);
            error = Loc.Get("Queue_RelatedFailed", Ui.ErrorText(ex));
        }
        if (_relatedFor != videoId) return;
        RelatedRing.IsActive = false;
        if (error is not null)
        {
            _relatedFor = null;
            ShowMessage(RelatedRing, RelatedMessage, error);
        }
        else if (page is not { Shelves.Count: > 0 }) ShowMessage(RelatedRing, RelatedMessage, Loc.Get("Queue_NoRelated"));
        // Song-Raster brauchen mehrere Spalten; im schmalen Panel stehen die Titel untereinander
        else RelatedShelves.ItemsSource = page.Shelves
            .Select(s => s.Layout == ShelfLayout.SongGrid ? s with { Layout = ShelfLayout.List } : s).ToList();
    }

    private void ShowLyricsMessage(string text) => ShowMessage(LyricsRing, LyricsMessage, text);

    private static void ShowMessage(ProgressRing ring, TextBlock message, string text)
    {
        ring.IsActive = false;
        message.Text = text;
        message.Visibility = Visibility.Visible;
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
        EmptyText.Visibility = Ui.Visible(_tab == "queue" && _rows.Count == 0);
        _autoplay.Hint = !_playback.Autoplay ? Loc.Get("Queue_AutoplayOff")
            : firstAutoplay >= 0 ? Loc.Get("Queue_AutoplayRelated")
            : _playback.Repeat != RepeatMode.Off ? Loc.Get("Queue_AutoplayRepeat")
            : Loc.Get("Queue_AutoplayEnd");

        var chips = _playback.QueueChips;
        if (!chips.SequenceEqual(_shownChips))
        {
            Chips.ItemsSource = _shownChips = chips;
            ChipBar.Visibility = Ui.Visible(_tab == "queue" && chips.Count > 0);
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

    // Alles über der Autoplay-Trennzeile, also auch Gespieltes und der Mix, in der Reihenfolge der Liste
    private void SaveQueue_Click(object sender, RoutedEventArgs e)
    {
        var tracks = _playback.QueueEntries.Where(q => !q.IsAutoplay).Select(q => q.Track).ToList();
        if (tracks.Count == 0) ShellPage.Current?.ShowInfo(Loc.Get("QueueEmpty.Text"));
        else _ = ShellPage.Current?.AddToPlaylistAsync(tracks);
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
