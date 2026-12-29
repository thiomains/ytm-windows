using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;
using YtmWindows.Core.Remote;

namespace YtmWindows.Core.Tests;

public class PhoneRemoteTests
{
    private static LoungeCommand Command(string name, object? data = null) =>
        new(1, name, data is null ? default : JsonSerializer.SerializeToElement(data));

    // Reading

    [Fact]
    public void Commands_are_found_wherever_the_pieces_end()
    {
        const string answer = "52\n[[0,[\"c\",\"SID\",\"\",8]]\n,[1,[\"S\",\"group\"]]\n]\n70\n[[2,[\"setVolume\",{\"volume\":\"40\",\"odd\":\"]}[\\\"\"}]]\n]\n14\n[[3,[\"noop\"]]]";
        for (var size = 1; size < answer.Length; size++)
        {
            var reader = new LoungeReader();
            var commands = answer.Chunk(size).SelectMany(p => reader.Read(p)).ToList();
            Assert.Equal(["c", "S", "setVolume", "noop"], commands.Select(c => c.Name));
            Assert.Equal([0, 1, 2, 3], commands.Select(c => c.Id));
            Assert.Equal("SID", commands[0].Data.GetString());
            Assert.Equal(40, commands[2].Number("volume"));
            Assert.Equal("]}[\"", commands[2].Text("odd"));
            Assert.Null(commands[3].Text("volume"));
        }
    }

    [Fact]
    public void Messages_become_form_fields_without_empty_values()
    {
        var form = LoungeMessage.ToForm([new("a", ("n", 1.5), ("b", true), ("gone", null)), new("c")], 7);
        Assert.Equal("count=2&ofs=7&req0__sc=a&req0_n=1.5&req0_b=true&req1__sc=c", string.Join('&', form.Select(f => $"{f.Key}={f.Value}")));
    }

    // Commands

    private sealed class Player : IRemotePlayer
    {
        public List<string> Calls { get; } = [];
        public RemoteState State { get; set; }
        public void Play(IReadOnlyList<string> ids, int index, double position) => Calls.Add($"play {string.Join('+', ids)} {index} {position}");
        public void ChangeQueue(IReadOnlyList<string> ids) => Calls.Add($"queue {string.Join('+', ids)}");
        public void Resume() => Calls.Add("resume");
        public void Pause() => Calls.Add("pause");
        public void Next() => Calls.Add("next");
        public void Previous() => Calls.Add("previous");
        public void Seek(double seconds) => Calls.Add($"seek {seconds}");
        public void SetVolume(double volume) => Calls.Add($"volume {volume}");
        public void StepVolume(int steps) => Calls.Add($"step {steps}");
        public void SetShuffle(bool on) => State = State with { IsShuffle = on };
        public void SetRepeat(RepeatMode mode) => State = State with { Repeat = mode };
    }

    private readonly Player _player = new();
    private readonly List<LoungeMessage> _sent = [];
    private DateTime _now = new(2026, 12, 25);

    private RemoteReceiver Receiver() => new(_player, _sent.AddRange, () => _now);

    private static LoungeCommand Phones(params string[] names) => Command("loungeStatus", new
    {
        devices = JsonSerializer.Serialize(names.Select(n => new { type = "REMOTE_CONTROL", id = n, name = n })
            .Append(new { type = "LOUNGE_SCREEN", id = "me", name = "me" })),
    });

    private object? Sent(string message, string key) => _sent.Last(m => m.Name == message).Data.FirstOrDefault(d => d.Key == key).Value;

    [Fact]
    public void Buttons_on_the_phone_reach_the_player()
    {
        Receiver().Handle([Command("play"), Command("pause"), Command("next"), Command("previous"), Command("stopVideo"),
            Command("seekTo", new { newTime = "61.5" }), Command("setVolume", new { volume = "35" }), Command("setVolume", new { volume = "400" }),
            Command("setVolume", new { volume = "35", muted = "true" }), Command("seekTo", new { newTime = "NaN" }), Command("somethingNew")]);
        Assert.Equal(["resume", "pause", "next", "previous", "pause", $"seek {61.5}", "volume 35", "volume 100", "volume 0"], _player.Calls);
    }

    [Theory]
    [InlineData("a,b,c", "b", "1", "play a+b+c 1 12")]
    [InlineData("a,b,c", "c", "0", "play a+b+c 2 12")] // the song counts, not the number
    [InlineData("a,b,c", null, "99", "play a+b+c 2 12")]
    [InlineData(null, "b", null, "play b 0 12")]
    public void A_list_starts_at_the_chosen_song(string? ids, string? id, string? index, string expected)
    {
        Receiver().Handle([Command("setPlaylist", new { videoIds = ids, videoId = id, currentIndex = index, currentTime = "12", listId = "L" })]);
        Assert.Equal([expected], _player.Calls);
    }

    [Fact]
    public void Connecting_without_a_song_starts_nothing()
    {
        Receiver().Handle([Command("setPlaylist", new { listId = "L" }), Command("setPlaylist")]);
        Assert.Empty(_player.Calls);
    }

    [Fact]
    public void A_changed_list_keeps_the_song()
    {
        var receiver = Receiver();
        receiver.Handle([Command("setPlaylist", new { videoIds = "a,b", videoId = "a", listId = "L" }),
            Command("updatePlaylist", new { videoIds = "a,x,b", listId = "L" }), Command("updatePlaylist", new { videoIds = "a,x,b", listId = "L" })]);
        Assert.Equal(["play a+b 0 0", "queue a+x+b"], _player.Calls);
    }

    private readonly Dictionary<string, PhoneAccess> _access = [];

    private RemoteReceiver Guarded() => new(_player, _sent.AddRange, () => _now, id => _access.GetValueOrDefault(id));

    private static readonly LoungeCommand List = Command("setPlaylist", new { videoIds = "a,b", videoId = "b", currentTime = "12" });

    [Fact]
    public void A_new_phone_waits_and_its_list_plays_once_it_is_allowed()
    {
        _player.State = new("x", true, false, 10, 200, 50, true);
        var receiver = Guarded();
        receiver.Handle([Phones("Guest"), List, Command("pause"), Command("setVolume", new { volume = "100" }), Command("getNowPlaying"), Command("getPartyGamesMode")]);
        receiver.Look();
        Assert.Empty(_player.Calls);
        Assert.Empty(receiver.Phones);
        Assert.Equal(new ConnectedPhone("Guest", "Guest"), receiver.Asking);
        Assert.Equal(["nowPlaying", "onPartyGamesModeChanged"], _sent.Select(m => m.Name));
        Assert.Null(Sent("nowPlaying", "videoId")); // does not learn what is playing

        _access["Guest"] = PhoneAccess.Allowed;
        receiver.Decided();
        Assert.Equal(["play a+b 1 12"], _player.Calls);
        Assert.Equal(["Guest"], receiver.Phones);
        Assert.Null(receiver.Asking);
        Assert.Equal("x", Sent("nowPlaying", "videoId"));
        receiver.Decided();
        receiver.Handle([Command("pause")]);
        Assert.Equal(["play a+b 1 12", "pause"], _player.Calls);
    }

    [Fact]
    public void A_blocked_phone_does_nothing_and_does_not_ask_again()
    {
        var receiver = Guarded();
        receiver.Handle([Phones("Guest"), List]);
        _access["Guest"] = PhoneAccess.Blocked;
        receiver.Decided();
        receiver.Handle([Phones(), Phones("Guest"), List, Command("play")]);
        Assert.Null(receiver.Asking);
        Assert.Empty(receiver.Phones);
        // Allowed later in the settings: the list from before is not wanted any more
        _access["Guest"] = PhoneAccess.Allowed;
        receiver.Decided();
        Assert.Empty(_player.Calls);
        receiver.Handle([Command("play")]);
        Assert.Equal(["resume"], _player.Calls);
    }

    /// <summary>Nothing in a command says which of the two it is from.</summary>
    [Fact]
    public void Next_to_a_blocked_phone_an_allowed_one_has_to_wait()
    {
        (_access["Mine"], _access["Guest"]) = (PhoneAccess.Allowed, PhoneAccess.Blocked);
        var receiver = Guarded();
        receiver.Handle([Phones("Mine"), Command("play"), Phones("Mine", "Guest"), Command("pause"), Phones("Mine"), Command("next")]);
        Assert.Equal(["resume", "next"], _player.Calls);
        Assert.Equal(["Mine"], receiver.Phones);
        Assert.Equal((true, false), (receiver.IsConnected("Mine"), receiver.IsConnected("Guest")));
        receiver.Handle([Phones("Mine", "Guest")]);
        Assert.True(receiver.IsConnected("Guest")); // also a declined one
    }

    [Theory]
    [InlineData(PhoneAccess.Allowed, true)]
    [InlineData(PhoneAccess.Blocked, false)]
    public void A_list_that_comes_before_the_name_of_the_phone_waits_for_it(PhoneAccess access, bool plays)
    {
        _access["Phone"] = access;
        Guarded().Handle([List, Phones("Phone")]);
        Assert.Equal(plays ? ["play a+b 1 12"] : [], _player.Calls);
    }

    [Fact]
    public void Nothing_is_sent_without_a_phone_and_everything_to_a_new_one()
    {
        _player.State = new("a", true, false, 10, 200, 50, true);
        var receiver = Receiver();
        receiver.Look();
        Assert.Empty(_sent);

        receiver.Handle([Phones("Phone")]);
        Assert.Equal(["Phone"], receiver.Phones);
        Assert.Equal(["nowPlaying", "onStateChange", "onHasPreviousNextChanged", "onVolumeChanged", "onPlaylistModeChanged", "onLoopModeChanged", "onHasPreviousNextChanged"], _sent.Select(m => m.Name));
        Assert.Equal("a", Sent("nowPlaying", "videoId"));
        Assert.Null(Sent("nowPlaying", "listId")); // started on the computer
        Assert.Equal(1, Sent("nowPlaying", "state"));
    }

    [Fact]
    public void The_phone_hears_of_changes_and_not_of_every_look()
    {
        var receiver = Receiver();
        receiver.Handle([Command("setPlaylist", new { videoIds = "a,b,a", videoId = "a", currentIndex = "0", listId = "L" }), Phones("Phone")]);

        void After(double seconds, RemoteState state, params string[] expected)
        {
            _sent.Clear();
            _now += TimeSpan.FromSeconds(seconds);
            _player.State = state;
            receiver.Look();
            Assert.Equal(expected, _sent.Select(m => m.Name).Take(1));
        }

        After(1, new("a", false, true, 0, 200, 50, true), "nowPlaying");
        Assert.Equal(3, Sent("nowPlaying", "state"));
        After(1, new("a", true, false, 0, 200, 50, true), "nowPlaying");
        After(1, new("a", true, false, 1, 200, 50, true));
        After(1, new("a", true, false, 90, 200, 50, true), "nowPlaying"); // moved
        After(1, new("a", true, false, 91, 200, 30, true), "onVolumeChanged");
        After(4, new("a", true, false, 95, 200, 30, true), "nowPlaying"); // from time to time
        After(1, new("a", false, false, 96, 200, 30, true), "nowPlaying");
        Assert.Equal(2, Sent("nowPlaying", "state"));
        After(60, new("a", false, false, 96, 200, 30, true));
        After(1, new("b", true, false, 0, 180, 30, true), "nowPlaying");
        Assert.Equal((object)1, Sent("nowPlaying", "currentIndex"));
        After(1, new("a", true, false, 0, 200, 30, false), "nowPlaying");
        Assert.Equal((object)2, Sent("nowPlaying", "currentIndex")); // the second of the two
        Assert.Equal("L", Sent("nowPlaying", "listId"));
        After(1, new(null, false, false, 0, 0, 30, false), "nowPlaying");
        Assert.Empty(_sent[0].Data);
    }

    [Fact]
    public void A_volume_step_counts_from_the_present_volume()
    {
        _player.State = new("a", true, false, 0, 200, 50, true);
        Receiver().Handle([Command("setVolume", new { volume = "90", delta = "-7" }), Command("setVolume", new { volume = "90", delta = "80" }),
            Command("setVolume", new { volume = "90", delta = "5" }), Command("setVolume", new { volume = "90", delta = "-5" }), // the buttons
            Command("setVolume", new { volume = "90", delta = "5", muted = "true" })]);
        Assert.Equal(["volume 43", "volume 100", "step 1", "step -1", "volume 0"], _player.Calls);
    }

    [Fact]
    public void Shuffle_and_repeat_go_both_ways()
    {
        var receiver = Receiver();
        receiver.Handle([Phones("Phone")]);
        (bool, RepeatMode) Now() => (_player.State.IsShuffle, _player.State.Repeat);
        (object?, object?, object?) Told() => (Sent("onPlaylistModeChanged", "shuffleEnabled"), Sent("onPlaylistModeChanged", "loopEnabled"), Sent("onLoopModeChanged", "loopMode"));
        Assert.Equal((false, false, "LOOP_MODE_OFF"), Told());

        receiver.Handle([Command("setPlaylistMode", new { shuffleEnabled = "true", loopEnabled = "true" })]);
        Assert.Equal((true, RepeatMode.All), Now());
        Assert.Equal((true, true, "LOOP_MODE_ALL"), Told());

        receiver.Handle([Command("setLoopMode", new { loopMode = "LOOP_MODE_ONE" })]);
        Assert.Equal((true, true, "LOOP_MODE_ONE"), Told());
        receiver.Handle([Command("setPlaylistMode", new { shuffleEnabled = "false", loopEnabled = "true" })]);
        Assert.Equal((false, RepeatMode.One), Now()); // only shuffle was meant
        receiver.Handle([Command("setPlaylistMode", new { shuffleEnabled = "false", loopEnabled = "false" })]);
        Assert.Equal((false, RepeatMode.Off), Now());

        _sent.Clear();
        receiver.Look();
        Assert.Empty(_sent);
        _player.State = _player.State with { IsShuffle = true }; // on the computer
        receiver.Look();
        Assert.Equal((true, false, "LOOP_MODE_OFF"), Told());
        _sent.Clear();
        receiver.Look();
        Assert.Empty(_sent);
    }

    [Fact]
    public void Repeat_alone_goes_to_phones_that_know_all_of_it()
    {
        LoungeCommand With(string capabilities) => Command("loungeStatus", new
        {
            devices = JsonSerializer.Serialize(new[] { new { type = "REMOTE_CONTROL", id = capabilities, name = "Phone", capabilities } }),
        });
        foreach (var (capabilities, expected) in new[] { ("que,mlm,scn", "onLoopModeChanged"), ("que", "onPlaylistModeChanged") })
        {
            _player.State = new("a", true, false, 0, 200, 50, true);
            var receiver = Receiver();
            receiver.Handle([With(capabilities)]);
            _sent.Clear();
            _player.State = _player.State with { Repeat = RepeatMode.One };
            receiver.Look();
            Assert.Equal(expected, _sent[0].Name);
            Assert.Equal("LOOP_MODE_ONE", Sent("onLoopModeChanged", "loopMode"));
        }
    }

    [Fact]
    public void Removing_the_playing_song_goes_on_to_the_next()
    {
        var receiver = Receiver();
        receiver.Handle([Command("setPlaylist", new { videoIds = "a,b,c", videoId = "b", listId = "L" })]);
        _player.Calls.Clear();
        _player.State = new("b", true, false, 10, 200, 50, true);
        receiver.Handle([Command("updatePlaylist", new { videoIds = "a,c", listId = "L" })]);
        Assert.Equal(["next", "queue a+c"], _player.Calls);

        _player.Calls.Clear();
        _player.State = _player.State with { VideoId = "started-here" };
        receiver.Handle([Command("updatePlaylist", new { videoIds = "a", listId = "L" })]);
        Assert.Equal(["queue a"], _player.Calls);
    }

    [Fact]
    public void Phones_that_leave_are_gone()
    {
        var changes = 0;
        var receiver = Receiver();
        receiver.PhonesChanged += () => changes++;
        receiver.Handle([Phones("One"), Phones("One"), Phones("One", "Two"), Phones()]);
        Assert.Empty(receiver.Phones);
        Assert.Equal(3, changes);
        receiver.Handle([Phones("One")]);
        receiver.Forget();
        Assert.Empty(receiver.Phones);
    }

    // Queue

    private static Track Song(string id) => new(id, id, [], null, null, []);

    private static Track[] Songs(string ids) => [.. ids.Where(c => c != ' ').Select(c => Song($"{c}"))];
    private static string[] Ids(string ids) => [.. Songs(ids).Select(t => t.VideoId)];
    private static string Order(PlayQueue queue) => string.Concat(queue.Entries.Select(e => e.Track.VideoId));

    [Theory]
    [InlineData("abc", "abxc", "abxc")] // next
    [InlineData("abc", "abcx", "abcx")] // at the end
    [InlineData("abc", "bc", "bc")]
    [InlineData("abc", "bca", "bca")] // moved
    [InlineData("abc", "bac", "bac")]
    [InlineData("abc", "xaby", "xaby")]
    [InlineData("abcdef", "fbdace", "fbdace")]
    [InlineData("aba", "abab", "abab")] // the same song twice
    [InlineData("abab", "abb", "abb")]
    [InlineData("abc", "ac", "abc")] // the playing song stays
    public void The_queue_follows_the_phone(string before, string after, string expected)
    {
        var queue = new PlayQueue();
        queue.Start(Songs(before), 1);
        var playing = queue.CurrentEntry;
        queue.Follow(Ids(before), Songs(after));
        Assert.Same(playing, queue.CurrentEntry);
        Assert.Equal(expected, Order(queue));
    }

    [Fact]
    public void Changes_from_the_phone_keep_those_of_the_computer()
    {
        var queue = new PlayQueue();
        queue.Start(Songs("abcd"), 0);
        queue.PlayNext(Songs("P")); // only here
        queue.Remove(queue.Entries.Single(e => e.Track.VideoId == "c"));
        queue.AppendAutoplay(Songs("Z"));
        Assert.Equal("aPbdZ", Order(queue));

        queue.Follow(Ids("abcd"), Songs("axbcdy"));
        Assert.Equal("axPbdyZ", Order(queue));
        queue.Follow(Ids("axbcdy"), Songs("axcdby"));
        Assert.Equal("axPdbyZ", Order(queue)); // c does not come back
    }

    [Fact]
    public void Changes_from_the_phone_keep_the_shuffled_order()
    {
        var queue = new PlayQueue(new Random(3));
        queue.Start(Songs("abcdefgh"), 0, shuffle: true);
        var before = Order(queue);
        queue.Follow(Ids("abcdefgh"), Songs("axycdefgh")); // two play next, b goes
        Assert.True(queue.IsShuffle);
        Assert.Equal("axy" + before[1..].Replace("b", ""), Order(queue));

        queue.Follow(Ids("axycdefgh"), Songs("axycdefghz"));
        Assert.Equal(before.Replace("b", "").Replace("a", "axy"), Order(queue).Replace("z", ""));
        Assert.Contains("z", Order(queue));
        queue.SetShuffle(false);
        Assert.Equal("axycdefghz", Order(queue));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // shuffled here before
    public void A_list_shuffled_on_the_phone_plays_in_that_order(bool shuffle)
    {
        var queue = new PlayQueue(new Random(3));
        queue.Start(Songs("abcdef"), 2, shuffle);
        var playing = queue.CurrentEntry;
        queue.Follow(Ids("abcdef"), Songs("cfbeda"), asListed: true);
        Assert.True(queue.IsShuffle);
        Assert.Same(playing, queue.CurrentEntry);
        Assert.Equal("cfbeda", Order(queue));
        queue.Follow(Ids("cfbeda"), Songs("cdaefb"), asListed: true); // again
        Assert.Equal("cdaefb", Order(queue));

        // Later changes there refer to that order
        queue.Follow(Ids("cdaefb"), Songs("cxdafby"));
        Assert.Equal("cxdafby", Order(queue));
        Assert.True(queue.IsShuffle);
        queue.SetShuffle(false);
        Assert.Equal("abycxdf", Order(queue));
        Assert.Same(playing, queue.CurrentEntry);
    }

    [Fact]
    public void Another_list_or_the_old_order_from_the_phone_ends_shuffle()
    {
        var queue = new PlayQueue();
        queue.Start(Songs("abcd"), 0);
        queue.Follow(Ids("abcd"), Songs("adbc"), asListed: true);
        Assert.True(queue.IsShuffle);
        queue.Follow(Ids("adbc"), Songs("adbc"), asListed: true); // connected again
        Assert.True(queue.IsShuffle);
        queue.Follow(Ids("adbc"), Songs("abcd"), asListed: true);
        Assert.False(queue.IsShuffle);
        queue.SetShuffle(true);
        queue.Follow(Ids("abcd"), Songs("xay"), asListed: true);
        Assert.False(queue.IsShuffle);
        Assert.Equal("xay", Order(queue));
    }

    [Fact]
    public void The_phone_gets_an_answer_even_if_the_song_plays_on()
    {
        var receiver = Receiver();
        receiver.Handle([Phones("Phone")]);
        _player.State = new("b", true, false, 60, 200, 50, true);
        receiver.Look();
        _sent.Clear();
        receiver.Handle([Command("setPlaylist", new { videoIds = "b,c,a", videoId = "b", currentIndex = "0", currentTime = "59", listId = "L" })]);
        Assert.Equal((object)0, Sent("nowPlaying", "currentIndex"));
        Assert.Equal(60.0, Sent("nowPlaying", "currentTime"));
    }

    [Fact]
    public void A_queue_the_phone_does_not_know_only_gets_the_new_songs()
    {
        var queue = new PlayQueue();
        queue.Start(Songs("mno"), 1);
        queue.Follow(Ids("abc"), Songs("acxb"));
        Assert.Equal("mnox", Order(queue));
        Assert.Equal("n", queue.Current?.VideoId);

        // YouTube adds the playing song to the phone's list by itself; from then on both know a place in common
        queue.Follow(Ids("acxb"), Songs("ancxb"));
        Assert.Equal("mnox", Order(queue));
        queue.Follow(Ids("ancxb"), Songs("anycxb"));
        Assert.Equal("mnyox", Order(queue));
    }

    [Fact]
    public void A_song_queued_here_does_not_come_twice_once_it_plays()
    {
        var queue = new PlayQueue();
        queue.Start(Songs("ab"), 0);
        queue.PlayNext(Songs("P"));
        queue.MoveNext();
        queue.Follow(Ids("ab"), Songs("aPb"));
        Assert.Equal("aPb", Order(queue));
        queue.Follow(Ids("aPb"), Songs("aPPb")); // on purpose this time
        Assert.Equal("aPPb", Order(queue));
    }

    [Fact]
    public async Task Songs_are_looked_up_by_id()
    {
        const string video = """{"playlistPanelVideoRenderer":{"videoId":"ID","title":{"runs":[{"text":"Title ID"}]},"shortBylineText":{"runs":[{"text":"Artist"}]},"lengthText":{"runs":[{"text":"3:05"}]}}}""";
        var handler = new InnerTubeClientTests.CapturingHandler("{\"queueDatas\":[{\"content\":" + video.Replace("ID", "a")
            + "},{\"content\":{\"playlistPanelVideoWrapperRenderer\":{\"primaryRenderer\":" + video.Replace("ID", "b") + "}}},{\"content\":{}}]}");
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));
        var tracks = await api.GetTracksAsync(["a", "b", "a", "unknown"]);
        Assert.Equal(["Title a", "Title b"], tracks.Select(t => t.Title));
        Assert.Equal(TimeSpan.FromSeconds(185), tracks[0].Duration);
        var (url, body) = Assert.Single(handler.Requests);
        Assert.Contains("/music/get_queue", url);
        Assert.Equal(3, body.GetProperty("videoIds").GetArrayLength());
    }

    // Network search

    [Theory]
    [InlineData("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nST: urn:dial-multiscreen-org:service:dial:1\r\n\r\n", true)]
    [InlineData("M-SEARCH * HTTP/1.1\r\nst:ssdp:all\r\n\r\n", true)]
    [InlineData("M-SEARCH * HTTP/1.1\r\nST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n\r\n", false)]
    [InlineData("NOTIFY * HTTP/1.1\r\nST: ssdp:all\r\n\r\n", false)]
    public void Only_searches_for_televisions_are_answered(string request, bool answered) => Assert.Equal(answered, DialServer.IsSearch(request));

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    public void Only_the_home_network_is_answered(string address, bool answered) => Assert.Equal(answered, DialServer.IsPrivate(IPAddress.Parse(address)));

    [Theory]
    [InlineData("pairingCode=abc-1&theme=m", "abc-1")]
    [InlineData("dialLaunch=browse&pairingCode=abc&theme=cl&topic=music", "abc")]
    [InlineData("pairingCode=abc&theme=cl", null)] // the YouTube app
    [InlineData("theme=m", null)]
    [InlineData("", null)]
    public void The_code_is_taken_from_YouTube_Music_only(string body, string? code) => Assert.Equal(code, DialServer.CodeFrom(body));

    [Fact]
    public async Task A_phone_finds_the_address_and_leaves_its_code()
    {
        string? got = null;
        await using var dial = new DialServer("A & B", "id-1", (code, _) => { got = code; return code == "bad" ? throw new HttpRequestException() : Task.CompletedTask; }, localOnly: true);
        dial.Start();
        using var http = new HttpClient();
        var root = $"http://127.0.0.1:{dial.Port}";

        var description = await http.GetAsync(root + "/dd.xml");
        Assert.Contains("<friendlyName>A &amp; B</friendlyName>", await description.Content.ReadAsStringAsync());
        var apps = Assert.Single(description.Headers.GetValues("Application-URL"));
        Assert.Contains("<state>running</state>", await http.GetStringAsync(apps + "YouTube"));

        var launch = await http.PostAsync(apps + "YouTube", new StringContent("pairingCode=c-1&theme=m"));
        Assert.Equal(HttpStatusCode.Created, launch.StatusCode);
        Assert.Equal($"{root}/apps/YouTube/run", launch.Headers.Location?.ToString());
        Assert.Equal("c-1", got);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.PostAsync(apps + "YouTube", new StringContent("pairingCode=bad&theme=m"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(apps + "Netflix")).StatusCode);
    }

    [Fact]
    public async Task A_search_in_the_network_leads_to_the_address()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var dial = new DialServer("x", "id-1", (_, _) => Task.CompletedTask, localOnly: true);
        dial.Start();
        using var phone = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        phone.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Loopback.GetAddressBytes());
        var search = Encoding.ASCII.GetBytes($"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: {DialServer.Service}\r\n\r\n");
        await phone.SendAsync(search, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), limit.Token);
        // Other programs on this computer may answer as well
        string answer;
        do answer = Encoding.ASCII.GetString((await phone.ReceiveAsync(limit.Token)).Buffer);
        while (!answer.Contains("uuid:id-1"));
        Assert.StartsWith("HTTP/1.1 200 OK\r\n", answer);
        Assert.Contains($"\r\nLOCATION: http://127.0.0.1:{dial.Port}/dd.xml\r\n", answer);
    }

    [Theory]
    [InlineData("Origin", "https://evil.example")]
    [InlineData("Origin", "null")]
    [InlineData("Host", "evil.example")]
    public async Task Web_pages_cannot_leave_a_code(string header, string value)
    {
        var called = false;
        await using var dial = new DialServer("x", "id", (_, _) => { called = true; return Task.CompletedTask; }, localOnly: true);
        dial.Start();
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{dial.Port}/apps/YouTube") { Content = new StringContent("pairingCode=c&theme=m") };
        request.Headers.TryAddWithoutValidation(header, value);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(request)).StatusCode);
        Assert.False(called);
    }

    // Lounge

    /// <summary>YouTube's side: answers like the real lounge did on 2026-12-25.</summary>
    private sealed class FakeLounge : HttpMessageHandler
    {
        public Channel<string> Down { get; } = Channel.CreateUnbounded<string>();
        public Channel<string> Up { get; } = Channel.CreateUnbounded<string>();
        public int Screens, Binds;
        public bool RefuseSend;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (url.Contains("generate_screen_id")) return Ok($"{{\"screenId\":\"screen{++Screens}\",\"screenIdSecret\":\"s+{Screens}=\"}}");
            if (url.Contains("get_lounge_token_batch")) return Ok("{\"screens\":[{\"loungeToken\":\"token\"}]}");
            if (url.Contains("register_pairing_code")) { Up.Writer.TryWrite("pair " + body); return Ok(""); }
            Assert.Contains("screenIdSecret=s%2B1%3D&enforce_screen_id_secret_validation=true", url);
            if (request.Method == HttpMethod.Get)
            {
                var text = await Down.Reader.ReadAsync(ct);
                return text == "gone" ? new HttpResponseMessage(HttpStatusCode.NotFound) : Ok(text);
            }
            if (url.Contains("&SID="))
            {
                Up.Writer.TryWrite(body);
                return RefuseSend ? new HttpResponseMessage(HttpStatusCode.BadRequest) : Ok("");
            }
            Binds++;
            return Ok("40\n[[0,[\"c\",\"SID\",\"\",8]]\n,[1,[\"S\",\"group\"]]\n,[2,[\"getNowPlaying\"]]\n]");
        }

        private static HttpResponseMessage Ok(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8) };
    }

    [Fact]
    public async Task The_connection_brings_commands_sends_messages_and_comes_back()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var store = new MemoryStore();
        var lounge = new FakeLounge();
        var commands = Channel.CreateUnbounded<string>();
        var connections = Channel.CreateUnbounded<bool>();
        using var http = new HttpClient(lounge);
        var connection = new LoungeConnection(http, store, "Test",
            got => { foreach (var c in got) commands.Writer.TryWrite(c.Name); }, (_, _) => Task.CompletedTask);
        connection.ConnectedChanged += on => connections.Writer.TryWrite(on);

        async Task Expect(params string[] names)
        {
            foreach (var name in names) Assert.Equal(name, await commands.Reader.ReadAsync(limit.Token));
        }

        await Expect("c", "S", "getNowPlaying");
        lounge.Down.Writer.TryWrite("9\n[[3,[\"pause\"]]]");
        await Expect("pause");
        lounge.Down.Writer.TryWrite("9\n[[3,[\"pause\"]]\n,[4,[\"next\"]]]"); // 3 comes twice
        await Expect("next");

        connection.Send(new LoungeMessage("nowPlaying", ("videoId", "a")));
        Assert.Equal("count=1&ofs=0&req0__sc=nowPlaying&req0_videoId=a", await lounge.Up.Reader.ReadAsync(limit.Token));
        await connection.PairAsync("code", limit.Token);
        Assert.Contains("screenIdSecret=s%2B1%3D", await lounge.Up.Reader.ReadAsync(limit.Token));

        // YouTube forgets the session: join again as the same screen
        lounge.Down.Writer.TryWrite("gone");
        await Expect("c", "S", "getNowPlaying");
        Assert.Equal((1, 2), (lounge.Screens, lounge.Binds));
        foreach (var on in (bool[])[true, false, true]) Assert.Equal(on, await connections.Reader.ReadAsync(limit.Token));

        // The same when it does not take a message
        lounge.RefuseSend = true;
        connection.Send(new LoungeMessage("nowPlaying"));
        await Expect("c", "S", "getNowPlaying");
        lounge.RefuseSend = false;
        Assert.Contains("nowPlaying", await lounge.Up.Reader.ReadAsync(limit.Token));

        await connection.DisposeAsync();
        Assert.Contains("loungeScreenDisconnected", await lounge.Up.Reader.ReadAsync(limit.Token));
        Assert.Equal(("screen1", "s+1="), (store.Screen.Id, store.Screen.Secret));
    }

    private sealed class MemoryStore : ILoungeScreenStore
    {
        public LoungeScreen Screen = LoungeScreen.New();
        public LoungeScreen Load() => Screen;
        public void Save(LoungeScreen screen) => Screen = screen;
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void The_screen_is_the_same_after_a_restart()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ytm-screen-{Guid.NewGuid():N}.bin");
        try
        {
            var screen = LoungeScreen.New() with { Id = "screen1", Secret = "s+1=" };
            new LoungeScreenStore(file).Save(screen);
            Assert.Equal(screen, new LoungeScreenStore(file).Load());
            Assert.DoesNotContain("screen1", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
            File.WriteAllText(file, "broken");
            Assert.Null(new LoungeScreenStore(file).Load().Id);
        }
        finally { File.Delete(file); }
    }
}
