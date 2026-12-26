using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

public class ParserTests
{
    private static JsonDocument Fixture(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    [Fact]
    public void Playlist_header_tracks_and_continuation()
    {
        using var doc = Fixture("playlist.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);

        Assert.NotNull(page.Header);
        Assert.Equal("Roadtrip", page.Header!.Title);
        Assert.Equal("Max Muster", page.Header.Author);
        Assert.Equal("3 Titel • 11 Minuten", page.Header.SecondSubtitle);

        Assert.Equal(2, page.Tracks.Items.Count);
        var first = page.Tracks.Items[0];
        Assert.Equal("vid00000001", first.VideoId);
        Assert.Equal("Erster Song", first.Title);
        Assert.Equal(["Künstler A", "Künstler B"], first.Artists.Select(a => a.Name));
        Assert.Equal("Ein Album", first.Album?.Name);
        Assert.Equal(TimeSpan.FromSeconds(225), first.Duration);
        Assert.True(first.IsExplicit);
        Assert.True(first.IsAvailable);

        var second = page.Tracks.Items[1];
        Assert.False(second.IsAvailable);
        Assert.Equal("Kanal C", second.ArtistsText);
        Assert.Equal(new TimeSpan(1, 2, 3), second.Duration);

        // The token of the song list, not that of the suggestions
        Assert.Equal(new ContinuationToken("TOKEN_PAGE_2", false), page.Tracks.Continuation);
    }

    [Fact]
    public void Liked_playlist_rows_carry_like_status()
    {
        using var doc = Fixture("playlist_liked.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);
        Assert.NotEmpty(page.Tracks.Items);
        Assert.All(page.Tracks.Items, t => Assert.Equal(LikeStatus.Like, t.Like));
        Assert.Equal("vid00000013", page.Tracks.Items[0].VideoId);
    }

    [Fact]
    public void Rows_without_like_button_have_unknown_status()
    {
        using var doc = Fixture("playlist.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);
        Assert.All(page.Tracks.Items, t => Assert.Null(t.Like));
    }

    [Theory]
    [InlineData("LIKE", LikeStatus.Like)]
    [InlineData("DISLIKE", LikeStatus.Dislike)]
    [InlineData("INDIFFERENT", LikeStatus.Indifferent)]
    [InlineData(null, null)]
    [InlineData("SOMETHING_NEW", null)]
    public void Like_status_text(string? text, LikeStatus? expected) =>
        Assert.Equal(expected, MusicParser.ParseLikeStatus(text));

    [Fact]
    public void Playlist_continuation_ends_without_token()
    {
        using var doc = Fixture("playlist_continuation.json");
        var page = MusicParser.ParseTrackContinuation(doc.RootElement);
        var t = Assert.Single(page.Items);
        Assert.Equal("Dritter Song", t.Title);
        Assert.Equal("Künstler D", t.ArtistsText);
        Assert.Null(page.Continuation);
    }

    [Fact]
    public void Album_tracks_inherit_artist_and_cover_from_header()
    {
        using var doc = Fixture("album.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);
        var t = Assert.Single(page.Tracks.Items);
        Assert.Equal("Intro", t.Title);
        Assert.Equal("Die Band", t.ArtistsText);
        // The artist from the header stays clickable, in the header and in the row
        Assert.Equal([new ArtistRef("Die Band", "UCband")], page.Header!.AuthorArtists);
        Assert.Equal("UCband", t.Artists[0].BrowseId);
        Assert.Contains("alb=", t.Thumbnails[0].Url);
    }

    [Fact]
    public void Library_grid_skips_create_button_and_reads_legacy_token()
    {
        using var doc = Fixture("library_playlists.json");
        var page = MusicParser.ParseLibraryPage(doc.RootElement);
        Assert.Equal(["Lieblingssongs", "Chill"], page.Items.Select(i => i.Title));
        Assert.Equal("VLPLchill", page.Items[1].BrowseId);
        Assert.Equal(LibraryItemKind.Playlist, page.Items[1].Kind);
        Assert.Equal("Max Muster • 42 Titel", page.Items[1].Subtitle);
        Assert.Equal(new ContinuationToken("GRID_TOKEN", true), page.Continuation);
    }

    [Fact]
    public void Account_menu()
    {
        using var doc = Fixture("account_menu.json");
        var acc = MusicParser.ParseAccount(doc.RootElement);
        Assert.Equal("Max Muster", acc?.Name);
        Assert.Equal("@maxmuster", acc?.Handle);
        Assert.Single(acc!.Photo);
    }

    [Fact]
    public void Account_missing_when_logged_out()
    {
        using var doc = JsonDocument.Parse("""{"actions":[{"openPopupAction":{}}]}""");
        Assert.Null(MusicParser.ParseAccount(doc.RootElement));
    }

    [Theory]
    [InlineData("3:45", 225)]
    [InlineData("1:02:03", 3723)]
    [InlineData("0:07", 7)]
    public void Durations(string text, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), MusicParser.ParseDuration(text));

    [Fact]
    public void Thumbnail_resizes_google_urls()
    {
        var thumbs = new[] { new Thumbnail("https://lh3.googleusercontent.com/abc=w60-h60-l90-rj", 60, 60) };
        Assert.Equal("https://lh3.googleusercontent.com/abc=w300-h300-l90-rj", Thumbnails.Best(thumbs, 300));
        var yt = new[] { new Thumbnail("https://i.ytimg.com/vi/x/sddefault.jpg", 640, 480) };
        Assert.Equal("https://i.ytimg.com/vi/x/sddefault.jpg", Thumbnails.Best(yt, 300));
    }
}
