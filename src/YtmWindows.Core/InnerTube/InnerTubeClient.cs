using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.InnerTube;

public class InnerTubeException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

public sealed class AuthExpiredException() : InnerTubeException("The sign-in has expired.", HttpStatusCode.Unauthorized);

/// <summary>Talks to the internal API of music.youtube.com (client WEB_REMIX).</summary>
public sealed class InnerTubeClient(HttpClient http, SessionService session)
{
    private const string BaseUrl = "https://music.youtube.com/youtubei/v1/";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36";

    /// <summary>Folder that raw responses are written to (only for debugging, environment variable YTM_DUMP=1).</summary>
    public string? DumpDirectory { get; set; }

    public string Language { get; set; } = SystemLanguage;
    public string Region { get; set; } = SafeRegion();

    private static string SystemLanguage => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    /// <summary>Language (hl) and region (gl) of the content; null = those of the system. Applies from the next call on.</summary>
    public void SetLocale(string? language, string? region)
    {
        Language = language ?? SystemLanguage;
        Region = region ?? SafeRegion();
    }

    /// <summary>Sends a request. If the sign-in has expired it is renewed silently, and the request goes out again.</summary>
    /// <param name="acceptSignedOut">Also return an answer for somebody who is not signed in, for callers that ask just that.</param>
    /// <exception cref="AuthExpiredException">The sign-in has expired and cannot be renewed.</exception>
    public async Task<JsonDocument> PostAsync(string endpoint, JsonObject? body = null, string? query = null,
        CancellationToken ct = default, bool acceptSignedOut = false)
    {
        var used = session.Current;
        try { return await SendAsync(endpoint, body, query, used, acceptSignedOut, ct).ConfigureAwait(false); }
        catch (AuthExpiredException) when (used is not null)
        {
            if (!await session.TryRefreshAsync(used).ConfigureAwait(false))
            {
                ThrowIfEnded(used);
                throw;
            }
        }
        if (session.Current is not { } renewed) throw SignedOut();
        try { return await SendAsync(endpoint, body, query, renewed, acceptSignedOut, ct).ConfigureAwait(false); }
        catch (AuthExpiredException)
        {
            ThrowIfEnded(renewed);
            session.RenewalWasUseless();
            throw;
        }
    }

    /// <summary>
    /// The user has signed out while the request was on its way. Nobody waits for the answer any more, and "expired" would be wrong:
    /// it would put the message over the sign-in page.
    /// </summary>
    private void ThrowIfEnded(CookieSession used)
    {
        if (session.HasEnded(used)) throw SignedOut();
    }

    private static OperationCanceledException SignedOut() => new("Signed out in the meantime.");

    private async Task<JsonDocument> SendAsync(string endpoint, JsonObject? body, string? query, CookieSession? s,
        bool acceptSignedOut, CancellationToken ct)
    {
        body ??= [];
        body["context"] = Context();
        var url = BaseUrl + endpoint + "?prettyPrint=false" + (query is null ? "" : "&" + query);

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept-Language", $"{Language},{Language}-{Region};q=0.9,en;q=0.8");
        req.Headers.TryAddWithoutValidation("Origin", CookieSession.Origin);
        req.Headers.TryAddWithoutValidation("X-Origin", CookieSession.Origin);
        req.Headers.TryAddWithoutValidation("Referer", CookieSession.Origin + "/");
        req.Headers.TryAddWithoutValidation("X-Goog-AuthUser", "0");
        req.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "67");
        req.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", ClientVersion);
        if (s is not null)
        {
            req.Headers.TryAddWithoutValidation("Cookie", s.CookieHeader());
            if (s.AuthorizationHeader() is { } auth) req.Headers.TryAddWithoutValidation("Authorization", auth);
        }

        using var res = await RequestAsync(req, ct).ConfigureAwait(false);
        if (res.Headers.TryGetValues("Set-Cookie", out var setCookies)) session.ApplySetCookies(setCookies, s);

        var bytes = await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        Dump(endpoint, body, bytes);

        if (!res.IsSuccessStatusCode) Log.Info($"YouTube answered {NameOf(endpoint, body)} with {(int)res.StatusCode}");
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new AuthExpiredException();
        if (!res.IsSuccessStatusCode)
        {
            var msg = TryErrorMessage(bytes) ?? res.ReasonPhrase ?? "Unknown error";
            throw new InnerTubeException($"YouTube Music returned {(int)res.StatusCode}: {msg}", res.StatusCode);
        }
        var answer = JsonDocument.Parse(bytes);
        if (acceptSignedOut || s is not { HasAuthCookies: true } || !IsSignedOut(answer.RootElement)) return answer;
        answer.Dispose();
        Log.Info($"YouTube answered {NameOf(endpoint, body)} as if nobody was signed in");
        throw new AuthExpiredException();
    }

    /// <summary>For the log: which request it was, without the ID of a list or an artist.</summary>
    private static string NameOf(string endpoint, JsonObject body)
    {
        const string own = "FEmusic_";
        return body["browseId"]?.GetValue<string>() is { } id && id.StartsWith(own, StringComparison.Ordinal) ? $"{endpoint} {id[own.Length..]}" : endpoint;
    }

    /// <summary>
    /// With cookies that have expired YouTube does not refuse a request. It answers with 200 and what somebody without an account
    /// gets, for example an empty library, and only the tracking parameters tell. Without them the answer counts as signed in.
    /// </summary>
    internal static bool IsSignedOut(JsonElement root) =>
        root.P("responseContext").P("serviceTrackingParams").Arr()
            .SelectMany(service => service.P("params").Arr())
            .Any(p => p.P("key").Str() == "logged_in" && p.P("value").Str() == "0");

    /// <summary>
    /// HttpClient reports its time limit as a cancellation. Callers ignore those, because they cancel requests themselves, and
    /// the page would stay empty without a word.
    /// </summary>
    private async Task<HttpResponseMessage> RequestAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try { return await http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException("YouTube Music did not answer in time.", ex);
        }
    }

    /// <summary>
    /// GET to a statistics URL (s.youtube.com) with the cookies of the session, as the browser sends it as an image
    /// ping. Rotating cookies from the response are saved.
    /// </summary>
    public async Task PingAsync(string url, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Origin", CookieSession.Origin);
        req.Headers.TryAddWithoutValidation("Referer", CookieSession.Origin + "/");
        var s = session.Current;
        if (s is not null) req.Headers.TryAddWithoutValidation("Cookie", s.CookieHeader(req.RequestUri!.Host));

        using var res = await RequestAsync(req, ct).ConfigureAwait(false);
        if (res.Headers.TryGetValues("Set-Cookie", out var setCookies)) session.ApplySetCookies(setCookies, s);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new AuthExpiredException();
        if (!res.IsSuccessStatusCode)
            throw new InnerTubeException($"Stats request returned {(int)res.StatusCode}", res.StatusCode);
    }

    public Task<JsonDocument> BrowseAsync(string browseId, CancellationToken ct = default) =>
        BrowseAsync(browseId, null, ct);

    /// <summary>Browse with <paramref name="params"/> from the response (chips, "More" links, sort order).</summary>
    public Task<JsonDocument> BrowseAsync(string browseId, string? @params, CancellationToken ct = default)
    {
        var body = new JsonObject { ["browseId"] = browseId };
        if (!string.IsNullOrEmpty(@params)) body["params"] = @params;
        return PostAsync("browse", body, ct: ct);
    }

    public Task<JsonDocument> ContinueAsync(string endpoint, ContinuationToken token, CancellationToken ct = default)
    {
        if (token.IsLegacy)
        {
            var t = Uri.EscapeDataString(token.Token);
            return PostAsync(endpoint, query: $"ctoken={t}&continuation={t}&type=next", ct: ct);
        }
        return PostAsync(endpoint, new JsonObject { ["continuation"] = token.Token }, ct: ct);
    }

    private JsonObject Context() => new()
    {
        ["client"] = new JsonObject
        {
            ["clientName"] = "WEB_REMIX",
            ["clientVersion"] = ClientVersion,
            ["hl"] = Language,
            ["gl"] = Region,
            ["userAgent"] = UserAgent,
        },
        ["user"] = new JsonObject(),
    };

    // music.youtube.com accepts date-based versions; a few days back is safe.
    internal static string ClientVersion { get; } = $"1.{DateTime.UtcNow.AddDays(-3):yyyyMMdd}.01.00";

    private static string SafeRegion()
    {
        try { return RegionInfo.CurrentRegion.TwoLetterISORegionName; }
        catch { return "DE"; }
    }

    private static string? TryErrorMessage(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.GetProperty("error").GetProperty("message").GetString();
        }
        catch { return null; }
    }

    private void Dump(string endpoint, JsonObject body, byte[] bytes)
    {
        if (DumpDirectory is null) return;
        try
        {
            Directory.CreateDirectory(DumpDirectory);
            var id = body["browseId"]?.GetValue<string>() ?? (body["continuation"] is not null ? "cont" : "");
            var name = $"{DateTime.Now:HHmmss-fff}_{endpoint.Replace('/', '_')}_{id}.json";
            File.WriteAllBytes(Path.Combine(DumpDirectory, string.Concat(name.Split(Path.GetInvalidFileNameChars()))), bytes);
        }
        catch (IOException) { }
    }
}
