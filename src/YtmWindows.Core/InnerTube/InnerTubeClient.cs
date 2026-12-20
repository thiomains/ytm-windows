using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.InnerTube;

public class InnerTubeException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

public sealed class AuthExpiredException() : InnerTubeException("Die Anmeldung ist abgelaufen.", HttpStatusCode.Unauthorized);

/// <summary>Spricht die interne API von music.youtube.com (Client WEB_REMIX) an.</summary>
public sealed class InnerTubeClient(HttpClient http, SessionService session)
{
    private const string BaseUrl = "https://music.youtube.com/youtubei/v1/";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36";

    /// <summary>Ordner, in den rohe Antworten geschrieben werden (nur zur Fehlersuche, Umgebungsvariable YTM_DUMP=1).</summary>
    public string? DumpDirectory { get; set; }

    public string Language { get; set; } = SystemLanguage;
    public string Region { get; set; } = SafeRegion();

    private static string SystemLanguage => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    /// <summary>Sprache (hl) und Region (gl) der Inhalte; null = die des Systems. Gilt ab dem nächsten Aufruf.</summary>
    public void SetLocale(string? language, string? region)
    {
        Language = language ?? SystemLanguage;
        Region = region ?? SafeRegion();
    }

    public async Task<JsonDocument> PostAsync(string endpoint, JsonObject? body = null, string? query = null,
        CancellationToken ct = default)
    {
        try { return await SendAsync(endpoint, body, query, ct).ConfigureAwait(false); }
        catch (AuthExpiredException) when (session.Current is not null)
        {
            if (!await session.TryRefreshAsync().ConfigureAwait(false)) throw;
            Log.Info("Sitzung still erneuert, Anfrage wird wiederholt");
            return await SendAsync(endpoint, body, query, ct).ConfigureAwait(false);
        }
    }

    private async Task<JsonDocument> SendAsync(string endpoint, JsonObject? body, string? query, CancellationToken ct)
    {
        body ??= [];
        body["context"] = Context();
        var url = BaseUrl + endpoint + "?prettyPrint=false" + (query is null ? "" : "&" + query);

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        var s = session.Current;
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

        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (res.Headers.TryGetValues("Set-Cookie", out var setCookies)) session.ApplySetCookies(setCookies);

        var bytes = await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        Dump(endpoint, body, bytes);

        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new AuthExpiredException();
        if (!res.IsSuccessStatusCode)
        {
            var msg = TryErrorMessage(bytes) ?? res.ReasonPhrase ?? "Unbekannter Fehler";
            throw new InnerTubeException($"YouTube Music meldet {(int)res.StatusCode}: {msg}", res.StatusCode);
        }
        return JsonDocument.Parse(bytes);
    }

    /// <summary>
    /// GET an eine Statistik-URL (s.youtube.com) mit den Cookies der Sitzung, wie der Browser sie als Bild-Ping
    /// sendet. Rotierende Cookies aus der Antwort werden gespeichert.
    /// </summary>
    public async Task PingAsync(string url, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Origin", CookieSession.Origin);
        req.Headers.TryAddWithoutValidation("Referer", CookieSession.Origin + "/");
        if (session.Current is { } s) req.Headers.TryAddWithoutValidation("Cookie", s.CookieHeader(req.RequestUri!.Host));

        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (res.Headers.TryGetValues("Set-Cookie", out var setCookies)) session.ApplySetCookies(setCookies);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new AuthExpiredException();
        if (!res.IsSuccessStatusCode)
            throw new InnerTubeException($"Statistik-Aufruf meldet {(int)res.StatusCode}", res.StatusCode);
    }

    public Task<JsonDocument> BrowseAsync(string browseId, CancellationToken ct = default) =>
        BrowseAsync(browseId, null, ct);

    /// <summary>Browse mit <paramref name="params"/> aus der Antwort (Chips, „Mehr“-Links, Sortierung).</summary>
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

    // music.youtube.com akzeptiert datumsbasierte Versionen; ein paar Tage zurück ist sicher.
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
