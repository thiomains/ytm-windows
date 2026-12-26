using System.Net;
using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Tests;

public class InnerTubeClientTests
{
    [Fact]
    public async Task Browse_sends_params_only_when_given()
    {
        var handler = new CapturingHandler();
        var client = new InnerTubeClient(new HttpClient(handler), new SessionService(new NullStore()));

        (await client.BrowseAsync("FEmusic_home", "ggMPOg1uX1")).Dispose();
        (await client.BrowseAsync("FEmusic_home")).Dispose();

        Assert.EndsWith("/youtubei/v1/browse?prettyPrint=false", handler.Requests[0].Url);
        Assert.Equal("FEmusic_home", handler.Requests[0].Body.GetProperty("browseId").GetString());
        Assert.Equal("ggMPOg1uX1", handler.Requests[0].Body.GetProperty("params").GetString());
        Assert.Equal("WEB_REMIX", handler.Requests[0].Body.GetProperty("context").GetProperty("client").GetProperty("clientName").GetString());
        Assert.False(handler.Requests[1].Body.TryGetProperty("params", out _));
    }

    [Theory]
    [InlineData(LikeStatus.Like, "like/like")]
    [InlineData(LikeStatus.Dislike, "like/dislike")]
    [InlineData(LikeStatus.Indifferent, "like/removelike")]
    public async Task Rate_posts_to_like_endpoint_with_video_target(LikeStatus status, string endpoint)
    {
        var handler = new CapturingHandler();
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new NullStore())));

        await api.RateAsync("vid00000001", status);

        var (url, body) = Assert.Single(handler.Requests);
        Assert.EndsWith($"/youtubei/v1/{endpoint}?prettyPrint=false", url);
        Assert.Equal("vid00000001", body.GetProperty("target").GetProperty("videoId").GetString());
    }

    internal sealed class CapturingHandler(string response = "{}") : HttpMessageHandler
    {
        public List<(string Url, JsonElement Body)> Requests { get; } = [];

        /// <summary>Responses in sequence; if the sequence is empty, the response from the constructor is always returned.</summary>
        public Queue<string> Then { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var json = await request.Content!.ReadAsStringAsync(ct);
            Requests.Add((request.RequestUri!.ToString(), JsonDocument.Parse(json).RootElement.Clone()));
            var answer = Then.Count > 0 ? Then.Dequeue() : response;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) };
        }
    }

    internal sealed class NullStore : ISessionStore
    {
        public CookieSession? Load() => null;
        public void Save(CookieSession session) { }
        public void Delete() { }
    }
}
