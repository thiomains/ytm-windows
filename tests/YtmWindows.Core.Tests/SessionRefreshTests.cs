using System.Net;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;

namespace YtmWindows.Core.Tests;

public class SessionRefreshTests
{
    private static CookieSession WithAuth() => new()
    {
        Cookies = [new SessionCookie("SAPISID", "x", ".youtube.com", "/", null, true, false)],
    };

    private sealed class Handler : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(++Calls == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK)
            { Content = new StringContent("{}") });
    }

    [Fact]
    public async Task Expired_session_is_refreshed_silently_and_request_repeated()
    {
        var session = new SessionService(new InnerTubeClientTests.NullStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(WithAuth()); };
        var handler = new Handler();
        var client = new InnerTubeClient(new HttpClient(handler), session);

        (await client.PostAsync("browse")).Dispose();

        Assert.Equal(1, refreshed);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Failed_refresh_still_reports_expired_and_is_not_retried_at_once()
    {
        var session = new SessionService(new InnerTubeClientTests.NullStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(null); };
        var client = new InnerTubeClient(new HttpClient(new Handler()), session);

        await Assert.ThrowsAsync<AuthExpiredException>(() => client.PostAsync("browse"));
        Assert.False(await session.TryRefreshAsync());

        Assert.Equal(1, refreshed);
    }
}
