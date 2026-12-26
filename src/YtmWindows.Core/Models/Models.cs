using System.Text.RegularExpressions;

namespace YtmWindows.Core.Models;

public sealed record Thumbnail(string Url, int Width, int Height);

public sealed record ArtistRef(string Name, string? BrowseId);

public sealed record AlbumRef(string Name, string? BrowseId);

/// <summary>Rating of a song as on the web (thumbs up/down).</summary>
public enum LikeStatus { Indifferent, Like, Dislike }

/// <param name="Like">Rating, if the response contains it; null = unknown.</param>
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
    /// Entry of the song in a playlist (playlistSetVideoId). With it the song can be removed and moved,
    /// even if the same song is in the playlist several times.
    /// </summary>
    public string? SetVideoId { get; init; }

    /// <summary>Feedback token "Remove from history", only for entries of the history (3C.4).</summary>
    public string? HistoryRemoveToken { get; init; }
}

public enum LibraryItemKind { Playlist, Album, Artist }

public sealed record LibraryItem(
    LibraryItemKind Kind,
    string Title,
    string? Subtitle,
    string BrowseId,
    IReadOnlyList<Thumbnail> Thumbnails);

/// <summary>Save button of an album or a playlist: its playlist ID and whether it is in the library.</summary>
public sealed record LibrarySave(string PlaylistId, bool IsSaved);

/// <summary>Header of a page with a song list (playlist, album, artist in the library).</summary>
public sealed record TrackListHeader(
    string Title,
    string? Author,
    string? Subtitle,
    string? SecondSubtitle,
    IReadOnlyList<Thumbnail> Thumbnails,
    LibrarySave? Save = null)
{
    /// <summary>The names from <see cref="Author"/>, with a browse ID where the response links them.</summary>
    public IReadOnlyList<ArtistRef> AuthorArtists { get; init; } = [];

    /// <summary>Details for editing, only for own playlists (otherwise null).</summary>
    public PlaylistEditInfo? Edit { get; init; }

    /// <summary>Description text shown under the title (playlists, some albums); null when there is none.</summary>
    public string? Description { get; init; }

    /// <summary>Small round picture of the artist or owner next to their name; empty when the response has none.</summary>
    public IReadOnlyList<Thumbnail> AuthorThumbnails { get; init; } = [];
}

// ---------- Eigene Playlists (3B) ----------

/// <summary>Visibility of a playlist as on the web.</summary>
public enum PlaylistPrivacy { Public, Unlisted, Private }

/// <summary>
/// Editable details of an own playlist (musicPlaylistEditHeaderRenderer).
/// <see cref="CanReorder"/>: the songs can be reordered.
/// </summary>
public sealed record PlaylistEditInfo(string PlaylistId, string Title, string? Description, PlaylistPrivacy Privacy,
    bool CanReorder = false);

/// <summary>
/// Target in the "Add to playlist" dialog. <see cref="IsLikedMusic"/>: "Liked music", which is a like.
/// </summary>
public sealed record PlaylistTarget(string PlaylistId, string Title, string? Subtitle, IReadOnlyList<Thumbnail> Thumbnails)
{
    public bool IsLikedMusic => PlaylistId == "LM";
}

public enum PlaylistEditStatus { Succeeded, Duplicate, Failed }

/// <summary>
/// Response to a change to a playlist. YouTube reports errors with HTTP 200, too, e.g. a song that is already
/// in it (<see cref="PlaylistEditStatus.Duplicate"/>, <see cref="Message"/> is then the message from the web).
/// </summary>
/// <param name="AddedSetVideoIds">Entries of the added songs, in order.</param>
/// <param name="Header">New page header if the response sends it along (loading again still returns the old one for a moment).</param>
public sealed record PlaylistEditResult(PlaylistEditStatus Status, string? Message = null,
    IReadOnlyList<string>? AddedSetVideoIds = null, TrackListHeader? Header = null)
{
    public bool Succeeded => Status == PlaylistEditStatus.Succeeded;

    /// <summary>
    /// When adding in blocks: the songs from the rejected block on. A block is accepted completely or not at all
    /// (checked with an account), earlier blocks are in already; so "Add anyway" sends only these.
    /// </summary>
    public IReadOnlyList<string>? NotAdded { get; init; }
}

/// <summary>Newly created playlist; <see cref="Item"/> is the tile from the response (for the side bar).</summary>
public sealed record CreatedPlaylist(string PlaylistId, LibraryItem? Item)
{
    /// <summary>
    /// Set if the playlist was created but songs after the first block were not added (error text,
    /// empty if YouTube gives no reason); the playlist exists nevertheless.
    /// </summary>
    public string? IncompleteMessage { get; init; }
}

/// <summary>Continuation token. Legacy tokens go as query parameters, new ones as a body field.</summary>
public sealed record ContinuationToken(string Token, bool IsLegacy);

/// <param name="Sorts">Sort orders of the library list (3C.3); empty for all other pages.</param>
public sealed record Page<T>(IReadOnlyList<T> Items, ContinuationToken? Continuation)
{
    public IReadOnlyList<SortOption> Sorts { get; init; } = [];
}

/// <summary>
/// A sort order of a library list ("Recently saved", "A to Z", …). <see cref="Reload"/> loads the list
/// again in this order; YouTube remembers the choice with the account, also for the web.
/// </summary>
public sealed record SortOption(string Title, ContinuationToken Reload, bool IsSelected);

public sealed record TrackListPage(TrackListHeader? Header, Page<Track> Tracks)
{
    public IReadOnlyList<SortOption> Sorts { get; init; } = [];
}

/// <summary>A group of the history ("Today", "Yesterday", "December 2026" …).</summary>
public sealed record HistoryGroup(string Title, IReadOnlyList<Track> Tracks);

// ---------- Shelves (start page, search, artist page) ----------

/// <summary>An item in a shelf: either a playable song or a tile with a page of its own.</summary>
public abstract record ShelfItem
{
    /// <summary>Place in a chart (Explore, Charts), e.g. "1"; null outside charts.</summary>
    public string? Rank { get; init; }

    /// <summary>Movement in the chart since last week, if the chart shows it.</summary>
    public ChartTrend? Trend { get; init; }

    /// <summary>"Pin to speed dial" and "Not interested" from the menu of the item (start page), otherwise null.</summary>
    public ItemFeedback? Feedback { get; init; }
}

/// <summary>
/// Feedback on an item of the start page (3B.6), each as a feedback token. Pinning only exists in the
/// speed dial; "Not interested" hides the item and can be taken back with <see cref="UndoToken"/>.
/// </summary>
/// <param name="NotInterestedMessage">Message from the web afterwards (e.g. "Removed from the home page").</param>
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

/// <param name="PlayPlaylistId">Playlist that the play button on the tile starts (if there is one).</param>
public sealed record TileItem(LibraryItem Item, string? PlayPlaylistId = null) : ShelfItem
{
    /// <summary>
    /// Personal mix without a page of its own (My Supermix, Replay Mix, Discover Mix, themed mixes): playlist
    /// RDTMAK…, browse ID VLRDTMAK…. A click plays it through next; the browse ID opens it as a list.
    /// Official playlists (RDCLAK…) are not such mixes.
    /// </summary>
    public string? MixPlaylistId =>
        PlayPlaylistId is { } play && play.StartsWith(PersonalMixPrefix) ? play
        : Item.BrowseId.StartsWith("VL" + PersonalMixPrefix) ? Item.BrowseId[2..]
        : null;

    private const string PersonalMixPrefix = "RDTMAK";
}

/// <summary>Presentation of a shelf as music.youtube.com specifies it.</summary>
/// <summary>
/// Button with a page of its own and no cover: mood or genre ("Workout", with <see cref="Color"/> as a colour stripe
/// on the left, ARGB) and the entries at the top of Explore ("New", "Charts", with <see cref="Icon"/>, e.g.
/// <c>TRENDING_UP</c>). Opens <see cref="BrowseId"/> with <see cref="Params"/>.
/// </summary>
public sealed record GenreItem(string Title, string BrowseId, string? Params, uint Color = 0, string? Icon = null) : ShelfItem;

public enum ShelfLayout
{
    /// <summary>Horizontal row of tiles (albums, playlists, artists, videos).</summary>
    Carousel,
    /// <summary>"Speed dial": large tile grid with several rows.</summary>
    QuickPicks,
    /// <summary>Songs in columns of several rows (e.g. "Song mixes").</summary>
    SongGrid,
    /// <summary>Senkrechte Titelliste (Top-Songs, Suchtreffer).</summary>
    List,
    /// <summary>Tile grid across the full width (gridRenderer, e.g. "More" pages).</summary>
    Grid,
    /// <summary>Buttons (moods, genres) in several rows, scroll horizontally (Explore).</summary>
    ButtonRows,
}

/// <summary>Button next to the shelf title: "More" opens a page, "Play all" starts playback.</summary>
public sealed record MoreLink(string Text, string? BrowseId, string? Params = null, string? VideoId = null,
    string? PlaylistId = null)
{
    public bool IsPlay => BrowseId is null && (VideoId is not null || PlaylistId is not null);

    /// <summary>
    /// What "Play all" starts: the playlist from the song on or, for song grids of the start page, the songs
    /// of the shelf (only videoId + params, without a playlist).
    /// </summary>
    public MixEndpoint? PlayEndpoint => IsPlay ? new MixEndpoint(PlaylistId, VideoId, Params) : null;
}

/// <param name="TitleBrowseId">Target if the title itself is a link (e.g. artist name).</param>
/// <param name="Continuation">More items of this shelf (e.g. search filter list).</param>
public sealed record Shelf(
    string? Title,
    string? Strapline,
    ShelfLayout Layout,
    IReadOnlyList<ShelfItem> Items,
    MoreLink? More = null,
    string? TitleBrowseId = null,
    ContinuationToken? Continuation = null);

/// <summary>Filter chip (moods on the start page, search filters). Selecting it loads again with <see cref="Params"/>.</summary>
public sealed record Chip(string Title, string? BrowseId, string? Params, bool IsSelected = false, string? Query = null);

/// <summary>A page made of shelves (start page, artist page, search) with optional chips.</summary>
/// <param name="Title">Heading of the page if the response has one ("More" pages, e.g. artist name).</param>
public sealed record ShelfPage(IReadOnlyList<Chip> Chips, IReadOnlyList<Shelf> Shelves, ContinuationToken? Continuation,
    string? Title = null);

// ---------- Artist page ----------

/// <summary>
/// Subscribe button of the artist or profile page. The web sends <see cref="Params"/> along when subscribing
/// (not when unsubscribing).
/// </summary>
public sealed record ArtistSubscription(string ChannelId, bool IsSubscribed, string? Params = null);

/// <summary>Header of the artist page (for profiles only name, profile picture and subscription).</summary>
/// <param name="MonthlyListeners">e.g. "497M monthly audience".</param>
/// <param name="Subscribers">Number of subscribers, short (e.g. "28.7M").</param>
/// <param name="Banner">Large header image (artists only).</param>
/// <param name="Avatar">Round image (profiles).</param>
/// <param name="Shuffle">"Shuffled mix" button.</param>
/// <param name="Mix">"Mix" button.</param>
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

/// <summary>Artist or profile page: header, "Top songs" (with a list of all songs) and the shelves below.</summary>
/// <param name="TopSongs">Shelf "Top songs"; <see cref="Shelf.More"/> leads to the list of all songs.</param>
public sealed record ArtistDetails(ArtistHeader? Header, Shelf? TopSongs, IReadOnlyList<Shelf> Shelves);

// ---------- Search ----------

/// <summary>Kind of button on the top result card (from the icon of the response).</summary>
public enum TopResultAction { Play, Shuffle, Mix }

/// <summary>Button on the top result card: "Play", "Shuffled mix" or "Mix", each through next.</summary>
public sealed record TopResultButton(string Text, TopResultAction Action, MixEndpoint Endpoint);

/// <summary>
/// Top result of the search "All" (musicCardShelfRenderer): artist, song, album or playlist with buttons
/// and up to three items below (top songs of the artist, "More from YouTube" for songs).
/// </summary>
/// <param name="Target">What a click on the card opens or plays.</param>
/// <param name="ItemsTitle">Heading of the items if the response has one (e.g. "More from YouTube").</param>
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
/// Correction of the search query. <see cref="IsApplied"/>: YouTube already shows the results for
/// <see cref="Query"/> ("Showing results for …") and offers the original search
/// (<see cref="OriginalQuery"/> with <see cref="OriginalParams"/>, so that it is not corrected again).
/// Otherwise only a suggestion ("Did you mean: …").
/// </summary>
public sealed record SearchCorrection(string Query, bool IsApplied, string? OriginalQuery = null, string? OriginalParams = null);

/// <summary>Search result: filter chips, top result, shelves or filter list (with continuation) and correction.</summary>
public sealed record SearchPage(
    IReadOnlyList<Chip> Chips,
    TopResult? Top,
    IReadOnlyList<Shelf> Shelves,
    SearchCorrection? Correction = null);

/// <summary>
/// Text suggestion while typing: <see cref="Query"/> is the search it starts. Entries from the user's search history
/// (<see cref="IsHistory"/>) carry a <see cref="FeedbackToken"/> with which they can be removed.
/// </summary>
public sealed record SearchSuggestion(string Text, string Query, bool IsHistory = false, string? FeedbackToken = null);

/// <summary>Suggestions for an input: texts (history first) and direct hits (artists, songs, albums).</summary>
public sealed record SearchSuggestions(IReadOnlyList<SearchSuggestion> Texts, IReadOnlyList<ShelfItem> Items);

// ---------- Playlist from "next" ----------

/// <summary>
/// Response of the next endpoint: the songs of the playlist (mix, or playlist from a song on)
/// and details of the chosen song.
/// </summary>
/// <param name="SelectedIndex">Position of the requested song in <see cref="Tracks"/>, otherwise -1.</param>
/// <param name="CurrentLike">Rating of the requested song (only in the first response).</param>
/// <param name="LyricsBrowseId">Browse ID for the lyrics tab (MPLY…), if there is one.</param>
/// <param name="RelatedBrowseId">Browse ID for "Related" (MPTR…), if there is one.</param>
public sealed record UpNext(
    string? PlaylistId,
    IReadOnlyList<Track> Tracks,
    int SelectedIndex,
    ContinuationToken? Continuation,
    LikeStatus? CurrentLike = null,
    string? LyricsBrowseId = null,
    string? RelatedBrowseId = null,
    IReadOnlyList<QueueChip>? Chips = null);

/// <summary>Lyrics of a song (page MPLY… from the "Lyrics" tab), lines separated by \n.</summary>
/// <param name="Source">Source given below the text (e.g. "Source: LyricFind").</param>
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
/// Chip above the queue of a mix ("All", "Popular", "Discover", …): the upcoming songs then come
/// from this list (next with <paramref name="PlaylistId"/> + <paramref name="Params"/>).
/// </summary>
public sealed record QueueChip(string Title, string PlaylistId, string? Params, bool IsSelected = false);

/// <summary>
/// Target of "Start mix": next with this playlist (RDAMVM… song, RDAMPL… album/playlist, RDEM… artist),
/// optionally from a song on. Without a playlist, <see cref="Params"/> describe the list themselves (e.g. "Play
/// all" on a song grid: videoId + params with the songs of the shelf).
/// </summary>
public sealed record MixEndpoint(string? PlaylistId, string? VideoId = null, string? Params = null);

/// <summary>Statistics URLs from the player response, through which a playback is reported (history, recommendations).</summary>
public sealed record PlaybackTracking(string PlaybackUrl, string? WatchtimeUrl);

public sealed record Account(string Name, string? Handle, IReadOnlyList<Thumbnail> Photo);

public static partial class Thumbnails
{
    /// <summary>Chooses the smallest image that is at least <paramref name="size"/> pixels wide
    /// and scales Google images (lh3/yt3) to the wanted size directly through the URL.</summary>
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

/// <summary>Country of the charts selection. <see cref="Code"/> ("DE", "ZZ" for Global) goes to <c>FEmusic_charts</c> as formData.</summary>
public sealed record ChartCountry(string Name, string Code, bool IsSelected);

/// <summary>Charts page: shelves (daily/weekly charts, top artists) and the countries to choose from.</summary>
public sealed record ChartsPage(ShelfPage Page, IReadOnlyList<ChartCountry> Countries);
