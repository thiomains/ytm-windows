using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.ViewModels;

/// <summary>Überschrift einer Gruppe im Verlauf („Heute“, „Gestern“ …).</summary>
public sealed record HistoryHeaderRow(string Title)
{
    public override string ToString() => Title; // Name für Screenreader
}

/// <summary>
/// Verlauf (3C.4): Gruppen mit Überschrift, darunter die Titel. Eine flache Liste aus <see cref="HistoryHeaderRow"/>
/// und <see cref="TrackItemViewModel"/>, damit die ListView virtualisieren kann.
/// </summary>
public sealed partial class HistoryViewModel(YouTubeMusicApi api, PlaybackService playback, LikeService likes) : ObservableObject
{
    private CancellationTokenSource? _cts;
    public ObservableCollection<object> Rows { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public bool HasContent => Rows.Count > 0;

    /// <summary>Ein Entfernen ist fehlgeschlagen (Meldung für die Seite); die Zeile ist schon zurückgekehrt.</summary>
    public event EventHandler<string>? RemoveFailed;

    public async Task LoadAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Rows.Clear();
        Error = null;
        IsEmpty = false;
        IsLoading = true;
        try
        {
            var groups = await api.GetHistoryAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            var current = playback.Current?.VideoId;
            foreach (var group in groups)
            {
                Rows.Add(new HistoryHeaderRow(group.Title));
                foreach (var track in group.Tracks)
                {
                    likes.Remember(track.VideoId, track.Like);
                    var row = new TrackItemViewModel(track, 0)
                    {
                        IsPlaying = track.VideoId == current,
                        Like = likes.Get(track.VideoId) ?? LikeStatus.Indifferent,
                    };
                    if (track.HistoryRemoveToken is not null) row.RemoveFromHistory = () => _ = RemoveAsync(row);
                    Rows.Add(row);
                }
            }
            IsEmpty = Rows.Count == 0;
            OnPropertyChanged(nameof(HasContent));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    /// <summary>
    /// „Aus Verlauf entfernen“: Die Zeile verschwindet sofort (mit ihrer Überschrift, wenn die Gruppe leer wird)
    /// und kommt an ihren Platz zurück, wenn YouTube ablehnt.
    /// </summary>
    public async Task RemoveAsync(TrackItemViewModel row)
    {
        if (row.Track.HistoryRemoveToken is not { } token) return;
        var index = Rows.IndexOf(row);
        if (index < 0) return;
        HistoryHeaderRow? header = null;
        var headerIndex = index - 1;
        var lastInGroup = Rows[headerIndex] is HistoryHeaderRow && (index + 1 >= Rows.Count || Rows[index + 1] is HistoryHeaderRow);
        Rows.RemoveAt(index);
        if (lastInGroup)
        {
            header = (HistoryHeaderRow)Rows[headerIndex];
            Rows.RemoveAt(headerIndex);
        }
        IsEmpty = Rows.Count == 0;
        OnPropertyChanged(nameof(HasContent));

        string? error;
        try { error = await api.RemoveFromHistoryAsync(token) ? null : "YouTube hat den Eintrag nicht entfernt."; }
        catch (Exception ex) { error = Ui.ErrorText(ex); }
        if (error is null) return;

        if (header is not null) Rows.Insert(Math.Min(headerIndex, Rows.Count), header);
        Rows.Insert(Math.Min(index, Rows.Count), row);
        IsEmpty = false;
        OnPropertyChanged(nameof(HasContent));
        RemoveFailed?.Invoke(this, "Der Titel konnte nicht aus dem Verlauf entfernt werden. " + error);
    }

    private List<Track> Snapshot() => Rows.OfType<TrackItemViewModel>().Select(t => t.Track).ToList();

    public bool CanPlay => Rows.OfType<TrackItemViewModel>().Any(t => t.Track.IsAvailable);

    public void PlayFrom(TrackItemViewModel item)
    {
        if (!item.Track.IsAvailable) return;
        var index = Rows.OfType<TrackItemViewModel>().ToList().IndexOf(item);
        if (index >= 0) playback.PlayList(Snapshot(), index, playback.IsShuffle);
    }

    public void ToggleLike(TrackItemViewModel item)
    {
        if (item.Track.IsAvailable) _ = likes.ToggleLikeAsync(item.Track.VideoId);
    }

    public void Attach()
    {
        playback.PropertyChanged += OnPlaybackChanged;
        likes.Changed += OnLikeChanged;
        foreach (var t in Rows.OfType<TrackItemViewModel>()) t.Like = likes.Get(t.Track.VideoId) ?? t.Like;
    }

    public void Detach()
    {
        playback.PropertyChanged -= OnPlaybackChanged;
        likes.Changed -= OnLikeChanged;
        _cts?.Cancel();
    }

    private void OnLikeChanged(object? sender, LikeChangedEventArgs e)
    {
        foreach (var t in Rows.OfType<TrackItemViewModel>())
            if (t.Track.VideoId == e.VideoId) t.Like = e.Status;
    }

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlaybackService.Current)) return;
        var id = playback.Current?.VideoId;
        foreach (var t in Rows.OfType<TrackItemViewModel>()) t.IsPlaying = t.Track.VideoId == id;
    }
}
