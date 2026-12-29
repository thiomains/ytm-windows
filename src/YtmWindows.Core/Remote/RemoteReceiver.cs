using System.Text.Json;
using YtmWindows.Core.Playback;

namespace YtmWindows.Core.Remote;

/// <summary>What the player does right now, for the phone.</summary>
public readonly record struct RemoteState(string? VideoId, bool IsPlaying, bool IsBusy, double Position, double Duration, double Volume, bool HasNext,
    bool IsShuffle = false, RepeatMode Repeat = RepeatMode.Off);

/// <summary>What a phone may do with the player.</summary>
public interface IRemotePlayer
{
    RemoteState State { get; }
    void Play(IReadOnlyList<string> videoIds, int index, double position);
    /// <summary>The songs around the playing one have changed; that one plays on.</summary>
    void ChangeQueue(IReadOnlyList<string> videoIds);
    void Resume();
    void Pause();
    void Next();
    void Previous();
    void Seek(double seconds);
    void SetVolume(double volume);
    /// <summary>One step louder (+1) or quieter (-1), as large as elsewhere in the app.</summary>
    void StepVolume(int steps);
    void SetShuffle(bool on);
    void SetRepeat(RepeatMode mode);
}

/// <summary>
/// The part of a television: carries out the commands of the phones and tells them what is playing. Not thread safe, the
/// app calls it on the UI thread only.
/// </summary>
/// <param name="access">What the user has decided about the phone with this ID. Without it every phone is allowed.</param>
public sealed class RemoteReceiver(IRemotePlayer player, Action<IReadOnlyList<LoungeMessage>> send, Func<DateTime>? now = null,
    Func<string, PhoneAccess>? access = null)
{
    // Numbers of YouTube's player
    private const int Idle = -1, Playing = 1, Paused = 2, Loading = 3;

    /// <summary>The phone counts on by itself; this only straightens it out.</summary>
    private static readonly TimeSpan Repeat = TimeSpan.FromSeconds(5);
    /// <summary>What the iPhone sends for its volume buttons. How far a press goes is decided here, like a notch of the wheel.</summary>
    private const double ButtonStep = 5;
    /// <summary>Further from where the song should be than this means that someone has moved it.</summary>
    private const double Jump = 2;

    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);
    private readonly Dictionary<string, string> _phones = [];
    private bool _allKnowRepeatOne;
    private string? _listId;
    private string? _token;
    private string[] _videoIds = [];
    private int _index = -1;
    private RemoteState _told;
    private DateTime _toldAt;
    private string? _nonceOf;
    private string _nonce = "";
    private bool _wasTrusted;
    /// <summary>The list that a phone came with while it had to wait: it plays as soon as the phone is allowed.</summary>
    private LoungeCommand? _held;

    /// <summary>Names of the connected phones that may control the player, as YouTube reports them.</summary>
    public IReadOnlyCollection<string> Phones => [.. _phones.Where(p => AccessOf(p.Key) == PhoneAccess.Allowed).Select(p => p.Value)];

    /// <summary>The connected phone that the user has to decide about next.</summary>
    public ConnectedPhone? Asking =>
        _phones.Where(p => AccessOf(p.Key) == PhoneAccess.Unknown).Select(p => (ConnectedPhone?)new(p.Key, p.Value)).FirstOrDefault();

    /// <summary>Whether the phone with this ID is there, allowed or not.</summary>
    public bool IsConnected(string id) => _phones.ContainsKey(id);

    /// <summary>A phone has come or gone, or <see cref="Decided"/> has changed what one may do.</summary>
    public event Action? PhonesChanged;

    private PhoneAccess AccessOf(string id) => access?.Invoke(id) ?? PhoneAccess.Allowed;

    /// <summary>
    /// A command does not say which phone it is from. So all connected phones have to be allowed; otherwise a blocked one could
    /// control the player whenever an allowed one is there.
    /// </summary>
    private bool IsTrusted => access is null || (_phones.Count > 0 && _phones.Keys.All(id => AccessOf(id) == PhoneAccess.Allowed));

    /// <summary>Call after the user has decided about a phone.</summary>
    public void Decided()
    {
        if (_phones.Count == 0) return;
        PhonesChanged?.Invoke();
        Welcome(isNew: false);
    }

    /// <summary>Tells the phones everything once they may know it, and plays what they came with.</summary>
    private void Welcome(bool isNew)
    {
        var (trusted, before) = (IsTrusted, _wasTrusted);
        _wasTrusted = trusted;
        if (!trusted)
        {
            if (Asking is null) _held = null; // it came from a blocked phone
            return;
        }
        if (before && !isNew) return;
        if (_held is { } held)
        {
            _held = null;
            SetPlaylist(held);
        }
        Tell(player.State);
        TellModes(player.State);
    }

    public void Handle(IEnumerable<LoungeCommand> commands)
    {
        foreach (var command in commands)
        {
            try { Handle(command); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                Log.Error($"Could not carry out {command.Name} from the phone", ex);
            }
        }
    }

    // YouTube sends these all the time
    private static readonly HashSet<string> Usual = ["loungeStatus", "remoteConnected", "remoteDisconnected", "getNowPlaying", "getVolume",
        "setVolume", "getSubtitlesTrack", "getPartyGamesMode", "getDiscoveryDeviceId", "onUserActivity", "noop", "c", "S"];

    /// <summary>What a phone sends is not documented, so the log keeps it, without songs and names.</summary>
    private static void Note(LoungeCommand command)
    {
        if (Usual.Contains(command.Name) && command.Text("delta") is null) return;
        var modes = string.Concat(new[] { "shuffleEnabled", "loopEnabled", "loopMode", "autoplayMode", "delta" }
            .Where(key => command.Text(key) is not null).Select(key => $" {key}={command.Text(key)}"));
        Log.Info($"From the phone: {command.Name}{modes}");
    }

    private void Handle(LoungeCommand command)
    {
        Note(command);
        if (command.Name is not ("loungeStatus" or "remoteConnected" or "remoteDisconnected") && !IsTrusted)
        {
            PutOff(command);
            return;
        }
        switch (command.Name)
        {
            case "loungeStatus": UpdatePhones(command); break;
            case "remoteConnected" or "remoteDisconnected": break; // loungeStatus says the same
            case "setPlaylist": SetPlaylist(command); break;
            case "updatePlaylist": UpdatePlaylist(command); break;
            case "play": player.Resume(); break;
            case "pause" or "stopVideo": player.Pause(); break;
            case "next": player.Next(); break;
            case "previous": player.Previous(); break;
            case "seekTo" when command.Number("newTime") is { } to: player.Seek(Math.Max(0, to)); break;
            case "setVolume" when command.Text("muted") != "true" && command.Number("delta") is { } press && Math.Abs(press) == ButtonStep:
                player.StepVolume(Math.Sign(press));
                break;
            case "setVolume" when command.Number("volume") is { } volume:
                // With a step, that is what counts, as on televisions: the phone may not know the present volume
                if (command.Number("delta") is { } step) volume = player.State.Volume + step;
                player.SetVolume(command.Text("muted") == "true" ? 0 : Math.Clamp(volume, 0, 100));
                break;
            case "setPlaylistMode":
                if (command.Text("shuffleEnabled") is { } shuffle) player.SetShuffle(shuffle == "true");
                // Knows on and off only: "repeat one" is left alone when the phone means shuffle
                if (command.Text("loopEnabled") is { } loop && (loop == "true") != (player.State.Repeat != RepeatMode.Off))
                    player.SetRepeat(loop == "true" ? RepeatMode.All : RepeatMode.Off);
                TellModes(player.State);
                break;
            case "setLoopMode":
                player.SetRepeat(command.Text("loopMode") switch { "LOOP_MODE_ONE" => RepeatMode.One, "LOOP_MODE_ALL" => RepeatMode.All, _ => RepeatMode.Off });
                TellModes(player.State, shuffle: false);
                break;
            case "getLoopMode": TellModes(player.State, shuffle: false); break;
            case "getVolume": send([VolumeMessage(player.State)]); break;
            case "getNowPlaying": Tell(player.State); break;
            // The app asks for these on connecting and waits for an answer
            case "getPartyGamesMode": send([new LoungeMessage("onPartyGamesModeChanged", ("isActive", false))]); break;
            case "getSubtitlesTrack":
                send([new LoungeMessage("onSubtitlesTrackChanged", ("videoId", player.State.VideoId ?? ""))]);
                break;
        }
    }

    /// <summary>
    /// The answer to a phone that may not control anything (yet). It gets the answers it needs to stay connected while the user
    /// decides, but does not learn what is playing.
    /// </summary>
    private void PutOff(LoungeCommand command)
    {
        switch (command.Name)
        {
            // On connecting this can come before YouTube says which phone it is
            case "setPlaylist" when _phones.Count == 0 || Asking is not null: _held = command; break;
            case "getNowPlaying": send([new LoungeMessage("nowPlaying")]); break;
            case "getPartyGamesMode": send([new LoungeMessage("onPartyGamesModeChanged", ("isActive", false))]); break;
            case "getSubtitlesTrack": send([new LoungeMessage("onSubtitlesTrackChanged", ("videoId", ""))]); break;
        }
    }

    /// <summary>Call twice a second: tells the phone about whatever has changed since.</summary>
    public void Look()
    {
        if (_phones.Count == 0 || !IsTrusted) return;
        var state = player.State;
        if (state.IsShuffle != _told.IsShuffle || state.Repeat != _told.Repeat)
            TellModes(state, shuffle: state.IsShuffle != _told.IsShuffle);
        var since = _now() - _toldAt;
        var expected = _told.Position + (_told is { IsPlaying: true, IsBusy: false } ? since.TotalSeconds : 0);
        if (state.VideoId != _told.VideoId || StatusOf(state) != StatusOf(_told) || Math.Abs(state.Duration - _told.Duration) > 0.5
            || Math.Abs(state.Position - expected) > Jump || state.HasNext != _told.HasNext
            || (state.IsPlaying && since >= Repeat))
            Tell(state);
        else if (Math.Abs(state.Volume - _told.Volume) >= 0.5)
        {
            _told = _told with { Volume = state.Volume };
            send([VolumeMessage(state)]);
        }
    }

    /// <summary>A new session does not know anything about the one before.</summary>
    public void Forget()
    {
        _held = null;
        _wasTrusted = false;
        if (_phones.Count == 0) return;
        _phones.Clear();
        PhonesChanged?.Invoke();
    }

    private void UpdatePhones(LoungeCommand command)
    {
        if (command.Text("devices") is not { } devices) return;
        using var doc = JsonDocument.Parse(devices);
        var phones = new Dictionary<string, string>();
        _allKnowRepeatOne = true;
        foreach (var device in doc.RootElement.EnumerateArray())
            if (Str(device, "type") == "REMOTE_CONTROL" && Str(device, "id") is { } id)
            {
                if (!_phones.ContainsKey(id)) Log.Info($"A phone with {Str(device, "app")}, theme {Str(device, "theme")}, that can {Str(device, "capabilities")}");
                _allKnowRepeatOne &= Str(device, "capabilities")?.Split(',').Contains("mlm") == true;
                phones[id] = Str(device, "name") is { Length: > 0 } name ? name : Str(device, "clientName") ?? "";
            }

        var isNew = phones.Keys.Any(id => !_phones.ContainsKey(id));
        var changed = isNew || phones.Count != _phones.Count;
        _phones.Clear();
        foreach (var (id, name) in phones) _phones[id] = name;
        if (phones.Count == 0) _held = null;
        if (changed) PhonesChanged?.Invoke();
        Welcome(isNew);

        static string? Str(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private void SetPlaylist(LoungeCommand command)
    {
        var videoId = command.Text("videoId");
        var ids = command.Text("videoIds")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (ids.Length == 0 && videoId is { Length: > 0 }) ids = [videoId];
        if (ids.Length == 0) return; // the phone has only opened the connection, without a song

        var index = (int)Math.Clamp(command.Number("currentIndex") ?? 0, 0, ids.Length - 1);
        if (videoId is { Length: > 0 } && ids[index] != videoId && Array.IndexOf(ids, videoId) is var found and >= 0) index = found;
        _listId = command.Text("listId");
        _token = command.Text("ctt");
        _videoIds = ids;
        _index = index;
        player.Play(ids, index, Math.Max(0, command.Number("currentTime") ?? 0));
        // Perhaps nothing has changed for the player, but the phone waits for an answer
        if (player.State.VideoId == ids[index]) Tell(player.State);
    }

    private void UpdatePlaylist(LoungeCommand command)
    {
        var ids = command.Text("videoIds")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
        _listId = command.Text("listId") ?? _listId;
        if (ids.Length == 0 || ids.SequenceEqual(_videoIds)) return;
        // The phone has removed the playing song, so it should end; one that was never in its list plays on
        if (player.State.VideoId is { } playing && _videoIds.Contains(playing) && !ids.Contains(playing)) player.Next();
        _videoIds = ids;
        player.ChangeQueue(ids);
        Tell(player.State);
    }

    /// <summary>Everything about the playing song. The phone takes all of it from these messages, it does not look anything up.</summary>
    private void Tell(RemoteState state)
    {
        _told = state with { IsShuffle = _told.IsShuffle, Repeat = _told.Repeat };
        _toldAt = _now();
        if (state.VideoId is not { } videoId)
        {
            send([new LoungeMessage("nowPlaying")]);
            return;
        }
        if (_nonceOf != videoId)
        {
            _nonceOf = videoId;
            _nonce = Guid.NewGuid().ToString("N")[..16];
        }
        // Someone may have started another list on the computer: then the song has no place in the phone's list. The same
        // song can be in it twice, so stay close to the last place.
        if (_index < 0 || _index >= _videoIds.Length || _videoIds[_index] != videoId)
        {
            var next = _index >= 0 && _index < _videoIds.Length ? Array.IndexOf(_videoIds, videoId, _index) : -1;
            _index = next >= 0 ? next : Array.IndexOf(_videoIds, videoId);
        }
        var inList = _index >= 0;
        var status = StatusOf(state);
        send(
        [
            new LoungeMessage("nowPlaying",
                ("videoId", videoId), ("listId", inList ? _listId : null), ("currentIndex", inList ? _index : null),
                ("ctt", inList ? _token : null), ("state", status), ("currentTime", Round(state.Position)), ("duration", Round(state.Duration)),
                ("loadedTime", Round(state.Duration)), ("seekableStartTime", 0), ("seekableEndTime", Round(state.Duration)), ("cpn", _nonce),
                ("playabilityStatus", "OK")),
            new LoungeMessage("onStateChange",
                ("state", status), ("currentTime", Round(state.Position)), ("duration", Round(state.Duration)), ("loadedTime", Round(state.Duration)),
                ("seekableStartTime", 0), ("seekableEndTime", Round(state.Duration)), ("cpn", _nonce)),
            new LoungeMessage("onHasPreviousNextChanged", ("hasPrevious", true), ("hasNext", state.HasNext)),
            VolumeMessage(state),
        ]);
    }

    /// <param name="shuffle">False when only repeat is meant: phones that know "repeat one" then get just that, as from a television.</param>
    private void TellModes(RemoteState state, bool shuffle = true)
    {
        _told = _told with { IsShuffle = state.IsShuffle, Repeat = state.Repeat };
        var loop = state.Repeat switch { RepeatMode.One => "LOOP_MODE_ONE", RepeatMode.All => "LOOP_MODE_ALL", _ => "LOOP_MODE_OFF" };
        var messages = new List<LoungeMessage>();
        if (shuffle || !_allKnowRepeatOne)
            messages.Add(new("onPlaylistModeChanged", ("shuffleEnabled", state.IsShuffle), ("loopEnabled", state.Repeat != RepeatMode.Off)));
        messages.Add(new("onLoopModeChanged", ("loopMode", loop)));
        messages.Add(new("onHasPreviousNextChanged", ("hasPrevious", true), ("hasNext", state.HasNext)));
        send(messages);
        if (_phones.Count > 0) Log.Info($"Told the phone: {string.Join(", ", messages.Select(m => m.Name))}, loopMode={loop} shuffle={state.IsShuffle}");
    }

    private static LoungeMessage VolumeMessage(RemoteState state) =>
        new("onVolumeChanged", ("volume", (int)Math.Round(state.Volume)), ("muted", state.Volume <= 0));

    private static double Round(double seconds) => Math.Round(seconds, 3);

    private static int StatusOf(RemoteState state) =>
        state.VideoId is null ? Idle : state.IsBusy ? Loading : state.IsPlaying ? Playing : Paused;
}
