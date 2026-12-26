using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>Own playlists (3B): edit header, "Add to playlist" dialog, responses to changes.</summary>
public static partial class MusicParser
{
    // Only own playlists have the edit header; "Liked songs" (LM) and lists of others do not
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

    /// <summary>Playlists from the "Add to playlist" dialog (playlist/get_add_to_playlist), in the order of the web.</summary>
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

    /// <summary>Response of browse/edit_playlist: success, duplicate (message from the web) or error.</summary>
    public static PlaylistEditResult ParsePlaylistEdit(JsonElement root)
    {
        var added = root.FindAll("playlistEditVideoAddedResultData")
            .Select(d => d.P("setVideoId").Str()).OfType<string>().ToList();
        var newHeader = root.P("newHeader") is { } h ? ParseHeader(h) : null;
        if (root.P("status").Str() == "STATUS_SUCCEEDED")
            return new PlaylistEditResult(PlaylistEditStatus.Succeeded, null, added, newHeader);

        // The message and "Add anyway" are in a toast; its button sends DEDUPE_OPTION_SKIP
        var toast = root.FindFirst("notificationActionRenderer");
        var message = toast.P("responseText").Text();
        var duplicate = toast.FindFirst("playlistEditEndpoint").FindAll("dedupeOption")
            .Any(o => o.ValueKind == JsonValueKind.String && o.GetString() == "DEDUPE_OPTION_SKIP");
        return new PlaylistEditResult(duplicate ? PlaylistEditStatus.Duplicate : PlaylistEditStatus.Failed, message);
    }

    /// <summary>Response of playlist/create: new playlist ID and the finished tile.</summary>
    public static CreatedPlaylist? ParseCreatedPlaylist(JsonElement root)
    {
        if (root.P("playlistId").Str() is not { } id) return null;
        var tile = root.FindFirst("createdPlaylist").FindFirst("musicTwoRowItemRenderer") is { } r ? ParseTile(r) : null;
        return new CreatedPlaylist(id, tile);
    }
}
