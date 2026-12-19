using YtmWindows.Core.Models;

namespace YtmWindows.Core;

public sealed record LikeChangedEventArgs(string VideoId, LikeStatus Status);

public sealed record LikeFailedEventArgs(string VideoId, LikeStatus Wanted, Exception Error);

/// <summary>
/// Bewertungen je Titel (Singleton). Änderungen erscheinen sofort (optimistisch); schlägt der Aufruf
/// fehl, springt der Status zurück und <see cref="Failed"/> meldet den Fehler. Die Events kommen im
/// Kontext des Aufrufers (in der App also auf dem UI-Thread).
/// </summary>
public sealed class LikeService(YouTubeMusicApi api)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, LikeStatus> _status = [];
    private readonly Dictionary<string, int> _versions = [];
    private readonly Dictionary<string, int> _inFlight = [];
    // Titel, die in dieser Sitzung selbst bewertet wurden: ältere Antworten dürfen sie nicht überschreiben
    private readonly HashSet<string> _userSet = [];
    private readonly HashSet<string> _fetching = [];

    public event EventHandler<LikeChangedEventArgs>? Changed;
    public event EventHandler<LikeFailedEventArgs>? Failed;

    /// <summary>Bekannter Status oder null, wenn noch keine Antwort ihn geliefert hat.</summary>
    public LikeStatus? Get(string videoId)
    {
        lock (_gate) return _status.TryGetValue(videoId, out var s) ? s : null;
    }

    /// <summary>
    /// Status aus einer Antwort übernehmen (Titelliste, next). Eigene Bewertungen dieser Sitzung haben Vorrang,
    /// weil Titel-Objekte aus früher geladenen Listen den alten Stand tragen.
    /// </summary>
    public void Remember(string videoId, LikeStatus? status)
    {
        if (status is not { } value) return;
        lock (_gate)
        {
            if (_userSet.Contains(videoId)) return;
            if (_status.TryGetValue(videoId, out var old) && old == value) return;
            _status[videoId] = value;
        }
        Changed?.Invoke(this, new LikeChangedEventArgs(videoId, value));
    }

    public void Remember(IEnumerable<Track> tracks)
    {
        foreach (var t in tracks) Remember(t.VideoId, t.Like);
    }

    /// <summary>
    /// Holt den Status über den next-Endpunkt, falls er noch unbekannt ist (z. B. für den laufenden Titel aus
    /// einer Liste ohne Bewertungen). Fehler werden nur protokolliert.
    /// </summary>
    public async Task EnsureKnownAsync(string videoId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_status.ContainsKey(videoId) || !_fetching.Add(videoId)) return;
        }
        try
        {
            var next = await api.GetUpNextAsync(videoId, ct: ct);
            Remember(videoId, next.CurrentLike);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error($"Bewertung von {videoId} nicht abrufbar", ex); }
        finally
        {
            lock (_gate) _fetching.Remove(videoId);
        }
    }

    /// <summary>Daumen hoch an/aus.</summary>
    public Task<bool> ToggleLikeAsync(string videoId) =>
        SetAsync(videoId, Get(videoId) == LikeStatus.Like ? LikeStatus.Indifferent : LikeStatus.Like);

    /// <summary>Daumen runter an/aus.</summary>
    public Task<bool> ToggleDislikeAsync(string videoId) =>
        SetAsync(videoId, Get(videoId) == LikeStatus.Dislike ? LikeStatus.Indifferent : LikeStatus.Dislike);

    /// <summary>Setzt die Bewertung. Gibt false zurück, wenn YouTube sie nicht angenommen hat.</summary>
    public async Task<bool> SetAsync(string videoId, LikeStatus status, CancellationToken ct = default)
    {
        LikeStatus previous;
        int version;
        lock (_gate)
        {
            previous = _status.TryGetValue(videoId, out var s) ? s : LikeStatus.Indifferent;
            if (previous == status && !_inFlight.ContainsKey(videoId)) return true;
            _status[videoId] = status;
            _userSet.Add(videoId);
            version = _versions[videoId] = _versions.GetValueOrDefault(videoId) + 1;
            _inFlight[videoId] = _inFlight.GetValueOrDefault(videoId) + 1;
        }
        Changed?.Invoke(this, new LikeChangedEventArgs(videoId, status));

        Exception? error = null;
        try
        {
            await api.RateAsync(videoId, status, ct);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        var reverted = false;
        lock (_gate)
        {
            if (--_inFlight[videoId] == 0) _inFlight.Remove(videoId);
            // Nur zurücksetzen, wenn inzwischen kein neuerer Klick den Status bestimmt hat
            if (error is not null && _versions[videoId] == version)
            {
                _status[videoId] = previous;
                reverted = true;
            }
        }
        if (error is null) return true;

        if (reverted) Changed?.Invoke(this, new LikeChangedEventArgs(videoId, previous));
        if (error is not OperationCanceledException) Failed?.Invoke(this, new LikeFailedEventArgs(videoId, status, error));
        return false;
    }
}
