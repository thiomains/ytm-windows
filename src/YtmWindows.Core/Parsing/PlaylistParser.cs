using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>Eigene Playlists (3B): Bearbeiten-Kopf, Dialog „Zu Playlist hinzufügen“, Antworten auf Änderungen.</summary>
public static partial class MusicParser
{
    // Nur eigene Playlists haben den Bearbeiten-Kopf; „Lieblingssongs“ (LM) und fremde Listen nicht
    private static PlaylistEditInfo? ParseEditInfo(JsonElement root, JsonElement? shelf)
    {
        var edit = root.FindFirst("musicPlaylistEditHeaderRenderer");
        var id = edit.P("playlistId").Str();
        var title = edit.P("title").Text();
        if (id is null || title is null) return null;
        return new PlaylistEditInfo(id, title, edit.P("description").Text(), ParsePrivacy(edit.P("privacy").Str()),
            shelf.P("contentsReorderable") is { ValueKind: JsonValueKind.True });
    }

    internal static PlaylistPrivacy ParsePrivacy(string? value) => value?.ToUpperInvariant() switch
    {
        "PUBLIC" => PlaylistPrivacy.Public,
        "UNLISTED" => PlaylistPrivacy.Unlisted,
        _ => PlaylistPrivacy.Private,
    };

    public static string PrivacyValue(PlaylistPrivacy privacy) => privacy switch
    {
        PlaylistPrivacy.Public => "PUBLIC",
        PlaylistPrivacy.Unlisted => "UNLISTED",
        _ => "PRIVATE",
    };

    /// <summary>Playlists aus dem Dialog „Zu Playlist hinzufügen“ (playlist/get_add_to_playlist), wie das Web sie ordnet.</summary>
    public static IReadOnlyList<PlaylistTarget> ParseAddToPlaylist(JsonElement root)
    {
        var list = new List<PlaylistTarget>();
        foreach (var r in root.FindAll("playlistAddToOptionRenderer"))
        {
            var id = r.P("playlistId").Str();
            var title = r.P("title").Text();
            if (id is null || title is null) continue;
            list.Add(new PlaylistTarget(id, title, r.P("shortBylineText").Text(), r.P("thumbnailRenderer").Thumbs()));
        }
        return list;
    }

    /// <summary>Antwort von browse/edit_playlist: Erfolg, Duplikat (Hinweis des Webs) oder Fehler.</summary>
    public static PlaylistEditResult ParsePlaylistEdit(JsonElement root)
    {
        var added = root.FindAll("playlistEditVideoAddedResultData")
            .Select(d => d.P("setVideoId").Str()).OfType<string>().ToList();
        var newHeader = root.P("newHeader") is { } h ? ParseHeader(h) : null;
        if (root.P("status").Str() == "STATUS_SUCCEEDED")
            return new PlaylistEditResult(PlaylistEditStatus.Succeeded, null, added, newHeader);

        // Der Hinweis samt „Trotzdem hinzufügen“ steht in einem Toast; dessen Knopf schickt DEDUPE_OPTION_SKIP
        var toast = root.FindFirst("notificationActionRenderer");
        var message = toast.P("responseText").Text();
        var duplicate = toast.FindFirst("playlistEditEndpoint").FindAll("dedupeOption")
            .Any(o => o.ValueKind == JsonValueKind.String && o.GetString() == "DEDUPE_OPTION_SKIP");
        return new PlaylistEditResult(duplicate ? PlaylistEditStatus.Duplicate : PlaylistEditStatus.Failed, message);
    }

    /// <summary>Antwort von playlist/create: neue Playlist-ID und die fertige Kachel.</summary>
    public static CreatedPlaylist? ParseCreatedPlaylist(JsonElement root)
    {
        if (root.P("playlistId").Str() is not { } id) return null;
        var tile = root.FindFirst("createdPlaylist").FindFirst("musicTwoRowItemRenderer") is { } r ? ParseTile(r) : null;
        return new CreatedPlaylist(id, tile);
    }
}
