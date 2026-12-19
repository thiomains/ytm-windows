using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>Künstler- und Profilseiten (browse UC…): Kopf und Regale.</summary>
public static partial class MusicParser
{
    public static ArtistDetails ParseArtist(JsonElement root)
    {
        var shelves = ParseShelfPage(root).Shelves;
        // Das einzige Listen-Regal der Seite ist „Top-Songs“, alles andere sind Karussells
        var songs = shelves.FirstOrDefault(s => s.Layout == ShelfLayout.List);
        return new ArtistDetails(ParseArtistHeader(root.P("header")), songs,
            songs is null ? shelves : shelves.Where(s => s != songs).ToList());
    }

    private static ArtistHeader? ParseArtistHeader(JsonElement? wrapper)
    {
        var h = FirstChild(wrapper);
        var name = h.P("title").Text();
        if (h is null || name is null) return null;

        var button = h.P("subscriptionButton").P("subscribeButtonRenderer");
        ArtistSubscription? subscription = null;
        if (button.P("channelId").Str() is { } channel)
        {
            var endpoint = button.P("serviceEndpoints").Arr()
                .Select(e => e.P("subscribeEndpoint")).FirstOrDefault(e => e is not null);
            subscription = new ArtistSubscription(channel,
                button.P("subscribed") is { ValueKind: JsonValueKind.True }, endpoint.P("params").Str());
        }

        return new ArtistHeader(
            name,
            h.P("description").Text(),
            h.P("monthlyListenerCount").Text(),
            button.P("subscriberCountText").Text(),
            h.P("thumbnail").Thumbs(),
            h.P("foregroundThumbnail").Thumbs(),
            subscription,
            MixFrom(h.P("playButton").P("buttonRenderer").P("navigationEndpoint")),
            MixFrom(h.P("startRadioButton").P("buttonRenderer").P("navigationEndpoint")));
    }
}
