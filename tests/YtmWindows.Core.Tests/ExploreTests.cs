using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Entdecken (3D): Einstiege, Neuerscheinungen, Charts mit Ländern, Stimmungen &amp; Genres.</summary>
public class ExploreTests
{
    private static JsonDocument Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    private static ShelfPage Page(string name)
    {
        using var doc = Load(name);
        return MusicParser.ParseShelfPage(doc.RootElement);
    }

    [Fact]
    public void Explore_starts_with_the_three_entry_buttons()
    {
        var page = Page("explore.json");
        var entries = page.Shelves[0].Items.OfType<GenreItem>().ToList();
        Assert.Equal(["FEmusic_new_releases", "FEmusic_charts", "FEmusic_moods_and_genres"], entries.Select(e => e.BrowseId));
        Assert.All(entries, e => Assert.NotNull(e.Icon));
        Assert.Equal(0u, entries[0].Color);
        // Charts öffnen mit den Params des Webs (Herkunft „explore“)
        Assert.NotNull(entries[1].Params);
    }

    [Fact]
    public void Explore_shelves_link_to_their_pages_and_moods_are_button_rows()
    {
        var page = Page("explore.json");
        var titles = page.Shelves.Select(s => s.Title).ToList();
        Assert.Contains("Neue Alben und Singles", titles);
        Assert.Contains("Top-Songs", titles);
        var releases = page.Shelves.First(s => s.Title == "Neue Alben und Singles");
        Assert.Equal("FEmusic_new_releases_albums", releases.More!.BrowseId);
        var moods = page.Shelves.First(s => s.Title?.StartsWith("Stimmungen") == true);
        Assert.Equal(ShelfLayout.ButtonRows, moods.Layout);
        Assert.All(moods.Items.OfType<GenreItem>(), g =>
        {
            Assert.Equal("FEmusic_moods_and_genres_category", g.BrowseId);
            Assert.NotNull(g.Params);
            Assert.NotEqual(0u, g.Color);
        });
    }

    [Fact]
    public void Top_songs_carry_their_chart_place_and_trend()
    {
        var page = Page("explore.json");
        var songs = page.Shelves.First(s => s.Title == "Top-Songs").Items.OfType<SongItem>().ToList();
        Assert.NotEmpty(songs);
        Assert.Equal("1", songs[0].Rank);
        Assert.All(songs, s => Assert.NotNull(s.Trend));
        // Rows outside charts have neither
        var releases = Page("new_releases.json").Shelves.SelectMany(s => s.Items).OfType<SongItem>();
        Assert.All(releases, s => Assert.Null(s.Rank));
    }

    [Fact]
    public void Chart_rows_know_up_down_and_unchanged()
    {
        var songs = Page("charts.json").Shelves.SelectMany(s => s.Items).Where(s => s.Rank is not null).ToList(); // artists here
        Assert.Contains(songs, s => s.Trend == ChartTrend.Up);
        Assert.Contains(songs, s => s.Trend == ChartTrend.Down);
        Assert.Contains(songs, s => s.Trend == ChartTrend.Same);
    }

    [Fact]
    public void New_releases_have_albums_and_videos_with_more_links()
    {
        var page = Page("new_releases.json");
        var shelves = page.Shelves.Where(s => s.Title is not null).ToList();
        Assert.Equal(["FEmusic_new_releases_albums", "FEmusic_new_releases_videos"], shelves.Select(s => s.More?.BrowseId));
        Assert.NotEmpty(shelves[0].Items.OfType<TileItem>());
        Assert.NotEmpty(shelves[1].Items.OfType<SongItem>());
    }

    [Fact]
    public void The_videos_page_is_a_grid_of_videos()
    {
        var page = Page("new_releases_videos.json");
        var grid = Assert.Single(page.Shelves);
        Assert.Equal(ShelfLayout.Grid, grid.Layout);
        Assert.All(grid.Items, i => Assert.IsType<SongItem>(i));
    }

    [Fact]
    public void Moods_and_genres_are_three_grids_of_colored_buttons()
    {
        var page = Page("moods_and_genres.json");
        Assert.Equal(3, page.Shelves.Count);
        var titles = page.Shelves.Select(s => s.Title!).ToList();
        Assert.Equal("Für dich", titles[0]);
        Assert.StartsWith("Stimmungen", titles[1]); // mit geschütztem Leerzeichen vor „&“
        Assert.Equal("Genres", titles[2]);
        Assert.All(page.Shelves, s => Assert.Equal(ShelfLayout.Grid, s.Layout));
        Assert.All(page.Shelves.SelectMany(s => s.Items), i =>
        {
            var g = Assert.IsType<GenreItem>(i);
            Assert.NotEqual(0u, g.Color);
        });
    }

    [Fact]
    public void A_mood_category_page_is_a_set_of_playlist_shelves()
    {
        var page = Page("mood_category.json");
        Assert.NotEmpty(page.Shelves);
        Assert.All(page.Shelves, s => Assert.NotEmpty(s.Items.OfType<TileItem>()));
    }

    [Fact]
    public void Charts_list_countries_and_mark_the_selected_one()
    {
        using var doc = Load("charts.json");
        var charts = MusicParser.ParseCharts(doc.RootElement);
        Assert.Contains(charts.Countries, c => c.Code == "DE" && c.Name == "Deutschland" && c.IsSelected);
        Assert.Contains(charts.Countries, c => c.Code == "ZZ" && c.Name == "Global" && !c.IsSelected);
        Assert.Single(charts.Countries, c => c.IsSelected);
        Assert.Equal(["Tägliche Charts", "Wöchentliche Charts", "Top-Künstler"], charts.Page.Shelves.Select(s => s.Title));
        Assert.All(charts.Page.Shelves[0].Items, i => Assert.IsType<TileItem>(i));
    }

    [Fact]
    public void Global_charts_select_global()
    {
        using var doc = Load("charts_global.json");
        var charts = MusicParser.ParseCharts(doc.RootElement);
        Assert.Equal("ZZ", Assert.Single(charts.Countries, c => c.IsSelected).Code);
    }
}
