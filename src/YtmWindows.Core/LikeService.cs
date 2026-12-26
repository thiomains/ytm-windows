using YtmWindows.Core.Models;

namespace YtmWindows.Core;

public sealed record LikeChangedEventArgs(string VideoId, LikeStatus Status);

public sealed record LikeFailedEventArgs(string VideoId, LikeStatus Wanted, Exception Error);

/// <summary>
/// Ratings per song (singleton). Changes appear at once (optimistic); if the call
/// fails, the status goes back and <see cref="Failed"/> reports the error. The events arrive in the
/// context of the caller (in the app that is the UI thread).
/// </summary>
public sealed class LikeService(YouTubeMusicApi api)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, LikeStatus> _status = [];
    private readonly Dictionary<string, int> _versions = [];
    private readonly Dictionary<string, int> _inFlight = [];
    // Songs rated by the user in this session: older responses must not overwrite them
    private readonly HashSet<string> _userSet = [];
    private readonly HashSet<string> _fetching = [];

    public event EventHandler<LikeChangedEventArgs>? Changed;
    public event EventHandler<LikeFailedEventArgs>? Failed;

    /// <summary>Known status, or null if no response has delivered it yet.</summary>
    public LikeStatus? Get(string videoId)
    {
        lock (_gate) return _status.TryGetValue(videoId, out var s) ? s : null;
    }

    /// <summary>
    /// Takes over the status from a response (song list, next). The user's ratings of this session take precedence,
    /// because song objects from lists loaded earlier carry the old state.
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
    /// Fetches the status through the next endpoint if it is still unknown (e.g. for the current song from
    /// a list without ratings). Errors are only logged.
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
        catch (Exception ex) { Log.Error($"Could not get rating of {videoId}", ex); }
        finally
        {
            lock (_gate) _fetching.Remove(videoId);
        }
    }

    /// <summary>
    /// Asks again, because the song may have been rated on another device in the meantime. A click here while the answer is on
    /// its way counts more. Errors are only logged.
    /// </summary>
    public async Task RefreshAsync(string videoId, CancellationToken ct = default)
    {
        int version;
        lock (_gate)
        {
            if (_inFlight.ContainsKey(videoId) || !_fetching.Add(videoId)) return;
            version = _versions.GetValueOrDefault(videoId);
        }
        try
        {
            if ((await api.GetUpNextAsync(videoId, ct: ct)).CurrentLike is not { } status) return;
            lock (_gate)
            {
                if (_versions.GetValueOrDefault(videoId) != version) return;
                if (_status.TryGetValue(videoId, out var old) && old == status) return;
                _status[videoId] = status;
                _userSet.Add(videoId); // newer than any list
            }
            Changed?.Invoke(this, new LikeChangedEventArgs(videoId, status));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error($"Could not refresh rating of {videoId}", ex); }
        finally
        {
            lock (_gate) _fetching.Remove(videoId);
        }
    }

    /// <summary>Thumbs up on/off.</summary>
    public Task<bool> ToggleLikeAsync(string videoId) =>
        SetAsync(videoId, Get(videoId) == LikeStatus.Like ? LikeStatus.Indifferent : LikeStatus.Like);

    /// <summary>Thumbs down on/off.</summary>
    public Task<bool> ToggleDislikeAsync(string videoId) =>
        SetAsync(videoId, Get(videoId) == LikeStatus.Dislike ? LikeStatus.Indifferent : LikeStatus.Dislike);

    /// <summary>Sets the rating. Returns false if YouTube did not accept it.</summary>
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
            // Only reset it if no newer click has set the status in the meantime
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
