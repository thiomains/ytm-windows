using System.Net;
using System.Text.Json.Nodes;
using YtmWindows.Core.Demo;

namespace YtmWindows.Core.Tests;

public class DemoModeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ytm-demo-" + Guid.NewGuid().ToString("N"));

    public DemoModeTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("FEmusic_home", "home.json")]
    [InlineData("MPREb_abc", "album.json")]
    [InlineData("VLPLxyz", "playlist.json")]
    [InlineData("MPLYt_abc", "lyrics.json")]
    [InlineData("MPTRt_abc", "related.json")]
    [InlineData("UCartist", "artist.json")]
    [InlineData("FEmusic_charts", "browse_FEmusiccharts.json")]
    public void Browse_requests_map_to_demo_files(string browseId, string file)
    {
        Assert.Equal(file, DemoHandler.FileFor("browse", new JsonObject { ["browseId"] = browseId }, ""));
    }

    [Fact]
    public void Other_endpoints_use_their_name_and_continuations_end_the_list()
    {
        Assert.Equal("account_account_menu.json", DemoHandler.FileFor("account/account_menu", null, ""));
        Assert.Equal("next.json", DemoHandler.FileFor("next", new JsonObject { ["videoId"] = "x" }, ""));
        Assert.Null(DemoHandler.FileFor("browse", new JsonObject { ["continuation"] = "c" }, ""));
        Assert.Null(DemoHandler.FileFor("next", null, "?ctoken=abc&continuation=abc"));
    }

    [Fact]
    public async Task Answers_from_files_and_never_goes_online()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "home.json"), """{"demo":true}""");
        using var http = new HttpClient(new DemoHandler(_dir));

        var home = await http.PostAsync("https://music.youtube.com/youtubei/v1/browse?prettyPrint=false",
            new StringContent("""{"browseId":"FEmusic_home"}"""));
        var missing = await http.PostAsync("https://music.youtube.com/youtubei/v1/search", new StringContent("{}"));
        var other = await http.GetAsync("https://github.com/yt-dlp/yt-dlp/releases");
        var lyrics = await http.GetAsync("https://lrclib.net/api/get?track_name=x");
        var stats = await http.GetAsync("https://s.youtube.com/api/stats/playback?docid=x");

        Assert.Equal("""{"demo":true}""", await home.Content.ReadAsStringAsync());
        Assert.Equal("{}", await missing.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, lyrics.StatusCode); // no lrclib.json in the folder
        Assert.Equal(HttpStatusCode.NoContent, stats.StatusCode);
    }

    [Fact]
    public async Task Synced_lyrics_from_the_folder_fit_every_song()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "lrclib.json"), """{"syncedLyrics":"[00:01.00]a"}""");
        using var http = new HttpClient(new DemoHandler(_dir));

        var lines = await new LrcLibClient(http, "test").FindAsync("Song", "Artist", TimeSpan.FromSeconds(123));

        Assert.Equal("a", Assert.Single(lines!).Text);
    }

    [Fact]
    public async Task Stream_is_a_silent_local_file()
    {
        var info = await new DemoStreamResolver(_dir).ResolveAsync("abc");

        Assert.True(info.Url.IsFile);
        var bytes = await File.ReadAllBytesAsync(info.Url.LocalPath);
        Assert.Equal("RIFF"u8.ToArray(), bytes[..4]);
        Assert.All(bytes[44..1000], b => Assert.Equal(128, b));
    }
}
