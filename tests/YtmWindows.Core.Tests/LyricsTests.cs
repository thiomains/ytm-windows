using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

public class LyricsTests
{
    private static JsonDocument Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    [Fact]
    public void Lyrics_text_with_normalized_lines_and_source()
    {
        using var doc = Load("lyrics.json");
        var lyrics = MusicParser.ParseLyrics(doc.RootElement);

        Assert.NotNull(lyrics);
        Assert.Equal("Quelle: LyricFind", lyrics.Source);
        Assert.DoesNotContain('\r', lyrics.Text);
        var lines = lyrics.Text.Split('\n');
        Assert.Equal("Zeile 1.1", lines[0]);
        Assert.Equal("", lines[4]); // Leerzeile zwischen Strophen bleibt
        Assert.Equal("Zeile 2.1", lines[5]);
        Assert.Equal("Zeile 3.7", lines[^1]);
    }

    [Fact]
    public void No_lyrics_message_gives_null()
    {
        using var doc = Load("lyrics_none.json");
        Assert.Null(MusicParser.ParseLyrics(doc.RootElement));
    }

    [Fact]
    public void Unselectable_lyrics_tab_has_no_browse_id()
    {
        using var doc = Load("next_no_lyrics.json");
        var next = MusicParser.ParseUpNext(doc.RootElement);

        Assert.Null(next.LyricsBrowseId);
        Assert.StartsWith("MPTR", next.RelatedBrowseId);
    }
}

public class TrackPagesTests
{
    /// <summary>next → <see cref="Next"/>, browse MPLY… → lyrics.json; zählt die Anfragen je Endpunkt.</summary>
    private sealed class Handler : HttpMessageHandler
    {
        public string Next { get; set; } = "next.json";
        public bool Fail { get; set; }
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Yield();
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            var name = request.RequestUri!.AbsolutePath.EndsWith("/next") ? Next
                : body.GetProperty("browseId").GetString()!.StartsWith("MPLY") ? "lyrics.json" : "related.json";
            Requests.Add(name);
            if (Fail) return new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name))),
            };
        }
    }

    private static (TrackPages Pages, Handler Handler) Create()
    {
        var handler = new Handler();
        var api = new YouTubeMusicApi(new InnerTube.InnerTubeClient(new HttpClient(handler),
            new Auth.SessionService(new InnerTubeClientTests.NullStore())));
        return (new TrackPages(api), handler);
    }

    [Fact]
    public async Task Lyrics_load_once_per_track()
    {
        var (pages, handler) = Create();

        var first = await pages.GetLyricsAsync("vid00000016");
        var again = await pages.GetLyricsAsync("vid00000016");

        Assert.NotNull(first);
        Assert.Same(first, again);
        Assert.Equal(["next.json", "lyrics.json"], handler.Requests);
    }

    [Fact]
    public async Task Track_without_lyrics_tab_skips_the_browse_call()
    {
        var (pages, handler) = Create();
        handler.Next = "next_no_lyrics.json";

        Assert.Null(await pages.GetLyricsAsync("vid1"));
        Assert.Equal(["next_no_lyrics.json"], handler.Requests);
    }

    [Fact]
    public async Task Related_shelves_after_lyrics_reuse_the_tab_ids()
    {
        var (pages, handler) = Create();
        await pages.GetLyricsAsync("vid00000016");

        var related = await pages.GetRelatedAsync("vid00000016");

        Assert.NotNull(related);
        Assert.Equal(5, related.Shelves.Count);
        Assert.Equal(["next.json", "lyrics.json", "related.json"], handler.Requests);
    }

    [Fact]
    public async Task Failed_call_is_not_remembered()
    {
        var (pages, handler) = Create();
        handler.Fail = true;
        await Assert.ThrowsAnyAsync<Exception>(() => pages.GetLyricsAsync("vid1"));

        handler.Fail = false;
        Assert.NotNull(await pages.GetLyricsAsync("vid1"));
    }
}

public class RelatedTests
{
    [Fact]
    public void Related_page_shelves()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "related.json")));
        var page = MusicParser.ParseShelfPage(doc.RootElement);

        // „Über den Interpreten“ (Beschreibung) zeigt die Künstlerseite, hier fällt sie weg
        Assert.Equal(["Das könnte dir auch gefallen", "Empfohlene Playlists", "Weitere Auftritte", "Ähnliche Interpreten", "Coldplay"],
            page.Shelves.Select(s => s.Title));
        Assert.Equal(ShelfLayout.SongGrid, page.Shelves[0].Layout);
        Assert.All(page.Shelves[0].Items, i => Assert.IsType<SongItem>(i));
        Assert.All(page.Shelves[3].Items, i => Assert.StartsWith("UC", Assert.IsType<TileItem>(i).Item.BrowseId));
    }
}
