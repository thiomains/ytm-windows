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
    /// <summary>Loudness in dB (positive = louder than YouTube's reference), null if the run did not tell it.</summary>
    public double? LoudnessDb { get; init; }

    public string MimeType => MimeTypeOf(Extension);

    public static string MimeTypeOf(string? extension) => extension switch
    {
        "webm" => "audio/webm",
        "mp3" => "audio/mpeg",
        _ => "audio/mp4",
    };

    /// <summary>The headers the player sends along; the URL needs no others.</summary>
    public IReadOnlyDictionary<string, string>? PlayerHeaders => HttpHeaders.TryGetValue("User-Agent", out var ua)
        ? new Dictionary<string, string> { ["User-Agent"] = ua }
        : null;

    /// <summary>
    /// Says which audio file the URL leads to (format, size and time of the last change). Two URLs with the same id
    /// deliver the same bytes. Null if the URL does not tell.
    /// </summary>
    public string? FileId
    {
        get
        {
            var q = HttpUtility.ParseQueryString(Url.Query);
            return q["itag"] is { } itag && q["clen"] is { } size && q["lmt"] is { } changed ? $"{itag}-{size}-{changed}" : null;
        }
    }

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

/// <summary>Resolves songs nobody has clicked yet: cheaply, or not at all.</summary>
public interface IBackgroundStreamResolver
{
    bool CanResolveInBackground { get; }
    Task<StreamInfo> ResolveInBackgroundAsync(string videoId, CancellationToken ct = default);
}

public class StreamResolveException(string message) : Exception(message)
{
    /// <summary>YouTube wants fewer requests from this account or address ("rate-limited", "not a bot").</summary>
    public bool IsRateLimit =>
        Message.Contains("rate-limit", StringComparison.OrdinalIgnoreCase)
        || Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
        || Message.Contains("HTTP Error 429", StringComparison.OrdinalIgnoreCase)
        || Message.Contains("not a bot", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Cacht aufgelöste Stream-URLs bis kurz vor Ablauf und bündelt gleichzeitige Anfragen,
/// sodass Vorladen und Abspielen desselben Titels nur einen yt-dlp-Aufruf kosten.
/// </summary>
public sealed class StreamUrlCache : IStreamResolver
{
    private static readonly TimeSpan SafetyMargin = TimeSpan.FromMinutes(10);
    private readonly IStreamResolver _inner;
    private readonly TimeProvider _time;
    private readonly StreamCacheFile? _file;
    private readonly Func<string>? _key;
    private readonly ConcurrentDictionary<string, Lazy<Task<StreamInfo>>> _entries = new();
    private readonly ConcurrentDictionary<string, Task<StreamInfo>> _background = new();
    private int _resolving;
    private int _generation;

    /// <summary>
    /// A click does not wait longer than this for a background run of the same song. Usually that takes half a second,
    /// but two when the background process has to start first; the process waiting for clicks is faster then.
    /// </summary>
    internal TimeSpan MaxBackgroundWait { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>A song someone wants to hear now (or next) is being resolved.</summary>
    public bool IsResolving => Volatile.Read(ref _resolving) > 0;

    /// <summary>When YouTube last refused a song because of too many requests.</summary>
    public DateTimeOffset? RateLimitedAt { get; private set; }

    /// <param name="file">Optional: gemerkte Adressen überstehen einen Neustart.</param>
    /// <param name="key">Welche Einstellung die Adressen prägt (z. B. das yt-dlp-Format); bei Änderung gelten alte nicht mehr.</param>
    public StreamUrlCache(IStreamResolver inner, TimeProvider? time = null, StreamCacheFile? file = null, Func<string>? key = null)
    {
        _inner = inner;
        _time = time ?? TimeProvider.System;
        _file = file;
        _key = key;
        if (file is null) return;
        foreach (var info in file.Load(key?.Invoke() ?? "", _time.GetUtcNow() + SafetyMargin))
            _entries[info.VideoId] = new Lazy<Task<StreamInfo>>(Task.FromResult(info));
    }

    public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
    {
        while (true)
        {
            var lazy = _entries.GetOrAdd(videoId, id => new Lazy<Task<StreamInfo>>(() => FetchAndRemember(id)));
            var task = lazy.Value;
            if (task.IsCompletedSuccessfully && task.Result.ExpiresAt - SafetyMargin <= _time.GetUtcNow())
            {
                _entries.TryRemove(new KeyValuePair<string, Lazy<Task<StreamInfo>>>(videoId, lazy));
                continue;
            }
            return task.WaitAsync(ct);
        }
    }

    /// <summary>The song if it is ready to play, otherwise null (nothing is started).</summary>
    public StreamInfo? TryGet(string videoId) =>
        _entries.TryGetValue(videoId, out var lazy) && lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully
        && lazy.Value.Result.ExpiresAt - SafetyMargin > _time.GetUtcNow() ? lazy.Value.Result : null;

    public bool CanResolveInBackground => _inner is IBackgroundStreamResolver { CanResolveInBackground: true };

    /// <summary>
    /// Resolves a song nobody has clicked yet. If it fails, nothing is remembered: a click then tries everything.
    /// </summary>
    public async Task<StreamInfo> ResolveInBackgroundAsync(string videoId, CancellationToken ct = default)
    {
        if (TryGet(videoId) is { } known) return known;
        if (_inner is not IBackgroundStreamResolver inner) throw new StreamResolveException("No background resolver.");
        var generation = _generation;
        try
        {
            var task = inner.ResolveInBackgroundAsync(videoId, ct);
            _background[videoId] = task;
            var info = await task.ConfigureAwait(false);
            if (generation != _generation) return info; // the quality has changed meanwhile
            _entries.TryAdd(videoId, new Lazy<Task<StreamInfo>>(Task.FromResult(info)));
            Persist();
            return info;
        }
        catch (StreamResolveException ex) when (ex.IsRateLimit)
        {
            RateLimitedAt = _time.GetUtcNow();
            throw;
        }
        finally { _background.TryRemove(videoId, out _); }
    }

    /// <summary>Löst im Hintergrund auf, Fehler werden ignoriert.</summary>
    public async Task<StreamInfo?> PrefetchAsync(string videoId)
    {
        try { return await ResolveAsync(videoId).ConfigureAwait(false); }
        catch (Exception ex)
        {
            Log.Info($"Could not prefetch {videoId}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Alles vergessen, z. B. nach einem Wechsel der Audioqualität.</summary>
    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _background.Clear();
        _entries.Clear();
        Persist();
    }

    public void Invalidate(string videoId) => _entries.TryRemove(videoId, out _);

    private Task<StreamInfo> FetchAndRemember(string videoId)
    {
        var task = Fetch(videoId);
        _ = task.ContinueWith(_ => Persist(), TaskContinuationOptions.OnlyOnRanToCompletion);
        return task;
    }

    private async Task<StreamInfo> Fetch(string videoId)
    {
        Interlocked.Increment(ref _resolving);
        try
        {
            if (await FromBackground(videoId).ConfigureAwait(false) is { } ready) return ready;
            // Eigenes Token: ein abgebrochener Aufrufer soll das Vorladen für andere nicht abbrechen.
            var info = await _inner.ResolveAsync(videoId, CancellationToken.None).ConfigureAwait(false);
            return info;
        }
        catch (Exception ex)
        {
            if (ex is StreamResolveException { IsRateLimit: true }) RateLimitedAt = _time.GetUtcNow();
            _entries.TryRemove(videoId, out _);
            throw;
        }
        finally { Interlocked.Decrement(ref _resolving); }
    }

    /// <summary>The result of a background run for the same song that is already under way.</summary>
    private async Task<StreamInfo?> FromBackground(string videoId)
    {
        if (!_background.TryGetValue(videoId, out var running)) return null;
        try { return await running.WaitAsync(MaxBackgroundWait).ConfigureAwait(false); }
        catch (Exception ex) when (ex is StreamResolveException or TimeoutException or OperationCanceledException or IOException)
        {
            return null;
        }
    }

    private void Persist()
    {
        if (_file is null) return;
        var now = _time.GetUtcNow() + SafetyMargin;
        var live = _entries.Values
            .Where(l => l.IsValueCreated && l.Value.IsCompletedSuccessfully && l.Value.Result.ExpiresAt > now)
            .Select(l => l.Value.Result)
            .ToList();
        _file.Save(_key?.Invoke() ?? "", live);
    }
}

/// <summary>Speichert aufgelöste Stream-Adressen als JSON, damit der erste Titel nach einem Neustart sofort startet.</summary>
public sealed class StreamCacheFile(string path)
{
    private readonly Lock _gate = new();

    private sealed record Entry(string VideoId, string Url, string? Extension, string? Codec, double? DurationSeconds,
        DateTimeOffset ExpiresAt, Dictionary<string, string> Headers, long? ContentLength, double? LoudnessDb = null);

    private sealed record Content(string Key, List<Entry> Entries);

    public IReadOnlyList<StreamInfo> Load(string key, DateTimeOffset validUntilAtLeast)
    {
        try
        {
            lock (_gate)
            {
                if (!File.Exists(path)) return [];
                var content = System.Text.Json.JsonSerializer.Deserialize<Content>(File.ReadAllText(path));
                if (content is null || content.Key != key) return [];
                return content.Entries
                    .Where(e => e.ExpiresAt > validUntilAtLeast && Uri.TryCreate(e.Url, UriKind.Absolute, out _))
                    .Select(e => new StreamInfo(e.VideoId, new Uri(e.Url), e.Extension, e.Codec,
                        e.DurationSeconds is { } d ? TimeSpan.FromSeconds(d) : null, e.ExpiresAt, e.Headers, e.ContentLength)
                    { LoudnessDb = e.LoudnessDb })
                    .ToList();
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            Log.Error("Could not read cached stream URLs", ex);
            return [];
        }
    }

    public void Save(string key, IEnumerable<StreamInfo> infos)
    {
        try
        {
            var content = new Content(key, infos.Select(i => new Entry(i.VideoId, i.Url.AbsoluteUri, i.Extension, i.Codec,
                i.Duration?.TotalSeconds, i.ExpiresAt, i.HttpHeaders.Where(h => h.Key == "User-Agent").ToDictionary(h => h.Key, h => h.Value), // nur das nutzt der Player
                i.ContentLength, i.LoudnessDb)).ToList());
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(content));
                File.Move(tmp, path, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not save stream URLs", ex);
        }
    }
}
