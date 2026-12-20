using System.Net;
using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;
using static YtmWindows.Core.Tests.PlayQueueTests;

namespace YtmWindows.Core.Tests;

public class QueueFeederTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>Erste next-Anfrage → next.json, Fortsetzungen → next_continuation.json (oder eigene Antworten).</summary>
    internal sealed class NextHandler : HttpMessageHandler
    {
        public List<JsonElement> Requests { get; } = [];
        public string First { get; set; } = Fixture("next.json");
        public string Continuation { get; set; } = Fixture("next_continuation.json");
        public bool Fail { get; set; }

        /// <summary>
        /// Hält jede Antwort zurück, bis der Test das Tor öffnet. Ohne Tor kommt die Antwort sofort nach einem
        /// Task.Yield; unter xUnit (mehrere Threads im Synchronisationskontext) kann sie dann schon da sein,
        /// bevor der Test seinen nächsten Schritt macht. Tests, die eine späte Antwort brauchen, nehmen das Tor.
        /// </summary>
        public TaskCompletionSource? Gate { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Yield(); // wie ein echter Netzaufruf: Antwort kommt später
            if (Gate is { } gate) await gate.Task;
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
            Requests.Add(body);
            if (Fail) return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };
            var json = body.TryGetProperty("continuation", out _) ? Continuation : First;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    internal static (QueueFeeder Feeder, PlayQueue Queue, LikeService Likes, NextHandler Handler) Create()
    {
        var handler = new NextHandler();
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));
        var likes = new LikeService(api);
        var queue = new PlayQueue(new Random(7));
        return (new QueueFeeder(api, likes, queue), queue, likes, handler);
    }

    private static string Ids(PlayQueue q) => string.Join(",", q.Entries.Select(e => e.Track.VideoId));

    [Fact]
    public async Task Mix_after_single_song_starts_with_song_and_skips_it_in_the_mix()
    {
        var (feeder, queue, likes, handler) = Create();
        var song = T("vid00000016");
        queue.Start([song]);
        feeder.Begin(MixSource.ForSong(song.VideoId));

        Assert.True(await feeder.FillAsync());

        // Starttitel steht in next.json an erster Stelle und kommt nicht doppelt
        Assert.Equal("vid00000016,vid00000017,vid00000019,vid00000021,vid00000022", Ids(queue));
        Assert.Same(song, queue.Current);
        var body = Assert.Single(handler.Requests);
        Assert.Equal("RDAMVMvid00000016", body.GetProperty("playlistId").GetString());
        Assert.Equal("vid00000016", body.GetProperty("videoId").GetString());
        // Bewertung des Starttitels aus derselben Antwort
        Assert.Equal(LikeStatus.Indifferent, likes.Get("vid00000016"));
    }

    [Fact]
    public async Task Continuation_is_loaded_with_playlist_id_when_few_tracks_are_left()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));
        await feeder.FillAsync();

        // 4 Titel folgen: noch nichts zu tun
        Assert.False(await feeder.FillAsync());
        queue.MoveNext();
        queue.MoveNext();
        Assert.True(feeder.NeedsMore);
        Assert.True(await feeder.FillAsync());

        Assert.Equal(2, handler.Requests.Count);
        var cont = handler.Requests[1];
        Assert.Equal("CONT_7", cont.GetProperty("continuation").GetString());
        Assert.Equal("RDAMVMvid00000016", cont.GetProperty("playlistId").GetString());
        Assert.False(cont.TryGetProperty("videoId", out _));
        Assert.Equal(8, queue.Entries.Count);
    }

    [Fact]
    public async Task Parallel_calls_share_one_request()
    {
        var (feeder, queue, _, handler) = Create();
        handler.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));

        var a = feeder.FillAsync();
        var b = feeder.FillAsync();
        handler.Gate.SetResult();
        Assert.True(await a);
        Assert.True(await b);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task New_list_discards_late_answer()
    {
        var (feeder, queue, _, handler) = Create();
        handler.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));
        var pending = feeder.FillAsync();

        // Nutzer startet eine eigene Liste, bevor die Antwort da ist
        feeder.Reset();
        queue.Start([T("own1"), T("own2")]);
        handler.Gate.SetResult();

        Assert.False(await pending);
        Assert.Equal("own1,own2", Ids(queue));
        Assert.Null(feeder.Source);
    }

    [Fact]
    public async Task Repeat_stops_loading()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("vid00000016")]);
        queue.Repeat = RepeatMode.All;
        feeder.Begin(MixSource.ForSong("vid00000016"));
        Assert.False(await feeder.FillAsync());
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Exhausted_list_is_not_requested_again()
    {
        var (feeder, queue, _, handler) = Create();
        handler.First = """{"contents":{"playlistPanelRenderer":{"playlistId":"PLx","contents":[]}}}""";
        queue.Start([T("a")]);
        feeder.Autoplay = false;
        feeder.Begin(MixSource.ForSong("a"));

        Assert.False(await feeder.FillAsync());
        Assert.False(feeder.NeedsMore);
        Assert.False(await feeder.FillAsync());
        Assert.Single(handler.Requests);
    }

    // ---------- Chips (3A.4) ----------

    [Fact]
    public async Task Chip_replaces_the_upcoming_mix_but_keeps_own_additions()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));
        await feeder.FillAsync();
        queue.PlayNext([T("own")]);
        var chip = feeder.Chips.Single(c => c.Title == "Beliebt");

        handler.First = handler.Continuation; // die Liste des Chips
        Assert.True(await feeder.SelectChipAsync(chip));

        var body = handler.Requests[^1];
        Assert.Equal("RDATpYvvid00000016", body.GetProperty("playlistId").GetString());
        Assert.Equal("PARAMS_33", body.GetProperty("params").GetString());
        Assert.False(body.TryGetProperty("videoId", out _));
        Assert.Equal(["vid00000016", "own"], queue.Entries.Take(2).Select(e => e.Track.VideoId));
        Assert.Equal(["Beispiel 96", "Beispiel 102", "Beispiel 107"], queue.Entries.Skip(2).Select(e => e.Track.Title));
        Assert.Equal("Beliebt", feeder.Chips.Single(c => c.IsSelected).Title);
        Assert.Equal(0, queue.AutoplayCount);
    }

    [Fact]
    public async Task Chip_in_autoplay_replaces_only_the_suggestions()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("own1"), T("own2")]);
        feeder.Reset();
        await feeder.FillAsync();
        handler.First = handler.Continuation;

        Assert.True(await feeder.SelectChipAsync(feeder.Chips[1]));

        Assert.Equal(["own1", "own2"], queue.Entries.Take(2).Select(e => e.Track.VideoId));
        Assert.Equal(5, queue.Entries.Count);
        Assert.Equal(3, queue.AutoplayCount);
        feeder.Autoplay = false;
        Assert.Empty(feeder.Chips);
        Assert.Equal(2, queue.Entries.Count);
    }

    [Fact]
    public async Task Late_chip_answer_is_discarded()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));
        await feeder.FillAsync();
        handler.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = feeder.SelectChipAsync(feeder.Chips[1]);

        feeder.Reset();
        queue.Start([T("own1")]);
        handler.Gate.SetResult();

        Assert.False(await pending);
        Assert.Equal("own1", Ids(queue));
        Assert.Empty(feeder.Chips);
    }

    // ---------- Autoplay (2C.3) ----------

    [Fact]
    public async Task Own_list_gets_autoplay_from_last_track_near_the_end()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("own1"), T("own2"), T("own3"), T("own4")]);
        feeder.Reset();

        Assert.False(feeder.NeedsMore); // 3 Titel folgen noch
        queue.MoveNext();
        Assert.True(await feeder.FillAsync());

        var body = Assert.Single(handler.Requests);
        Assert.Equal("own4", body.GetProperty("videoId").GetString());
        Assert.Equal("RDAMVMown4", body.GetProperty("playlistId").GetString());
        Assert.Equal("own1,own2,own3,own4,vid00000016,vid00000017,vid00000019,vid00000021,vid00000022",
            string.Join(",", queue.Entries.Select(e => e.Track.VideoId)));
        Assert.Equal(5, queue.AutoplayCount);
        Assert.True(feeder.IsAutoplaySource);
    }

    [Fact]
    public async Task Autoplay_continues_with_continuation_and_skips_known_titles()
    {
        var (feeder, queue, _, handler) = Create();
        // Titel aus dem Mix stehen schon in der eigenen Liste
        queue.Start([T("own1"), T("vid00000017")]);
        feeder.Reset();
        await feeder.FillAsync();
        Assert.Equal(4, queue.AutoplayCount); // vid00000017 nicht doppelt

        while (queue.Remaining > FeederLookahead) queue.MoveNext();
        Assert.True(await feeder.FillAsync());
        var cont = handler.Requests[^1];
        Assert.Equal("CONT_7", cont.GetProperty("continuation").GetString());
        Assert.Equal("RDAMVMvid00000016", cont.GetProperty("playlistId").GetString()); // aus der Antwort
        Assert.Equal("Beispiel 96", queue.Entries[^3].Track.Title);
        Assert.True(queue.Entries[^1].IsAutoplay);
    }

    private const int FeederLookahead = QueueFeeder.Lookahead;

    [Fact]
    public async Task Autoplay_off_loads_nothing_and_clears_waiting_titles()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("own1")]);
        feeder.Reset();
        await feeder.FillAsync();
        queue.MoveNext(); // ein Autoplay-Titel läuft schon

        feeder.Autoplay = false;
        Assert.Equal("own1,vid00000016", string.Join(",", queue.Entries.Select(e => e.Track.VideoId)));
        Assert.False(feeder.NeedsMore);
        Assert.False(await feeder.FillAsync());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Starting_own_list_ends_autoplay()
    {
        var (feeder, queue, _, _) = Create();
        queue.Start([T("own1")]);
        feeder.Reset();
        await feeder.FillAsync();

        queue.Start([T("x1"), T("x2"), T("x3"), T("x4")]);
        feeder.Reset();

        Assert.Equal(0, queue.AutoplayCount);
        Assert.False(feeder.IsAutoplaySource);
        Assert.False(feeder.NeedsMore);
    }

    [Fact]
    public async Task Repeat_all_plays_own_list_again_instead_of_autoplay()
    {
        var (feeder, queue, _, handler) = Create();
        queue.Start([T("own1")]);
        queue.Repeat = RepeatMode.All;
        feeder.Reset();
        Assert.False(await feeder.FillAsync());
        Assert.Empty(handler.Requests);
        Assert.True(queue.MoveNext());
        Assert.Equal("own1", queue.Current!.VideoId);
    }

    [Fact]
    public async Task Added_titles_play_before_autoplay()
    {
        var (feeder, queue, _, _) = Create();
        queue.Start([T("own1")]);
        feeder.Reset();
        await feeder.FillAsync();
        queue.AddToQueue([T("added")]);
        queue.MoveNext();
        Assert.Equal("added", queue.Current!.VideoId);
    }

    [Fact]
    public async Task Mix_titles_are_not_marked_as_autoplay()
    {
        var (feeder, queue, _, _) = Create();
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));
        await feeder.FillAsync();
        Assert.Equal(0, queue.AutoplayCount);
    }

    [Fact]
    public async Task Exhausted_mix_hands_over_to_autoplay_once()
    {
        var (feeder, queue, _, handler) = Create();
        handler.First = """{"contents":{"playlistPanelRenderer":{"playlistId":"PLx","contents":[]}}}""";
        queue.Start([T("a")]);
        feeder.Begin(MixSource.ForSong("a"));

        Assert.False(await feeder.FillAsync()); // Mix leer
        Assert.True(feeder.NeedsMore);           // Autoplay ist noch nicht versucht
        Assert.False(await feeder.FillAsync()); // Autoplay ebenfalls leer
        Assert.False(feeder.NeedsMore);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Error_is_logged_and_retried_on_next_call()
    {
        var (feeder, queue, _, handler) = Create();
        handler.Fail = true;
        queue.Start([T("vid00000016")]);
        feeder.Begin(MixSource.ForSong("vid00000016"));

        Assert.False(await feeder.FillAsync());
        handler.Fail = false;
        Assert.True(await feeder.FillAsync());
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Mix_titles_are_shuffled_into_queue_when_shuffle_is_on()
    {
        var (feeder, queue, _, _) = Create();
        queue.Start([T("vid00000016")], shuffle: true);
        feeder.Begin(MixSource.ForSong("vid00000016"));
        await feeder.FillAsync();

        Assert.Equal("vid00000016", queue.Current!.VideoId);
        Assert.Equal(0, queue.Index);
        Assert.Equal(5, queue.Entries.Count);
    }
}
