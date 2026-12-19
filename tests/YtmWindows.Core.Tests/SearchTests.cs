using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Suche über <see cref="YouTubeMusicApi.SearchAsync"/> gegen echte (gekürzte) Antworten (2E.1).</summary>
public class SearchTests
{
    private static (YouTubeMusicApi Api, InnerTubeClientTests.CapturingHandler Handler) Api(string fixture)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        var handler = new InnerTubeClientTests.CapturingHandler(json);
        var client = new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore()));
        return (new YouTubeMusicApi(client), handler);
    }

    [Fact]
    public async Task Search_all_sends_query_without_params_and_reads_artist_card()
    {
        var (api, handler) = Api("search_corrected.json");

        var page = await api.SearchAsync("coldpaly");

        var (url, body) = Assert.Single(handler.Requests);
        Assert.EndsWith("/youtubei/v1/search?prettyPrint=false", url);
        Assert.Equal("coldpaly", body.GetProperty("query").GetString());
        Assert.False(body.TryGetProperty("params", out _));

        // Künstler-Karte: rundes Bild, Zufallsmix + Mix, drei Top-Songs mit dem Künstler der Karte
        var top = Assert.IsType<TopResult>(page.Top);
        Assert.Equal("Coldplay", top.Title);
        Assert.Equal("Künstler • 498\u00a0Mio.\u00a0Zuschauer/Monat", top.Subtitle);
        Assert.True(top.IsArtist);
        var artist = Assert.IsType<TileItem>(top.Target);
        Assert.Equal("UCIaFw5VBEK8qaW6nRpx_qnw", artist.Item.BrowseId);
        Assert.Null(artist.PlayPlaylistId);
        Assert.NotEmpty(top.Thumbnails);
        Assert.Equal(
            [
                new TopResultButton("Zufallsmix", TopResultAction.Shuffle, new MixEndpoint("RDAOuf6htoZivPnz-ZIwGU0dDA", null, "wAEB8gECGAE%3D")),
                new TopResultButton("Mix", TopResultAction.Mix, new MixEndpoint("RDEMuf6htoZivPnz-ZIwGU0dDA", null, "wAEB")),
            ],
            top.Buttons);
        Assert.Equal(["ALL MY LOVE", "Sparks", "X&Y"], top.Items.Select(i => ((SongItem)i).Track.Title));
        var song = ((SongItem)top.Items[1]).Track;
        Assert.Equal([new ArtistRef("Coldplay", "UCIaFw5VBEK8qaW6nRpx_qnw")], song.Artists);
        Assert.Equal(TimeSpan.FromSeconds(3 * 60 + 48), song.Duration);
        Assert.Null(top.ItemsTitle);

        // Darunter wie bisher: „Noch mal anhören“ und die gemischte Liste
        Assert.Equal(["Noch mal anhören", "Mehr Ergebnisse"], page.Shelves.Select(s => s.Title));
        Assert.Equal(8, page.Shelves[1].Items.Count);
    }

    [Fact]
    public async Task Applied_correction_offers_original_query_with_its_params()
    {
        var (api, _) = Api("search_corrected.json");
        var page = await api.SearchAsync("coldpaly");
        Assert.Equal(new SearchCorrection("coldplay", true, "coldpaly", "QgIIAQ%3D%3D"), page.Correction);
    }

    [Fact]
    public async Task Did_you_mean_is_only_a_suggestion()
    {
        var (api, _) = Api("search_did_you_mean.json");
        var page = await api.SearchAsync("adel helo");
        Assert.Equal(new SearchCorrection("adel hello", false), page.Correction);
        Assert.Null((await Api("search_top_song.json").Api.SearchAsync("x")).Correction);
    }

    [Fact]
    public async Task Song_card_plays_the_song_and_lists_more_from_youtube()
    {
        var (api, _) = Api("search_top_song.json");

        var top = Assert.IsType<TopResult>((await api.SearchAsync("viva la vida coldplay")).Top);

        Assert.False(top.IsArtist);
        var track = Assert.IsType<SongItem>(top.Target).Track;
        Assert.Equal("ALsvdSA9tOU", track.VideoId);
        Assert.Equal("Viva La Vida", track.Title);
        Assert.Equal("Coldplay", track.ArtistsText);
        Assert.Equal(TimeSpan.FromSeconds(4 * 60 + 3), track.Duration);
        // „Speichern“ hat kein Wiedergabe-Ziel und fehlt
        var play = Assert.Single(top.Buttons);
        Assert.Equal(new TopResultButton("Wiedergeben", TopResultAction.Play, new MixEndpoint(null, "ALsvdSA9tOU", "wAEB")), play);
        Assert.Equal("Mehr von YouTube", top.ItemsTitle);
        Assert.Equal(3, top.Items.Count);
        var video = ((SongItem)top.Items[2]).Track;
        Assert.Equal("David Garrett", video.ArtistsText);
        Assert.Equal(TimeSpan.FromSeconds(4 * 60 + 29), video.Duration);
    }

    [Fact]
    public async Task Album_card_opens_album_and_has_play_and_shuffle()
    {
        var (api, _) = Api("search_top_album.json");

        var page = await api.SearchAsync("coldplay parachutes album");
        var top = Assert.IsType<TopResult>(page.Top);

        var album = Assert.IsType<TileItem>(top.Target);
        Assert.Equal(LibraryItemKind.Album, album.Item.Kind);
        Assert.Equal("MPREb_oBucXyijinj", album.Item.BrowseId);
        Assert.Equal("OLAK5uy_mO6LoBQmkXq6ZPyLQ6snqEs_IBlmbZAao", album.PlayPlaylistId);
        Assert.Equal([TopResultAction.Play, TopResultAction.Shuffle], top.Buttons.Select(b => b.Action));
        Assert.Equal(new MixEndpoint("OLAK5uy_mO6LoBQmkXq6ZPyLQ6snqEs_IBlmbZAao", "2XqpXmhM1Fc", "wAEB"), top.Buttons[0].Endpoint);
        Assert.Empty(top.Items);

        // Ohne „Noch mal anhören“ stehen die Einzeltreffer in einer Liste ohne Titel
        var list = Assert.Single(page.Shelves);
        Assert.Null(list.Title);
        Assert.Equal(ShelfLayout.List, list.Layout);
        Assert.Equal(LibraryItemKind.Artist, Assert.IsType<TileItem>(list.Items[0]).Item.Kind);
    }

    [Fact]
    public async Task Podcast_filters_are_left_out()
    {
        var (api, _) = Api("search_top_song.json");
        var page = await api.SearchAsync("viva la vida coldplay");
        Assert.Equal(["Titel", "Künstler", "Alben", "Videos", "Community-Playlists", "Profile", "Angesagte Playlists"],
            page.Chips.Select(c => c.Title));
        Assert.All(page.Chips, c => Assert.Equal("viva la vida coldplay", c.Query));
    }

    [Fact]
    public async Task Filter_list_sends_params_and_has_continuation()
    {
        var (api, handler) = Api("search_filter_titel.json");

        var page = await api.SearchAsync("Coldplay", "EgWKAQIIAWoSEAUQChADEAQQCRAOEBUQEBAR");

        Assert.Equal("EgWKAQIIAWoSEAUQChADEAQQCRAOEBUQEBAR", handler.Requests[0].Body.GetProperty("params").GetString());
        Assert.Null(page.Top);
        Assert.Equal("Titel", page.Chips.Single(c => c.IsSelected).Title);
        var shelf = Assert.Single(page.Shelves);
        Assert.Equal("Titel", shelf.Title);
        var song = Assert.IsType<SongItem>(shelf.Items[1]).Track;
        Assert.Equal("High Speed", song.Title);
        Assert.Equal("Coldplay", song.ArtistsText);
        Assert.Equal("Parachutes", song.Album?.Name);
        Assert.Equal(TimeSpan.FromSeconds(4 * 60 + 17), song.Duration);
        Assert.Equal(new ContinuationToken("CONT_9", true), shelf.Continuation);
    }

    [Fact]
    public async Task Search_more_continues_filter_list()
    {
        var (api, handler) = Api("search_filter_titel_continuation.json");

        var page = await api.SearchMoreAsync(new ContinuationToken("CONT_9", true));

        Assert.Contains("/youtubei/v1/search?prettyPrint=false&ctoken=CONT_9&continuation=CONT_9", handler.Requests[0].Url);
        Assert.Equal(3, page.Items.Count);
        Assert.Equal("Something Just Like This", Assert.IsType<SongItem>(page.Items[0]).Track.Title);
        Assert.Equal(new ContinuationToken("CONT_10", true), page.Continuation);
    }

    [Theory]
    [InlineData("search_filter_videos.json", "Videos", false)]
    [InlineData("search_filter_alben.json", "Alben", true)]
    [InlineData("search_filter_kuenstler.json", "Künstler", true)]
    [InlineData("search_filter_communityplaylists.json", "Community-Playlists", true)]
    [InlineData("search_filter_angesagteplaylists.json", "Angesagte Playlists", true)]
    [InlineData("search_filter_profile.json", "Profile", true)]
    public async Task Every_filter_yields_one_list(string fixture, string title, bool tiles)
    {
        var page = await Api(fixture).Api.SearchAsync("Coldplay", "x");
        var shelf = Assert.Single(page.Shelves);
        Assert.Equal(title, shelf.Title);
        Assert.Equal(title, page.Chips.Single(c => c.IsSelected).Title);
        Assert.NotEmpty(shelf.Items);
        Assert.All(shelf.Items, i => Assert.Equal(tiles, i is TileItem));
    }

    [Fact]
    public async Task Profiles_are_round_tiles_and_videos_have_duration()
    {
        var profiles = (await Api("search_filter_profile.json").Api.SearchAsync("Coldplay", "x")).Shelves[0];
        var profile = Assert.IsType<TileItem>(profiles.Items[0]).Item;
        Assert.Equal(LibraryItemKind.Artist, profile.Kind);
        Assert.Equal("Profil • @profil1", profile.Subtitle);

        var videos = (await Api("search_filter_videos.json").Api.SearchAsync("Coldplay", "x")).Shelves[0];
        var video = Assert.IsType<SongItem>(videos.Items[0]).Track;
        Assert.NotNull(video.Duration);
        Assert.NotEmpty(video.Artists);
    }

    [Fact]
    public async Task Suggestions_read_history_texts_and_direct_hits()
    {
        var (api, handler) = Api("search_suggestions.json");

        var result = await api.GetSearchSuggestionsAsync("Coldplay");

        var (url, body) = Assert.Single(handler.Requests);
        Assert.EndsWith("/youtubei/v1/music/get_search_suggestions?prettyPrint=false", url);
        Assert.Equal("Coldplay", body.GetProperty("input").GetString());

        // Verlauf zuerst (mit Token zum Entfernen), dann Textvorschläge
        Assert.Equal(new SearchSuggestion("coldplay", "coldplay", true, "TOKEN"), result.Texts[0]);
        Assert.Equal(
            ["coldplay viva la vida", "coldplay yellow", "coldplay clocks", "coldplay fix you", "coldplay christmas lights"],
            result.Texts.Skip(1).Select(t => t.Query));
        Assert.All(result.Texts.Skip(1), t => Assert.False(t.IsHistory));
        Assert.All(result.Texts.Skip(1), t => Assert.Null(t.FeedbackToken));

        // Direkte Treffer: Künstler (rund, öffnet seine Seite) und Titel mit Cover
        var artist = Assert.IsType<TileItem>(result.Items[0]);
        Assert.Equal(LibraryItemKind.Artist, artist.Item.Kind);
        Assert.Equal("Coldplay", artist.Item.Title);
        Assert.Equal("UCIaFw5VBEK8qaW6nRpx_qnw", artist.Item.BrowseId);
        Assert.NotEmpty(artist.Item.Thumbnails);
        var songs = result.Items.Skip(1).Cast<SongItem>().Select(s => s.Track).ToList();
        Assert.Equal(["ALsvdSA9tOU", "9qnqYL0eNNI", "8Xv_Hg8o1fw", "Oncu0bgdcXU"], songs.Select(t => t.VideoId));
        Assert.Equal("Viva La Vida", songs[0].Title);
        Assert.Equal("Coldplay", Assert.Single(songs[0].Artists).Name);
        Assert.NotEmpty(songs[0].Thumbnails);
    }

    [Fact]
    public async Task Suggestions_for_empty_input_are_the_search_history()
    {
        var (api, handler) = Api("search_suggestions_empty.json");

        var result = await api.GetSearchSuggestionsAsync("");

        Assert.Equal("", Assert.Single(handler.Requests).Body.GetProperty("input").GetString());
        Assert.Empty(result.Items);
        Assert.Equal(["coldplay", "colplay yelow", "coldpaly", "coldplay parachutes album", "viva la vida coldplay"],
            result.Texts.Select(t => t.Query));
        Assert.All(result.Texts, t => Assert.True(t.IsHistory));
        Assert.All(result.Texts, t => Assert.False(string.IsNullOrEmpty(t.FeedbackToken)));
    }

    [Fact]
    public async Task Remove_history_entry_sends_feedback_token()
    {
        var (api, handler) = Api("search_history_remove.json");

        Assert.True(await api.RemoveSearchHistoryAsync("TOKEN"));

        var (url, body) = Assert.Single(handler.Requests);
        Assert.EndsWith("/youtubei/v1/feedback?prettyPrint=false", url);
        Assert.Equal("TOKEN", Assert.Single(body.GetProperty("feedbackTokens").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("""{"feedbackResponses":[{"isProcessed":false}]}""")]
    [InlineData("""{"feedbackResponses":[]}""")]
    [InlineData("{}")]
    public void Feedback_not_processed_is_reported(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.False(MusicParser.ParseFeedbackProcessed(doc.RootElement));
    }
}
