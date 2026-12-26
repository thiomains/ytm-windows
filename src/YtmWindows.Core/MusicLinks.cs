using System.Text.RegularExpressions;

namespace YtmWindows.Core;

/// <summary>Target of a pasted address (<see cref="MusicLinks.Parse"/>).</summary>
public abstract record MusicLink;

/// <summary>A song (watch?v=…).</summary>
public sealed record SongLink(string VideoId) : MusicLink;

/// <summary>A page: album (MPRE…), playlist (VL…) or artist (UC…).</summary>
public sealed record PageLink(string BrowseId) : MusicLink;

/// <summary>A mix without a page of its own (playlist?list=RD…).</summary>
public sealed record MixLink(string PlaylistId) : MusicLink;

/// <summary>Addresses on music.youtube.com as "Share" gives them (2G).</summary>
public static partial class MusicLinks
{
    private const string Base = "https://music.youtube.com/";

    public static string ForTrack(string videoId) => $"{Base}watch?v={videoId}";

    /// <summary>
    /// Album, playlist or artist. <paramref name="playlistId"/> is the playlist of an album (OLAK5uy_…),
    /// which the web prefers for sharing.
    /// </summary>
    public static string ForPage(string browseId, string? playlistId = null)
    {
        if (browseId.StartsWith("MPLA")) return $"{Base}channel/{browseId[4..]}";
        if (browseId.StartsWith("UC")) return $"{Base}channel/{browseId}";
        if (playlistId is not null) return $"{Base}playlist?list={playlistId}";
        return browseId.StartsWith("VL") ? $"{Base}playlist?list={browseId[2..]}" : $"{Base}browse/{browseId}";
    }

    /// <summary>
    /// Target of a pasted music.youtube.com address (also without "https://"); null for everything else,
    /// so for ordinary search terms. Extras such as si= or the list after watch?v= do not count.
    /// </summary>
    public static MusicLink? Parse(string? text)
    {
        var s = text?.Trim() ?? "";
        if (s.StartsWith("music.youtube.com/", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
        if (s.Any(char.IsWhiteSpace) || !Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("https" or "http") || uri.Host != "music.youtube.com") return null;

        var path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var query = uri.Query.TrimStart('?').Split('&')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0])
            .ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
        string? Id(string? value) => value is not null && IdChars().IsMatch(value) ? value : null;

        switch (path)
        {
            case ["watch"]:
                return Id(query.GetValueOrDefault("v")) is { } video ? new SongLink(video) : null;
            case ["playlist"]:
                if (Id(query.GetValueOrDefault("list")) is not { } list) return null;
                // RD… are mixes; only the editorial playlists (RDCLAK…) have a page
                return list.StartsWith("RD") && !list.StartsWith("RDCLAK") ? new MixLink(list) : new PageLink("VL" + list);
            case ["channel", var channel]:
                return Id(channel) is { } c ? new PageLink(c) : null;
            case ["browse", var browse]:
                return Id(browse) is { } b
                       && (b.StartsWith("MPRE") || b.StartsWith("VL") || b.StartsWith("UC") || b.StartsWith("MPLA"))
                    ? new PageLink(b)
                    : null;
            default:
                return null;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex IdChars();
}
