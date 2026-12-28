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

    // What YouTube sends, cut down to the part that matters
    private static string Answer(bool signedIn) => $$$"""
        {"responseContext":{"serviceTrackingParams":[
            {"service":"CSI","params":[{"key":"c","value":"WEB_REMIX"}]},
            {"service":"GFEEDBACK","params":[{"key":"logged_in","value":"{{{(signedIn ? 1 : 0)}}}"}]}]}}
        """;

    /// <summary>Always 200; signed in only with the cookie of the fresh session.</summary>
    private sealed class SilentlySignedOutHandler : HttpMessageHandler
    {
        public int Calls;
        public Func<Task>? OnCall;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var isFresh = request.Headers.TryGetValues("Cookie", out var cookie) && cookie.Single().Contains("fresh");
            if (OnCall is not null) await OnCall();
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer(isFresh)) };
            if (!isFresh) response.Headers.Add("Set-Cookie", "SAPISID=; Domain=.youtube.com");
            return response;
        }
    }

    private static CookieSession Fresh() => CookieSession.FromCookieHeader("SAPISID=fresh");

    [Fact]
    public async Task An_answer_for_nobody_renews_the_session_and_repeats_the_request()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(Fresh()); };
        var handler = new SilentlySignedOutHandler();
        var client = new InnerTubeClient(new HttpClient(handler), session);

        using var answer = await client.PostAsync("browse");
        (await client.PostAsync("browse")).Dispose();

        Assert.False(InnerTubeClient.IsSignedOut(answer.RootElement));
        Assert.Equal(1, refreshed);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task A_renewal_that_does_not_help_is_not_repeated_with_every_request()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(WithAuth()); };
        var client = new InnerTubeClient(new HttpClient(new SilentlySignedOutHandler()), session);

        await Assert.ThrowsAsync<AuthExpiredException>(() => client.PostAsync("browse"));
        await Assert.ThrowsAsync<AuthExpiredException>(() => client.PostAsync("browse"));

        Assert.Equal(1, refreshed);
    }

    [Fact]
    public async Task A_session_renewed_meanwhile_is_used_without_renewing_it_again()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(Fresh()); };
        var handler = new SilentlySignedOutHandler();
        handler.OnCall = async () => { if (handler.Calls == 1) await session.TryRefreshAsync(); }; // by another request

        (await new InnerTubeClient(new HttpClient(handler), session).PostAsync("browse")).Dispose();

        Assert.Equal(1, refreshed);
        Assert.Equal(2, handler.Calls);
        Assert.Equal("fresh", session.Current!.Get("SAPISID")); // the late answer to the old session has cookies as well
    }

    [Fact]
    public async Task All_requests_of_a_page_share_one_renewal()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = async () => { refreshed++; await Task.Delay(20); return Fresh(); };
        var handler = new SilentlySignedOutHandler();
        var client = new InnerTubeClient(new HttpClient(handler), session);

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.PostAsync("browse")));

        Assert.All(answers, a => Assert.False(InnerTubeClient.IsSignedOut(a.RootElement)));
        Assert.Equal(1, refreshed);
    }

    /// <summary>For example a like: the account that has signed in since then may be somebody else's.</summary>
    [Fact]
    public async Task A_request_from_before_signing_out_is_not_repeated_for_the_next_account()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(Fresh()); };
        var handler = new SilentlySignedOutHandler();
        handler.OnCall = () => { session.SignOut(); session.SignIn(Fresh()); return Task.CompletedTask; };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new InnerTubeClient(new HttpClient(handler), session).PostAsync("like/like"));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, refreshed);
    }

    [Fact]
    public async Task Signing_out_while_the_session_is_renewed_is_no_expired_sign_in()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        session.Refresher = () => { session.SignOut(); return Task.FromResult<CookieSession?>(Fresh()); };
        var handler = new SilentlySignedOutHandler();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new InnerTubeClient(new HttpClient(handler), session).PostAsync("browse"));

        Assert.Null(session.Current);
        Assert.Equal(1, handler.Calls);
    }

    /// <summary>YouTube refuses changes for somebody who is not signed in with 401, so nothing is done twice.</summary>
    [Fact]
    public async Task A_refused_change_goes_out_again_with_the_same_content()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        session.Refresher = () => Task.FromResult<CookieSession?>(Fresh());
        var handler = new Refusing();

        await new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), session)).RateAsync("vid00000001", Models.LikeStatus.Like);

        Assert.Equal(2, handler.Bodies.Count);
        Assert.Equal(handler.Bodies[0], handler.Bodies[1]);
    }

    private sealed class Refusing : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(Bodies.Count == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }

    [Fact]
    public async Task Asking_who_is_signed_in_and_requests_without_a_session_renew_nothing()
    {
        var session = new SessionService(new MemoryStore());
        var refreshed = 0;
        session.Refresher = () => { refreshed++; return Task.FromResult<CookieSession?>(Fresh()); };
        var client = new InnerTubeClient(new HttpClient(new SilentlySignedOutHandler()), session);

        (await client.PostAsync("browse")).Dispose();
        session.SignIn(WithAuth());
        Assert.Null(await new YouTubeMusicApi(client).GetAccountAsync());

        Assert.Equal(0, refreshed);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"responseContext":{"serviceTrackingParams":[{"service":"GFEEDBACK"}]}}""")]
    [InlineData("[]")]
    public void An_answer_that_does_not_tell_counts_as_signed_in(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.False(InnerTubeClient.IsSignedOut(doc.RootElement));
    }

    [Fact]
    public async Task Signing_out_during_a_silent_renewal_stays_signed_out()
    {
        var store = new MemoryStore();
        var session = new SessionService(store);
        session.SignIn(WithAuth());
        var browser = new TaskCompletionSource<CookieSession?>();
        session.Refresher = () => browser.Task;
        var renewal = session.TryRefreshAsync();

        session.SignOut();
        browser.SetResult(WithAuth());

        Assert.False(await renewal);
        Assert.Null(session.Current);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task Nothing_is_renewed_silently_after_signing_out()
    {
        var session = new SessionService(new MemoryStore());
        session.SignIn(WithAuth());
        var asked = 0;
        session.Refresher = () => { asked++; return Task.FromResult<CookieSession?>(WithAuth()); };

        session.SignOut();

        Assert.False(await session.TryRefreshAsync());
        Assert.Equal(0, asked);
    }

    private sealed class MemoryStore : ISessionStore
    {
        public CookieSession? Saved;
        public CookieSession? Load() => Saved;
        public void Save(CookieSession session) => Saved = session;
        public void Delete() => Saved = null;
    }
}
