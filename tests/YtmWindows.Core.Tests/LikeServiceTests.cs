using System.Net;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Tests;

public class LikeServiceTests
{
    private static (LikeService Service, StatusHandler Handler) Create(HttpStatusCode status)
    {
        var handler = new StatusHandler(status);
        var client = new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore()));
        return (new LikeService(new YouTubeMusicApi(client)), handler);
    }

    [Fact]
    public async Task Like_is_shown_at_once_and_kept_on_success()
    {
        var (likes, handler) = Create(HttpStatusCode.OK);
        var seen = new List<LikeStatus>();
        likes.Changed += (_, e) => seen.Add(e.Status);

        Assert.True(await likes.ToggleLikeAsync("vid00000001"));

        Assert.Equal(LikeStatus.Like, likes.Get("vid00000001"));
        Assert.Equal([LikeStatus.Like], seen);
        Assert.EndsWith("/like/like?prettyPrint=false", Assert.Single(handler.Urls));
    }

    [Fact]
    public async Task Failure_reverts_status_and_reports_error()
    {
        var (likes, _) = Create(HttpStatusCode.InternalServerError);
        likes.Remember("vid00000001", LikeStatus.Like);
        var seen = new List<LikeStatus>();
        LikeFailedEventArgs? failed = null;
        likes.Changed += (_, e) => seen.Add(e.Status);
        likes.Failed += (_, e) => failed = e;

        Assert.False(await likes.ToggleLikeAsync("vid00000001"));

        Assert.Equal(LikeStatus.Like, likes.Get("vid00000001"));
        Assert.Equal([LikeStatus.Indifferent, LikeStatus.Like], seen);
        Assert.NotNull(failed);
        Assert.Equal(LikeStatus.Indifferent, failed!.Wanted);
        Assert.IsType<InnerTubeException>(failed.Error);
    }

    [Fact]
    public async Task Network_error_reverts_too()
    {
        var (likes, handler) = Create(HttpStatusCode.OK);
        handler.Throw = true;
        LikeFailedEventArgs? failed = null;
        likes.Failed += (_, e) => failed = e;

        Assert.False(await likes.ToggleDislikeAsync("vid00000001"));

        Assert.Equal(LikeStatus.Indifferent, likes.Get("vid00000001"));
        Assert.IsType<HttpRequestException>(failed?.Error);
    }

    [Fact]
    public async Task Toggles_switch_between_states()
    {
        var (likes, handler) = Create(HttpStatusCode.OK);
        await likes.ToggleLikeAsync("v");      // an
        await likes.ToggleDislikeAsync("v");   // Daumen runter ersetzt Daumen hoch
        await likes.ToggleDislikeAsync("v");   // wieder neutral
        Assert.Equal(LikeStatus.Indifferent, likes.Get("v"));
        Assert.Equal(["like/like", "like/dislike", "like/removelike"],
            handler.Urls.Select(u => u.Split("/v1/")[1].Split('?')[0]));
    }

    [Fact]
    public void Remember_reports_only_changes()
    {
        var (likes, _) = Create(HttpStatusCode.OK);
        var count = 0;
        likes.Changed += (_, _) => count++;
        likes.Remember("v", LikeStatus.Like);
        likes.Remember("v", LikeStatus.Like);
        likes.Remember("v", null);
        Assert.Equal(1, count);
        Assert.Null(likes.Get("other"));
    }

    [Fact]
    public async Task Own_rating_wins_over_stale_list_data()
    {
        var (likes, _) = Create(HttpStatusCode.OK);
        likes.Remember("v", LikeStatus.Indifferent);
        await likes.ToggleLikeAsync("v");
        likes.Remember("v", LikeStatus.Indifferent); // Titel aus einer vorher geladenen Liste
        Assert.Equal(LikeStatus.Like, likes.Get("v"));
    }

    [Fact]
    public async Task Unknown_status_is_fetched_once_via_next()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "next.json"));
        var handler = new InnerTubeClientTests.CapturingHandler(json);
        var likes = new LikeService(new YouTubeMusicApi(
            new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore()))));
        var changed = 0;
        likes.Changed += (_, _) => changed++;

        await likes.EnsureKnownAsync("vid00000001");
        await likes.EnsureKnownAsync("vid00000001");

        var (url, body) = Assert.Single(handler.Requests);
        Assert.EndsWith("/youtubei/v1/next?prettyPrint=false", url);
        Assert.Equal("vid00000001", body.GetProperty("videoId").GetString());
        Assert.Equal(LikeStatus.Indifferent, likes.Get("vid00000001"));
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Known_status_is_not_fetched()
    {
        var handler = new InnerTubeClientTests.CapturingHandler();
        var likes = new LikeService(new YouTubeMusicApi(
            new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore()))));
        likes.Remember("v", LikeStatus.Like);
        await likes.EnsureKnownAsync("v");
        Assert.Empty(handler.Requests);
    }

    private sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        public bool Throw { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Urls.Add(request.RequestUri!.ToString());
            if (Throw) throw new HttpRequestException("offline");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{}") });
        }
    }
}
