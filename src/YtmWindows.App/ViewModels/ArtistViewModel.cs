using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.ViewModels;

/// <summary>Künstler oder Profil (UC…) für die <see cref="Views.ArtistPage"/>; Title bis die Antwort da ist.</summary>
public sealed record ArtistArgs(string BrowseId, string? Title = null);

/// <summary>
/// Künstler- bzw. Profilseite: Kopf, Top-Songs und Regale. Lebt so lange wie die (zwischengespeicherte)
/// ArtistPage; derselbe Künstler lädt beim Zurück nicht neu.
/// </summary>
public sealed partial class ArtistViewModel(YouTubeMusicApi api, PlaybackService playback, LikeService likes) : ObservableObject
{
    /// <summary>So viele Top-Songs zeigt die Seite; „Alle anzeigen“ führt zur ganzen Liste.</summary>
    private const int TopSongCount = 5;

    private CancellationTokenSource? _cts;

    public ObservableCollection<TrackItemViewModel> TopSongs { get; } = [];
    public ObservableCollection<Shelf> Shelves { get; } = [];
    [ObservableProperty] public partial string TopSongsTitle { get; set; } = "";
    [ObservableProperty] public partial bool HasTopSongs { get; set; }
    [ObservableProperty] public partial bool HasMoreSongs { get; set; }

    public ArtistArgs? Args { get; private set; }
    public ArtistDetails? Details { get; private set; }

    // x:Bind ruft Funktionen mit null-Argument nicht auf: Texte sind leer statt null, Sichtbarkeit über bool
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string MonthlyListeners { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial ImageSource? Avatar { get; set; }
    [ObservableProperty] public partial string? BannerUrl { get; set; }
    /// <summary>Small version of the picture in the head, for the colours of the page.</summary>
    [ObservableProperty] public partial string? CoverUrl { get; set; }
    [ObservableProperty] public partial bool ShowAvatar { get; set; }
    [ObservableProperty] public partial bool HasMonthlyListeners { get; set; }
    [ObservableProperty] public partial bool HasDescription { get; set; }
    [ObservableProperty] public partial bool HasShuffle { get; set; }
    [ObservableProperty] public partial bool HasMix { get; set; }
    [ObservableProperty] public partial bool CanSubscribe { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SubscribeText))] public partial bool IsSubscribed { get; set; }
    private bool _changingSubscription;

    /// <summary>„Abonnieren · 28,7 Mio.“ bzw. „Abonniert · 28,7 Mio.“.</summary>
    public string SubscribeText => string.Join(" · ", new[]
    {
        IsSubscribed ? "Abonniert" : "Abonnieren",
        Details?.Header?.Subscribers,
    }.Where(s => !string.IsNullOrEmpty(s)));
    [ObservableProperty] public partial bool HasHeader { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public bool HasContent => Details is not null;

    public async Task LoadAsync(ArtistArgs args)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Args = args;
        Show(null, args.Title);
        Error = null;
        IsLoading = true;
        try
        {
            var details = await api.GetArtistAsync(args.BrowseId, cts.Token);
            if (cts.IsCancellationRequested) return;
            Show(details, args.Title);
            IsEmpty = details.TopSongs is null && details.Shelves.Count == 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    private void Show(ArtistDetails? details, string? fallbackName)
    {
        Details = details;
        var header = details?.Header;
        IsEmpty = false;
        Name = header?.Name ?? fallbackName ?? "";
        MonthlyListeners = header?.MonthlyListeners ?? "";
        Description = header?.Description ?? "";
        // Banner sind breit: die URL nicht über Thumbnails.Best auf ein Quadrat umschreiben
        BannerUrl = header?.Banner.OrderByDescending(t => t.Width).FirstOrDefault()?.Url;
        var small = header?.Banner.OrderBy(t => t.Width).FirstOrDefault()?.Url ?? Thumbnails.Best(header?.Avatar, 60);
        CoverUrl = small?.StartsWith("//") == true ? "https:" + small : small;
        ShowAvatar = header is not null && header.Banner.Count == 0;
        Avatar = header is null ? null : Ui.Image(Thumbnails.Best(header.Avatar, 240), 120);
        HasHeader = header is not null;
        HasMonthlyListeners = MonthlyListeners.Length > 0;
        HasDescription = Description.Length > 0;
        HasShuffle = header?.Shuffle is not null;
        HasMix = header?.Mix is not null;
        CanSubscribe = header?.Subscription is not null;
        IsSubscribed = header?.Subscription?.IsSubscribed ?? false;
        OnPropertyChanged(nameof(SubscribeText));
        ShowTopSongs(details?.TopSongs);
        Shelves.Clear();
        foreach (var shelf in details?.Shelves ?? []) Shelves.Add(shelf);
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(HasContent));
    }

    private void ShowTopSongs(Shelf? shelf)
    {
        TopSongs.Clear();
        var current = playback.Current?.VideoId;
        foreach (var track in (shelf?.Items.OfType<SongItem>().Select(s => s.Track) ?? []).Take(TopSongCount))
        {
            likes.Remember(track.VideoId, track.Like);
            TopSongs.Add(new TrackItemViewModel(track, TopSongs.Count + 1)
            {
                IsPlaying = track.VideoId == current,
                Like = likes.Get(track.VideoId) ?? LikeStatus.Indifferent,
            });
        }
        TopSongsTitle = shelf?.Title ?? "Top-Songs";
        HasTopSongs = TopSongs.Count > 0;
        HasMoreSongs = shelf?.More?.BrowseId is not null;
    }

    /// <summary>
    /// Abonniert bzw. beendet das Abo: der Knopf zeigt es sofort, bei einem Fehler springt er zurück und der
    /// Fehlertext kommt zurück.
    /// </summary>
    public async Task<string?> SetSubscribedAsync(bool subscribe)
    {
        if (_changingSubscription || Details?.Header?.Subscription is not { } subscription) return null;
        var details = Details;
        _changingSubscription = true;
        IsSubscribed = subscribe;
        try
        {
            await api.SetSubscriptionAsync(subscription, subscribe);
            return null;
        }
        catch (Exception ex)
        {
            if (Details == details) IsSubscribed = !subscribe;
            return Loc.Get(subscribe ? "Error.SubscribeFailed" : "Error.UnsubscribeFailed", Ui.ErrorText(ex));
        }
        finally { _changingSubscription = false; }
    }

    public void ToggleLike(TrackItemViewModel item)
    {
        if (item.Track.IsAvailable) _ = likes.ToggleLikeAsync(item.Track.VideoId);
    }

    public void Attach()
    {
        playback.PropertyChanged += OnPlaybackChanged;
        likes.Changed += OnLikeChanged;
        var current = playback.Current?.VideoId;
        foreach (var t in TopSongs)
        {
            t.Like = likes.Get(t.Track.VideoId) ?? t.Like;
            t.IsPlaying = t.Track.VideoId == current;
        }
    }

    public void Detach()
    {
        playback.PropertyChanged -= OnPlaybackChanged;
        likes.Changed -= OnLikeChanged;
        // Weg, bevor die Antwort da war: abbrechen und beim nächsten Besuch neu laden
        if (!IsLoading) return;
        _cts?.Cancel();
        IsLoading = false;
    }

    private void OnLikeChanged(object? sender, LikeChangedEventArgs e)
    {
        foreach (var t in TopSongs)
            if (t.Track.VideoId == e.VideoId) t.Like = e.Status;
    }

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlaybackService.Current)) return;
        var id = playback.Current?.VideoId;
        foreach (var t in TopSongs) t.IsPlaying = t.Track.VideoId == id;
    }
}
