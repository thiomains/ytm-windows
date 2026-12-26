using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>
/// Search: "All" (top result card, shelves and single hits), filter lists with continuation and corrections.
/// The shelves themselves are read by <see cref="ParseShelfPage"/>; podcasts (episodes, shows) are dropped there already.
/// </summary>
public static partial class MusicParser
{
    public static SearchPage ParseSearchPage(JsonElement root)
    {
        var shelves = ParseShelfPage(root);
        // First tab = YouTube Music; the tabs "Library" and "Uploads" are left out
        var list = root.FindFirst("sectionListRenderer");
        var top = list.FindFirst("musicCardShelfRenderer") is { } card ? ParseTopResult(card) : null;
        var chips = shelves.Chips.Where(c => !IsPodcastFilter(c)).ToList();
        return new SearchPage(chips, top, shelves.Shelves, ParseCorrection(list));
    }

    /// <summary>More items of a filter list (musicShelfContinuation).</summary>
    public static Page<ShelfItem> ParseSearchContinuation(JsonElement root)
    {
        var scope = root.P("continuationContents").P("musicShelfContinuation");
        if (scope is not { } s) return new Page<ShelfItem>([], null);
        return new Page<ShelfItem>(ParseShelfItems(s.P("contents")),
            s.P("continuations") is { } c ? FindContinuation(c) : null);
    }

    /// <summary>
    /// Suggestions (music/get_search_suggestions): history (historySuggestionRenderer), text suggestions
    /// (searchSuggestionRenderer) and direct hits as list rows. For empty input only the history.
    /// </summary>
    public static SearchSuggestions ParseSearchSuggestions(JsonElement root)
    {
        var texts = new List<SearchSuggestion>();
        var items = new List<ShelfItem>();
        foreach (var shelf in root.P("contents").FindAll("musicShelfRenderer"))
            foreach (var x in shelf.P("contents").Arr())
            {
                if ((x.P("historySuggestionRenderer") ?? x.P("searchSuggestionRenderer")) is { } r)
                {
                    var text = r.P("suggestion").Text();
                    var query = r.P("navigationEndpoint").P("searchEndpoint").P("query").Str() ?? text;
                    if (text is null || query is null) continue;
                    var history = x.P("historySuggestionRenderer") is not null;
                    var token = r.P("serviceEndpoint").P("feedbackEndpoint").P("feedbackToken").Str();
                    texts.Add(new SearchSuggestion(text, query, history, token));
                }
                else if (ParseShelfItem(x) is { } item) items.Add(item);
            }
        return new SearchSuggestions(texts, items);
    }

    /// <summary>Response to feedback: every entry in feedbackResponses must carry isProcessed.</summary>
    public static bool ParseFeedbackProcessed(JsonElement root)
    {
        var responses = root.P("feedbackResponses").Arr().ToList();
        return responses.Count > 0 && responses.All(r => r.P("isProcessed") is { ValueKind: JsonValueKind.True });
    }

    /// <summary>
    /// Filters "Episodes" and "Podcasts": podcasts are deliberately not planned. Recognized by the filter params
    /// (independent of the language, like ytmusicapi: EgWKAQ + JI = episodes, JQ = podcasts), to be safe also by the title.
    /// </summary>
    internal static bool IsPodcastFilter(Chip chip) =>
        chip.Params is { } p && (p.StartsWith("EgWKAQJI") || p.StartsWith("EgWKAQJQ"))
        || chip.Title is "Podcasts" or "Folgen" or "Episodes";

    private static SearchCorrection? ParseCorrection(JsonElement? list)
    {
        if (list.FindFirst("showingResultsForRenderer") is { } shown
            && shown.P("correctedQueryEndpoint").P("searchEndpoint").P("query").Str() is { } corrected)
        {
            var original = shown.P("originalQueryEndpoint").P("searchEndpoint");
            return new SearchCorrection(corrected, true, original.P("query").Str(), original.P("params").Str());
        }
        if (list.FindFirst("didYouMeanRenderer") is { } dym
            && dym.P("correctedQueryEndpoint").P("searchEndpoint").P("query").Str() is { } suggested)
            return new SearchCorrection(suggested, false);
        return null;
    }

    private static TopResult? ParseTopResult(JsonElement c)
    {
        var title = c.P("title").Text();
        if (title is null) return null;
        var thumbs = c.P("thumbnail").Thumbs();
        var subtitle = c.P("subtitle").Text();
        var buttons = ParseTopResultButtons(c.P("buttons"));
        var onTap = c.P("onTap");

        ShelfItem target;
        if (onTap.BrowseId() is { } browseId)
        {
            var kind = KindOf(onTap.PageType(), browseId);
            // Play playlist as for tiles (album: OLAK…); for artists it would be the shuffled mix, which exists as a button
            var play = kind == LibraryItemKind.Artist ? null
                : PlayPlaylistId(c.P("thumbnailOverlay")) ?? buttons.Select(b => b.Endpoint.PlaylistId).FirstOrDefault(p => p is not null);
            target = new TileItem(new LibraryItem(kind, title, subtitle, browseId, thumbs), play);
        }
        else if (onTap.P("watchEndpoint").P("videoId").Str() is { } videoId)
        {
            var runs = c.P("subtitle").P("runs").Arr().ToList();
            var (artists, album) = ArtistsAndAlbum(runs);
            var duration = ParseDuration(runs.LastOrDefault().P("text").Str());
            target = new SongItem(new Track(videoId, title, artists, album, duration, thumbs));
        }
        else return null;

        // Items below the card; a messageRenderer before them is their heading ("More from YouTube")
        string? itemsTitle = null;
        var items = new List<ShelfItem>();
        var artist = target is TileItem { Item: { Kind: LibraryItemKind.Artist } a } ? new ArtistRef(a.Title, a.BrowseId) : null;
        foreach (var x in c.P("contents").Arr())
        {
            if (x.P("messageRenderer") is { } message) { itemsTitle ??= message.P("text").Text(); continue; }
            if (ParseShelfItem(x) is not { } item) continue;
            // Top songs of an artist only carry "Song • 3:43": the artist is that of the card
            if (artist is not null && item is SongItem { Track: var t } && t.Artists.All(r => r.BrowseId is null))
                item = new SongItem(t with { Artists = [artist] });
            items.Add(item);
        }
        return new TopResult(title, subtitle, thumbs, target, buttons, items, itemsTitle);
    }

    /// <summary>Buttons with a playback target; "Save" (addToPlaylistEndpoint) belongs in the menus (3B).</summary>
    private static List<TopResultButton> ParseTopResultButtons(JsonElement? buttons)
    {
        var result = new List<TopResultButton>();
        foreach (var b in buttons.Arr())
        {
            var br = b.P("buttonRenderer");
            var text = br.P("text").Text();
            var command = br.P("command") ?? br.P("navigationEndpoint");
            var watch = command.P("watchEndpoint") ?? command.P("watchPlaylistEndpoint");
            if (text is null || watch is null) continue;
            var action = br.P("icon").P("iconType").Str() switch
            {
                "MUSIC_SHUFFLE" => TopResultAction.Shuffle,
                "MIX" => TopResultAction.Mix,
                _ => TopResultAction.Play,
            };
            result.Add(new TopResultButton(text, action,
                new MixEndpoint(watch.P("playlistId").Str(), watch.P("videoId").Str(), watch.P("params").Str())));
        }
        return result;
    }
}
