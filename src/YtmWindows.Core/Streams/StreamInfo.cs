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
public sealed class StreamUrlCache : IStreamResolver
{
    private static readonly TimeSpan SafetyMargin = TimeSpan.FromMinutes(10);
    private readonly IStreamResolver _inner;
    private readonly TimeProvider _time;
    private readonly StreamCacheFile? _file;
    private readonly Func<string>? _key;
    private readonly ConcurrentDictionary<string, Lazy<Task<StreamInfo>>> _entries = new();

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

    /// <summary>Löst nacheinander im Hintergrund auf (ein yt-dlp-Aufruf gleichzeitig), Fehler werden ignoriert.</summary>
    public async Task PrefetchSequentialAsync(IEnumerable<string> videoIds, CancellationToken ct = default)
    {
        foreach (var id in videoIds)
        {
            try { await ResolveAsync(id, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Info($"Vorladen von {id} fehlgeschlagen: {ex.Message}"); }
        }
    }

    /// <summary>Löst im Hintergrund auf, Fehler werden ignoriert.</summary>
    public void Prefetch(string videoId) => _ = ResolveAsync(videoId).ContinueWith(t => _ = t.Exception,
        TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>Alles vergessen, z. B. nach einem Wechsel der Audioqualität.</summary>
    public void Clear()
    {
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
        try
        {
            // Eigenes Token: ein abgebrochener Aufrufer soll das Vorladen für andere nicht abbrechen.
            var info = await _inner.ResolveAsync(videoId, CancellationToken.None).ConfigureAwait(false);
            return info;
        }
        catch
        {
            _entries.TryRemove(videoId, out _);
            throw;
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
        DateTimeOffset ExpiresAt, Dictionary<string, string> Headers, long? ContentLength);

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
                        e.DurationSeconds is { } d ? TimeSpan.FromSeconds(d) : null, e.ExpiresAt, e.Headers, e.ContentLength))
                    .ToList();
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            Log.Error("Gemerkte Stream-Adressen nicht lesbar", ex);
            return [];
        }
    }

    public void Save(string key, IEnumerable<StreamInfo> infos)
    {
        try
        {
            var content = new Content(key, infos.Select(i => new Entry(i.VideoId, i.Url.AbsoluteUri, i.Extension, i.Codec,
                i.Duration?.TotalSeconds, i.ExpiresAt, i.HttpHeaders.Where(h => h.Key == "User-Agent").ToDictionary(h => h.Key, h => h.Value), // nur das nutzt der Player
                i.ContentLength)).ToList());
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
            Log.Error("Stream-Adressen nicht gespeichert", ex);
        }
    }
}
