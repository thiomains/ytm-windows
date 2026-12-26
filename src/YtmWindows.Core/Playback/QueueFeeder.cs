using YtmWindows.Core.Models;

namespace YtmWindows.Core.Playback;

/// <summary>A playlist from the next endpoint (mix, radio) that is loaded page by page.</summary>
public sealed class MixSource(string? videoId, string? playlistId, string? @params = null)
{
    private ContinuationToken? _continuation;

    /// <summary>Song the mix belongs to; its rating comes with the first page.</summary>
    public string? VideoId { get; } = videoId;
    /// <summary>Playlist of the list; null while only videoId + params describe it.</summary>
    public string? PlaylistId { get; private set; } = playlistId;
    public string? Params { get; } = @params;
    public bool HasStarted { get; private set; }
    public bool IsExhausted => HasStarted && _continuation is null;

    /// <summary>Mix for a song, as music.youtube.com plays it after a song that was started on its own.</summary>
    public static MixSource ForSong(string videoId) => new(videoId, MixIds.ForSong(videoId));

    public static MixSource From(MixEndpoint mix) => new(mix.VideoId, mix.PlaylistId, mix.Params);

    /// <summary>Next page, or null if the list has ended.</summary>
    public async Task<UpNext?> LoadNextPageAsync(YouTubeMusicApi api, CancellationToken ct = default)
    {
        if (IsExhausted) return null;
        var page = _continuation is not null ? await api.GetUpNextContinuationAsync(PlaylistId, _continuation, ct)
            : PlaylistId is null && VideoId is not null ? await api.GetQueueAsync(VideoId, Params, ct)
            : await api.GetUpNextAsync(VideoId, PlaylistId, Params, ct);
        HasStarted = true;
        if (!string.IsNullOrEmpty(page.PlaylistId)) PlaylistId = page.PlaylistId;
        _continuation = page.Continuation;
        return page;
    }
}

/// <summary>Playlist IDs under which music.youtube.com plays mixes.</summary>
public static class MixIds
{
    /// <summary>params that the web sends along with "Start mix".</summary>
    public const string Params = "wAEB";

    /// <summary>params of "Shuffle play": the same list in random order.</summary>
    public const string ShuffleParams = "wAEB8gECKAE%3D";

    /// <summary>Mix for a song ("Start mix" on the song, mix after a single song).</summary>
    public static string ForSong(string videoId) => "RDAMVM" + videoId;

    /// <summary>Mix for a playlist or an album (OLAK5uy_…); a leading VL (browse ID) is dropped.</summary>
    public static string ForPlaylist(string playlistId) =>
        "RDAMPL" + (playlistId.StartsWith("VL") ? playlistId[2..] : playlistId);
}

/// <summary>
/// Keeps the queue filled as soon as only a few songs are left: loads the next pages of a
/// mix, and at the end of the user's own list autoplay adds similar songs (mix for the last song, like the
/// autoplay section on the web). Works without a MediaPlayer, results arrive in the context of the caller (UI thread).
/// </summary>
public sealed class QueueFeeder(YouTubeMusicApi api, LikeService likes, PlayQueue queue)
{
    /// <summary>Load more as soon as at most this many songs follow the current one.</summary>
    public const int Lookahead = 2;

    private MixSource? _source;
    private bool _sourceIsAutoplay;
    private Task<bool>? _loading;
    private bool _autoplay = true;

    /// <summary>Counts every restart of the queue; responses for an old list are discarded.</summary>
    public int Generation { get; private set; }

    private int _chipRequest;

    public MixSource? Source => _source;

    /// <summary>Chips of the current list (mix or autoplay), empty without one.</summary>
    public IReadOnlyList<QueueChip> Chips { get; private set; } = [];
    public bool IsAutoplaySource => _sourceIsAutoplay;

    /// <summary>
    /// Autoplay (on by default): at the end of the user's own list, similar songs go on playing. Switching it off
    /// removes the autoplay songs that have not been played yet.
    /// </summary>
    public bool Autoplay
    {
        get => _autoplay;
        set
        {
            if (_autoplay == value) return;
            _autoplay = value;
            if (value) return;
            if (_sourceIsAutoplay) { _source = null; _sourceIsAutoplay = false; _loading = null; Chips = []; }
            queue.ClearAutoplay();
        }
    }

    /// <summary>The user started a list: no mix and no autoplay of the old list after it any more.</summary>
    public void Reset()
    {
        Generation++;
        _source = null;
        _sourceIsAutoplay = false;
        _loading = null;
        Chips = [];
    }

    /// <summary>From now on this list goes on after the queue.</summary>
    public void Begin(MixSource source)
    {
        Reset();
        _source = source;
    }

    /// <summary>
    /// "Start mix": loads the first page of the mix and replaces the queue with it (without shuffle).
    /// Until the response is there, the old list goes on. Errors of the request go to the caller.
    /// </summary>
    /// <returns>false if the mix is empty or another list was started in the meantime.</returns>
    public async Task<bool> StartAsync(MixSource source, CancellationToken ct = default)
    {
        Begin(source);
        var generation = Generation;
        var page = await source.LoadNextPageAsync(api, ct);
        if (generation != Generation || page is null) return false;
        Chips = page.Chips ?? [];
        if (!queue.Start(page.Tracks, Math.Max(0, page.SelectedIndex), suggested: IsMix(source))) return false;
        if (source.VideoId is { } seed) likes.Remember(seed, page.CurrentLike);
        return true;
    }

    public bool NeedsMore =>
        queue.Current is not null && queue.Repeat == RepeatMode.Off && queue.Remaining <= Lookahead
        && (_source is { IsExhausted: false } || (_autoplay && !_sourceIsAutoplay));

    /// <summary>Loads more if needed. If a request is already running, it is awaited.</summary>
    /// <returns>true if there are new songs in the queue.</returns>
    public Task<bool> FillAsync(CancellationToken ct = default)
    {
        // Only a running request counts: if it ends on another thread before it is remembered below,
        // a finished task would stay and every later call would get its old response.
        if (_loading is { IsCompleted: false } running) return running;
        if (!NeedsMore) return Task.FromResult(false);
        var task = FillCoreAsync(Generation, ct);
        if (!task.IsCompleted) _loading = task;
        return task;
    }

    private async Task<bool> FillCoreAsync(int generation, CancellationToken ct)
    {
        try
        {
            var source = CurrentOrAutoplaySource();
            // Skip pages without new songs (everything already in the list), but not endlessly
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var first = !source.HasStarted;
                var page = await source.LoadNextPageAsync(api, ct);
                if (generation != Generation || _source != source || page is null) return false;
                // Take over the rating of the first song right away instead of fetching it separately through next
                if (first && source.VideoId is { } seed) likes.Remember(seed, page.CurrentLike);
                if (first) Chips = page.Chips ?? [];

                var fresh = page.Tracks.Where(t => t.IsAvailable && !queue.Contains(t.VideoId))
                    .DistinctBy(t => t.VideoId).ToList();
                if (fresh.Count == 0) continue;
                if (_sourceIsAutoplay) queue.AppendAutoplay(fresh);
                else queue.Append(fresh, suggested: IsMix(source));
                return true;
            }
            return false;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Log.Error("Could not load more tracks", ex);
            return false;
        }
        finally
        {
            if (generation == Generation) _loading = null;
        }
    }

    /// <summary>
    /// A chip was chosen: the upcoming suggested songs now come from its list (which also loads more).
    /// Errors of the request go to the caller.
    /// </summary>
    /// <returns>false if nothing new came or something else was chosen in the meantime.</returns>
    public async Task<bool> SelectChipAsync(QueueChip chip, CancellationToken ct = default)
    {
        var generation = Generation;
        var request = ++_chipRequest;
        var source = new MixSource(null, chip.PlaylistId, chip.Params);
        var page = await source.LoadNextPageAsync(api, ct);
        if (generation != Generation || request != _chipRequest || page is null || !Chips.Contains(chip)) return false;

        var before = Chips;
        Chips = [.. Chips.Select(c => c with { IsSelected = c == chip })];
        if (!queue.ReplaceUpcoming(page.Tracks, _sourceIsAutoplay))
        {
            Chips = before;
            return false;
        }
        _source = source; // this discards a response of the old list that is still on its way
        _loading = null;
        return true;
    }

    // A mix or radio (RD…) makes suggestions; official playlists (RDCLAK…) and albums are chosen lists
    private static bool IsMix(MixSource source) =>
        source.PlaylistId is { } id && id.StartsWith("RD") && !id.StartsWith("RDCLAK");

    /// <summary>Current mix or, when the list comes to its end, autoplay for the last song of the user's own.</summary>
    private MixSource CurrentOrAutoplaySource()
    {
        if (_source is { IsExhausted: false }) return _source;
        var seed = queue.Entries.Last(e => !e.IsAutoplay).Track.VideoId;
        _sourceIsAutoplay = true;
        return _source = MixSource.ForSong(seed);
    }
}
