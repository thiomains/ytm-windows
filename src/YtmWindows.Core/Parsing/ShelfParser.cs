using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>
/// Shelves (start page, artist page, search, "More" pages). Recognizes the shelf renderers at the top
/// level of a sectionList; anything unknown (description, notes, top result card) is skipped silently.
/// </summary>
public static partial class MusicParser
{
    public static ShelfPage ParseShelfPage(JsonElement root)
    {
        var list = ContinuationScope(root).FindFirst("sectionListContinuation")
                   ?? root.FindFirst("sectionListRenderer")
                   ?? ContinuationScope(root);
        if (list is not { } sl) return new ShelfPage([], [], null);

        var chips = ParseChips(sl.P("header").FindFirst("chipCloudRenderer"));
        var shelves = new List<Shelf>();
        foreach (var section in sl.P("contents").Arr()) AddSection(section, shelves);
        shelves.RemoveAll(s => s.Items.Count == 0);

        // The page continuation belongs to the sectionList itself, not to single shelves
        var continuation = sl.P("continuations") is { } c ? FindContinuation(c) : null;
        var title = root.P("header").P("musicHeaderRenderer").P("title").Text();
        return new ShelfPage(chips, shelves, continuation, title);
    }

    private static void AddSection(JsonElement section, List<Shelf> shelves)
    {
        foreach (var prop in section.EnumerateObject())
        {
            var v = prop.Value;
            switch (prop.Name)
            {
                case "musicCarouselShelfRenderer" or "musicImmersiveCarouselShelfRenderer":
                    shelves.Add(ParseCarousel(v));
                    break;
                case "musicGridCarouselShelfViewModel":
                    shelves.Add(ParseGridCarouselViewModel(v));
                    break;
                case "musicShelfRenderer":
                    shelves.Add(ParseListShelf(v));
                    break;
                case "gridRenderer":
                    shelves.Add(new Shelf(v.P("header").FindFirst("title").Text(), null, ShelfLayout.Grid,
                        ParseShelfItems(v.P("items")), null, null, FindContinuation(v)));
                    break;
                case "itemSectionRenderer":
                    // Search "All": shelves or single hits, each in an itemSection of its own
                    foreach (var inner in v.P("contents").Arr())
                    {
                        if (ParseShelfItem(inner) is { } loose) AddLooseItem(loose, shelves);
                        else AddSection(inner, shelves);
                    }
                    break;
            }
        }
    }

    /// <summary>Single hits without a shelf of their own belong to the list before them (e.g. "More results").</summary>
    private static void AddLooseItem(ShelfItem item, List<Shelf> shelves)
    {
        if (shelves.Count > 0 && shelves[^1].Layout == ShelfLayout.List)
            shelves[^1] = shelves[^1] with { Items = [.. shelves[^1].Items, item] };
        else
            shelves.Add(new Shelf(null, null, ShelfLayout.List, [item]));
    }

    private static Shelf ParseCarousel(JsonElement v)
    {
        var header = FirstChild(v.P("header"));
        var title = header.P("title");
        var items = ParseShelfItems(v.P("contents"));
        // Songs as list rows in columns (numItemsPerColumn) = song grid, otherwise tiles
        var layout = v.P("contents").Arr().Any(i => i.P("musicResponsiveListItemRenderer") is not null)
            ? ShelfLayout.SongGrid
            : items.Count > 0 && items.All(i => i is GenreItem) ? ShelfLayout.ButtonRows : ShelfLayout.Carousel;
        return new Shelf(title.Text(), header.P("strapline").Text(), layout, items,
            ParseButton(header.P("moreContentButton")), FirstRunBrowseId(title));
    }

    /// <summary>"Speed dial": new ViewModel format with lockupViewModel tiles.</summary>
    private static Shelf ParseGridCarouselViewModel(JsonElement v)
    {
        var title = v.P("header").FindFirst("headline").P("content").Str();
        return new Shelf(title, null, ShelfLayout.QuickPicks, ParseShelfItems(v.P("contents")),
            ParseButton(v.P("headerTrailingButton")));
    }

    private static Shelf ParseListShelf(JsonElement v)
    {
        var title = v.P("title");
        MoreLink? more = null;
        if (v.P("bottomEndpoint") is { } bottom)
            more = MoreLinkFrom(v.P("bottomText").Text() ?? "Alle anzeigen", bottom);
        return new Shelf(title.Text(), null, ShelfLayout.List, ParseShelfItems(v.P("contents")), more,
            FirstRunBrowseId(title), v.P("continuations") is { } c ? FindContinuation(c) : null);
    }

    private static List<ShelfItem> ParseShelfItems(JsonElement? contents)
    {
        var items = new List<ShelfItem>();
        foreach (var x in contents.Arr())
            if (ParseShelfItem(x) is { } item) items.Add(item);
        return items;
    }

    /// <summary>
    /// A shelf item from its wrapper object ({"musicTwoRowItemRenderer": …} etc.). Podcasts (shows
    /// MPSP…, episodes) are deliberately not planned and are dropped; a shelf of podcasts only disappears completely.
    /// </summary>
    internal static ShelfItem? ParseShelfItem(JsonElement wrapper)
    {
        var item = ParseShelfItemCore(wrapper);
        return item switch
        {
            null => null,
            TileItem t when t.Item.BrowseId.StartsWith("MPSP") => null,
            SongItem when IsPodcastEpisode(wrapper) => null,
            _ => ParseFeedback(wrapper) is { } feedback ? item with { Feedback = feedback } : item,
        };
    }

    // Recognize menu entries by their icon (independent of the language): KEEP = pin to speed dial, NOT_INTERESTED = not interested
    private static ItemFeedback? ParseFeedback(JsonElement wrapper)
    {
        string? pin = null, unpin = null, notInterested = null, undo = null, message = null;
        var pinned = false;
        foreach (var toggle in wrapper.FindAll("toggleMenuServiceItemRenderer"))
        {
            if (toggle.P("defaultIcon").P("iconType").Str() != "KEEP") continue;
            pin = toggle.P("defaultServiceEndpoint").P("feedbackEndpoint").P("feedbackToken").Str();
            unpin = toggle.P("toggledServiceEndpoint").P("feedbackEndpoint").P("feedbackToken").Str();
            pinned = toggle.P("isToggled") is { ValueKind: JsonValueKind.True };
        }
        foreach (var entry in wrapper.FindAll("menuServiceItemRenderer"))
        {
            if (entry.P("icon").P("iconType").Str() != "NOT_INTERESTED") continue;
            var feedback = entry.P("serviceEndpoint").P("feedbackEndpoint");
            notInterested = feedback.P("feedbackToken").Str();
            var toast = feedback.FindFirst("notificationActionRenderer");
            message = toast.P("responseText").Text();
            undo = toast.FindFirst("feedbackEndpoint").P("feedbackToken").Str();
        }
        return pin is null && notInterested is null ? null
            : new ItemFeedback(pin, unpin, pinned, notInterested, undo, message);
    }

    private static bool IsPodcastEpisode(JsonElement wrapper) =>
        wrapper.FindFirst("musicVideoType").Str() == "MUSIC_VIDEO_TYPE_PODCAST_EPISODE";

    private static ShelfItem? ParseShelfItemCore(JsonElement wrapper)
    {
        if (wrapper.P("musicTwoRowItemRenderer") is { } two)
        {
            if (two.P("navigationEndpoint").P("watchEndpoint") is not null)
                return ParseTwoRowTrack(two) is { } t ? new SongItem(t) : null;
            return ParseTile(two) is { } tile ? new TileItem(tile, PlayPlaylistId(two.P("thumbnailOverlay"))) : null;
        }
        if (wrapper.P("musicResponsiveListItemRenderer") is { } row)
        {
            // Row with a browse target = album/playlist/artist, otherwise a song
            ShelfItem? item = row.P("navigationEndpoint").BrowseId() is not null
                ? ParseTile(row) is { } tile ? new TileItem(tile, PlayPlaylistId(row.P("overlay"))) : null
                : ParseTrack(row) is { } t ? new SongItem(t) : null;
            if (item is null) return null;
            // Charts: place and arrow in their own column (musicCustomIndexColumnRenderer)
            var index = row.P("customIndexColumn").P("musicCustomIndexColumnRenderer");
            return item with
            {
                Rank = index.P("text").Text(),
                Trend = index.P("icon").P("iconType").Str() switch
                {
                    "ARROW_DROP_UP" => ChartTrend.Up,
                    "ARROW_DROP_DOWN" => ChartTrend.Down,
                    "ARROW_CHART_NEUTRAL" => ChartTrend.Same,
                    _ => null,
                },
            };
        }
        if (wrapper.P("lockupViewModel") is { } lockup)
            return ParseLockup(lockup);
        if (wrapper.P("musicNavigationButtonRenderer") is { } button)
            return ParseNavigationButton(button);
        return null;
    }

    private static GenreItem? ParseNavigationButton(JsonElement button)
    {
        var click = button.P("clickCommand");
        var title = button.P("buttonText").Text();
        if (title is null || click.BrowseId() is not { } browseId) return null;
        var color = button.P("solid").P("leftStripeColor") is { ValueKind: JsonValueKind.Number } c && c.TryGetUInt32(out var argb)
            ? argb : 0;
        return new GenreItem(title, browseId, click.P("browseEndpoint").P("params").Str(), color,
            button.P("iconStyle").P("icon").P("iconType").Str());
    }

    private static ShelfItem? ParseLockup(JsonElement l)
    {
        var title = l.P("metadata").P("lockupMetadataViewModel").P("title").P("content").Str();
        var command = l.P("rendererContext").P("commandContext").P("onTap").P("innertubeCommand");
        var thumbs = Sources(l.P("contentImage").FindFirst("sources"));
        if (title is null) return null;
        if (command.BrowseId() is { } browseId)
            return new TileItem(new LibraryItem(KindOf(command.PageType(), browseId), title, null, browseId, thumbs),
                PlayPlaylistId(l.P("contentImage")));
        if (command.P("watchEndpoint").P("videoId").Str() is { } videoId)
            return new SongItem(new Track(videoId, title, [], null, null, thumbs));
        return null;
    }

    /// <summary>Song or video as a tile (e.g. "Videos" on the artist page).</summary>
    private static Track? ParseTwoRowTrack(JsonElement r)
    {
        var videoId = r.P("navigationEndpoint").P("watchEndpoint").P("videoId").Str();
        var title = r.P("title").Text();
        if (videoId is null || title is null) return null;
        var (artists, album) = ArtistsAndAlbum(r.P("subtitle").P("runs").Arr());
        return new Track(videoId, title, artists, album, null, r.P("thumbnailRenderer").Thumbs());
    }

    private static (List<ArtistRef> Artists, AlbumRef? Album) ArtistsAndAlbum(IEnumerable<JsonElement> runs)
    {
        var artists = new List<ArtistRef>();
        AlbumRef? album = null;
        foreach (var run in runs)
        {
            var nav = run.P("navigationEndpoint");
            if (run.P("text").Str() is not { } text) continue;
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
        return (artists, album);
    }

    /// <summary>Playlist behind the play button of a tile (overlay).</summary>
    private static string? PlayPlaylistId(JsonElement? overlay)
    {
        foreach (var key in new[] { "watchPlaylistEndpoint", "watchEndpoint" })
            if (overlay.FindFirst(key).P("playlistId").Str() is { } id) return id;
        return null;
    }

    private static IReadOnlyList<Chip> ParseChips(JsonElement? chipCloud)
    {
        var chips = new List<Chip>();
        foreach (var c in chipCloud.FindAll("chipCloudChipRenderer"))
        {
            var title = c.P("text").Text();
            if (title is null) continue;
            var nav = c.P("navigationEndpoint");
            var browse = nav.P("browseEndpoint");
            var search = nav.P("searchEndpoint");
            chips.Add(new Chip(title, browse.P("browseId").Str(),
                browse.P("params").Str() ?? search.P("params").Str(),
                c.P("isSelected") is { ValueKind: JsonValueKind.True },
                search.P("query").Str()));
        }
        return chips;
    }

    /// <summary>"More"/"Play all" from buttonRenderer or buttonViewModel.</summary>
    private static MoreLink? ParseButton(JsonElement? button)
    {
        if (button.P("buttonRenderer") is { } br)
            return MoreLinkFrom(br.P("text").Text(), br.P("navigationEndpoint") ?? br.P("command"));
        if (button.P("buttonViewModel") is { } vm)
            return MoreLinkFrom(vm.P("title").Str(), vm.P("onTap").P("innertubeCommand"));
        return null;
    }

    private static MoreLink? MoreLinkFrom(string? text, JsonElement? endpoint)
    {
        if (text is null || endpoint is null) return null;
        var browse = endpoint.P("browseEndpoint");
        var watch = endpoint.P("watchEndpoint") ?? endpoint.P("watchPlaylistEndpoint");
        if (browse.P("browseId").Str() is { } browseId)
            return new MoreLink(text, browseId, browse.P("params").Str());
        if (watch is not null)
            return new MoreLink(text, null, watch.P("params").Str(), watch.P("videoId").Str(), watch.P("playlistId").Str());
        return null;
    }

    private static string? FirstRunBrowseId(JsonElement? text) =>
        text.P("runs").I(0).P("navigationEndpoint").BrowseId();

    private static JsonElement? FirstChild(JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Object } x ? x.EnumerateObject().Select(p => (JsonElement?)p.Value).FirstOrDefault() : null;

    /// <summary>Images in the ViewModel format ("sources" instead of "thumbnails").</summary>
    private static IReadOnlyList<Thumbnail> Sources(JsonElement? sources) =>
        sources.Arr()
            .Select(s => (url: s.P("url").Str(), w: s.P("width"), h: s.P("height")))
            .Where(s => !string.IsNullOrEmpty(s.url))
            .Select(s => new Thumbnail(s.url!, Int(s.w), Int(s.h)))
            .ToList();

    private static int Int(JsonElement? e) => e is { ValueKind: JsonValueKind.Number } x && x.TryGetInt32(out var i) ? i : 0;

    // ---------- Charts ----------

    /// <summary>Charts page. The countries are in the selection button at the top; the country is in the key of every option.</summary>
    public static ChartsPage ParseCharts(JsonElement root)
    {
        var countries = new List<ChartCountry>();
        var button = root.FindFirst("musicSortFilterButtonRenderer");
        var current = button.P("title").Text();
        foreach (var option in button.FindAll("musicMultiSelectMenuItemRenderer"))
        {
            var name = option.P("title").Text();
            var code = option.P("formItemEntityKey").Str() is { } key ? CountryCode(key) : null;
            if (name is not null && code is not null && countries.All(c => c.Code != code))
                countries.Add(new ChartCountry(name, code, name == current)); // the chosen country is at the top and once more in the list
        }
        return new ChartsPage(ParseShelfPage(root), countries);
    }

    // The key is URL-encoded base64 of "…explore_charts_country_menu_<number><country> …" (DE, ZZ = Global)
    private static string? CountryCode(string entityKey)
    {
        try
        {
            var b64 = Uri.UnescapeDataString(entityKey).Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var text = System.Text.Encoding.Latin1.GetString(Convert.FromBase64String(b64));
            var m = System.Text.RegularExpressions.Regex.Match(text, @"country_menu_\d+([A-Z]{2})");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch (FormatException) { return null; }
    }
}
