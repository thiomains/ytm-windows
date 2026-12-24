using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Models;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;

namespace YtmWindows.App.ViewModels;

/// <param name="Params">Aus einem „Alle anzeigen“-Link (z. B. Sortierung der Top-Songs).</param>
public sealed record TrackListArgs(string BrowseId, string? Title = null, IReadOnlyList<Thumbnail>? Thumbnails = null,
    string? Params = null);

/// <summary>A row or tile that shows its buttons while the pointer is on it, and as long as its menu is open.</summary>
public abstract class HoverViewModel : ObservableObject
{
    private bool _pointerOver, _menuOpen;

    public bool IsHovered => _pointerOver || _menuOpen;

    /// <summary>Set by the lists when the pointer comes and goes.</summary>
    public bool IsPointerOver
    {
        get => _pointerOver;
        set => Set(ref _pointerOver, value);
    }

    /// <summary>Set by <see cref="ContextMenus"/>; the pointer leaves the row for the menu, which would hide its button.</summary>
    public bool IsMenuOpen
    {
        get => _menuOpen;
        set => Set(ref _menuOpen, value);
    }

    /// <summary>Raises the changes of everything that depends on <see cref="IsHovered"/>.</summary>
    protected abstract void OnHoverChanged();

    private void Set(ref bool field, bool value, [CallerMemberName] string? name = null)
    {
        var before = IsHovered;
        if (!SetProperty(ref field, value, name) || IsHovered == before) return;
        OnPropertyChanged(nameof(IsHovered));
        OnHoverChanged();
    }
}

/// <summary>Grundlage der Kachel-Vorlagen in Styles/Templates.xaml (Mediathek und Regale).</summary>
public abstract class TileViewModel : HoverViewModel
{
    public abstract string Title { get; }
    public abstract string Subtitle { get; }
    public abstract bool IsArtist { get; }
    public abstract ImageSource? Cover { get; }
    /// <summary>Symbol, solange kein Cover geladen ist.</summary>
    public virtual string PlaceholderGlyph => "\uE8D6";

    protected override void OnHoverChanged() => OnPropertyChanged(nameof(HoverPlayVisible));

    /// <summary>▶ over a row cover while hovered.</summary>
    public bool HoverPlayVisible => IsHovered && CanPlay;

    /// <summary>The hover play button makes sense (user profiles have no mix to play).</summary>
    public virtual bool CanPlay => !(IsArtist && Subtitle.StartsWith("Profil"));

    /// <summary>Song to prepare while this is on screen; null for everything that is not one playable song.</summary>
    public virtual string? PreloadId => null;

    /// <summary>Name der Kachel für Screenreader (sonst der Typname).</summary>
    public override string ToString() => string.IsNullOrEmpty(Subtitle) ? Title : $"{Title}, {Subtitle}";
}

public sealed class LibraryItemViewModel(LibraryItem item) : TileViewModel
{
    private ImageSource? _cover;
    public LibraryItem Item { get; } = item;
    public override string Title => Item.Title;
    public override string Subtitle => Item.Subtitle ?? "";
    public override bool IsArtist => Item.Kind == LibraryItemKind.Artist;
    public override ImageSource? Cover => _cover ??= Ui.Image(Thumbnails.Best(Item.Thumbnails, 360), 180);
}

/// <summary>Eintrag eines Regals (<see cref="ShelfItem"/>): als Kachel oder als Zeile darstellbar.</summary>
public sealed class ShelfItemViewModel(ShelfItem item) : TileViewModel
{
    private ImageSource? _cover, _smallCover, _largeCover;
    public ShelfItem Item { get; } = item;

    /// <summary>In der Kurzwahl angepinnt (3B.6); ändert sich über das Menü.</summary>
    public bool IsPinned { get; set; } = item.Feedback?.IsPinned ?? false;

    /// <summary>Nimmt den Eintrag aus seinem Regal („Kein Interesse“) und gibt zurück, wie er wieder hineinkommt.</summary>
    public Func<Action>? Hide { get; set; }

    private Track? Song => (Item as SongItem)?.Track;
    private LibraryItem? Tile => (Item as TileItem)?.Item;
    private GenreItem? Genre => Item as GenreItem;

    public bool IsSong => Song is not null;

    /// <summary>Stimmung, Genre oder Einstieg von Entdecken: ein Knopf mit Farbstreifen statt einer Kachel (3D).</summary>
    public bool IsGenre => Genre is not null;

    /// <summary>Entry at the top of Explore (no colour, with a symbol): drawn as a large tile (6D.9).</summary>
    public bool IsEntry => Genre is { Color: 0, Icon: not null };

    /// <summary>Symbol of an Explore entry from the icon type of the answer.</summary>
    public string EntryGlyph => Genre?.Icon switch
    {
        "MUSIC_NEW_RELEASE" => "\uE8D6",
        "TRENDING_UP" => "\uE9D2",
        "STICKER_EMOTICON" => "\uE76E",
        _ => "\uE8B9",
    };

    /// <summary>Place in a chart, null elsewhere.</summary>
    public string? Rank => Item.Rank;

    public string TrendMark => Item.Trend switch
    {
        ChartTrend.Up => "\u25B2",
        ChartTrend.Down => "\u25BC",
        ChartTrend.Same => "\u25CF",
        _ => "",
    };

    public Brush TrendBrush => Item.Trend switch
    {
        ChartTrend.Up => Ui.AppBrush("TrendUpBrush"),
        ChartTrend.Down => Ui.AppBrush("TrendDownBrush"),
        _ => Ui.AppBrush("YtmTextTertiaryBrush"),
    };

    public string TrendName => Item.Trend switch
    {
        ChartTrend.Up => Loc.Get("Trend_Up"),
        ChartTrend.Down => Loc.Get("Trend_Down"),
        ChartTrend.Same => Loc.Get("Trend_Same"),
        _ => "",
    };

    /// <summary>Farbstreifen des Knopfs; die Einstiege oben auf Entdecken (ohne Farbe) tragen das Rot der App.</summary>
    public Brush GenreBrush => Genre is { Color: not 0 } g
        ? new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(g.Color >> 24), (byte)(g.Color >> 16), (byte)(g.Color >> 8), (byte)g.Color))
        : Ui.AppBrush("BrandBrush");

    public override string Title => Song?.Title ?? Tile?.Title ?? Genre?.Title ?? "";

    public override string Subtitle => Song is { } t
        ? string.Join(" • ", new[] { t.ArtistsText, t.Album?.Name }.Where(s => !string.IsNullOrEmpty(s)))
        : Tile?.Subtitle ?? "";

    public override bool IsArtist => Tile?.Kind == LibraryItemKind.Artist;
    public override string PlaceholderGlyph => IsSong ? "\uEC4F" : IsArtist ? "\uE77B" : "\uE8D6";
    public override bool CanPlay => !IsGenre && Song?.IsAvailable != false && base.CanPlay;

    /// <summary>Album, playlist or mix in the quick picks: gets a "›" after its title.</summary>
    public bool IsCollection => Tile is not null && !IsArtist;

    /// <summary>Video id of a song entry, for the thumbs in its row.</summary>
    public string? VideoId => Song?.VideoId;
    public override string? PreloadId => Song.PreloadId();

    private LikeStatus _like;

    /// <summary>Like status of a song entry, read from the like cache when the pointer enters the row.</summary>
    public LikeStatus Like
    {
        get => _like;
        set
        {
            if (SetProperty(ref _like, value))
            {
                OnPropertyChanged(nameof(IsLiked));
                OnPropertyChanged(nameof(IsDisliked));
            }
        }
    }

    public bool IsLiked => Like == LikeStatus.Like;
    public bool IsDisliked => Like == LikeStatus.Dislike;
    public string Duration => Ui.Duration(Song?.Duration);

    private IReadOnlyList<Thumbnail>? Thumbs => Song?.Thumbnails ?? Tile?.Thumbnails;
    public override ImageSource? Cover => _cover ??= Ui.Image(Thumbnails.Best(Thumbs, 360), 180);
    public ImageSource? LargeCover => _largeCover ??= Ui.Image(Thumbnails.Best(Thumbs, 544), 440);
    public ImageSource? SmallCover => _smallCover ??= Ui.Image(Thumbnails.Best(Thumbs, 120), 48);
}

public sealed partial class TrackItemViewModel(Track track, int number) : HoverViewModel
{
    private ImageSource? _cover;
    public Track Track { get; } = track;

    /// <summary>Platz in der Liste (ab 1); ändert sich beim Entfernen und Umsortieren in eigenen Playlists.</summary>
    [ObservableProperty] public partial int Number { get; set; } = number;

    /// <summary>„Aus Playlist entfernen“, nur in eigenen Playlists gesetzt (3B.3).</summary>
    public Action? RemoveFromPlaylist { get; set; }

    /// <summary>„Aus Verlauf entfernen“, nur auf der Verlaufsseite gesetzt (3C.4).</summary>
    public Action? RemoveFromHistory { get; set; }
    public string Title => Track.Title;
    public string Artists => Track.ArtistsText;
    public string? PreloadId => Track.PreloadId();
    public string Album => Track.Album?.Name ?? "";

    /// <summary>Name der Zeile für Screenreader (sonst der Typname).</summary>
    public override string ToString() => Artists.Length > 0 ? $"{Title}, {Artists}" : Title;
    public string Duration => Ui.Duration(Track.Duration);
    public bool IsExplicit => Track.IsExplicit;
    public double RowOpacity => Track.IsAvailable ? 1 : 0.4;
    public ImageSource? Cover => _cover ??= Ui.Image(Thumbnails.Best(Track.Thumbnails, 96), 40);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNumber), nameof(ShowHoverPlay))]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLiked), nameof(IsDisliked), nameof(LikeVisible))]
    public partial LikeStatus Like { get; set; }

    protected override void OnHoverChanged()
    {
        OnPropertyChanged(nameof(LikeVisible));
        OnPropertyChanged(nameof(ActionsVisible));
        OnPropertyChanged(nameof(ShowNumber));
        OnPropertyChanged(nameof(ShowHoverPlay));
    }

    /// <summary>Album rows show the track number instead of a cover (6C.6); set once by the list.</summary>
    public bool IsAlbumRow { get; init; }

    /// <summary>The artist below the title of an album row; <c>YtmRepeatAlbumArtist</c> decides whether also when it is the one of the album.</summary>
    public bool ShowArtists { get; init; }

    /// <summary>Playlist rows show a cover and name the album after the artists; album rows do neither.</summary>
    public bool ShowCover => !IsAlbumRow;

    /// <summary>Number in album rows, unless the row is hovered (▶) or playing (bars).</summary>
    public bool ShowNumber => IsAlbumRow && !IsHovered && !IsPlaying;

    /// <summary>▶ over the cover or number while the pointer is on the row (not on the playing row).</summary>
    public bool ShowHoverPlay => IsHovered && !IsPlaying && Track.IsAvailable;

    /// <summary>Dislike and menu buttons: only while the pointer is on the row or its menu is open.</summary>
    public bool ActionsVisible => IsHovered && Track.IsAvailable;

    public bool IsDisliked => Like == LikeStatus.Dislike;
    public bool IsLiked => Like == LikeStatus.Like;

    /// <summary>Daumen nur beim Überfahren oder wenn der Titel geliked ist (wie im Web).</summary>
    public bool LikeVisible => IsLiked || (IsHovered && Track.IsAvailable);
}

public sealed partial class ShellViewModel(YouTubeMusicApi api, SessionService session) : ObservableObject
{
    public ObservableCollection<LibraryItem> Playlists { get; } = [];

    [ObservableProperty] public partial Account? Account { get; set; }
    [ObservableProperty] public partial ImageSource? AccountPhoto { get; private set; }

    public string AccountName => Account?.Name ?? "Offline";
    public string AccountHandle => Account?.Handle ?? "";

    /// <summary>Nach dem Abmelden beim nächsten Login die WebView-Cookies löschen.</summary>
    public static bool ClearWebCookiesOnNextLogin { get; set; }

    partial void OnAccountChanged(Account? value)
    {
        AccountPhoto = Ui.Image(Thumbnails.Best(value?.Photo, 88), 32);
        OnPropertyChanged(nameof(AccountName));
        OnPropertyChanged(nameof(AccountHandle));
    }

    // ---------- Suchvorschläge (2E.5) ----------

    private CancellationTokenSource? _suggestCts;

    /// <summary>Vorschläge der AutoSuggestBox: Texte (Verlauf zuerst), danach direkte Treffer.</summary>
    public ObservableCollection<SearchSuggestionViewModel> Suggestions { get; } = [];

    /// <summary>
    /// Wartet 250 ms auf eine Tipp-Pause, bricht die vorige Anfrage ab und füllt dann die Vorschläge; leere Eingabe
    /// liefert den Suchverlauf. Fehler bleiben still (Vorschläge sind entbehrlich, Enter sucht trotzdem).
    /// </summary>
    public async Task UpdateSuggestionsAsync(string input)
    {
        _suggestCts?.Cancel();
        var cts = _suggestCts = new CancellationTokenSource();
        input = input.Trim();
        try
        {
            // Leeres Feld zeigt sofort den eigenen Suchverlauf, sonst erst nach einer Tipp-Pause
            if (input.Length > 0) await Task.Delay(250, cts.Token);
            var result = await api.GetSearchSuggestionsAsync(input, cts.Token);
            if (cts.IsCancellationRequested) return;
            Suggestions.Clear();
            foreach (var text in result.Texts) Suggestions.Add(new SearchSuggestionViewModel(text));
            foreach (var item in result.Items) Suggestions.Add(new SearchSuggestionViewModel(new ShelfItemViewModel(item)));
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!cts.IsCancellationRequested) Suggestions.Clear(); }
    }

    /// <summary>
    /// Verlaufseintrag entfernen: verschwindet sofort aus der Liste und kommt zurück, wenn YouTube ablehnt.
    /// Gibt dann den Fehlertext zurück.
    /// </summary>
    public async Task<string?> RemoveHistoryAsync(SearchSuggestionViewModel entry)
    {
        if (entry.Suggestion?.FeedbackToken is not { } token) return null;
        var index = Suggestions.IndexOf(entry);
        if (index < 0) return null;
        Suggestions.RemoveAt(index);
        string? error;
        try
        {
            error = await api.RemoveSearchHistoryAsync(token) ? null : Loc.Get("Error.EntryNotRemoved");
        }
        catch (Exception ex) { error = Ui.ErrorText(ex); }
        if (error is not null) Suggestions.Insert(Math.Min(index, Suggestions.Count), entry);
        return error is null ? null : Loc.Get("Error.SearchHistoryRemoveFailed", error);
    }

    /// <summary>Nach dem Abschicken: ausstehende Vorschläge verwerfen, damit die Liste nicht wieder aufgeht.</summary>
    public void CancelSuggestions()
    {
        _suggestCts?.Cancel();
        Suggestions.Clear();
    }

    private CancellationTokenSource? _playlistsCts;

    /// <summary>Playlists der Seitenleiste (neu) laden, z. B. nach dem Speichern einer Playlist.</summary>
    public async Task LoadPlaylistsAsync()
    {
        _playlistsCts?.Cancel();
        var cts = _playlistsCts = new CancellationTokenSource();
        Playlists.Clear();
        try
        {
            await foreach (var page in api.GetAllLibraryAsync(LibrarySection.Playlists, ct: cts.Token))
            {
                if (cts.IsCancellationRequested) return;
                foreach (var p in page.Items)
                    if (p.BrowseId != YouTubeMusicApi.LikedMusicBrowseId) Playlists.Add(p);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Ui.ErrorText(ex); }
    }

    [RelayCommand]
    private void SignOut()
    {
        ClearWebCookiesOnNextLogin = true;
        Account = null;
        Playlists.Clear();
        session.SignOut();
    }
}

public sealed partial class LibraryViewModel(YouTubeMusicApi api) : ObservableObject
{
    private CancellationTokenSource? _cts;
    public ObservableCollection<LibraryItemViewModel> Items { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    /// <summary>Sortierungen des Bereichs (3C.3); die gewählte ist die, die YouTube am Konto gespeichert hat.</summary>
    [ObservableProperty] public partial IReadOnlyList<SortOption> Sorts { get; set; } = [];

    /// <summary>Lädt den Bereich; mit <paramref name="sort"/> in dieser Reihenfolge (sie bleibt am Konto gespeichert).</summary>
    public async Task LoadAsync(LibrarySection section, SortOption? sort = null)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Title = section switch
        {
            LibrarySection.Albums => Loc.Get("Albums.Content"),
            LibrarySection.Artists => Loc.Get("Artists.Content"),
            LibrarySection.Subscriptions => Loc.Get("Subscriptions.Content"),
            _ => Loc.Get("Playlists.Content"),
        };
        Items.Clear();
        Sorts = [];
        Error = null;
        IsEmpty = false;
        IsLoading = true;
        try
        {
            var first = true;
            await foreach (var page in api.GetAllLibraryAsync(section, sort, cts.Token))
            {
                if (cts.IsCancellationRequested) return;
                if (first) Sorts = page.Sorts;
                first = false;
                foreach (var item in page.Items) Items.Add(new LibraryItemViewModel(item));
                IsLoading = false;
            }
            IsEmpty = Items.Count == 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    public void Cancel() => _cts?.Cancel();
}

/// <summary>
/// Startseite: Stimmungs-Chips und Regale aus FEmusic_home, weitere Regale seitenweise beim Scrollen.
/// Lebt so lange wie die (zwischengespeicherte) HomePage: Zurück und Seitenleiste laden nicht neu.
/// </summary>
public sealed partial class HomeViewModel(YouTubeMusicApi api) : ObservableObject
{
    private CancellationTokenSource? _cts;
    private string? _chipParams;
    private ContinuationToken? _continuation;
    private readonly HashSet<string> _seenTokens = [];
    private DateTime _retryMoreAfter;
    public ObservableCollection<Chip> Chips { get; } = [];
    public ObservableCollection<Shelf> Shelves { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsLoadingMore { get; set; }

    public bool HasContent => Shelves.Count > 0;
    public bool HasMore => _continuation is not null;

    /// <summary>Fehler beim Nachladen (die Seite zeigt ihn in der Fehlerleiste).</summary>
    public event EventHandler<string>? LoadMoreFailed;

    /// <summary>Lädt den Feed neu, mit dem zuletzt gewählten Chip.</summary>
    public Task LoadAsync() => LoadAsync(_chipParams);

    /// <summary>Chip an- oder (erneuter Klick) abwählen; der Feed lädt dann neu.</summary>
    public Task SelectChipAsync(Chip chip)
    {
        var select = !chip.IsSelected;
        // Auswahl sofort zeigen, die Antwort bringt die Chips dann erneut mit
        SetChips(Chips.Select(c => c with { IsSelected = select && c == chip }).ToList());
        return LoadAsync(select ? chip.Params : null);
    }

    private async Task LoadAsync(string? chipParams)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _chipParams = chipParams;
        _continuation = null;
        _seenTokens.Clear();
        _retryMoreAfter = default;
        Shelves.Clear();
        Error = null;
        IsEmpty = false;
        IsLoading = true;
        IsLoadingMore = false;
        try
        {
            var page = await api.GetHomeAsync(chipParams, ct: cts.Token);
            if (page.Chips.Count > 0) SetChips(page.Chips);
            foreach (var shelf in page.Shelves) Shelves.Add(shelf);
            _continuation = page.Continuation;
            IsEmpty = Shelves.Count == 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    /// <summary>
    /// Nächste Regale anhängen (Scrollen ans Ende). Läuft schon ein Abruf oder ist der Feed zu Ende, passiert
    /// nichts; nach einem Fehler erst wieder nach ein paar Sekunden, damit das Scrollen keine Schleife auslöst.
    /// </summary>
    public async Task LoadMoreAsync()
    {
        if (IsLoading || IsLoadingMore || _continuation is not { } token || DateTime.UtcNow < _retryMoreAfter) return;
        var cts = _cts ??= new CancellationTokenSource();
        IsLoadingMore = true;
        try
        {
            var page = await api.GetHomeAsync(continuation: token, ct: cts.Token);
            if (cts.IsCancellationRequested || _continuation != token) return; // inzwischen neu geladen
            foreach (var shelf in page.Shelves) Shelves.Add(shelf);
            // Schutz vor Endlosschleifen, falls YouTube dasselbe Token noch einmal liefert
            _continuation = page.Continuation is { } next && _seenTokens.Add(next.Token) ? next : null;
            _seenTokens.Add(token.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _retryMoreAfter = DateTime.UtcNow.AddSeconds(5);
            LoadMoreFailed?.Invoke(this, Loc.Get("Error.MoreShelvesFailed", Ui.ErrorText(ex)));
        }
        finally { if (_cts == cts) IsLoadingMore = false; }
    }

    private void SetChips(IReadOnlyList<Chip> chips)
    {
        Chips.Clear();
        // Podcasts sind bewusst nicht geplant (docs/architecture.md); der Chip heißt auch auf Deutsch so
        foreach (var c in chips)
            if (!c.Title.Equals("Podcasts", StringComparison.OrdinalIgnoreCase)) Chips.Add(c);
    }
}

public sealed partial class TrackListViewModel(YouTubeMusicApi api, PlaybackService playback, LikeService likes) : ObservableObject
{
    private CancellationTokenSource? _cts;
    private bool _isAlbum; // album pages number their rows instead of showing covers
    public ObservableCollection<TrackItemViewModel> Tracks { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial bool CanSave { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SaveText), nameof(SaveGlyph))]
    public partial bool IsSaved { get; set; }

    public string SaveText => IsSaved ? Loc.Get("Saved") : Loc.Get("Save");
    public string SaveGlyph => IsSaved ? "\uE73E" : "\uE710";

    /// <summary>Speichern-Knopf des geladenen Albums bzw. der Playlist; null, wenn es keinen gibt.</summary>
    public LibrarySave? Save { get; private set; }

    [ObservableProperty] public partial string? Author { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ArtistRef> AuthorArtists { get; set; } = [];

    /// <summary>Bearbeitbare Angaben, nur bei eigenen Playlists (3B).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOwn), nameof(CanReorder))]
    public partial PlaylistEditInfo? Edit { get; set; }

    /// <summary>
    /// Ziehen zum Umsortieren (3B.5): nur in eigenen Playlists und erst, wenn alle Titel geladen sind (sonst
    /// stimmen die Plätze nicht).
    /// </summary>
    public bool CanReorder => Edit is { CanReorder: true } && !IsLoading && !IsLoadingMore;

    public bool IsOwn => Edit is not null;

    /// <summary>Eine Änderung an der Playlist ist fehlgeschlagen (Meldung für die Seite).</summary>
    public event EventHandler<string>? EditFailed;
    // Two grey lines under the title as on the web: "Album • 2023" and "10 songs • 29 minutes"
    [ObservableProperty] public partial string? Subtitle { get; set; }
    [ObservableProperty] public partial string? SecondSubtitle { get; set; }
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial ImageSource? Cover { get; set; }

    /// <summary>Small cover for the colour wash behind the page (6D.1).</summary>
    [ObservableProperty] public partial string? CoverUrl { get; set; }

    /// <summary>Round picture next to the artist or owner, when the page has one.</summary>
    [ObservableProperty] public partial ImageSource? AuthorCover { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanReorder))] public partial bool IsLoading { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanReorder))] public partial bool IsLoadingMore { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public bool CanPlay => Tracks.Any(t => t.Track.IsAvailable);

    /// <summary>Sortierungen der gespeicherten Titel (3C.3); sonst leer.</summary>
    [ObservableProperty] public partial IReadOnlyList<SortOption> Sorts { get; set; } = [];

    public async Task LoadAsync(TrackListArgs args, SortOption? sort = null)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _isAlbum = args.BrowseId.StartsWith("MPRE");
        Title = args.Title ?? "";
        Sorts = [];
        Cover = Ui.Image(Thumbnails.Best(args.Thumbnails, 480), 264);
        CoverUrl = Thumbnails.Best(args.Thumbnails, 60);
        Tracks.Clear();
        Author = "";
        AuthorArtists = [];
        AuthorCover = null;
        Subtitle = SecondSubtitle = Description = null;
        Error = null;
        Save = null;
        CanSave = false;
        Edit = null;
        IsLoading = true;
        try
        {
            var page = sort is null
                ? await api.GetTrackListAsync(args.BrowseId, args.Params, cts.Token)
                : await api.GetTrackListSortedAsync(sort, cts.Token);
            Sorts = page.Sorts;
            // Eine gerade angelegte Playlist kennt YouTube erst nach ein, zwei Sekunden (Antwort ganz ohne Inhalt)
            for (var retry = 0; retry < 3 && page.Header is null && page.Tracks.Items.Count == 0
                                && args.BrowseId.StartsWith("VLPL"); retry++)
            {
                await Task.Delay(1500, cts.Token);
                page = await api.GetTrackListAsync(args.BrowseId, args.Params, cts.Token);
            }
            if (page.Header is { } h)
            {
                // Die Lieblingssongs gehören immer zur Mediathek
                Save = args.BrowseId == YouTubeMusicApi.LikedMusicBrowseId ? null : h.Save;
                IsSaved = Save?.IsSaved ?? false;
                CanSave = Save is not null;
                Title = h.Title;
                Author = h.Author;
                // Ohne verlinkte Namen bleibt der Autor reiner Text
                AuthorArtists = h.AuthorArtists.Count > 0 ? h.AuthorArtists
                    : h.Author is { } a ? new[] { new ArtistRef(a, null) } : Array.Empty<ArtistRef>();
                SetMeta(h);
                Description = h.Description;
                AuthorCover = Ui.Image(Thumbnails.Best(h.AuthorThumbnails, 48), 24);
                if (h.Thumbnails.Count > 0)
                {
                    Cover = Ui.Image(Thumbnails.Best(h.Thumbnails, 480), 264);
                    CoverUrl = Thumbnails.Best(h.Thumbnails, 60);
                }
                Edit = h.Edit;
            }
            Add(page.Tracks.Items);
            IsLoading = false;

            // Restliche Seiten im Hintergrund laden, damit "Abspielen"/"Zufall" die ganze Liste kennt
            var next = page.Tracks.Continuation;
            var seen = new HashSet<string>();
            IsLoadingMore = next is not null;
            while (next is not null && seen.Add(next.Token))
            {
                var more = await api.GetTrackListContinuationAsync(next, page.Header, cts.Token);
                Add(more.Items);
                next = more.Continuation;
            }
            IsEmpty = Tracks.Count == 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally
        {
            if (!cts.IsCancellationRequested) { IsLoading = false; IsLoadingMore = false; }
        }
    }

    private void SetMeta(TrackListHeader h)
    {
        Subtitle = h.Subtitle;
        SecondSubtitle = h.SecondSubtitle;
    }

    private void Add(IEnumerable<Track> tracks)
    {
        var current = playback.Current?.VideoId;
        foreach (var t in tracks)
        {
            likes.Remember(t.VideoId, t.Like);
            var row = new TrackItemViewModel(t, Tracks.Count + 1)
            {
                IsPlaying = t.VideoId == current,
                Like = likes.Get(t.VideoId) ?? LikeStatus.Indifferent,
                IsAlbumRow = _isAlbum,
                ShowArtists = _isAlbum && (Designs.Get<bool>("YtmRepeatAlbumArtist")
                    || !t.Artists.Select(a => a.Name).SequenceEqual(AuthorArtists.Select(a => a.Name))),
            };
            if (Edit is not null && t.SetVideoId is not null) row.RemoveFromPlaylist = () => _ = RemoveAsync(row);
            Tracks.Add(row);
        }
        OnPropertyChanged(nameof(CanPlay));
    }

    /// <summary>Neue Angaben nach „Bearbeiten“ übernehmen (Titel, Sichtbarkeit im Untertitel).</summary>
    public void ApplyEdit(EditedPlaylist changed)
    {
        Edit = changed.Edit;
        Title = changed.Edit.Title;
        Description = string.IsNullOrWhiteSpace(changed.Edit.Description) ? null : changed.Edit.Description;
        if (changed.Header is { } h) SetMeta(h);
    }

    /// <summary>
    /// Die ListView hat <paramref name="row"/> von <paramref name="from"/> an ihren neuen Platz gezogen: YouTube
    /// bekommt den Platz dahinter als Nachfolger (ohne Nachfolger ans Ende). Bei Fehler zurück an den alten Platz.
    /// </summary>
    public async Task MoveAsync(TrackItemViewModel row, int from)
    {
        var to = Tracks.IndexOf(row);
        if (Edit is not { } edit || row.Track.SetVideoId is not { } setId || to < 0 || to == from) return;
        Renumber();
        var before = to + 1 < Tracks.Count ? Tracks[to + 1].Track.SetVideoId : null;
        string? error;
        try
        {
            var result = await api.MoveInPlaylistAsync(edit.PlaylistId, setId, before);
            error = result.Succeeded ? null : result.Message ?? Loc.Get("Error.MoveRejected");
        }
        catch (Exception ex) { error = Ui.ErrorText(ex); }
        if (error is null) return;

        var now = Tracks.IndexOf(row);
        if (now >= 0 && from < Tracks.Count) Tracks.Move(now, from);
        Renumber();
        EditFailed?.Invoke(this, Loc.Get("Error.OrderFailed", error));
    }

    // Nummern folgen dem Platz in der Liste; „Abspielen ab“ nutzt sie als Index
    private void Renumber()
    {
        for (var i = 0; i < Tracks.Count; i++) Tracks[i].Number = i + 1;
    }

    /// <summary>
    /// Entfernt einen Titel aus der eigenen Playlist (über seinen Platz, nicht die videoId: ein Titel kann mehrmals
    /// drinstehen). Sofort sichtbar, bei Fehler wieder eingesetzt.
    /// </summary>
    public async Task RemoveAsync(TrackItemViewModel row)
    {
        if (Edit is not { } edit || row.Track.SetVideoId is not { } setId) return;
        var index = Tracks.IndexOf(row);
        if (index < 0) return;
        Tracks.RemoveAt(index);
        Renumber();
        OnPropertyChanged(nameof(CanPlay));
        IsEmpty = Tracks.Count == 0;
        string? error;
        try
        {
            var result = await api.RemoveFromPlaylistAsync(edit.PlaylistId, row.Track.VideoId, setId);
            if (result.Header is { } h) SetMeta(h);
            error = result.Succeeded ? null : result.Message ?? Loc.Get("Error.RemoveRejected");
        }
        catch (Exception ex) { error = Ui.ErrorText(ex); }
        if (error is null) return;

        Tracks.Insert(Math.Min(index, Tracks.Count), row);
        Renumber();
        OnPropertyChanged(nameof(CanPlay));
        IsEmpty = false;
        EditFailed?.Invoke(this, Loc.Get("Error.RemoveFailed", error));
    }

    public void ToggleLike(TrackItemViewModel item)
    {
        if (item.Track.IsAvailable) _ = likes.ToggleLikeAsync(item.Track.VideoId);
    }

    [RelayCommand]
    private void Play() => playback.PlayList(Snapshot(), 0, source: Title);

    [RelayCommand]
    private void Shuffle() => playback.PlayList(Snapshot(), -1, shuffle: true, source: Title);

    public void PlayFrom(TrackItemViewModel item)
    {
        if (!item.Track.IsAvailable) return;
        playback.PlayList(Snapshot(), item.Number - 1, playback.IsShuffle, Title);
    }

    private List<Track> Snapshot() => Tracks.Select(t => t.Track).ToList();

    public void Attach()
    {
        playback.PropertyChanged += OnPlaybackChanged;
        likes.Changed += OnLikeChanged;
        // Bewertungen, die sich geändert haben, während die Seite weg war (z. B. im Player)
        foreach (var t in Tracks) t.Like = likes.Get(t.Track.VideoId) ?? t.Like;
    }

    public void Detach()
    {
        playback.PropertyChanged -= OnPlaybackChanged;
        likes.Changed -= OnLikeChanged;
        _cts?.Cancel();
    }

    private void OnLikeChanged(object? sender, LikeChangedEventArgs e)
    {
        foreach (var t in Tracks)
            if (t.Track.VideoId == e.VideoId) t.Like = e.Status;
    }

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlaybackService.Current)) return;
        var id = playback.Current?.VideoId;
        foreach (var t in Tracks) t.IsPlaying = t.Track.VideoId == id;
    }
}

/// <summary>Suchanfrage für die <see cref="Views.SearchPage"/>: ohne Params „Alle“, sonst Filterliste bzw. Korrektur.</summary>
public sealed record SearchArgs(string Query, string? Params = null);

/// <summary>Knopf auf der Top-Ergebnis-Karte (Wiedergeben, Zufallsmix, Mix).</summary>
public sealed class TopResultButtonViewModel(TopResultButton button, bool isPrimary)
{
    public TopResultButton Button { get; } = button;
    public string Text => Button.Text;
    public bool IsPrimary { get; } = isPrimary;
    public string Glyph => Button.Action switch
    {
        TopResultAction.Shuffle => "\uE8B1",
        TopResultAction.Mix => "\uE93E",
        _ => "\uF5B0",
    };
}

/// <summary>Top-Ergebnis der Suche: Karte mit Bild, Knöpfen und den Einträgen daneben (Top-Songs, „Mehr von YouTube“).</summary>
public sealed class TopResultViewModel(TopResult top)
{
    public TopResult Top { get; } = top;
    public string Title => Top.Title;
    public string Subtitle => Top.Subtitle ?? "";
    public bool IsArtist => Top.IsArtist;
    public string PlaceholderGlyph => Top.IsArtist ? "\uE77B" : Top.Target is SongItem ? "\uEC4F" : "\uE8D6";
    public ImageSource? Cover { get; } = Ui.Image(Thumbnails.Best(top.Thumbnails, 360), 150);
    public IReadOnlyList<TopResultButtonViewModel> Buttons { get; } =
        top.Buttons.Select((b, i) => new TopResultButtonViewModel(b, i == 0)).ToList();
    public Shelf? ItemsShelf { get; } = top.Items.Count == 0 ? null : new Shelf(top.ItemsTitle, null, ShelfLayout.List, top.Items);
    public bool HasItems => ItemsShelf is not null;
    public string? PreloadId { get; } = (top.Target as SongItem)?.Track.PreloadId();
}

/// <summary>
/// Suchergebnis für eine Anfrage: Top-Ergebnis und Regale („Alle“) bzw. eine Filterliste. Lebt so lange wie die
/// (zwischengespeicherte) SearchPage; dieselbe Anfrage lädt beim Zurück nicht neu.
/// </summary>
public sealed partial class SearchViewModel(YouTubeMusicApi api) : ObservableObject
{
    private CancellationTokenSource? _cts;
    private ObservableCollection<ShelfItem>? _listItems;
    private ContinuationToken? _continuation;
    private readonly HashSet<string> _seenTokens = [];
    private DateTime _retryMoreAfter;
    public ObservableCollection<Chip> Chips { get; } = [];
    public ObservableCollection<Shelf> Shelves { get; } = [];

    public SearchArgs? Args { get; private set; }
    [ObservableProperty] public partial string Query { get; set; } = "";
    // x:Bind ruft Funktionen mit null-Argument nicht auf (die Karte bliebe stehen): Sichtbarkeit über HasTop
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTop))] public partial TopResultViewModel? Top { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? EmptyText { get; set; }
    [ObservableProperty] public partial bool IsLoadingMore { get; set; }

    /// <summary>Korrektur der Anfrage: angewandt („Ergebnisse für …, stattdessen suchen nach …“) oder nur vorgeschlagen.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCorrection), nameof(IsCorrectionApplied), nameof(IsCorrectionSuggested),
        nameof(CorrectionLead), nameof(CorrectionQuery), nameof(OriginalQuery))]
    public partial SearchCorrection? Correction { get; set; }

    public bool HasCorrection => Correction is not null;
    public bool IsCorrectionApplied => Correction is { IsApplied: true };
    public bool IsCorrectionSuggested => Correction is { IsApplied: false };
    public string CorrectionLead => IsCorrectionApplied ? Loc.Get("Search_ResultsFor") : Loc.Get("Search_DidYouMean");
    public string CorrectionQuery => Correction?.Query ?? "";
    public string OriginalQuery => Correction?.OriginalQuery ?? "";

    /// <summary>Suche, zu der die Korrektur führt: der Vorschlag bzw. (angewandt) die ursprüngliche Anfrage ohne Korrektur.</summary>
    public SearchArgs? CorrectionTarget => Correction switch
    {
        { IsApplied: false } c => new SearchArgs(c.Query),
        { OriginalQuery: { } q } c => new SearchArgs(q, c.OriginalParams),
        _ => null,
    };

    public bool HasTop => Top is not null;
    public bool HasContent => Top is not null || Shelves.Count > 0;
    public bool HasMore => _continuation is not null;

    /// <summary>Fehler beim Nachladen (die Seite zeigt ihn in der Fehlerleiste).</summary>
    public event EventHandler<string>? LoadMoreFailed;

    /// <summary>
    /// Anfrage für einen Filter-Chip: Auswahl zeigt dessen Liste, erneuter Klick auf den gewählten Chip führt zurück
    /// zu „Alle“. Die Auswahl erscheint sofort; die Antwort bringt die Chips dann erneut mit.
    /// </summary>
    public SearchArgs SelectChip(Chip chip)
    {
        var select = !chip.IsSelected;
        SetChips(Chips.Select(c => c with { IsSelected = select && c == chip }).ToList());
        return select ? new SearchArgs(chip.Query ?? Query, chip.Params) : new SearchArgs(chip.Query ?? Query);
    }

    public async Task LoadAsync(SearchArgs args)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Args = args;
        Query = args.Query;
        Top = null;
        Correction = null;
        Shelves.Clear();
        _listItems = null;
        _continuation = null;
        _seenTokens.Clear();
        _retryMoreAfter = default;
        Error = null;
        EmptyText = null;
        IsLoading = true;
        IsLoadingMore = false;
        try
        {
            var page = await api.SearchAsync(args.Query, args.Params, cts.Token);
            SetChips(page.Chips);
            Correction = page.Correction;
            Top = page.Top is { } top ? new TopResultViewModel(top) : null;
            foreach (var shelf in page.Shelves)
            {
                if (shelf.Continuation is { } token && _listItems is null)
                {
                    // Filterliste: Einträge beobachtbar, damit Nachgeladenes in derselben Liste erscheint
                    _listItems = new ObservableCollection<ShelfItem>(shelf.Items);
                    _continuation = token;
                    _seenTokens.Add(token.Token);
                    Shelves.Add(shelf with { Items = _listItems, Continuation = null });
                }
                else Shelves.Add(shelf);
            }
            if (!HasContent) EmptyText = Loc.Get("Search_NoResults", args.Query);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    /// <summary>Weitere Treffer der Filterliste anhängen (Scrollen ans Ende); nach einem Fehler erst nach 5 s wieder.</summary>
    public async Task LoadMoreAsync()
    {
        if (IsLoading || IsLoadingMore || _continuation is not { } token || _listItems is not { } items
            || DateTime.UtcNow < _retryMoreAfter) return;
        var cts = _cts ??= new CancellationTokenSource();
        IsLoadingMore = true;
        try
        {
            var page = await api.SearchMoreAsync(token, cts.Token);
            if (cts.IsCancellationRequested || _continuation != token) return; // inzwischen neu gesucht
            foreach (var item in page.Items) items.Add(item);
            // Schutz vor Endlosschleifen, falls YouTube dasselbe Token noch einmal liefert
            _continuation = page.Continuation is { } next && _seenTokens.Add(next.Token) ? next : null;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _retryMoreAfter = DateTime.UtcNow.AddSeconds(5);
            LoadMoreFailed?.Invoke(this, Loc.Get("Error.MoreResultsFailed", Ui.ErrorText(ex)));
        }
        finally { if (_cts == cts) IsLoadingMore = false; }
    }

    private void SetChips(IReadOnlyList<Chip> chips)
    {
        Chips.Clear();
        foreach (var c in chips) Chips.Add(c);
    }
}

/// <summary>Eintrag der Vorschlagsliste: Textvorschlag (Lupe, Verlauf mit Uhr) oder direkter Treffer mit Cover.</summary>
public sealed class SearchSuggestionViewModel
{
    public SearchSuggestionViewModel(SearchSuggestion suggestion) => Suggestion = suggestion;
    public SearchSuggestionViewModel(ShelfItemViewModel hit) => Hit = hit;

    public SearchSuggestion? Suggestion { get; }
    public ShelfItemViewModel? Hit { get; }

    public bool IsText => Suggestion is not null;
    public bool IsHit => Hit is not null;
    public bool CanRemove => Suggestion is { IsHistory: true, FeedbackToken: not null };
    public string Glyph => Suggestion is { IsHistory: true } ? "\uE81C" : "\uE721";
    public string Title => Suggestion?.Text ?? Hit?.Title ?? "";

    /// <summary>Art des Treffers vorne, wie im Web („Titel • Coldplay • Viva La Vida“).</summary>
    public string Subtitle => Hit switch
    {
        null => "",
        { IsSong: true } h => Join(Loc.Get("Search_Song"), h.Subtitle),
        { IsArtist: true } h => Join(Loc.Get("Search_Artist"), h.Subtitle),
        var h => h.Subtitle,
    };

    public bool IsRound => Hit?.IsArtist == true;
    public string PlaceholderGlyph => Hit?.PlaceholderGlyph ?? "";
    public ImageSource? Cover => Hit?.SmallCover;

    // Vorleser und Barrierefreiheit lesen ToString()
    public override string ToString() => Suggestion?.Query ?? Title;

    private static string Join(string kind, string rest) => string.IsNullOrEmpty(rest) ? kind : $"{kind} • {rest}";
}
