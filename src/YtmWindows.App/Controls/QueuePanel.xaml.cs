using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
/// To the right of the page (3A), with tabs like the player page on the web. "Up next": the whole queue with the
/// current song marked; the list follows every change without being rebuilt
/// (<see cref="ListSync"/>). "Lyrics" (<see cref="LyricsView"/>) and "Related" belong to the current song
/// and only load once their tab is visible (<see cref="TrackPages"/>).
/// While hidden, the panel does nothing.
/// </summary>
public sealed partial class QueuePanel : UserControl
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    public PlaybackService Playback => _playback;
    private readonly TrackPages _pages = App.Services.GetRequiredService<TrackPages>();
    private readonly ObservableCollection<object> _rows = []; // song rows and the autoplay divider
    private static readonly object AutoplayKey = new();
    private readonly AutoplayHeaderViewModel _autoplay;
    private QueueEntry? _shownCurrent;
    private bool _syncQueued;
    private bool _open;
    private bool _dragging;
    private IReadOnlyList<QueueChip> _shownChips = [];
    private string _tab = "queue";
    private string? _relatedFor; // videoId whose "Related" is shown or loading

    /// <summary>For closing the app, see <see cref="Views.ShellPage.StopTimers"/>.</summary>
    public void StopTimers() => Lyrics.StopTimers();

    public QueuePanel()
    {
        InitializeComponent();
        SaveQueueText.Text = Loc.Get("Save");
        Ui.UpperCaseTabs(Tabs);
        _autoplay = new AutoplayHeaderViewModel(_playback);
        List.ItemsSource = _rows;
        AutomationProperties.SetName(List, Loc.Get("Queue.AutomationProperties.Name"));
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

    // The switch and "Repeat" change the hint even if the list stays the same
    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackService.Autoplay) or nameof(PlaybackService.Repeat)) QueueSync();
        else if (e.PropertyName == nameof(PlaybackService.Current)) ShowTabContent();
    }

    /// <summary>Space above the tabs, for a panel that reaches up behind the header of the window.</summary>
    public double HeadRoom
    {
        get => Root.Padding.Top;
        set => Root.Padding = new Thickness(0, value, 0, 0);
    }

    /// <summary>Fill of the panel; the player page may use another one than the panel next to the page.</summary>
    public Brush PaneBackground
    {
        get => Root.Background;
        set => Root.Background = value;
    }

    public bool IsOpen
    {
        get => _open;
        set
        {
            _open = value;
            Visibility = Ui.Visible(value);
            Lyrics.IsActive = value && _tab == "lyrics";
            if (!value) return;
            _shownCurrent = null; // scroll to the current song on opening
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
        Lyrics.IsActive = _open && tab == "lyrics";
        RelatedView.Visibility = Ui.Visible(tab == "related");
        if (tab == "related") Fade.In(RelatedView);
        else if (queue)
        {
            Fade.In(QueueHead);
            Fade.In(List);
        }
        if (queue)
        {
            _shownCurrent = null; // back to the current song
            QueueSync();
        }
        ShowTabContent();
    }

    /// <summary>Loads what the visible tab needs for the current song (the queue follows through QueueSync).</summary>
    private void ShowTabContent()
    {
        if (_open && _tab == "related") _ = ShowRelatedAsync();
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
        // Song grids need several columns; in the narrow panel the songs are stacked
        else
        {
            RelatedShelves.ItemsSource = page.Shelves
                .Select(s => s.Layout == ShelfLayout.SongGrid ? s with { Layout = ShelfLayout.List } : s).ToList();
            Fade.In(RelatedShelves);
        }
    }

    private static void ShowMessage(ProgressRing ring, TextBlock message, string text)
    {
        ring.IsActive = false;
        message.Text = text;
        message.Visibility = Visibility.Visible;
    }

    // Show several changes made in one go (new list, then mix state) only once
    private void QueueSync()
    {
        if (!_open || _syncQueued) return;
        _syncQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, Sync);
    }

    private void Sync()
    {
        _syncQueued = false;
        if (_dragging) return; // do not rebuild the list under the pointer; DragItemsCompleted catches up
        var entries = _playback.QueueEntries;
        var keys = new List<object>(entries.Count + 1);
        keys.AddRange(entries);
        var firstAutoplay = -1;
        for (var i = 0; i < entries.Count && firstAutoplay < 0; i++)
            if (entries[i].IsAutoplay) firstAutoplay = i;
        if (entries.Count > 0) keys.Insert(firstAutoplay < 0 ? entries.Count : firstAutoplay, AutoplayKey);
        RowMoves.Show(List, () => ListSync.Apply(_rows, keys, r => r is QueueRowViewModel q ? q.Entry : AutoplayKey,
            k => k is QueueEntry entry ? new QueueRowViewModel(entry) : _autoplay));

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
        // The list only knows new rows after the layout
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
        if (e.Items is not [QueueRowViewModel]) e.Cancel = true; // the divider stays where it is
        else _dragging = true;
    }

    // The ListView has already moved the row; the queue follows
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

    // Everything above the autoplay divider, so also played songs and the mix, in the order of the list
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

    private void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) RowMoves.Rest(args.ItemContainer);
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
        if (RowOf(sender) is { } row) row.IsPointerOver = true;
    }

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) row.IsPointerOver = false;
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) ContextMenus.ShowAtButton(ContextMenus.ForQueued(row.Entry), sender);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _playback.Remove(row.Entry);
    }
}
