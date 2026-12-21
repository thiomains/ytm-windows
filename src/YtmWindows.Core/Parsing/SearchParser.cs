using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>
/// Suche: „Alle“ (Top-Ergebnis-Karte, Regale und Einzeltreffer), Filterlisten mit Fortsetzung und Korrekturen.
/// Die Regale selbst liest <see cref="ParseShelfPage"/>; Podcasts (Folgen, Sendungen) fallen dort schon weg.
/// </summary>
public static partial class MusicParser
{
    public static SearchPage ParseSearchPage(JsonElement root)
    {
        var shelves = ParseShelfPage(root);
        // Erster Tab = YouTube Music; die Tabs „Mediathek“ und „Uploads“ bleiben außen vor
        var list = root.FindFirst("sectionListRenderer");
        var top = list.FindFirst("musicCardShelfRenderer") is { } card ? ParseTopResult(card) : null;
        var chips = shelves.Chips.Where(c => !IsPodcastFilter(c)).ToList();
        return new SearchPage(chips, top, shelves.Shelves, ParseCorrection(list));
    }

    /// <summary>Weitere Einträge einer Filterliste (musicShelfContinuation).</summary>
    public static Page<ShelfItem> ParseSearchContinuation(JsonElement root)
    {
        var scope = root.P("continuationContents").P("musicShelfContinuation");
        if (scope is not { } s) return new Page<ShelfItem>([], null);
        return new Page<ShelfItem>(ParseShelfItems(s.P("contents")),
            s.P("continuations") is { } c ? FindContinuation(c) : null);
    }

    /// <summary>
    /// Vorschläge (music/get_search_suggestions): Verlauf (historySuggestionRenderer), Textvorschläge
    /// (searchSuggestionRenderer) und direkte Treffer als Listenzeilen. Bei leerer Eingabe nur der Verlauf.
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

    /// <summary>Antwort auf feedback: jeder Eintrag in feedbackResponses muss isProcessed tragen.</summary>
    public static bool ParseFeedbackProcessed(JsonElement root)
    {
        var responses = root.P("feedbackResponses").Arr().ToList();
        return responses.Count > 0 && responses.All(r => r.P("isProcessed") is { ValueKind: JsonValueKind.True });
    }

    /// <summary>
    /// Filter „Folgen“ und „Podcasts“: Podcasts sind bewusst nicht geplant. Erkannt an den Filter-Params
    /// (sprachunabhängig, wie ytmusicapi: EgWKAQ + JI = Folgen, JQ = Podcasts), zur Sicherheit auch am Titel.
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
            // Abspiel-Playlist wie bei Kacheln (Album: OLAK…); bei Künstlern wäre es der Zufallsmix, den es als Knopf gibt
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

        // Einträge unter der Karte; ein messageRenderer davor ist ihre Überschrift („Mehr von YouTube“)
        string? itemsTitle = null;
        var items = new List<ShelfItem>();
        var artist = target is TileItem { Item: { Kind: LibraryItemKind.Artist } a } ? new ArtistRef(a.Title, a.BrowseId) : null;
        foreach (var x in c.P("contents").Arr())
        {
            if (x.P("messageRenderer") is { } message) { itemsTitle ??= message.P("text").Text(); continue; }
            if (ParseShelfItem(x) is not { } item) continue;
            // Top-Songs eines Künstlers tragen nur „Titel • 3:43“: der Künstler ist der der Karte
            if (artist is not null && item is SongItem { Track: var t } && t.Artists.All(r => r.BrowseId is null))
                item = new SongItem(t with { Artists = [artist] });
            items.Add(item);
        }
        return new TopResult(title, subtitle, thumbs, target, buttons, items, itemsTitle);
    }

    /// <summary>Knöpfe mit Wiedergabe-Ziel; „Speichern“ (addToPlaylistEndpoint) gehört in die Menüs (3B).</summary>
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
