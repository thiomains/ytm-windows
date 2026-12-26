using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using YtmWindows.App.Helpers;
using YtmWindows.Core;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;

namespace YtmWindows.App.Services;

/// <summary>
/// Queue + Windows MediaPlayer. The MediaPlayer brings the system media controls
/// (media keys, overlay in Windows); only title, cover and previous/next are added here.
/// The order (shuffle, repeat, insert) lives in <see cref="PlayQueue"/> in the Core.
/// </summary>
public sealed partial class PlaybackService : ObservableObject, IDisposable
{
    private const int MaxConsecutiveErrors = 3;

    private readonly MediaPlayer _player = new() { AudioCategory = MediaPlayerAudioCategory.Media };
    private readonly StreamUrlCache _streams;
    private readonly StreamHeads _heads;
    private readonly YtDlpManager _ytDlp;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer;

    private readonly PlayQueue _queue = new();
    private readonly QueueFeeder _feeder;
    private readonly YouTubeMusicApi _api;
    // Report a playback to YouTube only after a few seconds of real playback (history, recommendations)
    private readonly ListenTracker _listen = new();
    // First song of a mix: its rating comes with the first page of the mix, no next call of its own
    private string? _likeFromMix;
    private CancellationTokenSource? _loadCts;
    private bool _retriedCurrent;
    private int _consecutiveErrors;
    private bool _suppressShuffleReorder;
    private readonly HttpClient _http;
    private readonly SettingsStore _settings;
    private readonly LikeService _likes;
    // Loudness per song (dB), so that it is there at the start; failures are not remembered
    private readonly Dictionary<string, Task<double?>> _loudness = [];
    private double _gain = 1;
    private DispatcherQueueTimer? _saveVolumeTimer;
    private RangedHttpStream? _currentStream;
    /// <summary>The song plays from its saved beginning, the URL for the rest is still being fetched.</summary>
    private bool _waitingForUrl;
    private bool _disposed;
    private double _startAt; // where the song that is being opened begins

    public PlaybackService(StreamUrlCache streams, StreamHeads heads, YtDlpManager ytDlp, HttpClient http, LikeService likes,
        YouTubeMusicApi api, SettingsStore settings)
    {
        _settings = settings;
        _streams = streams;
        _heads = heads;
        _ytDlp = ytDlp;
        _http = http;
        _likes = likes;
        _api = api;
        _feeder = new QueueFeeder(api, likes, _queue);
        Volume = VolumeCurve.Slider(settings.Current.Volume / 100);
        Autoplay = settings.Current.Autoplay;
        _queue.QueueBeforeList = settings.Current.QueueBeforeList;
        ApplyVolume();
        _quality = settings.Current.Quality;
        _normalizing = settings.Current.NormalizeVolume;
        settings.Changed += OnSettingsChanged;

        var commands = _player.CommandManager;
        commands.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.NextReceived += (_, e) => { e.Handled = true; Post(() => Next()); };
        commands.PreviousReceived += (_, e) => { e.Handled = true; Post(Previous); };

        _player.PlaybackSession.PlaybackStateChanged += (s, _) =>
        {
            var state = s.PlaybackState;
            Post(() =>
            {
                IsPlaying = state == MediaPlaybackState.Playing;
                IsBuffering = state is MediaPlaybackState.Opening or MediaPlaybackState.Buffering;
            });
        };
        _player.MediaOpened += (s, _) =>
        {
            var d = s.PlaybackSession.NaturalDuration;
            Log.Info($"MediaOpened, duration {d}");
            Post(() =>
            {
                if (!_waitingForUrl) _consecutiveErrors = 0; // otherwise only the saved beginning is known to work
                IsResolving = false;
                if (d > TimeSpan.Zero) DurationSeconds = d.TotalSeconds;
                if (_startAt > 0) Seek(_startAt);
                _startAt = 0;
            });
        };
        _player.MediaEnded += (s, _) =>
        {
            Log.Info($"MediaEnded at {s.PlaybackSession.Position} / {s.PlaybackSession.NaturalDuration}");
            Post(OnEnded);
        };
        _player.MediaFailed += (_, e) => Post(() => OnFailed(e.ErrorMessage, e.ExtendedErrorCode));

        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) =>
        {
            if (Current is null) return;
            var position = _player.PlaybackSession.Position.TotalSeconds;
            PositionSeconds = position;
            if (_settings.Current.ReportPlayback && _listen.Tick(position, IsPlaying) is { } videoId)
                _ = ReportPlaybackAsync(videoId, position);
        };
        _timer.Start();

        // Provide/update yt-dlp at startup already, so that the first song starts faster
        if (!DemoMode.IsOn) _ = Task.Run(async () =>
        {
            try
            {
                await _ytDlp.EnsureAsync();
                await _ytDlp.UpdateIfDueAsync();
            }
            catch (Exception ex) { Log.Error("Could not set up yt-dlp", ex); }
        });
    }

    public event EventHandler<PlaybackError>? Error;

    /// <summary>Entries in playback order (for the queue panel).</summary>
    public IReadOnlyList<QueueEntry> QueueEntries => _queue.Entries;
    public QueueEntry? CurrentEntry => _queue.CurrentEntry;

    /// <summary>Every change of the queue, also from menus, mix and autoplay (UI thread).</summary>
    public event Action? QueueChanged
    {
        add => _queue.Changed += value;
        remove => _queue.Changed -= value;
    }

    /// <summary>Click in the panel: continue from this entry. Mix and autoplay carry on.</summary>
    public void JumpTo(QueueEntry entry)
    {
        if (!_queue.JumpTo(entry)) return;
        _consecutiveErrors = 0;
        _ = LoadCurrentAsync(autoplay: true);
    }

    /// <summary>Chips of the current list (mix, autoplay).</summary>
    public IReadOnlyList<QueueChip> QueueChips => _feeder.Chips;

    /// <summary>Chip in the panel: replace the upcoming suggestions. Errors are reported by <see cref="Error"/>.</summary>
    public async Task SelectChipAsync(QueueChip chip)
    {
        try
        {
            if (!await _feeder.SelectChipAsync(chip)) return;
            PrefetchNext();
            _ = FillAsync();
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load chip \"{chip.Title}\"", ex);
            Error?.Invoke(this, new PlaybackError(Loc.Get("Error.SongsFailed", Ui.ErrorText(ex))));
        }
    }

    /// <summary>Dragged to another place in the panel.</summary>
    public void Move(QueueEntry entry, int toIndex, bool autoplay)
    {
        if (!_queue.Move(entry, toIndex, autoplay)) return;
        PrefetchNext();
        _ = FillAsync();
    }

    /// <summary>Take it out of the queue (not the current song).</summary>
    public void Remove(QueueEntry entry)
    {
        if (!_queue.Remove(entry)) return;
        PrefetchNext();
        _ = FillAsync(); // now there may be too few songs ahead
    }

    [ObservableProperty] public partial Track? Current { get; private set; }
    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool IsBuffering { get; private set; }
    [ObservableProperty] public partial bool IsResolving { get; private set; }
    [ObservableProperty] public partial double PositionSeconds { get; private set; }
    /// <summary>Position right now; <see cref="PositionSeconds"/> only follows four times a second.</summary>
    public double LivePosition => _player.PlaybackSession.Position.TotalSeconds;
    [ObservableProperty] public partial double DurationSeconds { get; private set; }
    [ObservableProperty] public partial double Volume { get; set; }
    [ObservableProperty] public partial bool IsShuffle { get; set; }
    [ObservableProperty] public partial RepeatMode Repeat { get; set; }

    /// <summary>
    /// Autoplay as on the web (on by default): at the end of the user's list, similar songs go on playing. Ends as soon as
    /// a new list is started; with "Repeat" the list plays again instead. The switch is in the queue panel.
    /// </summary>
    [ObservableProperty] public partial bool Autoplay { get; set; } = true;

    public bool HasTrack => Current is not null;
    public bool IsBusy => IsResolving || IsBuffering;

    partial void OnCurrentChanged(Track? value)
    {
        OnPropertyChanged(nameof(HasTrack));
        if (value is null) return;
        // Rating for the player bar: take it from the list or fetch it through next on the side
        // (runs in parallel to yt-dlp and does not delay the start)
        _likes.Remember(value.VideoId, value.Like);
        if (value.VideoId != _likeFromMix) _ = _likes.EnsureKnownAsync(value.VideoId);
    }

    partial void OnIsResolvingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsBufferingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnVolumeChanged(double value)
    {
        ApplyVolume();
        // Dragging the slider should not write the file at every step
        _saveVolumeTimer ??= CreateSaveTimer();
        _saveVolumeTimer.Stop();
        _saveVolumeTimer.Start();
    }

    private DispatcherQueueTimer CreateSaveTimer()
    {
        var timer = _dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(600);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => _settings.Update(x => x with { Volume = VolumeCurve.Amplitude(Volume) * 100 });
        return timer;
    }

    /// <summary>Volume of the slider (see <see cref="VolumeCurve"/>) times the normalization (only quieter, see <see cref="Loudness"/>).</summary>
    private void ApplyVolume() => _player.Volume = VolumeCurve.Amplitude(Volume) * _gain;

    private void OnSettingsChanged(AppSettings s)
    {
        if (s.Quality != _quality)
        {
            _quality = s.Quality;
            _streams.Clear(); // the current song keeps its stream, the new quality applies from the next one on
            PrefetchNext();
        }
        if (s.Autoplay != Autoplay) Autoplay = s.Autoplay;
        _queue.QueueBeforeList = s.QueueBeforeList;
        if (s.NormalizeVolume != _normalizing) _ = RefreshGainAsync();
    }

    /// <summary>yt-dlp can use the sign-in from now on: forget the streams it got without, they are of lower quality.</summary>
    public void RuntimeInstalled()
    {
        _streams.Clear();
        PrefetchNext();
    }

    private bool _normalizing = true;
    private AudioQuality _quality;

    /// <summary>
    /// Factor for the song. The loudness usually comes with the stream address already; otherwise a player call of its own,
    /// waited for only briefly, then unchanged.
    /// </summary>
    private async Task<double> GainForAsync(string videoId, double? loudnessDb)
    {
        _normalizing = _settings.Current.NormalizeVolume;
        if (!_normalizing) return 1;
        try
        {
            var db = loudnessDb ?? await LoudnessOf(videoId).WaitAsync(TimeSpan.FromSeconds(2));
            var gain = Loudness.Gain(db);
            Log.Info($"Volume normalisation {videoId}: {db?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} dB → gain {gain:0.00}");
            return gain;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException) { return 1; }
    }

    private Task<double?> LoudnessOf(string videoId)
    {
        if (_loudness.TryGetValue(videoId, out var known)) return known;
        if (_loudness.Count > 50) _loudness.Clear();
        return _loudness[videoId] = FetchLoudnessAsync(videoId);
    }

    private async Task<double?> FetchLoudnessAsync(string videoId)
    {
        try { return await _api.GetLoudnessDbAsync(videoId); }
        catch (Exception ex)
        {
            Log.Error($"Could not get loudness of {videoId}", ex);
            Post(() => _loudness.Remove(videoId));
            return null;
        }
    }

    /// <summary>"Normalize volume" was switched: takes effect at once for the current song.</summary>
    private async Task RefreshGainAsync()
    {
        if (Current is not { } track) { _normalizing = _settings.Current.NormalizeVolume; return; }
        var gain = await GainForAsync(track.VideoId, _streams.TryGet(track.VideoId)?.LoudnessDb);
        if (Current?.VideoId != track.VideoId) return;
        _gain = gain;
        ApplyVolume();
    }

    partial void OnIsShuffleChanged(bool value)
    {
        if (_suppressShuffleReorder) return;
        _queue.SetShuffle(value);
        PrefetchNext();
    }

    partial void OnRepeatChanged(RepeatMode value)
    {
        _queue.Repeat = value;
        PrefetchNext();
        _ = FillAsync(); // repeat off: autoplay may load more again
    }

    partial void OnAutoplayChanged(bool value)
    {
        _settings.Update(x => x with { Autoplay = value });
        _feeder.Autoplay = value;
        PrefetchNext();
        _ = FillAsync();
    }

    /// <summary>Name of the album or playlist the queue was started from ("Playing from …"); null when unknown.</summary>
    [ObservableProperty] public partial string? SourceTitle { get; private set; }

    /// <summary>Plays a list. startIndex &lt; 0 with shuffle: random start.</summary>
    /// <param name="startAt">Seconds into the first song, for one that was playing on a phone.</param>
    public void PlayList(IReadOnlyList<Track> tracks, int startIndex = 0, bool shuffle = false, string? source = null, double startAt = 0)
    {
        if (!_queue.Start(tracks, startIndex, shuffle)) return;
        SourceTitle = source;
        _feeder.Reset();
        _suppressShuffleReorder = true;
        IsShuffle = shuffle;
        _suppressShuffleReorder = false;
        StartPlayback();
        _startAt = startAt; // the start itself clears it
    }

    /// <summary>The phone has changed its list, see <see cref="PlayQueue.Follow"/>.</summary>
    public void FollowQueue(IReadOnlyList<string> before, IReadOnlyList<Track> after, bool asListed)
    {
        _queue.Follow(before, after, asListed);
        _suppressShuffleReorder = true;
        IsShuffle = _queue.IsShuffle;
        _suppressShuffleReorder = false;
        PrefetchNext();
        _ = FillAsync();
    }

    /// <summary>The song after this one is known, or Autoplay will find one.</summary>
    public bool HasNext => _queue.PeekNext() is not null || _feeder.NeedsMore;

    /// <summary>
    /// Single song as on the web: starts at once, then the mix for the song (RDAMVM…) carries on.
    /// Shuffle stays as it is; songs of the mix are then shuffled into the upcoming ones.
    /// </summary>
    public void PlayWithMix(Track track)
    {
        if (!_queue.Start(new[] { track }, 0, IsShuffle)) return;
        SourceTitle = null;
        _feeder.Begin(MixSource.ForSong(track.VideoId));
        _likeFromMix = track.VideoId;
        StartPlayback();
    }

    /// <summary>
    /// "Start mix" for an album, playlist or artist: loads the first page of the mix and plays it without shuffle.
    /// Until then the previous list goes on. Errors are reported by <see cref="Error"/>.
    /// </summary>
    public async Task PlayMixAsync(MixEndpoint mix)
    {
        var source = MixSource.From(mix);
        try
        {
            if (!await _feeder.StartAsync(source))
            {
                if (_feeder.Source == source) Error?.Invoke(this, new PlaybackError(Loc.Get("Error.NoMixForEntry")));
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load mix {mix.PlaylistId ?? mix.VideoId}", ex);
            if (_feeder.Source == source) Error?.Invoke(this, new PlaybackError(Loc.Get("Error.MixFailed", Ui.ErrorText(ex))));
            return;
        }
        SourceTitle = null;
        _suppressShuffleReorder = true;
        IsShuffle = false;
        _suppressShuffleReorder = false;
        StartPlayback();
    }

    private void StartPlayback()
    {
        _consecutiveErrors = 0;
        _ = LoadCurrentAsync(autoplay: true); // also loads the mix (FillAsync)
    }

    /// <summary>Loads more songs (mix continuation, autoplay) when only a few are left.</summary>
    private async Task FillAsync()
    {
        var mixSeed = _likeFromMix;
        var added = await _feeder.FillAsync();
        if (added) PrefetchNext();
        if (mixSeed is null || _likeFromMix != mixSeed) return;
        _likeFromMix = null;
        // Mix could not be loaded: then fetch the rating on its own as usual
        if (_likes.Get(mixSeed) is null) _ = _likes.EnsureKnownAsync(mixSeed);
    }

    /// <summary>"Play next". If nothing is playing, playback starts with it.</summary>
    public void PlayNext(IEnumerable<Track> tracks) => AfterInsert(_queue.PlayNext(tracks));

    /// <summary>
    /// "Add to queue": depending on the setting before the rest of the current list or after the user's own songs,
    /// always before autoplay.
    /// </summary>
    public void AddToQueue(IEnumerable<Track> tracks) => AfterInsert(_queue.AddToQueue(tracks));

    /// <summary>Extends the current list (e.g. more songs of a mix).</summary>
    public void Append(IEnumerable<Track> tracks) => AfterInsert(_queue.Append(tracks));

    private void AfterInsert(bool started)
    {
        if (!started) { PrefetchNext(); return; }
        _feeder.Reset();
        StartPlayback();
    }

    public void TogglePlayPause()
    {
        if (Current is null) return;
        if (_player.Source is null) { _ = LoadCurrentAsync(autoplay: true); return; }
        if (_player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) _player.Pause();
        else _player.Play();
    }

    /// <summary>Continues; unlike <see cref="TogglePlayPause"/> it never pauses.</summary>
    public void Resume()
    {
        if (!IsPlaying && !IsResolving) TogglePlayPause();
    }

    public void Pause() => _player.Pause();

    public void Next(bool automatic = false)
    {
        if (_queue.IsEmpty) return;
        if (_queue.MoveNext()) { _ = LoadCurrentAsync(autoplay: true); return; }
        _ = NextAfterFillAsync(automatic);
    }

    /// <summary>At the end of the list: first load more (mix, autoplay), then go on; otherwise stop.</summary>
    private async Task NextAfterFillAsync(bool automatic)
    {
        var generation = _feeder.Generation;
        var added = await _feeder.FillAsync();
        if (generation != _feeder.Generation) return; // another list was started in the meantime
        if (added && _queue.MoveNext()) { _ = LoadCurrentAsync(autoplay: true); return; }
        if (automatic) { _player.Pause(); Seek(0); }
    }

    public void Previous()
    {
        if (_queue.IsEmpty) return;
        if (PositionSeconds > 3 || !_queue.MovePrevious()) { Seek(0); return; }
        _ = LoadCurrentAsync(autoplay: true);
    }

    public void Seek(double seconds)
    {
        _player.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
        PositionSeconds = seconds;
    }

    /// <summary>One step louder (+1) or quieter (-1), the same for the shortcuts, the mouse wheel and the buttons of a phone.</summary>
    public void StepVolume(int steps) => Volume = Math.Clamp(Volume + steps * 5, 0, 100);

    private double _volumeBeforeMute = 80;

    /// <summary>Mute on/off (button and M key): remembers the volume from before.</summary>
    public void ToggleMute()
    {
        if (Volume > 0) { _volumeBeforeMute = Volume; Volume = 0; }
        else Volume = _volumeBeforeMute;
    }

    public void CycleRepeat() => Repeat = Repeat switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    };

    /// <summary>
    /// Songs from some lists (history, videos) carry no linked artists/album; the next endpoint knows them.
    /// Only completes the display of the current song.
    /// </summary>
    private async Task CompleteDetailsAsync(Track track, CancellationToken ct)
    {
        try
        {
            var next = await _api.GetUpNextAsync(track.VideoId, ct: ct);
            var full = next.Tracks.FirstOrDefault(t => t.VideoId == track.VideoId);
            if (full is null || ct.IsCancellationRequested) return;
            if (full.Artists.Count == 0 && full.Album is null) return;
            Post(() =>
            {
                if (Current is not { } cur || cur.VideoId != track.VideoId) return;
                Current = cur with
                {
                    Artists = full.Artists.Count > 0 ? full.Artists : cur.Artists,
                    Album = cur.Album ?? full.Album,
                };
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error($"Could not get details of {track.VideoId}", ex); }
    }

    private async Task LoadCurrentAsync(bool autoplay)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        if (_queue.Current is not { } track) return;

        if (Current?.VideoId != track.VideoId) _retriedCurrent = false;
        Current = track;
        Log.Info($"Track {track.VideoId} \"{track.Title}\" ({_queue.Index + 1}/{_queue.Entries.Count}, autoplay left: {_queue.AutoplayCount})");
        _listen.Begin(track.VideoId, track.Duration?.TotalSeconds);
        // _gain stays until the new song starts: the old one is still heard for a moment and would jump to the full volume
        PositionSeconds = 0;
        _startAt = 0;
        DurationSeconds = track.Duration?.TotalSeconds ?? 0;
        IsResolving = true;
        _waitingForUrl = false;
        _player.Pause();
        _ = FillAsync();
        if (track.Artists.All(a => a.BrowseId is null)) _ = CompleteDetailsAsync(track, cts.Token);

        try
        {
            var resolving = _streams.ResolveAsync(track.VideoId, cts.Token);
            var head = await _heads.GetAsync(track.VideoId, cts.Token);
            if (head is not null && !resolving.IsCompletedSuccessfully)
            {
                // The beginning is on disk: play it now, the rest follows as soon as the URL is there
                var url = SourceFor(head, resolving);
                var early = new RangedHttpStream(_http, url, head.ContentLength, head.Bytes);
                _waitingForUrl = true;
                if (!await StartAsync(early, () => CreateSource(early, head.Extension), head.LoudnessDb)) return;
                await url;
                if (cts.IsCancellationRequested) return;
                _waitingForUrl = false;
                _consecutiveErrors = 0;
                PrefetchNext();
                return;
            }

            var info = await resolving;
            if (head is not null && head.FileId != info.FileId)
            {
                _heads.Remove(track.VideoId);
                head = null;
            }
            // googlevideo rejects the range headers that the MediaPlayer sends with CreateFromUri.
            // That is why a stream of our own reads the data in blocks through the "range" parameter.
            var stream = info.ContentLength is { } length
                ? new RangedHttpStream(_http, info.Url, length, info.PlayerHeaders, head?.Bytes) : null;
            if (!await StartAsync(stream, () => stream is null ? MediaSource.CreateFromUri(info.Url) : CreateSource(stream, info.Extension),
                info.LoudnessDb)) return;
            PrefetchNext();
            if (stream is not null && head is null) await SaveHeadAsync(info, stream);
        }
        catch (FileChangedException) when (!cts.IsCancellationRequested)
        {
            Log.Info($"The file of {track.VideoId} has changed, starting again without the saved beginning");
            _heads.Remove(track.VideoId);
            _ = LoadCurrentAsync(autoplay: autoplay && _player.PlaybackSession.PlaybackState != MediaPlaybackState.Paused);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            IsResolving = false;
            if (_waitingForUrl)
            {
                // The rest will not come: do not let the saved beginning play on and then hang
                _waitingForUrl = false;
                _player.Source = null;
            }
            Log.Error($"Could not resolve {track.VideoId}", ex);
            var song = ex as StreamResolveException;
            Error?.Invoke(this, new PlaybackError(Loc.Get("Error.CannotPlay", track.Title), Ui.ErrorText(ex),
                song?.Details ?? $"Song: {track.VideoId}\n{ex.GetType().Name}: {ex.Message}", song?.Problem ?? StreamProblem.Other));
            SkipAfterError();
        }

        async Task<bool> StartAsync(RangedHttpStream? stream, Func<MediaSource> create, double? loudnessDb)
        {
            var gain = await GainForAsync(track.VideoId, loudnessDb);
            if (cts.IsCancellationRequested) { stream?.Dispose(); return false; }
            _gain = gain;
            ApplyVolume();
            var oldStream = _currentStream;
            _currentStream = stream;
            var item = new MediaPlaybackItem(create());
            ApplyDisplayProperties(item, track);
            _player.Source = item;
            oldStream?.Dispose(); // only after the switch, so that the old song does not break off in the middle of a read
            if (autoplay) _player.Play();
            return true;
        }
    }

    private static MediaSource CreateSource(RangedHttpStream stream, string? extension) =>
        MediaSource.CreateFromStream(stream.AsRandomAccessStream(), StreamInfo.MimeTypeOf(extension));

    private sealed class FileChangedException() : Exception("The saved beginning belongs to another file.");

    /// <summary>The URL for the rest of a song whose beginning is already playing.</summary>
    private static async Task<RangedHttpStream.Source> SourceFor(StreamHead head, Task<StreamInfo> resolving)
    {
        var info = await resolving.ConfigureAwait(false);
        return info.FileId == head.FileId ? new(info.Url, info.PlayerHeaders) : throw new FileChangedException();
    }

    /// <summary>Keeps the beginning of the playing song for the next time.</summary>
    private async Task SaveHeadAsync(StreamInfo info, RangedHttpStream stream)
    {
        try { await _heads.SaveAsync(info, stream); }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException)
        {
            Log.Info($"Could not save the beginning of {info.VideoId}: {ex.Message}");
        }
    }

    private void OnEnded()
    {
        if (Repeat == RepeatMode.One)
        {
            if (Current is { } t) _listen.Begin(t.VideoId, DurationSeconds); // every repeat counts as a playback
            Seek(0);
            _player.Play();
            return;
        }
        Next(automatic: true);
    }

    private void OnFailed(string message, Exception? code)
    {
        if (Current is not { } track) return;
        Log.Error($"Playback error {track.VideoId}: {message} {code?.HResult:X8}");
        if (!_retriedCurrent)
        {
            // Most common cause: expired or blocked URL -> resolve it again once
            _retriedCurrent = true;
            _streams.Invalidate(track.VideoId);
            _heads.Remove(track.VideoId); // or the saved beginning is the reason
            _ = LoadCurrentAsync(autoplay: true);
            return;
        }
        IsResolving = false;
        Error?.Invoke(this, new PlaybackError(Loc.Get("Error.CannotPlay", track.Title), ProblemText.For(StreamProblem.Other),
            $"Song: {track.VideoId}\nMedia player: {message} {code?.HResult:X8}", StreamProblem.Other));
        SkipAfterError();
    }

    private async Task ReportPlaybackAsync(string videoId, double seconds)
    {
        try
        {
            var reported = await _api.ReportPlaybackAsync(videoId, seconds);
            Log.Info(reported ? $"Reported playback of {videoId}" : $"No statistics URLs for {videoId}");
        }
        catch (Exception ex) { Log.Error($"Could not report playback of {videoId}", ex); }
    }

    private void SkipAfterError()
    {
        if (++_consecutiveErrors >= MaxConsecutiveErrors) { _player.Source = null; return; }
        // Go on at the end of the list, too, in case a mix is still loading songs
        Next(automatic: true);
    }

    private void PrefetchNext()
    {
        if (_queue.PeekNext() is not { } next || next.VideoId == Current?.VideoId) return;
        _ = PrefetchAsync(next.VideoId);
    }

    private async Task PrefetchAsync(string videoId)
    {
        if (await _streams.PrefetchAsync(videoId) is not { } info) return;
        if (info.LoudnessDb is null && _settings.Current.NormalizeVolume) _ = LoudnessOf(videoId);
        try { await _heads.LoadAsync(info); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { } // the player tries again
    }

    private static void ApplyDisplayProperties(MediaPlaybackItem item, Track track)
    {
        var props = item.GetDisplayProperties();
        props.Type = MediaPlaybackType.Music;
        props.MusicProperties.Title = track.Title;
        props.MusicProperties.Artist = track.ArtistsText;
        props.MusicProperties.AlbumTitle = track.Album?.Name ?? "";
        if (Thumbnails.Best(track.Thumbnails, 300) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            props.Thumbnail = RandomAccessStreamReference.CreateFromUri(uri);
        item.ApplyDisplayProperties(props);
    }

    /// <summary>
    /// Runs on the UI thread, but not after <see cref="Dispose"/>: the dispatcher queue still runs while the app shuts
    /// down, and a property change would then reach controls that XAML has already torn down (fail fast).
    /// </summary>
    private void Post(Action action) => _dispatcher.TryEnqueue(() => { if (!_disposed) action(); });

    /// <summary>Called when the main window closes. Also saves a volume change that is still waiting for its timer.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _saveVolumeTimer?.Stop();
        _loadCts?.Cancel();
        _settings.Changed -= OnSettingsChanged;
        _settings.Update(x => x with { Volume = VolumeCurve.Amplitude(Volume) * 100 });
        _player.Pause();
        // Not on the UI thread: closing the player waits inside COM, and when the mouse or a key is used meanwhile, COM throws
        // that input away with the warning sound of Windows. The click on the close button was often enough for it
        var stream = _currentStream;
        _ = Task.Run(() =>
        {
            _player.Dispose();
            stream?.Dispose();
        });
    }
}
