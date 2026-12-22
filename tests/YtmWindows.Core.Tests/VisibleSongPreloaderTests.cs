using System.Net;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public sealed class VisibleSongPreloaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ytm-heads-{Guid.NewGuid():N}");
    private readonly ManualTime _time = new();
    private readonly FakeResolver _resolver = new();
    private readonly ByteServer _server = new();
    private readonly StreamUrlCache _streams;
    private readonly StreamHeads _heads;
    private readonly VisibleSongPreloader _preloader;
    private PreloadLevel _level = PreloadLevel.High;

    public VisibleSongPreloaderTests()
    {
        _streams = new StreamUrlCache(_resolver, _time) { MaxBackgroundWait = TimeSpan.FromMilliseconds(50) };
        _heads = NewHeads();
        _preloader = new VisibleSongPreloader(_streams, _heads, () => _level, _time) { Manual = true };
    }

    private string _quality = "High";
    private long _maxBytes = long.MaxValue;

    private StreamHeads NewHeads() => new(new HttpClient(_server), _dir, () => _quality, () => _maxBytes);

    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } }

    private void Show(params string[] ids)
    {
        foreach (var id in ids) _preloader.Show(id);
        _time.Now += VisibleSongPreloader.MinVisible;
    }

    private async Task RunAsync(int steps = 1000)
    {
        while (steps-- > 0 && await _preloader.StepAsync() is not null) { }
    }

    [Fact]
    public async Task Prepares_url_and_beginning_in_order()
    {
        Show("a", "b");
        await RunAsync();
        Assert.Equal(["a", "b"], _resolver.Background);
        Assert.Empty(_resolver.Clicked);
        var head = await _heads.GetAsync("a");
        Assert.Equal(ByteServer.Data[..StreamHeads.HeadSize], head!.Bytes);

        // A click finds everything in place
        var info = await _streams.ResolveAsync("a");
        Assert.Empty(_resolver.Clicked);
        var before = _server.Ranges.Count;
        using var stream = new RangedHttpStream(new HttpClient(_server), info.Url, info.ContentLength!.Value, head: head.Bytes);
        Assert.Equal(100, await stream.ReadAsync(new byte[100]));
        Assert.DoesNotContain(_server.Ranges.Skip(before), r => r.StartsWith("0-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Songs_that_scroll_past_cost_nothing()
    {
        _preloader.Show("a");
        Assert.Equal(VisibleSongPreloader.MinVisible, await _preloader.StepAsync());
        _preloader.Hide("a");
        Assert.Null(await _preloader.StepAsync());
        Assert.Empty(_resolver.Background);
    }

    [Fact]
    public async Task A_song_shown_twice_stays_visible_until_both_are_gone()
    {
        Show("a", "a");
        _preloader.Hide("a");
        await RunAsync();
        Assert.Equal(["a"], _resolver.Background);
    }

    [Theory]
    [InlineData(PreloadLevel.Off, 0)]
    [InlineData(PreloadLevel.Low, 5)]
    [InlineData(PreloadLevel.Medium, 20)]
    [InlineData(PreloadLevel.High, 30)]
    public async Task Level_limits_the_songs_on_screen(PreloadLevel level, int expected)
    {
        _level = level;
        Show([.. Enumerable.Range(0, 30).Select(i => $"s{i}")]);
        await RunAsync();
        Assert.Equal(Enumerable.Range(0, expected).Select(i => $"s{i}"), _resolver.Background);
    }

    [Fact]
    public async Task Stops_at_the_hourly_limit_and_goes_on_later()
    {
        _level = PreloadLevel.Low;
        var limit = PreloadLevel.Low.Limits().SongsPerHour;
        for (var i = 0; i < limit + 5; i++)
        {
            Show($"s{i}");
            await RunAsync(3);
            _preloader.Hide($"s{i}");
        }
        Assert.Equal(limit, _resolver.Background.Count);
        _time.Now += TimeSpan.FromHours(1);
        Show("later");
        await RunAsync(3);
        Assert.Equal("later", _resolver.Background[^1]);
    }

    [Fact]
    public async Task The_song_under_the_pointer_comes_first()
    {
        _level = PreloadLevel.Low; // only the first five on screen
        Show([.. Enumerable.Range(0, 10).Select(i => $"s{i}")]);
        _preloader.Hover("s8");
        Assert.Equal(VisibleSongPreloader.MinHover, await _preloader.StepAsync());
        Assert.Empty(_resolver.Background); // the pointer may only be passing
        _time.Now += VisibleSongPreloader.MinHover;
        await RunAsync();
        Assert.Equal(["s8", "s0", "s1", "s2", "s3", "s4"], _resolver.Background);
    }

    [Fact]
    public async Task A_pointer_that_only_crosses_songs_loads_nothing()
    {
        _preloader.Hover("a");
        _preloader.Hover("b"); // the next row is entered before the old one is left
        _preloader.Unhover("a");
        _time.Now += VisibleSongPreloader.MinHover;
        await RunAsync();
        Assert.Equal(["b"], _resolver.Background);

        _preloader.Hover("c");
        _preloader.Unhover("c");
        _time.Now += VisibleSongPreloader.MinHover;
        await RunAsync();
        Assert.Equal(["b"], _resolver.Background);
    }

    [Fact]
    public async Task Off_also_means_no_loading_under_the_pointer()
    {
        _level = PreloadLevel.Off;
        _preloader.Hover("a");
        _time.Now += VisibleSongPreloader.MinHover;
        Assert.Null(await _preloader.StepAsync());
        Assert.Empty(_resolver.Background);
    }

    [Fact]
    public async Task The_pointer_does_not_wait_for_the_next_look()
    {
        // A song that is paused lets the loop sleep for 30 seconds
        var preloader = new VisibleSongPreloader(_streams, _heads, () => _level);
        _resolver.CanResolveInBackground = false;
        preloader.Show("a");
        await Task.Delay(VisibleSongPreloader.MinVisible + TimeSpan.FromMilliseconds(300));
        _resolver.CanResolveInBackground = true;
        preloader.Hover("b");
        for (var i = 0; i < 250 && _streams.TryGet("b") is null; i++) await Task.Delay(20);
        Assert.Equal("b", _resolver.Background[0]);
    }

    [Fact]
    public async Task Waits_while_a_click_is_being_resolved()
    {
        var click = new TaskCompletionSource<StreamInfo>();
        _resolver.OnClick = _ => click.Task;
        var clicked = _streams.ResolveAsync("clicked");
        Show("a");
        Assert.NotNull(await _preloader.StepAsync());
        Assert.Empty(_resolver.Background);
        click.SetResult(FakeResolver.Info("clicked"));
        await clicked;
        for (var i = 0; i < 100 && _streams.IsResolving; i++) await Task.Delay(10);
        await RunAsync();
        Assert.Equal(["a"], _resolver.Background);
    }

    [Fact]
    public async Task Pauses_for_an_hour_when_youtube_limits_the_account()
    {
        _resolver.OnBackground = _ => throw new StreamResolveException(
            "[youtube] a: Video unavailable. The current session has been rate-limited by YouTube for up to an hour.");
        Show("a", "b", "c");
        await RunAsync(5);
        Assert.Equal(["a"], _resolver.Background);
        _resolver.OnBackground = null;
        _time.Now += VisibleSongPreloader.RateLimitPause;
        await RunAsync(5);
        Assert.Equal(["a", "b", "c"], _resolver.Background);
    }

    [Fact]
    public async Task A_limit_hit_by_a_click_pauses_it_too()
    {
        _resolver.OnClick = _ => throw new StreamResolveException("Sign in to confirm you’re not a bot");
        await Assert.ThrowsAsync<StreamResolveException>(() => _streams.ResolveAsync("clicked"));
        Show("a");
        await RunAsync(3);
        Assert.Empty(_resolver.Background);
    }

    [Fact]
    public async Task Pauses_after_failures_in_a_row_and_does_not_repeat_them()
    {
        _resolver.OnBackground = _ => throw new StreamResolveException("Requested format is not available");
        Show("a", "b", "c", "d");
        await RunAsync(8);
        Assert.Equal(VisibleSongPreloader.MaxFailures, _resolver.Background.Count);
        _resolver.OnBackground = null;
        _time.Now += VisibleSongPreloader.FailurePause;
        await RunAsync();
        Assert.Equal(["a", "b", "c", "d"], _resolver.Background);
    }

    [Fact]
    public async Task Does_nothing_without_a_cheap_way_to_resolve()
    {
        _resolver.CanResolveInBackground = false;
        Show("a");
        await RunAsync(3);
        Assert.Empty(_resolver.Background);
    }

    [Fact]
    public async Task A_click_shares_a_running_background_request()
    {
        var running = new TaskCompletionSource<StreamInfo>();
        _resolver.OnBackground = _ => running.Task;
        var background = _streams.ResolveInBackgroundAsync("a");
        var click = _streams.ResolveAsync("a");
        running.SetResult(FakeResolver.Info("a"));
        Assert.Equal("a", (await click).VideoId);
        await background;
        Assert.Empty(_resolver.Clicked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_click_does_not_depend_on_the_background(bool fails)
    {
        var running = new TaskCompletionSource<StreamInfo>();
        _resolver.OnBackground = _ => running.Task;
        var background = _streams.ResolveInBackgroundAsync("a");
        var click = _streams.ResolveAsync("a");
        if (fails) running.SetException(new StreamResolveException("no")); // otherwise it hangs
        await click;
        Assert.Equal(["a"], _resolver.Clicked);
        if (fails) await Assert.ThrowsAsync<StreamResolveException>(() => background);
    }

    [Fact]
    public async Task A_result_for_the_previous_quality_is_not_kept()
    {
        var running = new TaskCompletionSource<StreamInfo>();
        _resolver.OnBackground = _ => running.Task;
        var background = _streams.ResolveInBackgroundAsync("a");
        _streams.Clear();
        running.SetResult(FakeResolver.Info("a"));
        await background;
        Assert.Null(_streams.TryGet("a"));
    }

    [Fact]
    public async Task A_song_whose_beginning_is_on_disk_costs_no_request()
    {
        await _heads.LoadAsync(FakeResolver.Info("a"));
        Show("a");
        Assert.Null(await _preloader.StepAsync());
        Assert.Empty(_resolver.Background);
    }

    [Fact]
    public async Task Beginnings_survive_a_restart_with_all_the_player_needs()
    {
        var info = FakeResolver.Info("a") with { Duration = TimeSpan.FromSeconds(200), LoudnessDb = 1.5 };
        await _heads.LoadAsync(info);
        var head = await NewHeads().GetAsync("a");
        Assert.NotNull(head);
        Assert.Equal(((string?)info.FileId, (string?)"webm", (string?)"opus", info.Duration, info.ContentLength!.Value, (double?)1.5),
            ((string?)head.FileId, head.Extension, head.Codec, head.Duration, head.ContentLength, head.LoudnessDb));
        Assert.Equal(ByteServer.Data[..StreamHeads.HeadSize], head.Bytes);
        Assert.DoesNotContain("googlevideo", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Directory.GetFiles(_dir).Single())));
    }

    [Fact]
    public async Task Each_quality_and_each_spelling_has_its_own_file()
    {
        await _heads.LoadAsync(FakeResolver.Info("abc"));
        Assert.False(_heads.Contains("ABC")); // two different videos, but the same file name for Windows
        await _heads.LoadAsync(FakeResolver.Info("ABC"));
        Assert.Equal("abc", (await _heads.GetAsync("abc"))!.VideoId);
        _quality = "Low";
        Assert.False(_heads.Contains("abc"));
    }

    [Fact]
    public async Task The_longest_unused_songs_make_room()
    {
        await _heads.LoadAsync(FakeResolver.Info("a"));
        _maxBytes = _heads.TotalBytes * 3 + 100;
        await _heads.LoadAsync(FakeResolver.Info("b"));
        await _heads.LoadAsync(FakeResolver.Info("c"));
        await Task.Delay(20);
        await _heads.GetAsync("a"); // played again
        await _heads.LoadAsync(FakeResolver.Info("d"));
        Assert.Equal([true, false, true, true], new[] { "a", "b", "c", "d" }.Select(_heads.Contains));
        Assert.Equal(3, Directory.GetFiles(_dir).Length);

        _maxBytes = 0;
        NewHeads().Trim(); // the limit also counts what an earlier start has saved
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Broken_and_unfinished_files_are_deleted()
    {
        await _heads.LoadAsync(FakeResolver.Info("a"));
        var file = Directory.GetFiles(_dir).Single();
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..1000]);
        File.WriteAllText(file + ".x.tmp", "half");
        var heads = NewHeads();
        Assert.Null(await heads.GetAsync("a"));
        Assert.False(heads.Contains("a"));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task What_was_played_is_saved_without_a_second_download()
    {
        var info = FakeResolver.Info("a");
        using var stream = new RangedHttpStream(new HttpClient(_server), info.Url, ByteServer.Length);
        await stream.ReadExactlyAsync(new byte[ByteServer.Length]);
        var requests = _server.Ranges.Count;
        await _heads.SaveAsync(info, stream);
        Assert.Equal(requests, _server.Ranges.Count);
        Assert.Equal(ByteServer.Data[..StreamHeads.HeadSize], (await _heads.GetAsync("a"))!.Bytes);
    }

    [Fact]
    public async Task Clear_deletes_everything()
    {
        await _heads.LoadAsync(FakeResolver.Info("a"));
        Assert.Equal(new FileInfo(Directory.GetFiles(_dir).Single()).Length, _heads.Clear());
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Equal(0, _heads.TotalBytes);
    }

    [Fact]
    public async Task Plays_the_beginning_before_the_url_is_known()
    {
        var url = new TaskCompletionSource<RangedHttpStream.Source>();
        using var stream = new RangedHttpStream(new HttpClient(_server), url.Task, ByteServer.Length, ByteServer.Data[..StreamHeads.HeadSize]);
        var all = new byte[ByteServer.Length];
        await stream.ReadExactlyAsync(all.AsMemory(0, StreamHeads.HeadSize)).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(_server.Ranges);

        var rest = stream.ReadExactlyAsync(all.AsMemory(StreamHeads.HeadSize)).AsTask();
        Assert.False(rest.IsCompleted);
        url.SetResult(new(FakeResolver.Info("a").Url, null));
        await rest.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ByteServer.Data, all);
    }

    [Fact]
    public async Task Without_a_url_the_rest_waits_until_the_stream_is_closed()
    {
        var stream = new RangedHttpStream(new HttpClient(_server), Task.FromException<RangedHttpStream.Source>(new StreamResolveException("gone")),
            ByteServer.Length, ByteServer.Data[..StreamHeads.HeadSize]);
        stream.Position = StreamHeads.HeadSize;
        var read = stream.ReadAsync(new byte[10]).AsTask();
        await Task.Delay(50);
        Assert.False(read.IsCompleted);
        stream.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    [Fact]
    public async Task Runs_by_itself_when_songs_come_into_view()
    {
        var preloader = new VisibleSongPreloader(_streams, _heads, () => _level);
        preloader.Show("a");
        for (var i = 0; i < 300 && _streams.TryGet("a") is null; i++) await Task.Delay(20);
        Assert.Equal(["a"], _resolver.Background);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeResolver : IStreamResolver, IBackgroundStreamResolver
    {
        public List<string> Clicked { get; } = [];
        public List<string> Background { get; } = [];
        public Func<string, Task<StreamInfo>>? OnClick { get; set; }
        public Func<string, Task<StreamInfo>>? OnBackground { get; set; }
        public bool CanResolveInBackground { get; set; } = true;

        public static StreamInfo Info(string id) => new(id, new Uri($"https://x.googlevideo.com/videoplayback?id={id}&itag=251&clen={ByteServer.Length}&lmt=1700000000000000"), "webm", "opus",
            null, DateTimeOffset.UtcNow.AddHours(20), new Dictionary<string, string>(), ByteServer.Length);

        public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
        {
            Clicked.Add(videoId);
            return OnClick?.Invoke(videoId) ?? Task.FromResult(Info(videoId));
        }

        public Task<StreamInfo> ResolveInBackgroundAsync(string videoId, CancellationToken ct = default)
        {
            Background.Add(videoId);
            return OnBackground?.Invoke(videoId) ?? Task.FromResult(Info(videoId));
        }
    }

    private sealed class ByteServer : HttpMessageHandler
    {
        public const int Length = 2_000_000;
        public static readonly byte[] Data = new byte[Length];
        static ByteServer() => new Random(1).NextBytes(Data);
        public List<string> Ranges { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var range = request.RequestUri!.Query.Split("range=")[1];
            lock (Ranges) Ranges.Add(range);
            var ends = range.Split('-').Select(int.Parse).ToArray();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Data[ends[0]..(ends[1] + 1)]) });
        }
    }
}
