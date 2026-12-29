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
        Assert.Equal("", lines[4]); // the empty line between verses stays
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
    /// <summary>next → <see cref="Next"/>, browse MPLY… → lyrics.json; counts the requests per endpoint.</summary>
    private sealed class Handler : HttpMessageHandler
    {
        public string Next { get; set; } = "next.json";
        public bool Fail { get; set; }
        /// <summary>Answer of LRCLIB; null = 404, "" = server error.</summary>
        public string? LrcLib { get; set; }
        public List<string> Requests { get; } = [];
        public string? LrcLibUserAgent { get; private set; }
        public string? LrcLibAppId { get; private set; }
        /// <summary>LRCLIB has too many requests and names this time to wait.</summary>
        public TimeSpan? RetryAfter { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Yield();
            if (request.RequestUri!.Host == "lrclib.net")
            {
                Requests.Add(request.RequestUri.PathAndQuery);
                LrcLibUserAgent = request.Headers.UserAgent.ToString();
                LrcLibAppId = request.Headers.TryGetValues("Lrclib-App-Id", out var ids) ? ids.Single() : null;
                if (RetryAfter is { } wait)
                    return new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(wait) } };
                return new HttpResponseMessage(LrcLib is null ? System.Net.HttpStatusCode.NotFound
                    : LrcLib == "" ? System.Net.HttpStatusCode.InternalServerError : System.Net.HttpStatusCode.OK)
                { Content = new StringContent(LrcLib ?? "{}") };
            }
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

    private const string UserAgent = "app/1.2.3 (https://example.org/app)";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static (TrackPages Pages, Handler Handler) Create(TimeProvider? time = null)
    {
        var handler = new Handler();
        var http = new HttpClient(handler);
        var api = new YouTubeMusicApi(new InnerTube.InnerTubeClient(http,
            new Auth.SessionService(new InnerTubeClientTests.NullStore())));
        return (new TrackPages(api, new LrcLibClient(http, UserAgent, "app-id", time)), handler);
    }

    private static Track Song(string videoId, TimeSpan? duration = null) =>
        new(videoId, "Song A", [new ArtistRef("Artist A", null)], null, duration, []);

    private const string Synced = """{"trackName":"Song A","artistName":"Artist A","duration":200.4,"syncedLyrics":"[00:01.00] One\n[00:05.50] Two"}""";

    [Fact]
    public async Task Lyrics_load_once_per_track()
    {
        var (pages, handler) = Create();

        var first = await pages.GetLyricsAsync(Song("vid00000016"), synced: false);
        var again = await pages.GetLyricsAsync(Song("vid00000016"), synced: false);

        Assert.NotNull(first);
        Assert.Same(first, again);
        Assert.Equal(["next.json", "lyrics.json"], handler.Requests);
    }

    [Fact]
    public async Task Track_without_lyrics_tab_skips_the_browse_call()
    {
        var (pages, handler) = Create();
        handler.Next = "next_no_lyrics.json";

        Assert.Null(await pages.GetLyricsAsync(Song("vid1"), synced: false));
        Assert.Equal(["next_no_lyrics.json"], handler.Requests);
    }

    [Fact]
    public async Task Related_shelves_after_lyrics_reuse_the_tab_ids()
    {
        var (pages, handler) = Create();
        await pages.GetLyricsAsync(Song("vid00000016"), synced: false);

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
        await Assert.ThrowsAnyAsync<Exception>(() => pages.GetLyricsAsync(Song("vid1"), synced: false));

        handler.Fail = false;
        Assert.NotNull(await pages.GetLyricsAsync(Song("vid1"), synced: false));
    }

    [Fact]
    public async Task Synced_lyrics_come_from_lrclib_once_and_without_asking_youtube()
    {
        var (pages, handler) = Create();
        handler.LrcLib = Synced;
        var song = Song("vid1", TimeSpan.FromSeconds(200));

        var lyrics = await pages.GetLyricsAsync(song, synced: true);

        Assert.Equal([new LyricsLine(TimeSpan.FromSeconds(1), "One"), new LyricsLine(TimeSpan.FromSeconds(5.5), "Two")], lyrics!.Lines!);
        Assert.Same(lyrics, await pages.GetLyricsAsync(song, synced: true));
        Assert.Equal(["/api/get?track_name=Song%20A&artist_name=Artist%20A&duration=200"], handler.Requests);
        Assert.Equal(UserAgent, handler.LrcLibUserAgent);
        Assert.Equal("app-id", handler.LrcLibAppId);
    }

    [Fact]
    public async Task Too_many_requests_pause_lrclib_for_the_time_it_asks_for()
    {
        var clock = new Clock();
        var (pages, handler) = Create(clock);
        handler.LrcLib = Synced;
        handler.RetryAfter = TimeSpan.FromSeconds(100);
        var song = Song("vid1", TimeSpan.FromSeconds(200));
        int Asked() => handler.Requests.Count(r => r.StartsWith("/api/"));

        Assert.Null((await pages.GetLyricsAsync(song, synced: true))!.Lines);
        Assert.Equal(1, Asked()); // no search after it

        handler.RetryAfter = null;
        clock.Now += TimeSpan.FromSeconds(99);
        Assert.Null((await pages.GetLyricsAsync(song, synced: true))!.Lines);
        Assert.Equal(1, Asked());

        clock.Now += TimeSpan.FromSeconds(32); // 131 s, more than the 30 % on top
        Assert.NotNull((await pages.GetLyricsAsync(song, synced: true))!.Lines);
        Assert.Equal(2, Asked());
    }

    [Theory]
    [InlineData(null)] // not in the database
    [InlineData("")] // server error
    public async Task Without_synced_lyrics_the_plain_text_shows(string? answer)
    {
        var (pages, handler) = Create();
        handler.LrcLib = answer;

        var lyrics = await pages.GetLyricsAsync(Song("vid1", TimeSpan.FromSeconds(200)), synced: true);

        Assert.Null(lyrics!.Lines);
        Assert.StartsWith("Zeile 1.1", lyrics.Text);
    }

    [Fact]
    public async Task Turned_off_lrclib_is_never_asked()
    {
        var (pages, handler) = Create();
        handler.LrcLib = Synced;

        Assert.Null((await pages.GetLyricsAsync(Song("vid1", TimeSpan.FromSeconds(200)), synced: false))!.Lines);
        Assert.DoesNotContain(handler.Requests, r => r.StartsWith("/api/"));
    }

    [Fact]
    public async Task Unknown_length_is_not_remembered_as_no_lyrics()
    {
        var (pages, handler) = Create();
        handler.LrcLib = Synced;
        Assert.Null((await pages.GetLyricsAsync(Song("not in next"), synced: true))!.Lines);

        Assert.NotNull((await pages.GetLyricsAsync(Song("not in next", TimeSpan.FromSeconds(200)), synced: true))!.Lines);
    }

    [Fact]
    public async Task Missing_length_is_taken_from_the_player_tabs()
    {
        var (pages, handler) = Create();
        using var next = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "next.json")));
        var track = MusicParser.ParseUpNext(next.RootElement).Tracks.First(t => t.Duration is not null);

        await pages.GetLyricsAsync(track with { Duration = null }, synced: true);

        Assert.Equal("next.json", handler.Requests[0]);
        Assert.EndsWith($"&duration={track.Duration!.Value.TotalSeconds}", handler.Requests[1]);
    }
}

public class RelatedTests
{
    [Fact]
    public void Related_page_shelves()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "related.json")));
        var page = MusicParser.ParseShelfPage(doc.RootElement);

        // "About the artist" (description) is shown by the artist page, here it is dropped
        Assert.Equal(["Das könnte dir auch gefallen", "Empfohlene Playlists", "Weitere Auftritte", "Ähnliche Interpreten", "Coldplay"],
            page.Shelves.Select(s => s.Title));
        Assert.Equal(ShelfLayout.SongGrid, page.Shelves[0].Layout);
        Assert.All(page.Shelves[0].Items, i => Assert.IsType<SongItem>(i));
        Assert.All(page.Shelves[3].Items, i => Assert.StartsWith("UC", Assert.IsType<TileItem>(i).Item.BrowseId));
    }
}
