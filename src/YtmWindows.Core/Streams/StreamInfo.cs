using System.Collections.Concurrent;
using System.Globalization;
using System.Web;

namespace YtmWindows.Core.Streams;

public sealed record StreamInfo(
    string VideoId,
    Uri Url,
    string? Extension,
    string? Codec,
    TimeSpan? Duration,
    DateTimeOffset ExpiresAt,
    IReadOnlyDictionary<string, string> HttpHeaders,
    long? ContentLength = null)
{
    public string MimeType => Extension switch
    {
        "webm" => "audio/webm",
        "mp3" => "audio/mpeg",
        _ => "audio/mp4",
    };

    /// <summary>Dateigröße aus dem "clen"-Parameter der URL.</summary>
    public static long? LengthFromUrl(Uri url) =>
        long.TryParse(HttpUtility.ParseQueryString(url.Query)["clen"], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            ? n : null;

    /// <summary>Liest den "expire"-Parameter der googlevideo-URL (Unix-Sekunden), sonst 5 Stunden.</summary>
    public static DateTimeOffset ExpiryFromUrl(Uri url, DateTimeOffset now)
    {
        var expire = HttpUtility.ParseQueryString(url.Query)["expire"];
        if (expire is null)
        {
            // Manche URLs tragen Parameter im Pfad: /expire/1700000000/...
            var segs = url.AbsolutePath.Split('/');
            var i = Array.IndexOf(segs, "expire");
            if (i >= 0 && i + 1 < segs.Length) expire = segs[i + 1];
        }
        return long.TryParse(expire, NumberStyles.None, CultureInfo.InvariantCulture, out var unix)
            ? DateTimeOffset.FromUnixTimeSeconds(unix)
            : now.AddHours(5);
    }
}

public interface IStreamResolver
{
    Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default);
}

public class StreamResolveException(string message) : Exception(message);

/// <summary>
/// Cacht aufgelöste Stream-URLs bis kurz vor Ablauf und bündelt gleichzeitige Anfragen,
/// sodass Vorladen und Abspielen desselben Titels nur einen yt-dlp-Aufruf kosten.
/// </summary>
public sealed class StreamUrlCache(IStreamResolver inner, TimeProvider? time = null) : IStreamResolver
{
    private static readonly TimeSpan SafetyMargin = TimeSpan.FromMinutes(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<StreamInfo>>> _entries = new();

    public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
    {
        while (true)
        {
            var lazy = _entries.GetOrAdd(videoId, id => new Lazy<Task<StreamInfo>>(() => Fetch(id)));
            var task = lazy.Value;
            if (task.IsCompletedSuccessfully && task.Result.ExpiresAt - SafetyMargin <= _time.GetUtcNow())
            {
                _entries.TryRemove(new KeyValuePair<string, Lazy<Task<StreamInfo>>>(videoId, lazy));
                continue;
            }
            return task.WaitAsync(ct);
        }
    }

    /// <summary>Löst im Hintergrund auf, Fehler werden ignoriert.</summary>
    public void Prefetch(string videoId) => _ = ResolveAsync(videoId).ContinueWith(t => _ = t.Exception,
        TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>Alles vergessen, z. B. nach einem Wechsel der Audioqualität.</summary>
    public void Clear() => _entries.Clear();

    public void Invalidate(string videoId) => _entries.TryRemove(videoId, out _);

    private async Task<StreamInfo> Fetch(string videoId)
    {
        try
        {
            // Eigenes Token: ein abgebrochener Aufrufer soll das Vorladen für andere nicht abbrechen.
            return await inner.ResolveAsync(videoId, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            _entries.TryRemove(videoId, out _);
            throw;
        }
    }
}
