using System.Net;
using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Künstler-, Profil- und „Mehr“-Seiten gegen echte (gekürzte) Antworten.</summary>
public class ArtistTests
{
    private static JsonDocument Fixture(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    private static ArtistDetails Artist(string name)
    {
        using var doc = Fixture(name);
        return MusicParser.ParseArtist(doc.RootElement);
    }

    [Fact]
    public void Header_with_description_listeners_subscription_and_mixes()
    {
        var header = Artist("artist.json").Header!;

        Assert.Equal("Coldplay", header.Name);
        Assert.StartsWith("Coldplay ist eine britische", header.Description);
        Assert.Contains("Zuschauer/Monat", header.MonthlyListeners);
        Assert.Equal("28,7\u00a0Mio.", header.Subscribers);
        Assert.NotEmpty(header.Banner);
        Assert.Equal(new ArtistSubscription("UCDPM_n1atn2ijUwHd0NNRQw", false, "EgIIGxgA"), header.Subscription);
        Assert.Equal("RDAOuf6htoZivPnz-ZIwGU0dDA", header.Shuffle!.PlaylistId);
        Assert.Equal("KWuyx6yZ21U", header.Shuffle.VideoId);
        Assert.Equal("RDEMuf6htoZivPnz-ZIwGU0dDA", header.Mix!.PlaylistId);
    }

    [Fact]
    public void Top_songs_with_link_to_all_songs_and_shelves_below()
    {
        var artist = Artist("artist.json");

        var songs = artist.TopSongs!;
        Assert.Equal("Top-Songs", songs.Title);
        Assert.All(songs.Items, i => Assert.IsType<SongItem>(i));
        Assert.StartsWith("VLOLAK5uy_", songs.More!.BrowseId);
        Assert.NotNull(songs.More.Params);
        // Bewertung aus dem Menü der Zeile
        Assert.All(songs.Items, i => Assert.NotNull(((SongItem)i).Track.Like));

        var titles = artist.Shelves.Select(s => s.Title).ToList();
        Assert.Contains("Alben", titles);
        Assert.Contains("Liveauftritte", titles);
        Assert.DoesNotContain("Top-Songs", titles);
        var albums = artist.Shelves.First(s => s.Title == "Alben");
        Assert.StartsWith("MPAD", albums.More!.BrowseId);
        Assert.False(albums.More.IsPlay);
    }

    [Fact]
    public void Profile_has_header_without_banner_and_playlists()
    {
        var profile = Artist("profile.json");

        Assert.Equal("Profil 1", profile.Header!.Name);
        Assert.Empty(profile.Header.Banner);
        Assert.NotEmpty(profile.Header.Avatar);
        Assert.False(profile.Header.Subscription!.IsSubscribed);
        Assert.Null(profile.Header.Shuffle);
        Assert.Null(profile.Header.Mix);
        Assert.Null(profile.TopSongs);
        var playlists = Assert.Single(profile.Shelves);
        Assert.All(playlists.Items, i => Assert.IsType<TileItem>(i));
    }

    [Fact]
    public void More_page_of_albums_is_a_grid_with_page_title()
    {
        using var doc = Fixture("artist_albums.json");
        var page = MusicParser.ParseShelfPage(doc.RootElement);

        Assert.Equal("Coldplay", page.Title);
        var grid = Assert.Single(page.Shelves);
        Assert.Equal(ShelfLayout.Grid, grid.Layout);
        Assert.NotEmpty(grid.Items);
        Assert.All(grid.Items, i => Assert.Equal(LibraryItemKind.Album, ((TileItem)i).Item.Kind));
    }

    [Theory]
    [InlineData("UCabc", null, "https://music.youtube.com/channel/UCabc")]
    [InlineData("MPLAUCabc", null, "https://music.youtube.com/channel/UCabc")]
    [InlineData("VLPLxyz", null, "https://music.youtube.com/playlist?list=PLxyz")]
    [InlineData("MPREb_abc", "OLAK5uy_1", "https://music.youtube.com/playlist?list=OLAK5uy_1")]
    [InlineData("MPREb_abc", null, "https://music.youtube.com/browse/MPREb_abc")]
    public void Share_links(string browseId, string? playlistId, string expected) =>
        Assert.Equal(expected, MusicLinks.ForPage(browseId, playlistId));

    private sealed class Pages(params string[] fixtures) : HttpMessageHandler
    {
        private int _next;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures",
                    fixtures[Math.Min(_next++, fixtures.Length - 1)]))),
            });
    }

    [Fact]
    public async Task All_tracks_follow_the_continuations()
    {
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(new Pages("playlist.json", "playlist_continuation.json")),
            new SessionService(new InnerTubeClientTests.NullStore())));
        using var doc = Fixture("playlist.json");
        var first = MusicParser.ParseTrackListPage(doc.RootElement).Tracks;

        // Die Fortsetzung der Fixture hat selbst wieder ein Token (dasselbe): die Schleife muss enden
        var all = await api.GetAllTracksAsync("VLPL1");

        Assert.NotNull(first.Continuation);
        Assert.True(all.Count > first.Items.Count);
    }

    [Fact]
    public void Album_header_knows_whether_it_is_saved()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "album_save.json"));
        using var unsaved = JsonDocument.Parse(json);
        using var saved = JsonDocument.Parse(json.Replace("\"isToggled\": false", "\"isToggled\": true"));

        var header = MusicParser.ParseTrackListPage(unsaved.RootElement).Header!;

        Assert.StartsWith("OLAK5uy_", header.Save!.PlaylistId);
        Assert.False(header.Save.IsSaved);
        Assert.True(MusicParser.ParseTrackListPage(saved.RootElement).Header!.Save!.IsSaved);
    }

    [Theory]
    [InlineData("https://music.youtube.com/watch?v=abc_DEF-123&si=xyz", typeof(SongLink), "abc_DEF-123")]
    [InlineData("https://music.youtube.com/watch?v=abc&list=RDAMVMabc", typeof(SongLink), "abc")]
    [InlineData(" music.youtube.com/playlist?list=PL123&si=x ", typeof(PageLink), "VLPL123")]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_1", typeof(PageLink), "VLOLAK5uy_1")]
    [InlineData("https://music.youtube.com/playlist?list=RDCLAK5uy_1", typeof(PageLink), "VLRDCLAK5uy_1")]
    [InlineData("https://music.youtube.com/playlist?list=RDTMAK5uy_1", typeof(MixLink), "RDTMAK5uy_1")]
    [InlineData("https://music.youtube.com/channel/UC123", typeof(PageLink), "UC123")]
    [InlineData("https://music.youtube.com/browse/MPREb_1", typeof(PageLink), "MPREb_1")]
    public void Pasted_links_are_recognised(string text, Type kind, string id)
    {
        var link = MusicLinks.Parse(text);

        Assert.IsType(kind, link);
        Assert.Equal(id, link switch { SongLink s => s.VideoId, PageLink p => p.BrowseId, MixLink x => x.PlaylistId, _ => null });
    }

    [Theory]
    [InlineData("coldplay")]
    [InlineData("music.youtube.com")]
    [InlineData("https://music.youtube.com/library/playlists")]
    [InlineData("https://music.youtube.com/watch?v=")]
    [InlineData("https://music.youtube.com/browse/FEmusic_home")]
    [InlineData("https://www.example.com/watch?v=abc")]
    [InlineData("https://music.youtube.com/watch?v=abc und mehr")]
    public void Other_input_stays_a_search(string text) => Assert.Null(MusicLinks.Parse(text));

    [Fact]
    public async Task Album_playlist_links_lead_to_the_album_page()
    {
        var handler = new Recorder(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "album_playlist.json")));
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));

        Assert.StartsWith("MPRE", await api.ResolvePageAsync("VLOLAK5uy_1"));
        Assert.Equal("VLPL123", await api.ResolvePageAsync("VLPL123"));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Save_and_remove_target_the_playlist()
    {
        var handler = new Recorder();
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));

        await api.SetSavedAsync("OLAK5uy_1", true);
        await api.SetSavedAsync("OLAK5uy_1", false);

        Assert.EndsWith("/like/like", handler.Requests[0].Path);
        Assert.EndsWith("/like/removelike", handler.Requests[1].Path);
        Assert.Equal("OLAK5uy_1", handler.Requests[0].Body.GetProperty("target").GetProperty("playlistId").GetString());
    }

    private sealed class Recorder(string answer = "{}") : HttpMessageHandler
    {
        public List<(string Path, JsonElement Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
            Requests.Add((request.RequestUri!.AbsolutePath, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) };
        }
    }

    [Fact]
    public async Task Subscribe_sends_params_unsubscribe_does_not()
    {
        var handler = new Recorder();
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));
        var subscription = new ArtistSubscription("UCabc", false, "EgIIGxgA");

        await api.SetSubscriptionAsync(subscription, true);
        await api.SetSubscriptionAsync(subscription, false);

        Assert.EndsWith("/subscription/subscribe", handler.Requests[0].Path);
        Assert.Equal("UCabc", handler.Requests[0].Body.GetProperty("channelIds")[0].GetString());
        Assert.Equal("EgIIGxgA", handler.Requests[0].Body.GetProperty("params").GetString());
        Assert.EndsWith("/subscription/unsubscribe", handler.Requests[1].Path);
        Assert.False(handler.Requests[1].Body.TryGetProperty("params", out _));
    }
}
