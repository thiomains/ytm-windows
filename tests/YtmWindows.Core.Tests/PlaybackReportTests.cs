using System.Net;
using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;
using YtmWindows.Core.Playback;

namespace YtmWindows.Core.Tests;

/// <summary>Wiedergaben an YouTube melden (2C.5).</summary>
public class PlaybackReportTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Tracking_urls_come_from_player_response()
    {
        using var doc = JsonDocument.Parse(Fixture("player.json"));
        var t = MusicParser.ParsePlaybackTracking(doc.RootElement);
        Assert.StartsWith("https://s.youtube.com/api/stats/playback?", t?.PlaybackUrl);
        Assert.StartsWith("https://s.youtube.com/api/stats/watchtime?", t?.WatchtimeUrl);
        Assert.Contains("docid=8Xv_Hg8o1fw", t!.PlaybackUrl);
        Assert.Null(MusicParser.ParsePlaybackTracking(JsonDocument.Parse("{}").RootElement));
    }

    [Fact]
    public void Urls_get_cpn_client_and_watch_time()
    {
        var tracking = new PlaybackTracking("https://s.youtube.com/api/stats/playback?docid=v&len=200",
            "https://s.youtube.com/api/stats/watchtime?docid=v&len=200");
        var cpn = PlaybackStats.NewCpn(new Random(1));
        Assert.Matches("^[A-Za-z0-9_-]{16}$", cpn);

        var playback = PlaybackStats.PlaybackUrl(tracking, cpn);
        Assert.Contains($"&ver=2&cpn={cpn}&c=WEB_REMIX&cver=1.", playback);
        Assert.EndsWith("&cmt=0", playback);

        var watch = PlaybackStats.WatchtimeUrl(tracking, cpn, 10.25);
        Assert.Contains($"cpn={cpn}", watch);
        Assert.EndsWith("&cmt=10.25&st=0&et=10.25&state=playing", watch);
        Assert.Null(PlaybackStats.WatchtimeUrl(tracking with { WatchtimeUrl = null }, cpn, 10));
    }

    [Fact]
    public void Listen_tracker_reports_once_after_ten_seconds_of_real_playback()
    {
        var l = new ListenTracker();
        l.Begin("v", 200);
        string? reported = null;
        for (var pos = 0.0; pos <= 9.5; pos += 0.25) Assert.Null(l.Tick(pos, isPlaying: true));
        for (var pos = 9.75; pos <= 12 && reported is null; pos += 0.25) reported = l.Tick(pos, true);
        Assert.Equal("v", reported);
        // danach nicht noch einmal
        Assert.Null(l.Tick(30, true));
        Assert.Null(l.Tick(30.25, true));
    }

    [Fact]
    public void Seeking_and_pause_do_not_count()
    {
        var l = new ListenTracker();
        l.Begin("v", 300);
        l.Tick(0, true);
        Assert.Null(l.Tick(120, true));          // vorgespult
        for (var pos = 120.25; pos < 130; pos += 0.25) Assert.Null(l.Tick(pos, isPlaying: false)); // Pause bzw. Puffern
        Assert.Equal(0, l.PlayedSeconds);
        Assert.Null(l.Tick(60, true));           // zurückgespult
        Assert.Equal(0, l.PlayedSeconds);
    }

    [Fact]
    public void Short_track_reports_after_half_and_repeat_counts_again()
    {
        var l = new ListenTracker();
        l.Begin("short", 8);
        string? first = null;
        for (var pos = 0.0; pos <= 5 && first is null; pos += 0.25) first = l.Tick(pos, true);
        Assert.Equal("short", first);
        Assert.InRange(l.PlayedSeconds, 4, 4.5);

        l.Begin("short", 8); // Wiederholen von vorn
        string? second = null;
        for (var pos = 0.0; pos <= 5 && second is null; pos += 0.25) second = l.Tick(pos, true);
        Assert.Equal("short", second);
    }

    [Fact]
    public void Nothing_is_reported_before_begin()
    {
        var l = new ListenTracker();
        for (var pos = 0.0; pos < 20; pos += 0.25) Assert.Null(l.Tick(pos, true));
    }

    private sealed class MemoryStore : ISessionStore
    {
        public CookieSession? Saved { get; private set; }
        public CookieSession? Load() => Saved;
        public void Save(CookieSession session) => Saved = session;
        public void Delete() => Saved = null;
    }

    private sealed class StatsHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public string Player { get; set; } = Fixture("player.json");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            if (request.RequestUri!.Host == "music.youtube.com")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Player) });
            var res = new HttpResponseMessage(HttpStatusCode.NoContent);
            res.Headers.Add("Set-Cookie", "__Secure-1PSIDTS=neu; Domain=.youtube.com; Path=/; Secure");
            return Task.FromResult(res);
        }
    }

    [Fact]
    public async Task Report_calls_player_then_both_stats_urls_with_cookies_and_keeps_rotated_cookie()
    {
        var handler = new StatsHandler();
        var store = new MemoryStore();
        var session = new SessionService(store);
        session.SignIn(new CookieSession
        {
            Cookies = [new SessionCookie("SAPISID", "abc", ".youtube.com"), new SessionCookie("__Secure-1PSIDTS", "alt", ".youtube.com")],
        });
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), session));

        Assert.True(await api.ReportPlaybackAsync("8Xv_Hg8o1fw", 10.5));

        Assert.Equal(3, handler.Requests.Count);
        Assert.EndsWith("/youtubei/v1/player?prettyPrint=false", handler.Requests[0].RequestUri!.ToString());
        var playback = handler.Requests[1];
        var watch = handler.Requests[2];
        Assert.Equal(HttpMethod.Get, playback.Method);
        Assert.StartsWith("https://s.youtube.com/api/stats/playback?", playback.RequestUri!.ToString());
        Assert.StartsWith("https://s.youtube.com/api/stats/watchtime?", watch.RequestUri!.ToString());
        Assert.Contains("et=10.5", watch.RequestUri!.Query);
        // gleiche Wiedergabe-ID in beiden Aufrufen
        string Cpn(HttpRequestMessage r) => r.RequestUri!.Query.Split('&').Single(p => p.StartsWith("cpn="));
        Assert.Equal(Cpn(playback), Cpn(watch));
        Assert.Contains("SAPISID=abc", playback.Headers.GetValues("Cookie").Single());
        // rotierter Cookie wird gespeichert und beim nächsten Aufruf benutzt
        Assert.Equal("neu", store.Saved!.Get("__Secure-1PSIDTS"));
        Assert.Contains("__Secure-1PSIDTS=neu", watch.Headers.GetValues("Cookie").Single());
    }

    [Fact]
    public async Task Report_without_tracking_sends_no_ping()
    {
        var handler = new StatsHandler { Player = """{"playabilityStatus":{"status":"ERROR"}}""" };
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));
        Assert.False(await api.ReportPlaybackAsync("v", 12));
        Assert.Single(handler.Requests);
    }
}
