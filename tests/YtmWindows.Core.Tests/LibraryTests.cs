using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Library: songs, subscriptions, sort order (3C.1–3C.3) and the grouped history (3C.4).</summary>
public class LibraryTests
{
    private static JsonDocument Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    [Fact]
    public void Library_titles_skip_the_shuffle_row_and_offer_three_sorts()
    {
        using var doc = Load("library_titles.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);
        Assert.NotEmpty(page.Tracks.Items);
        Assert.All(page.Tracks.Items, t => Assert.False(string.IsNullOrEmpty(t.VideoId)));
        Assert.Equal(3, page.Sorts.Count);
        Assert.Equal(["Zuletzt gespeichert", "A bis Z", "Z bis A"], page.Sorts.Select(s => s.Title));
        Assert.Equal(["Zuletzt gespeichert"], page.Sorts.Where(s => s.IsSelected).Select(s => s.Title));
        Assert.All(page.Sorts, s => Assert.False(s.Reload.IsLegacy));
        Assert.Equal(3, page.Sorts.Select(s => s.Reload.Token).Distinct().Count());
    }

    [Fact]
    public void A_sorted_reload_marks_the_chosen_sort()
    {
        using var doc = Load("library_titles_sorted.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);
        Assert.NotEmpty(page.Tracks.Items);
        Assert.Equal("A bis Z", Assert.Single(page.Sorts, s => s.IsSelected).Title);
    }

    [Fact]
    public void Sorted_playlists_come_with_their_sorts()
    {
        using var doc = Load("library_playlists_sorted.json");
        var page = MusicParser.ParseLibraryPage(doc.RootElement);
        Assert.NotEmpty(page.Items);
        Assert.Equal("A bis Z", Assert.Single(page.Sorts, s => s.IsSelected).Title);
        Assert.Equal(3, page.Sorts.Count);
    }

    [Fact]
    public void The_outline_of_an_answer_names_its_parts_once_and_no_contents()
    {
        using var doc = JsonDocument.Parse("""
            {"contents":{"singleColumnBrowseResultsRenderer":{"tabs":[
                {"tabRenderer":{"title":"Secret","content":{"messageRenderer":{"text":{"runs":[{"text":"My list"}]}}}}},
                {"tabRenderer":{"content":{"lockupViewModel":{}}}}]}}}
            """);
        Assert.Equal("singleColumnBrowseResultsRenderer, tabRenderer, messageRenderer, lockupViewModel", MusicParser.Outline(doc.RootElement));

        using var nothing = JsonDocument.Parse("{}");
        Assert.Equal("nothing", MusicParser.Outline(nothing.RootElement));
    }

    [Fact]
    public void Subscriptions_are_artists_with_their_own_pages()
    {
        using var doc = Load("library_subscriptions.json");
        var page = MusicParser.ParseLibraryPage(doc.RootElement);
        Assert.NotEmpty(page.Items);
        Assert.All(page.Items, i =>
        {
            Assert.Equal(LibraryItemKind.Artist, i.Kind);
            Assert.StartsWith("UC", i.BrowseId);
        });
        Assert.NotEmpty(page.Sorts);
    }

    [Fact]
    public void History_is_grouped_and_every_entry_can_be_removed()
    {
        using var doc = Load("history.json");
        var groups = MusicParser.ParseHistoryGroups(doc.RootElement);
        Assert.Equal(["Heute", "Gestern", "Letzte Woche"], groups.Select(g => g.Title));
        var tracks = groups.SelectMany(g => g.Tracks).ToList();
        Assert.All(tracks, t => Assert.StartsWith("FEEDBACK_", t.HistoryRemoveToken));
        Assert.Equal(tracks.Count, tracks.Select(t => t.HistoryRemoveToken).Distinct().Count());
        // The flat list (song list page) contains the same songs in the same order
        Assert.Equal(tracks.Select(t => t.VideoId), MusicParser.ParseHistory(doc.RootElement).Tracks.Items.Select(t => t.VideoId));
    }
}
