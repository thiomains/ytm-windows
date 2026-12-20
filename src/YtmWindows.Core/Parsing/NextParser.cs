using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;

namespace YtmWindows.Core.Parsing;

/// <summary>Wiedergabeliste aus dem next-Endpunkt (erste Antwort und Fortsetzungen).</summary>
public static partial class MusicParser
{
    public static UpNext ParseUpNext(JsonElement root)
    {
        // Fortsetzungen liefern playlistPanelContinuation, die erste Antwort playlistPanelRenderer
        var panel = root.P("continuationContents").FindFirst("playlistPanelContinuation")
                    ?? root.FindFirst("playlistPanelRenderer");

        var tracks = new List<Track>();
        var selected = -1;
        foreach (var entry in panel.P("contents").Arr())
        {
            // Wrapper enthalten neben dem Titel (primaryRenderer) die Video-Fassung (counterpart)
            var r = entry.P("playlistPanelVideoWrapperRenderer").P("primaryRenderer").P("playlistPanelVideoRenderer")
                    ?? entry.P("playlistPanelVideoRenderer");
            if (r is not { } video || ParsePanelTrack(video) is not { } track) continue;
            if (video.P("selected") is { ValueKind: JsonValueKind.True } && selected < 0) selected = tracks.Count;
            tracks.Add(track);
        }

        string? lyrics = null, related = null;
        foreach (var tab in root.FindFirst("watchNextTabbedResultsRenderer").FindAll("tabRenderer"))
        {
            // Ohne Songtext (Instrumental) steht der Tab mit Browse-ID da, ist aber nicht wählbar
            if (tab.P("unselectable") is { ValueKind: JsonValueKind.True }) continue;
            var endpoint = tab.P("endpoint");
            switch (endpoint.PageType())
            {
                case "MUSIC_PAGE_TYPE_TRACK_LYRICS": lyrics ??= endpoint.BrowseId(); break;
                case "MUSIC_PAGE_TYPE_TRACK_RELATED": related ??= endpoint.BrowseId(); break;
            }
        }

        var like = ParseLikeStatus(root.P("playerOverlays").FindFirst("likeButtonRenderer").P("likeStatus").Str());
        return new UpNext(panel.P("playlistId").Str(), tracks, selected, PanelContinuation(panel), like, lyrics, related,
            ParseQueueChips(root));
    }

    /// <summary>Songtext-Seite (MPLY…); null, wenn sie statt des Texts nur „Kein Songtext verfügbar“ meldet.</summary>
    public static Lyrics? ParseLyrics(JsonElement root)
    {
        var shelf = root.FindFirst("musicDescriptionShelfRenderer");
        if (shelf.P("description").Text() is not { Length: > 0 } text) return null;
        return new Lyrics(text.ReplaceLineEndings("\n").Trim(), shelf.P("footer").Text());
    }

    private static List<QueueChip> ParseQueueChips(JsonElement root)
    {
        var chips = new List<QueueChip>();
        foreach (var chip in root.FindFirst("musicQueueRenderer").P("subHeaderChipCloud").FindAll("chipCloudChipRenderer"))
        {
            var target = chip.FindFirst("queueUpdateCommand").FindFirst("watchEndpoint");
            if (chip.P("text").Text() is not { } title || target.P("playlistId").Str() is not { } playlistId) continue;
            chips.Add(new QueueChip(title, playlistId, target.P("params").Str(),
                chip.P("isSelected") is { ValueKind: JsonValueKind.True }));
        }
        return chips;
    }

    private static Track? ParsePanelTrack(JsonElement r)
    {
        var videoId = r.P("videoId").Str() ?? r.P("navigationEndpoint").P("watchEndpoint").P("videoId").Str();
        var title = r.P("title").Text();
        if (videoId is null || title is null) return null;

        var (artists, album) = ArtistsAndAlbum(r.P("longBylineText").P("runs").Arr());
        if (artists.Count == 0 && r.P("shortBylineText").Text() is { } byline)
            artists.Add(new ArtistRef(byline, null));

        var isExplicit = r.FindFirst("badges").FindFirst("iconType").Str() == "MUSIC_EXPLICIT_BADGE";
        return new Track(videoId, title, artists, album, ParseDuration(r.P("lengthText").Text()),
            r.P("thumbnail").Thumbs(), IsAvailable: r.P("unplayableText") is null, IsExplicit: isExplicit);
    }

    private static ContinuationToken? PanelContinuation(JsonElement? panel)
    {
        // Mixe: nextRadioContinuationData; Playlists: nextContinuationData. Beide gehen im Body mit.
        foreach (var key in new[] { "nextRadioContinuationData", "nextContinuationData" })
            if (panel.P("continuations").FindFirst(key).P("continuation").Str() is { } token)
                return new ContinuationToken(token, IsLegacy: false);
        return null;
    }

    /// <summary>
    /// „Mix starten“ aus dem Kopf einer Seite: Mix-Knopf der Künstlerseite (RDEM…), „Mix starten“ im Menü von
    /// Album und Playlist (RDAMPL…) oder, falls das Menü fehlt, abgeleitet aus der Playlist des Abspiel-Knopfs.
    /// Regale unter dem Kopf (andere Alben) zählen nicht.
    /// </summary>
    public static MixEndpoint? ParseMixEndpoint(JsonElement root)
    {
        foreach (var key in HeaderKeys)
        {
            if (root.FindFirst(key) is not { } header) continue;
            if (MixFrom(header.P("startRadioButton").FindFirst("navigationEndpoint")) is { } radio) return radio;
            foreach (var name in new[] { "watchPlaylistEndpoint", "watchEndpoint" })
                foreach (var ep in header.FindAll(name))
                    if (ep.P("playlistId").Str() is { } id && (id.StartsWith("RDAMPL") || id.StartsWith("RDEM")))
                        return new MixEndpoint(id, ep.P("videoId").Str(), ep.P("params").Str());
            if (header.FindFirst("musicPlayButtonRenderer").FindFirst("playlistId").Str() is { } pl && !pl.StartsWith("RD"))
                return new MixEndpoint(MixIds.ForPlaylist(pl), Params: MixIds.Params);
        }
        return null;
    }

    private static MixEndpoint? MixFrom(JsonElement? navigationEndpoint)
    {
        var ep = navigationEndpoint.P("watchEndpoint") ?? navigationEndpoint.P("watchPlaylistEndpoint");
        return ep.P("playlistId").Str() is { } id ? new MixEndpoint(id, ep.P("videoId").Str(), ep.P("params").Str()) : null;
    }

    /// <summary>Statistik-URLs aus der player-Antwort (playbackTracking), null wenn sie fehlen.</summary>
    public static PlaybackTracking? ParsePlaybackTracking(JsonElement root)
    {
        var tracking = root.P("playbackTracking");
        var playback = tracking.P("videostatsPlaybackUrl").P("baseUrl").Str();
        return playback is null ? null : new PlaybackTracking(playback, tracking.P("videostatsWatchtimeUrl").P("baseUrl").Str());
    }

    /// <summary>
    /// Lautheit des Titels in dB gegenüber dem Referenzpegel von YouTube (playerConfig.audioConfig.loudnessDb);
    /// positiv = lauter als der Referenzpegel. Null, wenn die Antwort sie nicht enthält.
    /// </summary>
    public static double? ParseLoudnessDb(JsonElement root) =>
        root.P("playerConfig").P("audioConfig").P("loudnessDb") is { ValueKind: JsonValueKind.Number } n
        && n.GetDouble() is var db && double.IsFinite(db) ? db : null;

    internal static LikeStatus? ParseLikeStatus(string? value) => value switch
    {
        "LIKE" => LikeStatus.Like,
        "DISLIKE" => LikeStatus.Dislike,
        "INDIFFERENT" => LikeStatus.Indifferent,
        _ => null,
    };
}
