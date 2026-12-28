using System.Globalization;
using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>
/// Turns InnerTube responses (client WEB_REMIX) into models. Searches for renderers recursively instead of
/// through fixed paths, so that small changes by YouTube do not break everything at once.
/// </summary>
public static partial class MusicParser
{
    private static readonly string[] ShelfKeys = ["musicPlaylistShelfRenderer", "musicShelfRenderer"];
    private static readonly string[] HeaderKeys =
    [
        "musicResponsiveHeaderRenderer", "musicDetailHeaderRenderer", "musicImmersiveHeaderRenderer",
        "musicVisualHeaderRenderer", "musicHeaderRenderer",
    ];

    // ---------- Konto ----------

    public static Account? ParseAccount(JsonElement root)
    {
        var header = root.FindFirst("activeAccountHeaderRenderer");
        var name = header.P("accountName").Text();
        if (header is null || string.IsNullOrWhiteSpace(name)) return null;
        return new Account(name, header.P("channelHandle").Text(), header.P("accountPhoto").Thumbs());
    }

    // ---------- Library (tiles) ----------

    public static Page<LibraryItem> ParseLibraryPage(JsonElement root)
    {
        var scope = ContinuationScope(root) ?? root.FindFirst("gridRenderer") ?? FirstShelf(root) ?? root;
        return new Page<LibraryItem>(ParseLibraryItems(scope), FindContinuation(scope)) { Sorts = ParseSortOptions(root) };
    }

    /// <summary>
    /// Sort orders from the sort button of a library page. Every option carries a token that loads the list again
    /// (reloadContinuationData); the chosen one is the one the button itself names.
    /// </summary>
    internal static IReadOnlyList<SortOption> ParseSortOptions(JsonElement root)
    {
        if (root.FindFirst("musicSortFilterButtonRenderer") is not { } button) return [];
        var current = button.P("title").Text();
        var options = new List<SortOption>();
        foreach (var o in button.FindAll("musicMultiSelectMenuItemRenderer"))
        {
            var title = o.P("title").Text();
            var token = o.FindFirst("reloadContinuationData").P("continuation").Str();
            if (title is null || token is null) continue;
            options.Add(new SortOption(title, new ContinuationToken(token, IsLegacy: false), title == current));
        }
        return options;
    }

    /// <summary>The kinds of parts an answer is made of, for the log: only names YouTube has given them, no contents.</summary>
    internal static string Outline(JsonElement root)
    {
        var names = new List<string>();
        Collect(root);
        return names.Count == 0 ? "nothing" : string.Join(", ", names);

        void Collect(JsonElement e)
        {
            if (names.Count >= 15) return;
            if (e.ValueKind == JsonValueKind.Array)
                foreach (var x in e.EnumerateArray()) Collect(x);
            if (e.ValueKind != JsonValueKind.Object) return;
            foreach (var p in e.EnumerateObject())
            {
                if ((p.Name.EndsWith("Renderer", StringComparison.Ordinal) || p.Name.EndsWith("ViewModel", StringComparison.Ordinal))
                    && !names.Contains(p.Name)) names.Add(p.Name);
                Collect(p.Value);
            }
        }
    }

    private static List<LibraryItem> ParseLibraryItems(JsonElement scope)
    {
        var items = new List<LibraryItem>();
        foreach (var key in TileKeys)
            foreach (var r in scope.FindAll(key))
                if (ParseTile(r) is { } item) items.Add(item); // without a target (e.g. "New playlist") skipped
        return items;
    }

    private static readonly string[] TileKeys = ["musicTwoRowItemRenderer", "musicResponsiveListItemRenderer"];

    /// <summary>
    /// Tile with a page of its own (album, playlist, artist). Understands both shapes:
    /// musicTwoRowItemRenderer (title/subtitle) and musicResponsiveListItemRenderer (flexColumns).
    /// Returns null if there is no browse target or no title.
    /// </summary>
    internal static LibraryItem? ParseTile(JsonElement r)
    {
        var nav = r.P("navigationEndpoint");
        var browseId = nav.BrowseId();
        var isList = r.P("flexColumns") is not null;
        var title = isList ? FlexText(r, 0) : r.P("title").Text();
        if (browseId is null || title is null) return null;
        var subtitle = isList ? FlexText(r, 1) : r.P("subtitle").Text();
        var thumbs = (isList ? r.P("thumbnail") : r.P("thumbnailRenderer")).Thumbs();
        return new LibraryItem(KindOf(nav.PageType(), browseId), title, subtitle, browseId, thumbs);
    }

    private static LibraryItemKind KindOf(string? pageType, string browseId) => pageType switch
    {
        "MUSIC_PAGE_TYPE_ALBUM" or "MUSIC_PAGE_TYPE_AUDIOBOOK" => LibraryItemKind.Album,
        "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_LIBRARY_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL" => LibraryItemKind.Artist,
        "MUSIC_PAGE_TYPE_PLAYLIST" => LibraryItemKind.Playlist,
        _ when browseId.StartsWith("MPRE") => LibraryItemKind.Album,
        _ when browseId.StartsWith("UC") || browseId.StartsWith("MPLA") => LibraryItemKind.Artist,
        _ => LibraryItemKind.Playlist,
    };

    // ---------- Song lists (playlist, album, library artist) ----------

    public static TrackListPage ParseTrackListPage(JsonElement root)
    {
        var shelf = FirstShelf(root);
        var header = ParseHeader(root, shelf);
        var tracks = shelf is { } s ? ParseTracks(s, header) : [];
        return new TrackListPage(header, new Page<Track>(tracks, shelf is { } sh ? FindContinuation(sh) : null))
        {
            Sorts = ParseSortOptions(root),
        };
    }

    /// <summary>History (FEmusic_history) as one song list: all groups one after the other.</summary>
    public static TrackListPage ParseHistory(JsonElement root) =>
        new(null, new Page<Track>(ParseHistoryGroups(root).SelectMany(g => g.Tracks).ToList(), null));

    /// <summary>History by group (today, yesterday, last week, months …); empty groups are left out.</summary>
    public static IReadOnlyList<HistoryGroup> ParseHistoryGroups(JsonElement root)
    {
        var groups = new List<HistoryGroup>();
        foreach (var shelf in root.FindAll("musicShelfRenderer"))
        {
            var tracks = ParseTracks(shelf, null);
            if (tracks.Count > 0) groups.Add(new HistoryGroup(shelf.P("title").Text() ?? "", tracks));
        }
        return groups;
    }

    public static Page<Track> ParseTrackContinuation(JsonElement root, TrackListHeader? header = null)
    {
        var scope = ContinuationScope(root) ?? root;
        return new Page<Track>(ParseTracks(scope, header), FindContinuation(scope));
    }

    internal static TrackListHeader? ParseHeader(JsonElement root, JsonElement? shelf = null)
    {
        JsonElement? h = null;
        foreach (var key in HeaderKeys)
            if ((h = root.FindFirst(key)) is not null) break;
        var title = h.P("title").Text();
        if (h is null || title is null) return null;

        var author = h.P("straplineTextOne").Text() ?? FirstArtistRun(h.P("subtitle"))?.Name;
        var thumbs = h.P("thumbnail").Thumbs();
        if (thumbs.Count == 0) thumbs = h.Thumbs();
        return new TrackListHeader(title, author, h.P("subtitle").Text(), h.P("secondSubtitle").Text(), thumbs, ParseSave(h))
        {
            AuthorArtists = ParseAuthorArtists(h),
            Edit = ParseEditInfo(root, shelf),
            Description = h.P("description").P("musicDescriptionShelfRenderer").P("description").Text() is { Length: > 0 } d ? d : null,
            AuthorThumbnails = h.P("straplineThumbnail").Thumbs(),
        };
    }

    // The bookmark in the header ("Save to library"); own playlists have none
    private static LibrarySave? ParseSave(JsonElement? header)
    {
        foreach (var button in header.P("buttons").Arr())
        {
            var toggle = button.P("toggleButtonRenderer");
            if (toggle.P("defaultIcon").P("iconType").Str() != "BOOKMARK_BORDER") continue;
            var playlistId = toggle.P("defaultServiceEndpoint").P("likeEndpoint").P("target").P("playlistId").Str();
            if (playlistId is null) return null;
            return new LibrarySave(playlistId, toggle.P("isToggled") is { ValueKind: JsonValueKind.True });
        }
        return null;
    }

    private static List<Track> ParseTracks(JsonElement scope, TrackListHeader? header)
    {
        var list = new List<Track>();
        foreach (var r in scope.FindAll("musicResponsiveListItemRenderer"))
            if (ParseTrack(r, header) is { } t) list.Add(t);
        return list;
    }

    internal static Track? ParseTrack(JsonElement r, TrackListHeader? header = null)
    {
        var videoId = r.P("playlistItemData").P("videoId").Str()
            ?? r.FindFirst("watchEndpoint").P("videoId").Str();
        var title = FlexText(r, 0);
        if (videoId is null || title is null) return null;

        var artists = new List<ArtistRef>();
        AlbumRef? album = null;
        var flex = r.P("flexColumns").Arr().ToList();
        for (var col = 1; col < flex.Count; col++)
        {
            foreach (var run in FlexRuns(flex[col]))
            {
                var nav = run.P("navigationEndpoint");
                var text = run.P("text").Str();
                if (text is null) continue;
                switch (nav.PageType())
                {
                    case "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL" or "MUSIC_PAGE_TYPE_LIBRARY_ARTIST":
                        artists.Add(new ArtistRef(text, nav.BrowseId()));
                        break;
                    case "MUSIC_PAGE_TYPE_ALBUM":
                        album ??= new AlbumRef(text, nav.BrowseId());
                        break;
                }
            }
        }
        if (artists.Count == 0 && flex.Count > 1)
        {
            // Without links (e.g. album songs by the same artist): first segment before " • "
            var plain = FlexText(r, 1)?.Split(" • ")[0].Trim();
            if (!string.IsNullOrEmpty(plain) && !LooksLikeCount(plain)) artists.Add(new ArtistRef(plain, null));
        }
        // Album songs carry no artist of their own: take the one from the page header, including the link
        if (artists.Count == 0 && header is not null)
        {
            if (header.AuthorArtists.Count > 0) artists.AddRange(header.AuthorArtists);
            else if (header.Author is { } author) artists.Add(new ArtistRef(author, null));
        }

        var thumbs = r.P("thumbnail").Thumbs();
        if (thumbs.Count == 0 && header is not null) thumbs = header.Thumbnails;

        // The duration is in fixedColumns in lists, in search hits it is the last segment of the second column ("… • 4:17")
        var durationText = r.P("fixedColumns").I(0).P("musicResponsiveListItemFixedColumnRenderer").P("text").Text()
            ?? FlexText(r, 1)?.Split(" • ")[^1].Trim();
        var unavailable = r.P("musicItemRendererDisplayPolicy").Str() == "MUSIC_ITEM_RENDERER_DISPLAY_POLICY_GREY_OUT";
        var isExplicit = r.FindFirst("badges").FindFirst("iconType").Str() == "MUSIC_EXPLICIT_BADGE";
        // The rating is in the menu of the row (playlists); if it is missing, it stays unknown
        var like = ParseLikeStatus(r.P("menu").FindFirst("likeButtonRenderer").P("likeStatus").Str());

        return new Track(videoId, title, artists, album, ParseDuration(durationText), thumbs, !unavailable, isExplicit, like)
        {
            SetVideoId = r.P("playlistItemData").P("playlistSetVideoId").Str(),
            HistoryRemoveToken = HistoryRemoveToken(r),
        };
    }

    // "Remove from history" is recognized by its icon (independent of the language)
    private static string? HistoryRemoveToken(JsonElement row)
    {
        foreach (var entry in row.P("menu").FindAll("menuServiceItemRenderer"))
            if (entry.P("icon").P("iconType").Str() == "REMOVE_FROM_HISTORY")
                return entry.P("serviceEndpoint").P("feedbackEndpoint").P("feedbackToken").Str();
        return null;
    }

    // ---------- Helfer ----------

    private static JsonElement? FirstShelf(JsonElement root)
    {
        // For playlists/albums the songs are in "secondaryContents"; the rest of the page
        // (e.g. suggestions) must not be read as a song list.
        var secondary = root.FindFirst("secondaryContents");
        foreach (var scope in new[] { secondary, root })
            foreach (var key in ShelfKeys)
                if (scope.FindFirst(key) is { } shelf) return shelf;
        return null;
    }

    private static JsonElement? ContinuationScope(JsonElement root) =>
        root.P("continuationContents") ?? root.P("onResponseReceivedActions");

    internal static ContinuationToken? FindContinuation(JsonElement scope)
    {
        // New format: the last element is a continuationItemRenderer
        if (scope.FindFirst("continuationItemRenderer") is { } item
            && item.FindFirst("continuationCommand").P("token").Str() is { } token)
            return new ContinuationToken(token, IsLegacy: false);
        if (scope.FindFirst("nextContinuationData").P("continuation").Str() is { } legacy)
            return new ContinuationToken(legacy, IsLegacy: true);
        return null;
    }

    private static IEnumerable<JsonElement> FlexRuns(JsonElement flexColumn) =>
        flexColumn.P("musicResponsiveListItemFlexColumnRenderer").P("text").P("runs").Arr();

    private static string? FlexText(JsonElement r, int column) =>
        r.P("flexColumns").I(column).P("musicResponsiveListItemFlexColumnRenderer").P("text").Text();

    private static ArtistRef? FirstArtistRun(JsonElement? text)
    {
        foreach (var run in text.P("runs").Arr())
        {
            var nav = run.P("navigationEndpoint");
            if (nav.PageType() is "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL" && run.P("text").Str() is { } t)
                return new ArtistRef(t, nav.BrowseId());
        }
        return null;
    }

    // Albums name the artists in straplineTextOne (several joined by separators), otherwise in the subtitle
    private static IReadOnlyList<ArtistRef> ParseAuthorArtists(JsonElement? header)
    {
        var artists = new List<ArtistRef>();
        foreach (var run in header.P("straplineTextOne").P("runs").Arr())
        {
            var text = run.P("text").Str()?.Trim();
            var id = run.P("navigationEndpoint").BrowseId();
            if (string.IsNullOrEmpty(text) || id is null && text is "," or "&" or "und" or "•") continue;
            artists.Add(new ArtistRef(text, id));
        }
        if (artists.Count == 0 && FirstArtistRun(header.P("subtitle")) is { } artist) artists.Add(artist);
        return artists;
    }

    private static bool LooksLikeCount(string s) => s.Length > 0 && char.IsDigit(s[0]);

    public static TimeSpan? ParseDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().Split(':');
        var seconds = 0;
        foreach (var p in parts)
        {
            if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
            seconds = seconds * 60 + n;
        }
        return TimeSpan.FromSeconds(seconds);
    }
}
