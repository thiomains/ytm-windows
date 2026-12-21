using System.Text.RegularExpressions;

namespace YtmWindows.Core.Models;

public sealed record Thumbnail(string Url, int Width, int Height);

public sealed record ArtistRef(string Name, string? BrowseId);

public sealed record AlbumRef(string Name, string? BrowseId);

/// <summary>Bewertung eines Titels wie im Web (Daumen hoch/runter).</summary>
public enum LikeStatus { Indifferent, Like, Dislike }

/// <param name="Like">Bewertung, falls die Antwort sie enthält; null = unbekannt.</param>
public sealed record Track(
    string VideoId,
    string Title,
    IReadOnlyList<ArtistRef> Artists,
    AlbumRef? Album,
    TimeSpan? Duration,
    IReadOnlyList<Thumbnail> Thumbnails,
    bool IsAvailable = true,
    bool IsExplicit = false,
    LikeStatus? Like = null)
{
    public string ArtistsText => string.Join(", ", Artists.Select(a => a.Name));

    /// <summary>
    /// Platz des Titels in einer Playlist (playlistSetVideoId). Damit lässt er sich entfernen und verschieben,
    /// auch wenn derselbe Titel mehrmals darin steht.
    /// </summary>
    public string? SetVideoId { get; init; }

    /// <summary>Feedback-Token „Aus Verlauf entfernen“, nur bei Einträgen des Verlaufs (3C.4).</summary>
    public string? HistoryRemoveToken { get; init; }
}

public enum LibraryItemKind { Playlist, Album, Artist }

public sealed record LibraryItem(
    LibraryItemKind Kind,
    string Title,
    string? Subtitle,
    string BrowseId,
    IReadOnlyList<Thumbnail> Thumbnails);

/// <summary>Speichern-Knopf eines Albums oder einer Playlist: deren Playlist-ID und ob sie in der Mediathek ist.</summary>
public sealed record LibrarySave(string PlaylistId, bool IsSaved);

/// <summary>Kopf einer Seite mit Titelliste (Playlist, Album, Künstler in der Mediathek).</summary>
public sealed record TrackListHeader(
    string Title,
    string? Author,
    string? Subtitle,
    string? SecondSubtitle,
    IReadOnlyList<Thumbnail> Thumbnails,
    LibrarySave? Save = null)
{
    /// <summary>Die Namen aus <see cref="Author"/>, mit Browse-ID, soweit die Antwort sie verlinkt.</summary>
    public IReadOnlyList<ArtistRef> AuthorArtists { get; init; } = [];

    /// <summary>Angaben zum Bearbeiten, nur bei eigenen Playlists (sonst null).</summary>
    public PlaylistEditInfo? Edit { get; init; }

    /// <summary>Description text shown under the title (playlists, some albums); null when there is none.</summary>
    public string? Description { get; init; }

    /// <summary>Small round picture of the artist or owner next to their name; empty when the response has none.</summary>
    public IReadOnlyList<Thumbnail> AuthorThumbnails { get; init; } = [];
}

// ---------- Eigene Playlists (3B) ----------

/// <summary>Sichtbarkeit einer Playlist wie im Web.</summary>
public enum PlaylistPrivacy { Public, Unlisted, Private }

/// <summary>
/// Bearbeitbare Angaben einer eigenen Playlist (musicPlaylistEditHeaderRenderer).
/// <see cref="CanReorder"/>: Die Titel lassen sich umsortieren.
/// </summary>
public sealed record PlaylistEditInfo(string PlaylistId, string Title, string? Description, PlaylistPrivacy Privacy,
    bool CanReorder = false);

/// <summary>
/// Ziel im Dialog „Zu Playlist hinzufügen“. <see cref="IsLikedMusic"/>: „Musik, die ich mag“, das ist ein Like.
/// </summary>
public sealed record PlaylistTarget(string PlaylistId, string Title, string? Subtitle, IReadOnlyList<Thumbnail> Thumbnails)
{
    public bool IsLikedMusic => PlaylistId == "LM";
}

public enum PlaylistEditStatus { Succeeded, Duplicate, Failed }

/// <summary>
/// Antwort auf eine Änderung an einer Playlist. YouTube meldet auch Fehler mit HTTP 200, z. B. einen Titel, der schon
/// drinsteht (<see cref="PlaylistEditStatus.Duplicate"/>, <see cref="Message"/> ist dann der Hinweis des Webs).
/// </summary>
/// <param name="AddedSetVideoIds">Plätze der hinzugefügten Titel, in Reihenfolge.</param>
/// <param name="Header">Neuer Seitenkopf, falls die Antwort ihn mitschickt (ein Neuladen liefert kurz noch den alten).</param>
public sealed record PlaylistEditResult(PlaylistEditStatus Status, string? Message = null,
    IReadOnlyList<string>? AddedSetVideoIds = null, TrackListHeader? Header = null)
{
    public bool Succeeded => Status == PlaylistEditStatus.Succeeded;

    /// <summary>
    /// Beim Hinzufügen in Blöcken: die Titel ab dem abgelehnten Block. Ein Block wird ganz oder gar nicht übernommen
    /// (am Konto geprüft), frühere Blöcke sind schon drin; „Trotzdem hinzufügen“ schickt deshalb nur diese.
    /// </summary>
    public IReadOnlyList<string>? NotAdded { get; init; }
}

/// <summary>Neu angelegte Playlist; <see cref="Item"/> ist die Kachel aus der Antwort (für die Seitenleiste).</summary>
public sealed record CreatedPlaylist(string PlaylistId, LibraryItem? Item)
{
    /// <summary>
    /// Gesetzt, wenn die Playlist angelegt ist, aber Titel nach dem ersten Block nicht dazukamen (Fehlertext);
    /// die Playlist gibt es dann trotzdem.
    /// </summary>
    public string? IncompleteMessage { get; init; }
}

/// <summary>Fortsetzungs-Token. Legacy-Token gehen als Query-Parameter, neue als Body-Feld.</summary>
public sealed record ContinuationToken(string Token, bool IsLegacy);

/// <param name="Sorts">Sortierungen der Mediathek-Liste (3C.3); leer bei allen anderen Seiten.</param>
public sealed record Page<T>(IReadOnlyList<T> Items, ContinuationToken? Continuation)
{
    public IReadOnlyList<SortOption> Sorts { get; init; } = [];
}

/// <summary>
/// Eine Sortierung einer Mediathek-Liste („Zuletzt gespeichert“, „A bis Z“, …). <see cref="Reload"/> lädt die Liste
/// in dieser Reihenfolge neu; YouTube merkt sich die Wahl am Konto, auch für das Web.
/// </summary>
public sealed record SortOption(string Title, ContinuationToken Reload, bool IsSelected);

public sealed record TrackListPage(TrackListHeader? Header, Page<Track> Tracks)
{
    public IReadOnlyList<SortOption> Sorts { get; init; } = [];
}

/// <summary>Eine Gruppe des Verlaufs („Heute“, „Gestern“, „Dezember 2026“ …).</summary>
public sealed record HistoryGroup(string Title, IReadOnlyList<Track> Tracks);

// ---------- Regale (Startseite, Suche, Künstlerseite) ----------

/// <summary>Ein Eintrag in einem Regal: entweder ein abspielbarer Titel oder eine Kachel mit eigener Seite.</summary>
public abstract record ShelfItem
{
    /// <summary>Place in a chart (Explore, Charts), e.g. "1"; null outside charts.</summary>
    public string? Rank { get; init; }

    /// <summary>Movement in the chart since last week, if the chart shows it.</summary>
    public ChartTrend? Trend { get; init; }

    /// <summary>„An Kurzwahl anpinnen“ und „Kein Interesse“ aus dem Menü des Eintrags (Startseite), sonst null.</summary>
    public ItemFeedback? Feedback { get; init; }
}

/// <summary>
/// Rückmeldungen zu einem Eintrag der Startseite (3B.6), jeweils als Feedback-Token. Anpinnen gibt es nur in der
/// Kurzwahl; „Kein Interesse“ blendet den Eintrag aus und lässt sich mit <see cref="UndoToken"/> zurücknehmen.
/// </summary>
/// <param name="NotInterestedMessage">Hinweis des Webs danach (z. B. „Von der Startseite entfernt“).</param>
public sealed record ItemFeedback(
    string? PinToken = null,
    string? UnpinToken = null,
    bool IsPinned = false,
    string? NotInterestedToken = null,
    string? UndoToken = null,
    string? NotInterestedMessage = null)
{
    public bool CanPin => PinToken is not null && UnpinToken is not null;
}

public sealed record SongItem(Track Track) : ShelfItem;

/// <summary>Arrow next to a chart place: up (green), down (red) or unchanged (grey dot).</summary>
public enum ChartTrend { Same, Up, Down }

/// <param name="PlayPlaylistId">Playlist, die der Abspiel-Knopf auf der Kachel startet (falls vorhanden).</param>
public sealed record TileItem(LibraryItem Item, string? PlayPlaylistId = null) : ShelfItem
{
    /// <summary>
    /// Persönlicher Mix ohne eigene Seite (Mein Supermix, Replay Mix, Entdecker Mix, Themen-Mixe): Playlist
    /// RDTMAK…, Browse-ID VLRDTMAK…. Er wird per Klick über next gespielt; als Liste öffnet ihn die Browse-ID.
    /// Offizielle Playlists (RDCLAK…) sind keine solchen Mixe.
    /// </summary>
    public string? MixPlaylistId =>
        PlayPlaylistId is { } play && play.StartsWith(PersonalMixPrefix) ? play
        : Item.BrowseId.StartsWith("VL" + PersonalMixPrefix) ? Item.BrowseId[2..]
        : null;

    private const string PersonalMixPrefix = "RDTMAK";
}

/// <summary>Darstellung eines Regals, wie music.youtube.com sie vorgibt.</summary>
/// <summary>
/// Knopf mit eigener Seite ohne Cover: Stimmung oder Genre („Workout“, mit <see cref="Color"/> als Farbstreifen
/// links, ARGB) und die Einstiege oben auf Entdecken („Neu“, „Charts“, mit <see cref="Icon"/>, z. B.
/// <c>TRENDING_UP</c>). Öffnet <see cref="BrowseId"/> mit <see cref="Params"/>.
/// </summary>
public sealed record GenreItem(string Title, string BrowseId, string? Params, uint Color = 0, string? Icon = null) : ShelfItem;

public enum ShelfLayout
{
    /// <summary>Waagerechte Kachelreihe (Alben, Playlists, Künstler, Videos).</summary>
    Carousel,
    /// <summary>„Kurzwahl“: großes Kachelraster mit mehreren Reihen.</summary>
    QuickPicks,
    /// <summary>Titel in Spalten zu mehreren Zeilen (z. B. „Song-Mixe“).</summary>
    SongGrid,
    /// <summary>Senkrechte Titelliste (Top-Songs, Suchtreffer).</summary>
    List,
    /// <summary>Kachelraster über die ganze Breite (gridRenderer, z. B. „Mehr“-Seiten).</summary>
    Grid,
    /// <summary>Knöpfe (Stimmungen, Genres) in mehreren Reihen, waagerecht blätterbar (Entdecken).</summary>
    ButtonRows,
}

/// <summary>Knopf neben dem Regaltitel: „Mehr“ öffnet eine Seite, „Alle abspielen“ startet die Wiedergabe.</summary>
public sealed record MoreLink(string Text, string? BrowseId, string? Params = null, string? VideoId = null,
    string? PlaylistId = null)
{
    public bool IsPlay => BrowseId is null && (VideoId is not null || PlaylistId is not null);

    /// <summary>
    /// Was „Alle abspielen“ startet: die Playlist ab dem Titel oder, bei Song-Rastern der Startseite, die Titel
    /// des Regals (nur videoId + params, ohne Playlist).
    /// </summary>
    public MixEndpoint? PlayEndpoint => IsPlay ? new MixEndpoint(PlaylistId, VideoId, Params) : null;
}

/// <param name="TitleBrowseId">Ziel, wenn der Titel selbst ein Link ist (z. B. Künstlername).</param>
/// <param name="Continuation">Weitere Einträge dieses Regals (z. B. Suchfilter-Liste).</param>
public sealed record Shelf(
    string? Title,
    string? Strapline,
    ShelfLayout Layout,
    IReadOnlyList<ShelfItem> Items,
    MoreLink? More = null,
    string? TitleBrowseId = null,
    ContinuationToken? Continuation = null);

/// <summary>Filter-Chip (Stimmungen auf der Startseite, Suchfilter). Auswahl lädt mit <see cref="Params"/> neu.</summary>
public sealed record Chip(string Title, string? BrowseId, string? Params, bool IsSelected = false, string? Query = null);

/// <summary>Eine Seite aus Regalen (Startseite, Künstlerseite, Suche) mit optionalen Chips.</summary>
/// <param name="Title">Überschrift der Seite, falls die Antwort eine hat („Mehr“-Seiten, z. B. Künstlername).</param>
public sealed record ShelfPage(IReadOnlyList<Chip> Chips, IReadOnlyList<Shelf> Shelves, ContinuationToken? Continuation,
    string? Title = null);

// ---------- Künstlerseite ----------

/// <summary>
/// Abo-Knopf der Künstler- bzw. Profilseite. <see cref="Params"/> schickt das Web beim Abonnieren mit
/// (beim Abbestellen nicht).
/// </summary>
public sealed record ArtistSubscription(string ChannelId, bool IsSubscribed, string? Params = null);

/// <summary>Kopf der Künstlerseite (bei Profilen nur Name, Profilbild und Abo).</summary>
/// <param name="MonthlyListeners">z. B. „497 Mio. Zuschauer/Monat“.</param>
/// <param name="Subscribers">Abonnentenzahl, kurz (z. B. „28,7 Mio.“).</param>
/// <param name="Banner">Großes Kopfbild (nur Künstler).</param>
/// <param name="Avatar">Rundes Bild (Profile).</param>
/// <param name="Shuffle">„Zufallsmix“-Knopf.</param>
/// <param name="Mix">„Mix“-Knopf.</param>
public sealed record ArtistHeader(
    string Name,
    string? Description,
    string? MonthlyListeners,
    string? Subscribers,
    IReadOnlyList<Thumbnail> Banner,
    IReadOnlyList<Thumbnail> Avatar,
    ArtistSubscription? Subscription,
    MixEndpoint? Shuffle,
    MixEndpoint? Mix);

/// <summary>Künstler- bzw. Profilseite: Kopf, „Top-Songs“ (mit Liste aller Songs) und die Regale darunter.</summary>
/// <param name="TopSongs">Regal „Top-Songs“; <see cref="Shelf.More"/> führt zur Liste aller Songs.</param>
public sealed record ArtistDetails(ArtistHeader? Header, Shelf? TopSongs, IReadOnlyList<Shelf> Shelves);

// ---------- Suche ----------

/// <summary>Art eines Knopfs auf der Top-Ergebnis-Karte (aus dem Symbol der Antwort).</summary>
public enum TopResultAction { Play, Shuffle, Mix }

/// <summary>Knopf auf der Top-Ergebnis-Karte: „Wiedergeben“, „Zufallsmix“ oder „Mix“, jeweils über next.</summary>
public sealed record TopResultButton(string Text, TopResultAction Action, MixEndpoint Endpoint);

/// <summary>
/// Top-Ergebnis der Suche „Alle“ (musicCardShelfRenderer): Künstler, Titel, Album oder Playlist mit Knöpfen
/// und bis zu drei Einträgen darunter (Top-Songs des Künstlers, „Mehr von YouTube“ bei Titeln).
/// </summary>
/// <param name="Target">Was ein Klick auf die Karte öffnet bzw. abspielt.</param>
/// <param name="ItemsTitle">Überschrift der Einträge, falls die Antwort eine liefert (z. B. „Mehr von YouTube“).</param>
public sealed record TopResult(
    string Title,
    string? Subtitle,
    IReadOnlyList<Thumbnail> Thumbnails,
    ShelfItem Target,
    IReadOnlyList<TopResultButton> Buttons,
    IReadOnlyList<ShelfItem> Items,
    string? ItemsTitle = null)
{
    public bool IsArtist => Target is TileItem { Item.Kind: LibraryItemKind.Artist };
}

/// <summary>
/// Korrektur der Suchanfrage. <see cref="IsApplied"/>: YouTube zeigt schon die Ergebnisse für
/// <see cref="Query"/> („Ergebnisse werden angezeigt für …“) und bietet die ursprüngliche Suche an
/// (<see cref="OriginalQuery"/> mit <see cref="OriginalParams"/>, damit sie nicht erneut korrigiert wird).
/// Sonst nur ein Vorschlag („Meintest du: …“).
/// </summary>
public sealed record SearchCorrection(string Query, bool IsApplied, string? OriginalQuery = null, string? OriginalParams = null);

/// <summary>Suchergebnis: Filter-Chips, Top-Ergebnis, Regale bzw. Filterliste (mit Fortsetzung) und Korrektur.</summary>
public sealed record SearchPage(
    IReadOnlyList<Chip> Chips,
    TopResult? Top,
    IReadOnlyList<Shelf> Shelves,
    SearchCorrection? Correction = null);

/// <summary>
/// Textvorschlag beim Tippen: <see cref="Query"/> ist die Suche, die er startet. Einträge aus dem eigenen Suchverlauf
/// (<see cref="IsHistory"/>) tragen ein <see cref="FeedbackToken"/>, mit dem sie sich entfernen lassen.
/// </summary>
public sealed record SearchSuggestion(string Text, string Query, bool IsHistory = false, string? FeedbackToken = null);

/// <summary>Vorschläge zu einer Eingabe: Texte (Verlauf zuerst) und direkte Treffer (Künstler, Titel, Alben).</summary>
public sealed record SearchSuggestions(IReadOnlyList<SearchSuggestion> Texts, IReadOnlyList<ShelfItem> Items);

// ---------- Wiedergabeliste aus "next" ----------

/// <summary>
/// Antwort des next-Endpunkts: die Titel der Wiedergabeliste (Mix oder Playlist ab einem Titel)
/// und Angaben zum gewählten Titel.
/// </summary>
/// <param name="SelectedIndex">Position des angefragten Titels in <see cref="Tracks"/>, sonst -1.</param>
/// <param name="CurrentLike">Bewertung des angefragten Titels (nur in der ersten Antwort).</param>
/// <param name="LyricsBrowseId">Browse-ID für den Songtext-Tab (MPLY…), falls vorhanden.</param>
/// <param name="RelatedBrowseId">Browse-ID für „Ähnliche Titel“ (MPTR…), falls vorhanden.</param>
public sealed record UpNext(
    string? PlaylistId,
    IReadOnlyList<Track> Tracks,
    int SelectedIndex,
    ContinuationToken? Continuation,
    LikeStatus? CurrentLike = null,
    string? LyricsBrowseId = null,
    string? RelatedBrowseId = null,
    IReadOnlyList<QueueChip>? Chips = null);

/// <summary>Songtext eines Titels (Seite MPLY… aus dem Tab „Songtext“), Zeilen mit \n getrennt.</summary>
/// <param name="Source">Quellenangabe unter dem Text (z. B. „Quelle: LyricFind“).</param>
/// <param name="Lines">Lines with time stamps, if the lyrics can follow the song (from LRCLIB); otherwise null.</param>
public sealed record Lyrics(string Text, string? Source, IReadOnlyList<LyricsLine>? Lines = null)
{
    /// <summary>Index in <see cref="Lines"/> of the line sung at this time; -1 before the first one.</summary>
    public int LineAt(TimeSpan position)
    {
        if (Lines is null) return -1;
        int low = 0, high = Lines.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (Lines[mid].Start <= position) low = mid + 1;
            else high = mid;
        }
        return low - 1;
    }
}

/// <summary>Line of time-stamped lyrics; an empty text is a longer instrumental part.</summary>
public sealed record LyricsLine(TimeSpan Start, string Text);

/// <summary>
/// Chip über der Warteschlange eines Mixes („Alle“, „Beliebt“, „Neu entdecken“, …): die kommenden Titel kommen
/// danach aus dieser Liste (next mit <paramref name="PlaylistId"/> + <paramref name="Params"/>).
/// </summary>
public sealed record QueueChip(string Title, string PlaylistId, string? Params, bool IsSelected = false);

/// <summary>
/// Ziel von „Mix starten“: next mit dieser Playlist (RDAMVM… Song, RDAMPL… Album/Playlist, RDEM… Künstler),
/// optional ab einem Titel. Ohne Playlist beschreiben <see cref="Params"/> die Liste selbst (z. B. „Alle
/// abspielen“ an einem Song-Raster: videoId + params mit den Titeln des Regals).
/// </summary>
public sealed record MixEndpoint(string? PlaylistId, string? VideoId = null, string? Params = null);

/// <summary>Statistik-URLs aus der player-Antwort, über die eine Wiedergabe gemeldet wird (Verlauf, Empfehlungen).</summary>
public sealed record PlaybackTracking(string PlaybackUrl, string? WatchtimeUrl);

public sealed record Account(string Name, string? Handle, IReadOnlyList<Thumbnail> Photo);

public static partial class Thumbnails
{
    /// <summary>Wählt das kleinste Bild, das mindestens <paramref name="size"/> Pixel breit ist,
    /// und skaliert Google-Bilder (lh3/yt3) direkt über die URL auf die gewünschte Größe.</summary>
    public static string? Best(IReadOnlyList<Thumbnail>? thumbs, int size)
    {
        if (thumbs is null || thumbs.Count == 0) return null;
        var pick = thumbs.Where(t => t.Width >= size).OrderBy(t => t.Width).FirstOrDefault()
                   ?? thumbs.OrderByDescending(t => t.Width).First();
        var url = pick.Url;
        if (url.StartsWith("//")) url = "https:" + url;
        if (SizeSuffix().IsMatch(url))
            url = SizeSuffix().Replace(url, $"=w{size}-h{size}$1", 1);
        return url;
    }

    [GeneratedRegex(@"=w\d+-h\d+((?:-[a-z0-9]+)*)$")]
    private static partial Regex SizeSuffix();
}


// ---------- Charts (3D.3) ----------

/// <summary>Land der Charts-Auswahl. <see cref="Code"/> („DE“, „ZZ“ für Global) geht als formData an <c>FEmusic_charts</c>.</summary>
public sealed record ChartCountry(string Name, string Code, bool IsSelected);

/// <summary>Charts-Seite: Regale (Tägliche/Wöchentliche Charts, Top-Künstler) und die wählbaren Länder.</summary>
public sealed record ChartsPage(ShelfPage Page, IReadOnlyList<ChartCountry> Countries);
