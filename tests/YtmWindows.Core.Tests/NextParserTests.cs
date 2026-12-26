using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

public class NextParserTests
{
    private static UpNext Parse(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    [Fact]
    public void Mix_for_song_tracks_like_status_and_tab_ids()
    {
        var next = Parse("next.json");

        Assert.Equal("RDAMVMvid00000016", next.PlaylistId);
        Assert.Equal(0, next.SelectedIndex);
        Assert.Equal(5, next.Tracks.Count);

        // Only the song version, not the video version (counterpart) of the wrapper
        Assert.Equal(["vid00000016", "vid00000017", "vid00000019", "vid00000021", "vid00000022"], next.Tracks.Select(t => t.VideoId));
        var first = next.Tracks[0];
        Assert.Equal("Beispiel 78", first.Title);
        Assert.Equal("Beispiel 79", first.ArtistsText);
        Assert.NotNull(first.Artists[0].BrowseId);
        Assert.Equal("Beispiel 80", first.Album?.Name);
        Assert.StartsWith("MPRE", first.Album?.BrowseId);
        Assert.Equal(TimeSpan.FromSeconds(257), first.Duration);
        Assert.NotEmpty(first.Thumbnails);

        Assert.Equal(LikeStatus.Indifferent, next.CurrentLike);
        Assert.Equal("MPLYt_x000002", next.LyricsBrowseId);
        Assert.Equal("MPTRt_x000003", next.RelatedBrowseId);
        Assert.Equal(new ContinuationToken("CONT_7", false), next.Continuation);
    }

    [Fact]
    public void Mix_has_queue_chips()
    {
        var chips = Parse("next.json").Chips!;

        Assert.Equal("Alle", chips[0].Title);
        Assert.True(chips[0].IsSelected);
        Assert.Single(chips, c => c.IsSelected);
        Assert.Contains(chips, c => c.Title == "Neu entdecken");
        Assert.Equal(new QueueChip("Beliebt", "RDATpYvvid00000016", "PARAMS_33"), chips.Single(c => c.Title == "Beliebt"));
        Assert.Empty(Parse("next_continuation.json").Chips!);
    }

    [Fact]
    public void Continuation_reads_panel_continuation()
    {
        var next = Parse("next_continuation.json");
        Assert.Equal("RDAMVMALsvdSA9tOU", next.PlaylistId);
        Assert.Equal(["Beispiel 96", "Beispiel 102", "Beispiel 107"], next.Tracks.Select(t => t.Title));
        Assert.Equal(-1, next.SelectedIndex);
        Assert.Null(next.CurrentLike);
        Assert.Null(next.LyricsBrowseId);
        Assert.Equal(new ContinuationToken("CONT_8", false), next.Continuation);
    }

    [Fact]
    public void Plain_renderer_without_links_and_unplayable()
    {
        using var doc = JsonDocument.Parse("""
            {"contents":{"playlistPanelRenderer":{"playlistId":"PLx","contents":[
              {"playlistPanelVideoRenderer":{"videoId":"v1","title":{"runs":[{"text":"Ein Video"}]},
                "longBylineText":{"runs":[{"text":"Kanal"},{"text":" • "},{"text":"1 Mio. Aufrufe"}]},
                "shortBylineText":{"runs":[{"text":"Kanal"}]},"lengthText":{"runs":[{"text":"1:02:03"}]},
                "unplayableText":{"runs":[{"text":"Nicht verfügbar"}]}}}
            ]}},
             "playerOverlays":{"playerOverlayRenderer":{"actions":[{"likeButtonRenderer":{"likeStatus":"LIKE"}}]}}}
            """);
        var next = MusicParser.ParseUpNext(doc.RootElement);
        var t = Assert.Single(next.Tracks);
        Assert.Equal("Kanal", t.ArtistsText);
        Assert.Equal(new TimeSpan(1, 2, 3), t.Duration);
        Assert.False(t.IsAvailable);
        Assert.Equal(LikeStatus.Like, next.CurrentLike);
        Assert.Null(next.Continuation);
    }

    [Fact]
    public async Task GetUpNext_uses_song_mix_when_no_playlist_given()
    {
        var handler = new InnerTubeClientTests.CapturingHandler();
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler),
            new SessionService(new InnerTubeClientTests.NullStore())));

        await api.GetUpNextAsync("abc123");
        await api.GetUpNextAsync("abc123", "PLfoo", "wAEB");
        await api.GetUpNextContinuationAsync("RDAMVMabc123", new ContinuationToken("TOK", false));

        var (url, body) = handler.Requests[0];
        Assert.EndsWith("/youtubei/v1/next?prettyPrint=false", url);
        Assert.Equal("abc123", body.GetProperty("videoId").GetString());
        Assert.Equal("RDAMVMabc123", body.GetProperty("playlistId").GetString());
        Assert.True(body.GetProperty("isAudioOnly").GetBoolean());
        Assert.False(body.TryGetProperty("params", out _));

        Assert.Equal("PLfoo", handler.Requests[1].Body.GetProperty("playlistId").GetString());
        Assert.Equal("wAEB", handler.Requests[1].Body.GetProperty("params").GetString());

        var cont = handler.Requests[2].Body;
        Assert.Equal("TOK", cont.GetProperty("continuation").GetString());
        Assert.Equal("RDAMVMabc123", cont.GetProperty("playlistId").GetString());
        Assert.False(cont.TryGetProperty("videoId", out _));
    }
}
