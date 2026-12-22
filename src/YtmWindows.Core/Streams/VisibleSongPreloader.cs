using YtmWindows.Core.Settings;

namespace YtmWindows.Core.Streams;

/// <summary>
/// Prepares the songs that are on screen, one after the other: the stream URL and from it the beginning of
/// the song, which stays on disk (<see cref="StreamHeads"/>). A click then starts at once, also days later. The song under the pointer comes first, wherever it is on the page. YouTube limits how many songs an account may ask for (about 2000 an hour according to yt-dlp) and
/// can block accounts that ask for too many, so this stays far below that and stops as soon as YouTube complains.
/// </summary>
public sealed class VisibleSongPreloader(StreamUrlCache streams, StreamHeads heads, Func<PreloadLevel> level, TimeProvider? time = null)
{
    /// <summary>Songs that only scroll past are not worth a request.</summary>
    internal static readonly TimeSpan MinVisible = TimeSpan.FromSeconds(1);
    /// <summary>The pointer rests on a song and does not just cross it.</summary>
    internal static readonly TimeSpan MinHover = TimeSpan.FromMilliseconds(150);
    internal static readonly TimeSpan RateLimitPause = TimeSpan.FromHours(1);
    internal static readonly TimeSpan FailurePause = TimeSpan.FromMinutes(10);
    internal const int MaxFailures = 3;
    private static readonly TimeSpan BetweenSongs = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan BusyWait = TimeSpan.FromMilliseconds(250);
    /// <summary>The longest wait while paused: by then other songs may be visible, or the setting may have changed.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private sealed class Song(string id, long order, DateTimeOffset since)
    {
        public string Id => id;
        public long Order => order;
        public DateTimeOffset Since => since;
        /// <summary>The same song can be on the page more than once.</summary>
        public int Places { get; set; } = 1;
    }

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Song> _visible = [];
    private readonly HashSet<string> _failed = [];
    private readonly Queue<DateTimeOffset> _requests = new();
    private Song? _hovered;
    private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset _pausedUntil;
    private int _failures;
    private long _order;
    private bool _running;

    /// <summary>Set by tests, which call <see cref="StepAsync"/> themselves.</summary>
    internal bool Manual { get; init; }

    /// <summary>A song has come into view.</summary>
    public void Show(string videoId)
    {
        lock (_gate)
        {
            if (_visible.TryGetValue(videoId, out var song)) { song.Places++; return; }
            _visible[videoId] = new Song(videoId, _order++, _time.GetUtcNow());
        }
        Wake();
    }

    /// <summary>A song has left the view.</summary>
    public void Hide(string videoId)
    {
        lock (_gate)
            if (_visible.TryGetValue(videoId, out var song) && --song.Places == 0) _visible.Remove(videoId);
    }

    /// <summary>The pointer is on a song.</summary>
    public void Hover(string videoId)
    {
        lock (_gate)
        {
            if (_hovered?.Id == videoId) return;
            _hovered = new Song(videoId, 0, _time.GetUtcNow());
        }
        Wake();
    }

    /// <summary>The pointer has left a song.</summary>
    public void Unhover(string videoId)
    {
        lock (_gate)
            if (_hovered?.Id == videoId) _hovered = null;
    }

    /// <summary>Looks again at what there is to do, e.g. after the setting was changed.</summary>
    public void Wake()
    {
        if (Manual || level() == PreloadLevel.Off) return;
        lock (_gate)
        {
            if (_running)
            {
                _wake.TrySetResult(); // cuts a wait short, the pointer may be on a song now
                return;
            }
            _running = true;
        }
        _ = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        while (true)
        {
            Task wake;
            lock (_gate)
            {
                if (_wake.Task.IsCompleted) _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
                wake = _wake.Task;
            }
            TimeSpan? wait;
            try { wait = await StepAsync().ConfigureAwait(false); }
            catch (Exception ex)
            {
                Log.Error("Preloading failed", ex);
                wait = MaxWait;
            }
            if (wait is { } delay)
            {
                await Task.WhenAny(Task.Delay(delay, _time), wake).ConfigureAwait(false);
                continue;
            }
            lock (_gate)
            {
                // A song may have come into view since the step looked
                if (Pending(level().Limits(), out _) is not null) continue;
                _running = false;
                return;
            }
        }
    }

    /// <summary>Prepares at most one song. Returns how long to wait until the next step, null if nothing is left.</summary>
    internal async Task<TimeSpan?> StepAsync()
    {
        var limits = level().Limits();
        Song? song;
        StreamInfo? info;
        lock (_gate)
        {
            song = Pending(limits, out info);
            if (song is null) return null;
            var visible = _time.GetUtcNow() - song.Since;
            var needed = song == _hovered ? MinHover : MinVisible;
            if (visible < needed) return needed - visible;
        }
        if (streams.IsResolving) return BusyWait; // a click comes first
        if (info is null && !MayRequest(limits)) return MaxWait;

        try
        {
            if (song == _hovered) Log.Info($"Preloading {song.Id} under the pointer");
            if (info is null)
            {
                lock (_gate) _requests.Enqueue(_time.GetUtcNow());
                info = await streams.ResolveInBackgroundAsync(song.Id).ConfigureAwait(false);
                _failures = 0;
            }
            await heads.LoadAsync(info).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is StreamResolveException or HttpRequestException or IOException or OperationCanceledException)
        {
            Log.Info($"Could not preload {song.Id}: {ex.Message}");
            lock (_gate) _failed.Add(song.Id); // a click still tries everything
            if (info is null && ++_failures >= MaxFailures)
            {
                _failures = 0;
                _pausedUntil = _time.GetUtcNow() + FailurePause;
                Log.Info($"Preloading pauses for {FailurePause.TotalMinutes:0} minutes after {MaxFailures} failures in a row");
            }
        }
        return BetweenSongs;
    }

    /// <summary>The next song that is not ready yet, with its URL if that is known. Call it inside the lock.</summary>
    private Song? Pending(PreloadLimits limits, out StreamInfo? info)
    {
        info = null;
        var songs = _visible.Values.OrderBy(s => s.Order).Take(limits.VisibleSongs);
        if (_hovered is not null && limits.VisibleSongs > 0) songs = songs.Prepend(_hovered);
        foreach (var song in songs)
        {
            if (_failed.Contains(song.Id)) continue;
            if (heads.Contains(song.Id)) continue;
            info = streams.TryGet(song.Id);
            if (info is null || StreamHeads.CanStore(info)) return song;
        }
        info = null;
        return null;
    }

    private bool MayRequest(PreloadLimits limits)
    {
        var now = _time.GetUtcNow();
        if (!streams.CanResolveInBackground || now < _pausedUntil) return false;
        if (streams.RateLimitedAt is { } limited && now - limited < RateLimitPause) return false;
        lock (_gate)
        {
            while (_requests.TryPeek(out var first) && now - first >= TimeSpan.FromHours(1)) _requests.Dequeue();
            return _requests.Count < limits.SongsPerHour;
        }
    }
}
