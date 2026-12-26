using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;
using YtmWindows.Core.Playback;
using static YtmWindows.Core.Tests.PlayQueueTests;

namespace YtmWindows.Core.Tests;

/// <summary>"Start mix" for song, album, playlist and artist (2C.4).</summary>
public class MixTests
{
    private static JsonElement Fixture(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Mix_ids_for_song_and_playlist()
    {
        Assert.Equal("RDAMVMabc", MixIds.ForSong("abc"));
        Assert.Equal("RDAMPLPLx", MixIds.ForPlaylist("VLPLx"));
        Assert.Equal("RDAMPLOLAK5uy_a", MixIds.ForPlaylist("OLAK5uy_a"));
        Assert.Equal("RDAMPLLM", MixIds.ForPlaylist("VLLM"));
    }

    [Fact]
    public void Artist_mix_comes_from_radio_button_not_shuffle()
    {
        var mix = MusicParser.ParseMixEndpoint(Fixture("artist.json"));
        Assert.Equal(new MixEndpoint("RDEMuf6htoZivPnz-ZIwGU0dDA", "NlrW3lqj3kI", "wAEB"), mix);
    }

    [Fact]
    public void Album_mix_comes_from_header_menu_not_from_other_albums()
    {
        var mix = MusicParser.ParseMixEndpoint(Fixture("album_header.json"));
        Assert.Equal(new MixEndpoint("RDAMPLOLAK5uy_l3yCl4IOFKJ4vpj2jl6_gL3gZQOJPVP3w", null, "wAEB"), mix);
    }

    [Fact]
    public void Album_without_menu_derives_mix_from_play_button()
    {
        var root = JsonDocument.Parse("""
            {"contents":{"musicResponsiveHeaderRenderer":{"buttons":[{"musicPlayButtonRenderer":{
              "playNavigationEndpoint":{"watchEndpoint":{"videoId":"v1","playlistId":"OLAK5uy_x"}}}}]}}}
            """).RootElement;
        Assert.Equal(new MixEndpoint("RDAMPLOLAK5uy_x", null, "wAEB"), MusicParser.ParseMixEndpoint(root));
        Assert.Null(MusicParser.ParseMixEndpoint(JsonDocument.Parse("{}").RootElement));
    }

    private static (YouTubeMusicApi Api, InnerTubeClientTests.CapturingHandler Handler) Api(string response = "{}")
    {
        var handler = new InnerTubeClientTests.CapturingHandler(response);
        return (new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore()))), handler);
    }

    [Fact]
    public async Task Playlist_and_album_with_known_playlist_need_no_request()
    {
        var (api, handler) = Api();
        Assert.Equal(new MixEndpoint("RDAMPLPLabc", null, "wAEB"), await api.GetMixAsync("VLPLabc"));
        Assert.Equal(new MixEndpoint("RDAMPLOLAK5uy_a", null, "wAEB"), await api.GetMixAsync("MPREb_x", "OLAK5uy_a"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Library_artist_loads_artist_page_for_its_mix()
    {
        var (api, handler) = Api(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "artist.json")));
        // The play playlist of an artist tile (shuffled mix) is not a mix
        var mix = await api.GetMixAsync("MPLAUCIaFw5VBEK8qaW6nRpx_qnw", "RDAOuf6htoZivPnz-ZIwGU0dDA");

        Assert.Equal("RDEMuf6htoZivPnz-ZIwGU0dDA", mix?.PlaylistId);
        var (_, body) = Assert.Single(handler.Requests);
        Assert.Equal("UCIaFw5VBEK8qaW6nRpx_qnw", body.GetProperty("browseId").GetString());
    }

    [Fact]
    public async Task Album_without_playlist_loads_album_page()
    {
        var (api, handler) = Api(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "album_header.json")));
        var mix = await api.GetMixAsync("MPREb_U4m9ZEeYxdi");
        Assert.Equal("RDAMPLOLAK5uy_l3yCl4IOFKJ4vpj2jl6_gL3gZQOJPVP3w", mix?.PlaylistId);
        Assert.Equal("MPREb_U4m9ZEeYxdi", Assert.Single(handler.Requests).Body.GetProperty("browseId").GetString());
    }

    [Fact]
    public async Task Starting_a_mix_replaces_queue_and_continues_it()
    {
        var (feeder, queue, likes, handler) = QueueFeederTests.Create();
        queue.Start([T("old1"), T("old2")], shuffle: true);
        var source = MixSource.From(new MixEndpoint("RDEMxyz", "vid00000016", "wAEB"));

        Assert.True(await feeder.StartAsync(source));

        Assert.False(queue.IsShuffle);
        Assert.Equal("vid00000016", queue.Current!.VideoId);
        Assert.Equal(5, queue.Entries.Count);
        Assert.Equal(LikeStatus.Indifferent, likes.Get("vid00000016"));
        var body = Assert.Single(handler.Requests);
        Assert.Equal("RDEMxyz", body.GetProperty("playlistId").GetString());
        Assert.Equal("wAEB", body.GetProperty("params").GetString());

        // goes on with the continuation of the mix, not with autoplay
        queue.MoveNext();
        queue.MoveNext();
        Assert.True(await feeder.FillAsync());
        Assert.Equal("CONT_7", handler.Requests[^1].GetProperty("continuation").GetString());
        Assert.Equal(0, queue.AutoplayCount);
    }

    [Fact]
    public async Task Play_all_of_song_grid_sends_list_params_without_playlist()
    {
        var (feeder, queue, _, handler) = QueueFeederTests.Create();
        // "Play all" on the shelf "Song-Mixe": only videoId + params with the songs of the shelf
        var more = new MoreLink("Alle abspielen", null, "KgtKWG15", "vid00000016");
        Assert.Equal(new MixEndpoint(null, "vid00000016", "KgtKWG15"), more.PlayEndpoint);

        Assert.True(await feeder.StartAsync(MixSource.From(more.PlayEndpoint!)));

        Assert.Equal("vid00000016", queue.Current!.VideoId);
        var body = Assert.Single(handler.Requests);
        Assert.False(body.TryGetProperty("playlistId", out _));
        Assert.Equal("vid00000016", body.GetProperty("videoId").GetString());
        Assert.Equal("KgtKWG15", body.GetProperty("params").GetString());

        // The continuation goes through the playlist that the response names
        queue.MoveNext();
        queue.MoveNext();
        Assert.True(await feeder.FillAsync());
        Assert.Equal("RDAMVMvid00000016", handler.Requests[^1].GetProperty("playlistId").GetString());
    }

    [Fact]
    public void More_link_to_a_page_has_no_play_endpoint()
    {
        Assert.Null(new MoreLink("Mehr", "FEmusic_mixed_for_you", "ggMEgAKCBA%3D%3D").PlayEndpoint);
        Assert.Equal(new MixEndpoint("RDCLAK5uy_x", "v1", "wAEB"),
            new MoreLink("Alle abspielen", null, "wAEB", "v1", "RDCLAK5uy_x").PlayEndpoint);
    }

    [Fact]
    public async Task Mix_started_meanwhile_wins_over_slower_one()
    {
        var (feeder, queue, _, handler) = QueueFeederTests.Create();
        handler.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = feeder.StartAsync(MixSource.From(new MixEndpoint("RDAMPLa")));
        feeder.Reset();
        queue.Start([T("own")]);
        handler.Gate.SetResult();

        Assert.False(await slow);
        Assert.Equal("own", queue.Current!.VideoId);
    }
}
