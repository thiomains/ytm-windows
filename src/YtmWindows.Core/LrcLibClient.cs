using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core;

/// <summary>
/// Time-stamped lyrics from LRCLIB (https://lrclib.net), a free community database without sign-in. YouTube Music
/// only gives them to its mobile apps. A request carries artist, title and length of the song, nothing about the user.
/// </summary>
/// <param name="userAgent">Name, version and project page of the app; LRCLIB asks every client to say who it is.</param>
/// <param name="appId">ID of the app registered at LRCLIB, for higher limits; an ID it does not know gets a 401.</param>
public sealed partial class LrcLibClient(HttpClient http, string userAgent, string? appId = null, TimeProvider? time = null)
{
    private const string Api = "https://lrclib.net/api/";
    private static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long _pausedUntil; // UTC ticks; LRCLIB had too many requests and wants none before
    /// <summary>Lyrics of a version with another length (live, video with intro) would run out of step.</summary>
    private const double MaxDifference = 2;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Lines with time stamps, or null if LRCLIB has none for a version of this length.</summary>
    public async Task<IReadOnlyList<LyricsLine>?> FindAsync(string title, string artist, TimeSpan duration, CancellationToken ct = default)
    {
        if (title.Length == 0 || artist.Length == 0 || duration < TimeSpan.FromSeconds(1)) return null;
        // One slow answer must not hold back the plain lyrics for long
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            var seconds = Math.Round(duration.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            using (var exact = await GetAsync($"get?{Query(title, artist)}&duration={seconds}", limit.Token).ConfigureAwait(false))
            {
                if (exact is not null && Lines(exact.RootElement, duration) is { } lines) return lines;
            }

            var clean = CleanTitle(title, artist);
            using var search = await GetAsync($"search?{Query(clean, artist)}", limit.Token).ConfigureAwait(false);
            return search is null ? null : Best(search.RootElement, clean, artist, duration);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("LRCLIB did not answer in time.");
        }
    }

    /// <summary>The synced result closest in length whose title and artist are really the ones asked for.</summary>
    internal static IReadOnlyList<LyricsLine>? Best(JsonElement results, string title, string artist, TimeSpan duration)
    {
        string wantedTitle = Fold(CleanTitle(title, artist)), wantedArtist = Fold(artist);
        if (results.ValueKind != JsonValueKind.Array || wantedTitle.Length == 0) return null;
        return results.EnumerateArray()
            .Where(r => Fold(CleanTitle(Text(r, "trackName"), artist)) == wantedTitle && SameArtist(Fold(Text(r, "artistName")), wantedArtist))
            .OrderBy(r => Math.Abs(Length(r) - duration.TotalSeconds))
            .Select(r => Lines(r, duration))
            .FirstOrDefault(l => l is not null);
    }

    /// <summary>
    /// Title without what only YouTube adds: "Artist - " in front, "(Official Video)", "(feat. …)" and the like.
    /// "(Live)" or "(Remix)" stay, they are other versions.
    /// </summary>
    internal static string CleanTitle(string title, string artist)
    {
        var clean = Extras().Replace(title, "").Trim();
        foreach (var dash in new[] { " - ", " – " })
            if (clean.StartsWith(artist + dash, StringComparison.OrdinalIgnoreCase)) clean = clean[(artist.Length + dash.Length)..].Trim();
        return clean.Length > 0 ? clean : title;
    }

    private static IReadOnlyList<LyricsLine>? Lines(JsonElement record, TimeSpan duration) =>
        Math.Abs(Length(record) - duration.TotalSeconds) <= MaxDifference + 0.5 // the length on YouTube is in full seconds
        && LrcParser.Parse(Text(record, "syncedLyrics")) is { Count: > 0 } lines ? lines : null;

    private static double Length(JsonElement record) =>
        record.ValueKind == JsonValueKind.Object && record.TryGetProperty("duration", out var d)
        && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : double.MaxValue;

    private static string Text(JsonElement record, string name) =>
        record.ValueKind == JsonValueKind.Object && record.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static bool SameArtist(string a, string b) =>
        a.Length > 0 && b.Length > 0 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal));

    /// <summary>Letters and digits in lower case without accents, for comparing names.</summary>
    private static string Fold(string text) => string.Concat(text.Normalize(NormalizationForm.FormKD)
        .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    private static string Query(string title, string artist) =>
        $"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";

    private async Task<JsonDocument?> GetAsync(string path, CancellationToken ct)
    {
        if (_time.GetUtcNow().UtcTicks < Interlocked.Read(ref _pausedUntil))
            throw new HttpRequestException("LRCLIB had too many requests and is not asked for a while.", null, HttpStatusCode.TooManyRequests);
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        if (appId is not null) request.Headers.TryAddWithoutValidation("Lrclib-App-Id", appId);
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode == HttpStatusCode.TooManyRequests) Pause(response.Headers.RetryAfter);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>Up to 30 % longer than asked for, as LRCLIB wants it, so that not all clients come back at once.</summary>
    private void Pause(RetryConditionHeaderValue? retryAfter)
    {
        var now = _time.GetUtcNow();
        var wait = retryAfter?.Delta ?? (retryAfter?.Date - now) ?? DefaultPause;
        if (wait > TimeSpan.Zero) Interlocked.Exchange(ref _pausedUntil, (now + wait * (1 + Random.Shared.NextDouble() * 0.3)).UtcTicks);
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*\b(official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|feat|ft|featuring|hd|4k|musikvideo|offiziell(es)?)\b[^\)\]]*[\)\]]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Extras();
}
