using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Tests;

/// <summary>Start page through <see cref="YouTubeMusicApi.GetHomeAsync"/> (2D.1).</summary>
public class HomeTests
{
    private static (YouTubeMusicApi Api, InnerTubeClientTests.CapturingHandler Handler) Api(string? fixture, string? inline = null)
    {
        var json = fixture is null
            ? System.Text.RegularExpressions.Regex.Replace(inline!, "%ROW:(\\w+)%", m => Row(m.Groups[1].Value))
            : File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        var handler = new InnerTubeClientTests.CapturingHandler(json);
        var client = new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore()));
        return (new YouTubeMusicApi(client), handler);
    }

    private static string Row(string videoId) =>
        "{\"musicResponsiveListItemRenderer\":{\"playlistItemData\":{\"videoId\":\"" + videoId + "\"}," +
        "\"flexColumns\":[{\"musicResponsiveListItemFlexColumnRenderer\":{\"text\":{\"runs\":[{\"text\":\"Titel " +
        videoId + "\"}]}}}]}}";

    [Fact]
    public async Task Home_browses_feed_without_params()
    {
        var (api, handler) = Api("home.json");

        var page = await api.GetHomeAsync();

        var (url, body) = Assert.Single(handler.Requests);
        Assert.EndsWith("/youtubei/v1/browse?prettyPrint=false", url);
        Assert.Equal("FEmusic_home", body.GetProperty("browseId").GetString());
        Assert.False(body.TryGetProperty("params", out _));
        Assert.Equal(11, page.Chips.Count);
        Assert.Equal(ShelfLayout.QuickPicks, page.Shelves[0].Layout);
        Assert.Equal(new ContinuationToken("CONT_1", true), page.Continuation);
    }

    [Fact]
    public async Task Chip_sends_its_params()
    {
        var (api, handler) = Api("home_chip.json");

        var page = await api.GetHomeAsync("ggMPOg1uX1");

        var body = Assert.Single(handler.Requests).Body;
        Assert.Equal("FEmusic_home", body.GetProperty("browseId").GetString());
        Assert.Equal("ggMPOg1uX1", body.GetProperty("params").GetString());
        Assert.Equal("Entspannung", page.Chips.Single(c => c.IsSelected).Title);
        Assert.Equal(new ContinuationToken("CONT_3", true), page.Continuation);
    }

    [Fact]
    public async Task History_lists_all_groups_one_after_another()
    {
        // Structure like FEmusic_history: one musicShelfRenderer per period, no header
        var (api, handler) = Api(null, """
            {"contents":{"singleColumnBrowseResultsRenderer":{"tabs":[{"tabRenderer":{"content":{"sectionListRenderer":{"contents":[
              {"musicShelfRenderer":{"title":{"runs":[{"text":"Heute"}]},"contents":[%ROW:aaaaaaaaaa1%]}},
              {"musicShelfRenderer":{"title":{"runs":[{"text":"Gestern"}]},"contents":[%ROW:bbbbbbbbbb2%,%ROW:cccccccccc3%]}}
            ]}}}}]}}}
            """);

        var page = await api.GetTrackListAsync("FEmusic_history");

        Assert.Equal("FEmusic_history", Assert.Single(handler.Requests).Body.GetProperty("browseId").GetString());
        Assert.Null(page.Header);
        Assert.Equal(["aaaaaaaaaa1", "bbbbbbbbbb2", "cccccccccc3"], page.Tracks.Items.Select(t => t.VideoId));
        Assert.Null(page.Tracks.Continuation);
    }

    [Fact]
    public async Task Continuation_uses_legacy_token_and_ignores_chip()
    {
        var (api, handler) = Api("home_continuation.json");

        var page = await api.GetHomeAsync("ggMPOg1uX1", new ContinuationToken("CONT_1", true));

        var (url, body) = Assert.Single(handler.Requests);
        Assert.Contains("/youtubei/v1/browse?prettyPrint=false&ctoken=CONT_1&continuation=CONT_1", url);
        Assert.False(body.TryGetProperty("browseId", out _));
        Assert.Empty(page.Chips);
        Assert.Equal(["Empfohlene Mixe", "Vergessene Favoriten"], page.Shelves.Select(s => s.Title));
        Assert.Equal(new ContinuationToken("CONT_2", true), page.Continuation);
    }
}
