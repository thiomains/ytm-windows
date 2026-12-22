using YtmWindows.Core.Auth;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public class AuthTests
{
    [Fact]
    public void Sapisid_hash_matches_reference() =>
        Assert.Equal("1700000000_ca8c70f4bdddce91f59a5f10a7983f25c34ebdf0",
            SapisidHash.Compute(1700000000, "TESTSAPISID", "https://music.youtube.com"));

    [Fact]
    public void Authorization_header_contains_all_variants()
    {
        var s = CookieSession.FromCookieHeader("SAPISID=TESTSAPISID; __Secure-1PAPISID=a; __Secure-3PAPISID=b; SID=x");
        var auth = s.AuthorizationHeader(1700000000)!;
        Assert.StartsWith("SAPISIDHASH 1700000000_ca8c70f4bdddce91f59a5f10a7983f25c34ebdf0", auth);
        Assert.Contains("SAPISID1PHASH 1700000000_", auth);
        Assert.Contains("SAPISID3PHASH 1700000000_", auth);
    }

    [Fact]
    public void Cookie_header_filters_by_domain_and_expiry()
    {
        var s = new CookieSession
        {
            Cookies =
            [
                new("SID", "1", ".youtube.com"),
                new("OTHER", "2", ".google.com"),
                new("OLD", "3", ".youtube.com", Expires: DateTimeOffset.UtcNow.AddDays(-1)),
                new("MUSIC", "4", "music.youtube.com"),
            ],
        };
        Assert.Equal("SID=1; MUSIC=4", s.CookieHeader());
    }

    [Fact]
    public void Set_cookie_updates_rotating_values()
    {
        var s = CookieSession.FromCookieHeader("SAPISID=a; __Secure-1PSIDTS=old");
        var changed = s.Apply(["__Secure-1PSIDTS=new; Domain=.youtube.com; Path=/; Secure; HttpOnly"]);
        Assert.True(changed);
        Assert.Equal("new", s.Get("__Secure-1PSIDTS"));
        Assert.False(s.Apply(["__Secure-1PSIDTS=new; Domain=.youtube.com"]));
    }

    [Fact]
    public void Netscape_format_has_seven_columns()
    {
        var s = new CookieSession { Cookies = [new("SID", "v", ".youtube.com", HttpOnly: true)] };
        var line = s.ToNetscapeFormat().Split('\n')[1];
        Assert.StartsWith("#HttpOnly_.youtube.com\tTRUE\t/\tTRUE\t0\tSID\tv", line);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Dpapi_store_roundtrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ytm-test-{Guid.NewGuid():N}.bin");
        try
        {
            var store = new DpapiSessionStore(path);
            store.Save(CookieSession.FromCookieHeader("SAPISID=geheim"));
            Assert.DoesNotContain("geheim", File.ReadAllText(path));
            Assert.Equal("geheim", store.Load()?.Get("SAPISID"));
            store.Delete();
            Assert.Null(store.Load());
        }
        finally { File.Delete(path); }
    }
}

public class StreamTests
{
    [Fact]
    public void Ytdlp_output_parses_url_and_expiry()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ytdlp_output.json"));
        var info = YtDlpResolver.Parse("vid00000001", json, DateTimeOffset.UtcNow);
        Assert.Equal("webm", info.Extension);
        Assert.Equal("audio/webm", info.MimeType);
        Assert.Equal(2945563, info.ContentLength);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1800000000), info.ExpiresAt);
        Assert.Equal(TimeSpan.FromSeconds(225), info.Duration);
        Assert.Equal("Mozilla/5.0", info.HttpHeaders["User-Agent"]);
        Assert.Null(info.LoudnessDb); // plain yt-dlp does not tell it
    }

    [Theory]
    [InlineData("itag=774&clen=5&lmt=17&expire=1&sig=a", "774-5-17")]
    [InlineData("expire=2&lmt=17&clen=5&itag=774&sig=b", "774-5-17")] // a new URL of the same file
    [InlineData("itag=774&clen=5", null)]
    public void File_id_stays_the_same_when_the_url_expires(string query, string? expected) =>
        Assert.Equal(expected, new StreamInfo("a", new Uri("https://x.googlevideo.com/videoplayback?" + query), null, null, null,
            DateTimeOffset.UtcNow, new Dictionary<string, string>()).FileId);

    [Fact]
    public void Loudness_from_the_plugin_is_relative_to_the_target_of_youtube_music()
    {
        var info = YtDlpResolver.Parse("a", """{"url":"https://x.googlevideo.com/videoplayback?clen=5","ytm_windows_lkfs":-8.08}""",
            DateTimeOffset.UtcNow);
        Assert.Equal(-1.08, info.LoudnessDb!.Value, 2); // the same as loudnessDb in the answer to music.youtube.com
    }

    [Fact]
    public async Task Cache_dedupes_and_refreshes_after_expiry()
    {
        var time = new FakeTime(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));
        var inner = new CountingResolver(time);
        var cache = new StreamUrlCache(inner, time);

        var a = cache.ResolveAsync("x");
        var b = cache.ResolveAsync("x");
        await Task.WhenAll(a, b);
        Assert.Equal(1, inner.Calls);

        time.Now = time.Now.AddHours(5).AddMinutes(55); // innerhalb der Sicherheitsmarge vor Ablauf
        await cache.ResolveAsync("x");
        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task Cache_forgets_failures()
    {
        var inner = new FailingOnceResolver();
        var cache = new StreamUrlCache(inner);
        await Assert.ThrowsAsync<StreamResolveException>(() => cache.ResolveAsync("x"));
        var ok = await cache.ResolveAsync("x");
        Assert.Equal("x", ok.VideoId);
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CountingResolver(FakeTime time) : IStreamResolver
    {
        public int Calls;
        public async Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(20, ct);
            var expire = time.Now.AddHours(6).ToUnixTimeSeconds();
            var url = new Uri($"https://x.googlevideo.com/videoplayback?expire={expire}");
            return new StreamInfo(videoId, url, "m4a", null, null, StreamInfo.ExpiryFromUrl(url, time.Now),
                new Dictionary<string, string>());
        }
    }

    private sealed class FailingOnceResolver : IStreamResolver
    {
        private int _calls;
        public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default) =>
            Interlocked.Increment(ref _calls) == 1
                ? Task.FromException<StreamInfo>(new StreamResolveException("kaputt"))
                : Task.FromResult(new StreamInfo(videoId, new Uri("https://x/"), null, null, null,
                    DateTimeOffset.UtcNow.AddHours(6), new Dictionary<string, string>()));
    }
}
