using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Regal-Parser gegen echte (gekürzte) Antworten von music.youtube.com.</summary>
public class ShelfParserTests
{
    private static ShelfPage Parse(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));
        return MusicParser.ParseShelfPage(doc.RootElement);
    }

    [Fact]
    public void Home_chips_quick_picks_carousel_song_grid_and_continuation()
    {
        var page = Parse("home.json");

        Assert.Equal(11, page.Chips.Count);
        var relax = page.Chips[1];
        Assert.Equal("Entspannung", relax.Title);
        Assert.Equal("FEmusic_home", relax.BrowseId);
        Assert.False(string.IsNullOrEmpty(relax.Params));
        Assert.False(relax.IsSelected);

        Assert.Equal([ShelfLayout.QuickPicks, ShelfLayout.Carousel, ShelfLayout.SongGrid], page.Shelves.Select(s => s.Layout));

        // Kurzwahl (lockupViewModel): Kacheln und Titel gemischt, „Verlauf“ als Knopf
        var quick = page.Shelves[0];
        Assert.Equal("Kurzwahl", quick.Title);
        Assert.Equal(new MoreLink("Verlauf", "FEmusic_history"), quick.More);
        var liked = Assert.IsType<TileItem>(quick.Items[0]);
        Assert.Equal("Musik, die ich mag", liked.Item.Title);
        Assert.Equal("VLLM", liked.Item.BrowseId);
        Assert.Equal("LM", liked.PlayPlaylistId);
        Assert.NotEmpty(liked.Item.Thumbnails);
        Assert.Equal(LibraryItemKind.Artist, Assert.IsType<TileItem>(quick.Items[1]).Item.Kind);
        var song = Assert.IsType<SongItem>(quick.Items[2]);
        Assert.Equal("vid00000001", song.Track.VideoId);

        // Karussell mit Strapline, verlinktem Titel und „Mehr“
        var library = page.Shelves[1];
        Assert.Equal("Aus deiner Mediathek", library.Title);
        Assert.Equal("EINSCHLIESSLICH DEINER IMPORTIERTEN PLAYLISTS", library.Strapline);
        Assert.Equal("FEmusic_library_landing", library.TitleBrowseId);
        Assert.Equal("FEmusic_library_landing", library.More?.BrowseId);
        Assert.False(library.More!.IsPlay);
        var tile = Assert.IsType<TileItem>(library.Items[0]);
        Assert.Equal(LibraryItemKind.Playlist, tile.Item.Kind);
        Assert.Equal("Max Muster • 101\u00a0Titel", tile.Item.Subtitle);
        Assert.Equal("PLeigene000", tile.PlayPlaylistId);

        // Song-Raster mit „Alle abspielen“
        var grid = page.Shelves[2];
        Assert.Equal("Coverversionen und Remixe", grid.Title);
        Assert.True(grid.More!.IsPlay);
        Assert.Equal("vid00000003", grid.More.VideoId);
        Assert.All(grid.Items, i => Assert.IsType<SongItem>(i));
        var first = ((SongItem)grid.Items[0]).Track;
        Assert.Equal("Beispiel 9", first.Title);
        Assert.Equal("Beispiel 7", first.ArtistsText);
        Assert.Equal("MPREb_album000001", first.Album?.BrowseId);

        Assert.Equal(new ContinuationToken("CONT_1", true), page.Continuation);
    }

    [Fact]
    public void Home_continuation_reads_shelves_and_next_token()
    {
        var page = Parse("home_continuation.json");
        Assert.Empty(page.Chips);
        Assert.Equal(["Empfohlene Mixe", "Vergessene Favoriten"], page.Shelves.Select(s => s.Title));
        var mix = Assert.IsType<TileItem>(page.Shelves[0].Items[0]);
        Assert.Equal("Mein Supermix", mix.Item.Title);
        Assert.Equal("RDTMAK5uy_list000008", mix.PlayPlaylistId);
        // Persönlicher Mix ohne eigene Seite: Klick spielt ihn, als Liste öffnet ihn die VL-Browse-ID
        Assert.Equal("RDTMAK5uy_list000008", mix.MixPlaylistId);
        Assert.Equal("VLRDTMAK5uy_list000008", mix.Item.BrowseId);

        // Einzelner Titel als Kachel (musicTwoRowItemRenderer mit watchEndpoint)
        var song = Assert.IsType<SongItem>(page.Shelves[1].Items[^1]);
        Assert.Equal("vid00000012", song.Track.VideoId);
        Assert.Equal("Beispiel 7", song.Track.ArtistsText);

        Assert.Equal(new ContinuationToken("CONT_2", true), page.Continuation);
    }

    [Fact]
    public void Only_personal_mixes_count_as_mixes()
    {
        static TileItem Tile(string browseId, string? play) =>
            new(new LibraryItem(LibraryItemKind.Playlist, "x", null, browseId, []), play);

        Assert.Equal("RDTMAK5uy_a", Tile("VLRDTMAK5uy_a", null).MixPlaylistId); // Kurzwahl ohne Abspiel-Knopf
        Assert.Null(Tile("VLRDCLAK5uy_b", "RDCLAK5uy_b").MixPlaylistId);          // offizielle Playlist
        Assert.Null(Tile("VLLM", "LM").MixPlaylistId);
        Assert.Null(Tile("MPREb_x", "OLAK5uy_x").MixPlaylistId);
    }

    [Fact]
    public void Home_chip_marks_selected_chip()
    {
        var page = Parse("home_chip.json");
        Assert.Equal(["Entspannung"], page.Chips.Where(c => c.IsSelected).Select(c => c.Title));
        Assert.Contains(page.Shelves, s => s.Title == "Beispiel 45");
    }

    [Fact]
    public void Artist_page_shelves()
    {
        var page = Parse("artist.json");
        Assert.Equal(
            ["Top-Songs", "Alben", "Singles\u00a0& EPs", "Videos", "Liveauftritte", "Zu hören in", "Playlists von „Coldplay“", "Das könnte Fans auch gefallen"],
            page.Shelves.Select(s => s.Title));

        var top = page.Shelves[0];
        Assert.Equal(ShelfLayout.List, top.Layout);
        Assert.Equal("Alle anzeigen", top.More?.Text);
        Assert.Equal("VLOLAK5uy_liXcxQvpMB2kqa4Ub-tAmhjT3u-SSQxKA", top.More?.BrowseId);
        var scientist = Assert.IsType<SongItem>(top.Items[0]).Track;
        Assert.Equal("The Scientist", scientist.Title);
        Assert.Equal("A Rush of Blood to the Head", scientist.Album?.Name);

        var albums = page.Shelves[1];
        Assert.Equal("MPADUCIaFw5VBEK8qaW6nRpx_qnw", albums.More?.BrowseId);
        Assert.NotNull(albums.More?.Params);
        var album = Assert.IsType<TileItem>(albums.Items[0]);
        Assert.Equal(LibraryItemKind.Album, album.Item.Kind);
        Assert.StartsWith("OLAK5uy_", album.PlayPlaylistId);

        // Videos sind Titel (watchEndpoint), keine Kacheln
        Assert.All(page.Shelves[3].Items, i => Assert.IsType<SongItem>(i));
        Assert.All(page.Shelves[^1].Items, i => Assert.Equal(LibraryItemKind.Artist, ((TileItem)i).Item.Kind));
    }

    [Fact]
    public void Search_all_collects_loose_results_and_skips_top_card()
    {
        var page = Parse("search_all.json");
        Assert.Equal("Titel", page.Chips[2].Title);
        Assert.Equal("Coldplay", page.Chips[2].Query);
        Assert.NotNull(page.Chips[2].Params);

        Assert.Equal(["Noch mal anhören", "Mehr Ergebnisse"], page.Shelves.Select(s => s.Title));
        var more = page.Shelves[1];
        Assert.Equal(8, more.Items.Count);
        Assert.IsType<TileItem>(more.Items[0]);
        Assert.Equal("Let Somebody Go", Assert.IsType<SongItem>(more.Items[1]).Track.Title);
    }

    [Fact]
    public void Search_filter_list_has_shelf_continuation()
    {
        var page = Parse("search_songs.json");
        Assert.True(page.Chips.Single(c => c.IsSelected).Title == "Titel");
        var shelf = Assert.Single(page.Shelves);
        Assert.Equal(ShelfLayout.List, shelf.Layout);
        Assert.All(shelf.Items, i => Assert.IsType<SongItem>(i));
        Assert.Equal(new ContinuationToken("CONT_6", true), shelf.Continuation);
        Assert.Null(page.Continuation);
    }

    [Fact]
    public void Podcast_shows_and_episodes_are_left_out()
    {
        // Aufbau wie „Sendungen für dich“ auf der Startseite (gekürzt)
        using var doc = JsonDocument.Parse("""
            {"contents":{"sectionListRenderer":{"contents":[
              {"musicCarouselShelfRenderer":{"header":{"musicCarouselShelfBasicHeaderRenderer":{"title":{"runs":[{"text":"Sendungen für dich"}]}}},"contents":[
                {"musicTwoRowItemRenderer":{"title":{"runs":[{"text":"The WAN Show"}]},"navigationEndpoint":{"browseEndpoint":{"browseId":"MPSPPLx",
                  "browseEndpointContextSupportedConfigs":{"browseEndpointContextMusicConfig":{"pageType":"MUSIC_PAGE_TYPE_PODCAST_SHOW_DETAIL_PAGE"}}}}}},
                {"musicTwoRowItemRenderer":{"title":{"runs":[{"text":"Folge 1"}]},"navigationEndpoint":{"watchEndpoint":{"videoId":"ep000000001",
                  "watchEndpointMusicSupportedConfigs":{"watchEndpointMusicConfig":{"musicVideoType":"MUSIC_VIDEO_TYPE_PODCAST_EPISODE"}}}}}}
              ]}},
              {"musicCarouselShelfRenderer":{"header":{"musicCarouselShelfBasicHeaderRenderer":{"title":{"runs":[{"text":"Musik"}]}}},"contents":[
                {"musicTwoRowItemRenderer":{"title":{"runs":[{"text":"Song"}]},"navigationEndpoint":{"watchEndpoint":{"videoId":"song0000001",
                  "watchEndpointMusicSupportedConfigs":{"watchEndpointMusicConfig":{"musicVideoType":"MUSIC_VIDEO_TYPE_ATV"}}}}}}
              ]}}
            ]}}}
            """);
        var page = MusicParser.ParseShelfPage(doc.RootElement);
        var shelf = Assert.Single(page.Shelves);
        Assert.Equal("Musik", shelf.Title);
        Assert.Equal("song0000001", Assert.IsType<SongItem>(Assert.Single(shelf.Items)).Track.VideoId);
    }

    [Fact]
    public void Unknown_renderers_are_skipped()
    {
        using var doc = JsonDocument.Parse("""
            {"contents":{"sectionListRenderer":{"contents":[
              {"musicDescriptionShelfRenderer":{"description":{"runs":[{"text":"x"}]}}},
              {"somethingNewRenderer":{"contents":[]}},
              {"musicCarouselShelfRenderer":{"header":{"musicCarouselShelfBasicHeaderRenderer":{"title":{"runs":[{"text":"Leer"}]}}},"contents":[]}}
            ]}}}
            """);
        var page = MusicParser.ParseShelfPage(doc.RootElement);
        Assert.Empty(page.Shelves);
        Assert.Null(page.Continuation);
    }
}
