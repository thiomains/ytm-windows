using System.Globalization;
using System.Text.Json.Nodes;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Discord;

/// <summary>What Discord shows on the profile: "Listening to …" with song, artist, album, cover and a time bar.</summary>
public sealed record PresenceActivity
{
    // Checked against Discord (2026-12): it rejects the whole activity when one text is too short or too long.
    // It counts UTF-16 units, as .NET does.
    private const int MinText = 2;
    private const int MaxText = 128;
    private const int MaxImageUrl = 300;
    private const int MaxButtonLabel = 32;
    private const int CoverSize = 512;

    public required string Title { get; init; }
    public string? Artists { get; init; }
    public string? Album { get; init; }
    /// <summary>Public https address of the cover; Discord loads it itself. Null shows the icon of the Discord app.</summary>
    public string? CoverUrl { get; init; }
    public required string Link { get; init; }
    public string? ButtonLabel { get; init; }
    public required DateTimeOffset Start { get; init; }
    /// <summary>Null when the length is unknown: Discord then counts up instead of drawing a bar.</summary>
    public DateTimeOffset? End { get; init; }

    public static PresenceActivity For(Track track, DateTimeOffset start, TimeSpan duration, string? buttonLabel)
    {
        var cover = Thumbnails.Best(track.Thumbnails, CoverSize);
        return new PresenceActivity
        {
            Title = Fit(track.Title) ?? "–\u200B",
            Artists = Fit(track.ArtistsText),
            Album = Fit(track.Album?.Name),
            CoverUrl = cover is { Length: <= MaxImageUrl } && cover.StartsWith("https://", StringComparison.Ordinal) ? cover : null,
            Link = MusicLinks.ForTrack(track.VideoId),
            ButtonLabel = buttonLabel is null ? null : Cut(buttonLabel, MaxButtonLabel),
            Start = start,
            End = duration > TimeSpan.Zero ? start + duration : null,
        };
    }

    /// <summary>The <c>activity</c> object of Discord's SET_ACTIVITY command.</summary>
    public JsonObject ToJson()
    {
        var timestamps = new JsonObject { ["start"] = Start.ToUnixTimeMilliseconds() };
        if (End is { } end) timestamps["end"] = end.ToUnixTimeMilliseconds();

        var json = new JsonObject
        {
            ["type"] = 2, // listening
            // Member list: "Listening to <artist>" (1 = state), or the title (2 = details) when there is no artist
            ["status_display_type"] = Artists is null ? 2 : 1,
            ["details"] = Title,
            ["details_url"] = Link,
            ["timestamps"] = timestamps,
        };
        if (Artists is not null) json["state"] = Artists;

        var assets = new JsonObject();
        if (CoverUrl is not null)
        {
            assets["large_image"] = CoverUrl;
            assets["large_url"] = Link;
        }
        if (Album is not null) assets["large_text"] = Album;
        if (assets.Count > 0) json["assets"] = assets;

        if (ButtonLabel is not null)
            json["buttons"] = new JsonArray(new JsonObject { ["label"] = ButtonLabel, ["url"] = Link });
        return json;
    }

    /// <summary>Text within Discord's limits; null when there is nothing to show.</summary>
    private static string? Fit(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        // One-letter titles exist; an invisible character makes them long enough
        return text.Length < MinText ? text + "\u200B" : Cut(text, MaxText);
    }

    /// <summary>Shortens without splitting an emoji or an accented letter.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        var length = 0;
        while (length < text.Length)
        {
            var next = StringInfo.GetNextTextElementLength(text, length);
            if (length + next > max - 1) break;
            length += next;
        }
        return text[..length].TrimEnd() + "…";
    }
}
