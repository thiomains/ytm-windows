using System.Net;
using System.Net.Sockets;
using Microsoft.UI.Dispatching;
using YtmWindows.Core;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;
using YtmWindows.Core.Remote;
using YtmWindows.Core.Settings;

namespace YtmWindows.App.Services;

/// <summary>
/// Lets the YouTube Music app on a phone control this player while the setting is on: the computer shows up in its cast
/// menu like a television. Lives on the UI thread; the network runs in the background.
/// </summary>
public sealed class PhoneRemoteService : IRemotePlayer
{
    /// <summary>Until the user chooses another name. The demo mode does not show the name of the computer.</summary>
    public static readonly string DefaultName = AppSettings.DefaultPhoneName(DemoMode.IsOn ? "PC" : Dns.GetHostName());

    /// <summary><c>YTM_REMOTE_LOCAL=1</c> does not open the network, for tests: no question from the firewall.</summary>
    private static readonly bool LocalOnly = Environment.GetEnvironmentVariable("YTM_REMOTE_LOCAL") == "1";

    /// <summary>What the phone knows of the position is old, up to the time between two messages; closer than this it means the present one.</summary>
    private const double SamePlace = 10;
    private static readonly TimeSpan LikeInterval = TimeSpan.FromSeconds(20);
    private DateTime _likeAsked;

    private readonly PlaybackService _player;
    private readonly YouTubeMusicApi _api;
    private readonly LikeService _likes;
    private readonly HttpClient _http;
    private readonly SettingsStore _settings;
    private readonly RemoteReceiver _receiver;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer;
    private readonly Dictionary<string, Track> _known = [];
    /// <summary>The phone's list as it was last taken over; the queue here can have become another one since.</summary>
    private IReadOnlyList<string> _list = [];
    private LoungeConnection? _lounge;
    private DialServer? _dial;
    private string? _openAs;
    private CancellationTokenSource? _loading;
    private Task _work = Task.CompletedTask;
    private bool _switching, _stopped;

    public PhoneRemoteService(PlaybackService player, YouTubeMusicApi api, LikeService likes, HttpClient http, SettingsStore settings)
    {
        _likes = likes;
        _player = player;
        _api = api;
        _http = http;
        _settings = settings;
        _decidedOn = settings.Current.KnownPhones;
        _receiver = new RemoteReceiver(this, messages => _lounge?.Send(messages), access: AccessOf);
        _receiver.PhonesChanged += () =>
        {
            Log.Info($"Phones connected: {_receiver.Phones.Count}{(_receiver.Asking is null ? "" : ", one more asks")}");
            StatusChanged?.Invoke();
        };
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(500);
        _timer.Tick += (_, _) => { _receiver.Look(); LookAtLike(); };
    }

    /// <summary>What the phone lists. YouTube gets to know it as well.</summary>
    public string ScreenName => _settings.Current.PhoneName ?? DefaultName;

    public bool IsReady => _lounge?.IsConnected == true;
    public IReadOnlyCollection<string> Phones => DemoMode.Phone is { } demo
        ? _settings.Current.PhoneRemote ? new[] { demo } : Array.Empty<string>()
        : _receiver.Phones;

    /// <summary>For people; some phones do not say what they are called.</summary>
    public string PhoneNames => string.Join(", ", Phones.Select(NameOf).Distinct());

    public static string NameOf(string phone) => AppSettings.CleanName(phone) ?? Helpers.Loc.Get("Phone_NoName");

    /// <summary>A phone that waits until the user allows or blocks it.</summary>
    public ConnectedPhone? Asking => DemoMode.NewPhone is not { } demo ? _receiver.Asking
        : _settings.Current.PhoneRemote && AccessOf("demo") == PhoneAccess.Unknown ? new("demo", demo) : null;

    private IReadOnlyList<KnownPhone> _decidedOn;

    private PhoneAccess AccessOf(string id) => _settings.Current.KnownPhones.FirstOrDefault(p => p.Id == id) switch
    {
        null => PhoneAccess.Unknown,
        { IsAllowed: true } => PhoneAccess.Allowed,
        _ => PhoneAccess.Blocked,
    };

    /// <summary>Remembered until <see cref="Forget"/>.</summary>
    public void Decide(ConnectedPhone phone, bool allow)
    {
        Log.Info(allow ? "A phone was allowed" : "A phone was blocked");
        var decided = new KnownPhone(phone.Id, phone.Name, allow);
        // A known phone keeps its place in the list of the settings. Arrays: WinRT wants a concrete type (CsWinRT1032)
        _settings.Update(s => s with
        {
            KnownPhones = s.KnownPhones.Any(p => p.Id == phone.Id) ? s.KnownPhones.Select(p => p.Id == phone.Id ? decided : p).ToArray()
                : s.KnownPhones.Append(decided).ToArray(),
        });
    }

    /// <summary>Also true for a phone that may not control anything.</summary>
    public bool IsConnected(string id) => DemoMode.NewPhone is null ? _receiver.IsConnected(id) : id == "demo" && _settings.Current.PhoneRemote;

    /// <summary>The phone has to ask again.</summary>
    public void Forget(string id) => _settings.Update(s => s with { KnownPhones = s.KnownPhones.Where(p => p.Id != id).ToArray() });

    private void LookAtDecisions()
    {
        if (_stopped || ReferenceEquals(_decidedOn, _settings.Current.KnownPhones)) return;
        _decidedOn = _settings.Current.KnownPhones;
        _receiver.Decided();
        StatusChanged?.Invoke();
    }

    /// <summary>Raised on the UI thread.</summary>
    public event Action? StatusChanged;

    private bool IsWanted => _settings.Current.PhoneRemote && !DemoMode.IsOn;
    /// <summary>What runs is what the settings ask for. YouTube takes a new name only with a new connection.</summary>
    private bool IsApplied => _lounge is null ? !IsWanted : IsWanted && _openAs == ScreenName;

    public void Start()
    {
        _settings.Changed += s => _dispatcher.TryEnqueue(() => { LookAtDecisions(); _ = ApplyAsync(); });
        if (DemoMode.Phone is not null || DemoMode.NewPhone is not null) _settings.Changed += _ => _dispatcher.TryEnqueue(() => StatusChanged?.Invoke());
        _ = ApplyAsync();
    }

    /// <summary>Follows the switch and the name, one change at a time.</summary>
    private async Task ApplyAsync()
    {
        if (_switching || _stopped || IsApplied) return;
        _switching = true;
        try
        {
            while (!_stopped && !IsApplied)
            {
                if (_lounge is null) Open();
                else await CloseAsync();
            }
        }
        catch (Exception ex) { Log.Error("Could not switch the phone remote", ex); }
        finally { _switching = false; }
        if (!_stopped) StatusChanged?.Invoke();
    }

    private void Open()
    {
        var name = _openAs = ScreenName;
        LoungeConnection? lounge = null;
        lounge = new LoungeConnection(_http, new LoungeScreenStore(Path.Combine(App.DataDirectory, "screen.bin")), name,
            commands => Post(lounge, () => _receiver.Handle(commands)));
        _lounge = lounge;
        lounge.ConnectedChanged += _ => Post(lounge, () =>
        {
            if (!lounge.IsConnected) _receiver.Forget();
            StatusChanged?.Invoke();
        });
        _timer.Start();
        _dial = new DialServer(name, lounge.Screen.DeviceId, lounge.PairAsync, LocalOnly);
        try
        {
            _dial.Start();
            if (LocalOnly) Log.Info($"Phone search only on this computer, port {_dial.Port}");
        }
        catch (SocketException ex) { Log.Error("Phones cannot find this computer", ex); }
        StatusChanged?.Invoke();
    }

    private void Post(LoungeConnection? from, Action action) => _dispatcher.TryEnqueue(() =>
    {
        if (!_stopped && (from is null || ReferenceEquals(from, _lounge))) action();
    });

    private async Task CloseAsync()
    {
        _timer.Stop();
        _loading?.Cancel();
        var (lounge, dial) = (_lounge, _dial);
        (_lounge, _dial) = (null, null);
        _receiver.Forget();
        if (dial is not null) await dial.DisposeAsync();
        if (lounge is not null) await lounge.DisposeAsync();
    }

    /// <summary>Says goodbye to the phone when the app closes.</summary>
    public void Stop()
    {
        _stopped = true;
        _timer.Stop();
        _loading?.Cancel();
        var (lounge, dial) = (_lounge, _dial);
        (_lounge, _dial) = (null, null);
        if (lounge is null) return;
        Task.Run(async () =>
        {
            if (dial is not null) await dial.DisposeAsync();
            await lounge.DisposeAsync();
        }).Wait(TimeSpan.FromMilliseconds(700));
    }

    RemoteState IRemotePlayer.State => new(_player.Current?.VideoId, _player.IsPlaying, _player.IsBusy, _player.LivePosition,
        _player.DurationSeconds, _player.Volume, _player.HasNext, _player.IsShuffle, _player.Repeat);

    /// <summary>A thumbs up on the phone goes to YouTube and not to this computer, so ask there while somebody uses one.</summary>
    private void LookAtLike()
    {
        if (_receiver.Phones.Count == 0 || !_player.IsPlaying || _player.Current is not { } track || DateTime.UtcNow - _likeAsked < LikeInterval) return;
        _likeAsked = DateTime.UtcNow;
        _ = _likes.RefreshAsync(track.VideoId);
    }

    void IRemotePlayer.Resume() => _player.Resume();
    void IRemotePlayer.Pause() => _player.Pause();
    void IRemotePlayer.Next() => _player.Next();
    void IRemotePlayer.Previous() => _player.Previous();
    void IRemotePlayer.Seek(double seconds) => _player.Seek(seconds);
    void IRemotePlayer.SetVolume(double volume) => _player.Volume = volume;
    void IRemotePlayer.StepVolume(int steps) => _player.StepVolume(steps);
    void IRemotePlayer.SetShuffle(bool on) => _player.IsShuffle = on;
    void IRemotePlayer.SetRepeat(RepeatMode mode) => _player.Repeat = mode;

    void IRemotePlayer.Play(IReadOnlyList<string> videoIds, int index, double position)
    {
        // Another song of the list that already plays: no need to start over
        if (position < 1 && videoIds.SequenceEqual(_list) && EntryOf(videoIds, index) is { } entry)
        {
            _loading?.Cancel();
            _player.JumpTo(entry);
            return;
        }
        // The iPhone shuffles by itself and sends the whole list again with the playing song in front, and so do phones that
        // connect again: the song plays on without a gap. From the start means that somebody wants to hear it again
        var gap = Math.Abs(position - _player.LivePosition);
        if (_player.Current?.VideoId == videoIds[index] && gap < (position < 1 ? 3 : SamePlace))
        {
            if (videoIds.Except(_list).Any()) _player.Resume(); // another list, so somebody wants to hear it
            Follow(videoIds, asListed: true);
            return;
        }
        _loading?.Cancel();
        _loading = new CancellationTokenSource();
        _work = LoadAsync(Task.CompletedTask, videoIds, _loading.Token, tracks =>
        {
            _list = videoIds;
            var start = tracks.FindIndex(t => t.VideoId == videoIds[index]);
            _player.PlayList(tracks, Math.Max(0, start), startAt: start >= 0 ? position : 0);
        });
    }

    /// <summary>The song at this place of the phone's list, unless the computer plays something else by now.</summary>
    private QueueEntry? EntryOf(IReadOnlyList<string> videoIds, int index)
    {
        var queue = _player.QueueEntries;
        if (videoIds.Except(queue.Select(e => e.Track.VideoId)).Any()) return null;
        // The same place as long as nobody has shuffled or added anything
        return index < queue.Count && queue[index].Track.VideoId == videoIds[index] ? queue[index]
            : queue.FirstOrDefault(e => e.Track.VideoId == videoIds[index]);
    }

    void IRemotePlayer.ChangeQueue(IReadOnlyList<string> videoIds) => Follow(videoIds, asListed: false);

    private void Follow(IReadOnlyList<string> videoIds, bool asListed)
    {
        if (_loading is null or { IsCancellationRequested: true }) _loading = new CancellationTokenSource();
        // After the list itself, which may still be loading
        _work = LoadAsync(_work, videoIds, _loading.Token, tracks =>
        {
            _player.FollowQueue(_list, tracks, asListed);
            _list = videoIds;
        });
    }

    /// <summary>The phone only sends IDs; titles and covers come from YouTube Music. A new list ends whatever is loading.</summary>
    private async Task LoadAsync(Task before, IReadOnlyList<string> videoIds, CancellationToken ct, Action<List<Track>> use)
    {
        try
        {
            await before;
            var missing = videoIds.Where(id => !_known.ContainsKey(id)).ToList();
            if (missing.Count > 0)
            {
                var tracks = await _api.GetTracksAsync(missing, ct);
                if (_known.Count > 2000) _known.Clear();
                foreach (var t in tracks) _known[t.VideoId] = t;
            }
            if (ct.IsCancellationRequested) return;
            var found = videoIds.Where(_known.ContainsKey).Select(id => _known[id]).ToList();
            Log.Info($"List from the phone: {found.Count} of {videoIds.Count} songs");
            if (found.Count > 0) use(found);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Could not load the list from the phone", ex); }
    }
}
