using System.Collections.Concurrent;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public sealed class YtDlpResolverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ytm-test-{Guid.NewGuid():N}");
    private readonly ConcurrentQueue<FakeProcess> _started = new();
    private readonly ConcurrentQueue<FakeProcess> _workers = new();
    private TimeSpan _workerIdle = TimeSpan.FromMinutes(1);
    private string _format = "best";
    private JsRuntimeStatus? _runtime;

    public YtDlpResolverTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "bin"));
        File.WriteAllText(Path.Combine(_dir, "bin", "yt-dlp.exe"), "");
        File.WriteAllText(Path.Combine(_dir, "bin", "yt-dlp.lastcheck"), ""); // no update check
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Temp => Path.Combine(_dir, "tmp");

    private YtDlpResolver Create(Func<FakeProcess, string, ProcessRunner.Result> answer, bool signedIn = true, string? js = "node")
    {
        var session = new SessionService(new MemoryStore());
        if (signedIn) session.SignIn(CookieSession.FromCookieHeader("SAPISID=secret"));
        var manager = new YtDlpManager(new HttpClient(), Path.Combine(_dir, "bin"))
        {
            DetectJsRuntime = () => _runtime ?? (js is null ? JsRuntimeStatus.Missing
                : new(JsRuntimeState.Ready, new(js, $@"C:\{js}\{js}.exe", null))),
        };
        return new YtDlpResolver(manager, session, Temp, () => _format)
        {
            MaxWorkerIdle = _workerIdle,
            WorkerLauncher = (_, args) =>
            {
                var p = new FakeProcess(args, answer);
                _workers.Enqueue(p);
                return p;
            },
            Launcher = (_, args) =>
            {
                var p = new FakeProcess(args, answer);
                _started.Enqueue(p);
                return p;
            },
        };
    }

    private static ProcessRunner.Result Ok(string url) =>
        new(0, $$"""{"url":"https://x.googlevideo.com/videoplayback?expire=1800000000&clen=5&from={{Uri.EscapeDataString(url)}}","ext":"webm"}""", "");

    private static readonly ProcessRunner.Result Failed = new(1, "", "ERROR: blocked");

    private FakeProcess[] Used => [.. _started.Where(p => p.Url is not null)];

    private async Task WaitForSpareAsync()
    {
        for (var i = 0; i < 200 && !_started.Any(p => p.Url is null && !p.Finished); i++) await Task.Delay(10);
        Assert.Single(_started, p => p.Url is null && !p.Finished);
        await Task.Delay(20); // the resolver stores it right after the start
    }

    [Fact]
    public async Task Signed_in_uses_the_short_run_first()
    {
        await Create((_, url) => Ok(url)).ResolveAsync("a");
        var run = Assert.Single(Used);
        Assert.Contains(YtDlpResolver.FastArguments, run.Args);
        Assert.Equal("https://www.youtube.com/watch?v=a", run.Url);
        Assert.Contains("secret", run.Cookies);
        Assert.Equal(YtDlpResolver.PluginAddress, run.Args[^1]);
        var plugins = run.Args[run.Args.ToList().IndexOf("--plugin-dirs") + 1];
        Assert.True(File.Exists(Path.Combine(plugins, "ytm-windows", "yt_dlp_plugins", "extractor", "ytm_windows.py")));
    }

    [Fact]
    public async Task Falls_back_to_the_full_run_and_then_without_cookies()
    {
        await Create((p, url) => p.HasCookies ? Failed : Ok(url)).ResolveAsync("a");
        Assert.Equal(["https://www.youtube.com/watch?v=a", "https://music.youtube.com/watch?v=a", "https://music.youtube.com/watch?v=a"],
            Used.Select(p => p.Url));
        Assert.Equal([true, false, false], Used.Select(p => p.IsFast));
        Assert.Equal([true, true, false], Used.Select(p => p.HasCookies));
        Assert.All(Used.Skip(1), p => Assert.Equal(["--no-cache-dir", "-a", "-"], p.Args.TakeLast(3))); // plain yt-dlp
    }

    [Theory]
    [InlineData(false, "node", 1)]
    [InlineData(true, null, 2)]
    public async Task No_short_run_without_sign_in_or_js_runtime(bool signedIn, string? js, int runs)
    {
        var resolver = Create((_, _) => Failed, signedIn, js);
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync("a"));
        Assert.Equal("blocked", ex.Message);
        Assert.Equal(runs, Used.Length);
        Assert.DoesNotContain(Used, p => p.IsFast);
    }

    [Fact]
    public async Task Next_song_uses_the_waiting_process()
    {
        var resolver = Create((_, url) => Ok(url));
        await resolver.WarmUpAsync();
        await WaitForSpareAsync();
        var waiting = _started.Single();
        await resolver.ResolveAsync("a");
        Assert.Equal("https://www.youtube.com/watch?v=a", waiting.Url);
        await WaitForSpareAsync(); // and the next one is ready again
    }

    [Fact]
    public async Task A_waiting_process_for_another_quality_is_not_used()
    {
        var resolver = Create((_, url) => Ok(url));
        await resolver.WarmUpAsync();
        await WaitForSpareAsync();
        var waiting = _started.Single();
        _format = "worst";
        await resolver.ResolveAsync("a");
        Assert.Null(waiting.Url);
        Assert.Contains("worst", Assert.Single(Used).Args);
        await WaitForSpareAsync();
        Assert.True(waiting.Finished);
    }

    [Fact]
    public async Task A_waiting_process_that_ended_is_not_used()
    {
        var resolver = Create((_, url) => Ok(url));
        await resolver.WarmUpAsync();
        await WaitForSpareAsync();
        var waiting = _started.Single();
        waiting.HasExited = true;
        await resolver.ResolveAsync("a");
        Assert.Null(waiting.Url);
    }

    [Fact]
    public async Task Short_run_pauses_after_repeated_failures_and_comes_back()
    {
        var resolver = Create((p, url) => p.IsFast ? Failed : Ok(url));
        for (var i = 0; i < YtDlpResolver.MaxFastFailures; i++) await resolver.ResolveAsync($"fail{i}");
        Assert.Equal(YtDlpResolver.MaxFastFailures, Used.Count(p => p.IsFast));
        for (var i = 0; i < YtDlpResolver.SongsWithoutFast; i++) await resolver.ResolveAsync($"full{i}");
        Assert.Equal(YtDlpResolver.MaxFastFailures, Used.Count(p => p.IsFast));
        await resolver.ResolveAsync("again");
        Assert.Equal(YtDlpResolver.MaxFastFailures + 1, Used.Count(p => p.IsFast));
    }

    private static ProcessRunner.Result Error(string text) => new(1, "", $"ERROR: [youtube] a: {text}");

    [Fact]
    public async Task Error_of_a_private_upload_names_the_missing_runtime_and_keeps_the_signed_in_message()
    {
        // As reported by a user without Deno and Node.js
        var resolver = Create((p, _) => Error(p.HasCookies ? "Video unavailable. This video is not available"
            : "Private video. If the owner of this video has granted you access, please sign in. Use --cookies"), js: null);
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync("a"));
        Assert.Equal(StreamProblem.NoJsRuntime, ex.Problem);
        Assert.Equal("[youtube] a: Video unavailable. This video is not available", ex.Message);
        Assert.Contains("full, signed in: [youtube] a: Video unavailable", ex.Details);
        Assert.Contains("anonymous, not signed in: [youtube] a: Private video.", ex.Details);
        Assert.Contains("JavaScript runtime: not found", ex.Details);
        Assert.DoesNotContain("--cookies", ex.Details);
    }

    [Fact]
    public async Task Error_of_a_private_song_says_private_when_the_runtime_is_there()
    {
        var resolver = Create((p, _) => Error(p.HasCookies ? "Video unavailable. This video is not available" : "Private video."));
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync("a"));
        Assert.Equal(StreamProblem.Private, ex.Problem);
    }

    [Fact]
    public async Task Too_many_requests_come_before_a_missing_runtime()
    {
        var resolver = Create((p, _) => Error(p.HasCookies ? "HTTP Error 429: Too Many Requests" : "blocked"), js: null);
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync("a"));
        Assert.True(ex.IsRateLimit);
    }

    [Fact]
    public async Task A_full_disk_comes_before_a_missing_runtime_and_details_name_the_free_space()
    {
        // yt-dlp could not unpack itself: no "ERROR:" line of its own
        var resolver = Create((_, _) => new(-1, "", @"[PYI-1:ERROR] Failed to extract entry: Cryptodome\Cipher\_ARC4.pyd."), js: null);
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync("a"));
        Assert.Equal(StreamProblem.NoSpace, ex.Problem);
        Assert.Matches(@"Free space for temporary files: \d+ MB", ex.Details);
    }

    [Theory]
    [InlineData(0x80070027, true)]
    [InlineData(0x80070070, true)]
    [InlineData(0x80070020, false)] // used by another process
    public void A_full_disk_is_told_from_other_errors(uint code, bool full) =>
        Assert.Equal(full, YtDlpResolver.IsDiskFull(new IOException("x", unchecked((int)code))));

    [Fact]
    public async Task Without_sign_in_the_runtime_is_not_blamed()
    {
        var resolver = Create((_, _) => Error("Private video."), signedIn: false, js: null);
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync("a"));
        Assert.Equal(StreamProblem.Private, ex.Problem);
    }

    [Fact]
    public async Task A_runtime_installed_meanwhile_is_used_for_the_next_song()
    {
        _runtime = JsRuntimeStatus.Missing;
        var resolver = Create((_, url) => Ok(url));
        await resolver.ResolveAsync("a");
        Assert.False(Used.Last().IsFast);
        Assert.DoesNotContain("--js-runtimes", Used.Last().Args);

        _runtime = new(JsRuntimeState.Ready, new("deno", @"C:\deno\deno.exe", new(2, 5, 0)));
        await resolver.ResolveAsync("b");
        Assert.True(Used.Last().IsFast);
        Assert.Contains(@"deno:C:\deno\deno.exe", Used.Last().Args);
    }

    [Fact]
    public async Task Songs_that_cannot_be_played_do_not_pause_the_short_run()
    {
        var resolver = Create((_, _) => Failed);
        for (var i = 0; i < YtDlpResolver.MaxFastFailures + 1; i++)
            await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveAsync($"x{i}"));
        Assert.Equal(YtDlpResolver.MaxFastFailures + 1, Used.Count(p => p.IsFast));
    }

    [Fact]
    public async Task Only_the_newest_parsed_players_of_this_ytdlp_version_are_kept()
    {
        var exe = Path.Combine(_dir, "bin", "yt-dlp.exe");
        var root = Path.Combine(Temp, "yt-dlp");
        var players = Path.Combine(root, $"{File.GetLastWriteTimeUtc(exe).Ticks:x}", "challenge-solver");
        Directory.CreateDirectory(players);
        Directory.CreateDirectory(Path.Combine(root, "old-version", "challenge-solver"));
        for (var i = 0; i < YtDlpResolver.PlayersToKeep + 2; i++)
        {
            var file = Path.Combine(players, $"{i}.json");
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-i));
        }
        await Create((_, url) => Ok(url)).WarmUpAsync();
        Assert.Equal(["0.json", "1.json", "2.json"], Directory.GetFiles(players).Select(Path.GetFileName).Order());
        Assert.Single(Directory.GetDirectories(root));
    }

    [Fact]
    public async Task Cookie_files_are_deleted_also_old_ones()
    {
        Directory.CreateDirectory(Temp);
        var old = Path.Combine(Temp, "cookies-old.txt");
        var recent = Path.Combine(Temp, "cookies-recent.txt"); // may belong to a second app window
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        var resolver = Create((_, url) => Ok(url));
        await resolver.WarmUpAsync();
        await resolver.ResolveAsync("a");
        for (var i = 0; i < 200 && Directory.GetFiles(Temp).Length > 1; i++) await Task.Delay(10);
        Assert.Equal([recent], Directory.GetFiles(Temp));
    }

    [Fact]
    public async Task Background_songs_share_one_process()
    {
        var resolver = Create((_, url) => Ok(url));
        await resolver.ResolveInBackgroundAsync("a");
        await resolver.ResolveInBackgroundAsync("b");
        var worker = Assert.Single(_workers);
        Assert.Equal("https://www.youtube.com/watch?v=b", worker.Url);
        Assert.Equal(YtDlpResolver.PluginAddressForMany, worker.Args[^1]);
        Assert.DoesNotContain("-J", worker.Args); // prints only when all songs are done
        Assert.Contains("secret", worker.Cookies);
        Assert.Empty(Directory.GetFiles(Temp)); // no cookie file between the songs
        Assert.Empty(Used); // the process waiting for a click is not touched
    }

    [Fact]
    public async Task Background_process_is_replaced_after_a_change_and_ends_when_idle()
    {
        _workerIdle = TimeSpan.FromMilliseconds(200);
        var resolver = Create((_, url) => Ok(url));
        await resolver.ResolveInBackgroundAsync("a");
        _format = "worst";
        await resolver.ResolveInBackgroundAsync("b");
        Assert.Equal(2, _workers.Count);
        for (var i = 0; i < 200 && !_workers.All(w => w.Finished); i++) await Task.Delay(10);
        Assert.All(_workers, w => Assert.True(w.Finished));
        await resolver.ResolveInBackgroundAsync("c");
        Assert.Equal(3, _workers.Count);
    }

    [Theory]
    [InlineData(false, "node")]
    [InlineData(true, null)]
    public async Task No_background_without_the_short_run(bool signedIn, string? js)
    {
        var resolver = Create((_, url) => Ok(url), signedIn, js);
        Assert.False(resolver.CanResolveInBackground);
        await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveInBackgroundAsync("a"));
        Assert.Empty(_workers);
    }

    [Fact]
    public async Task Background_failure_has_no_second_attempt()
    {
        var resolver = Create((_, _) => Failed);
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => resolver.ResolveInBackgroundAsync("a"));
        Assert.Equal("blocked", ex.Message);
        Assert.Empty(Used);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task Worker_answers_one_address_after_the_other()
    {
        // Stands in for yt-dlp with our plugin: "bad" fails, "slow" never answers, everything else is a song
        const string script = """
            while ($true) {
              [Console]::Out.WriteLine('ytm-windows: ready')
              $a = [Console]::In.ReadLine()
              if (-not $a) { exit }
              if ($a -eq 'slow') { Start-Sleep 60 }
              if ($a -eq 'bad') { [Console]::Out.WriteLine('ERROR: [youtube] gone') }
              else { [Console]::Out.WriteLine('{"id":"' + $a + '"}') }
            }
            """;
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var w = YtDlpWorker.Start(powershell, ["-NoProfile", "-Command", script]);
        var timeout = TimeSpan.FromSeconds(30);
        Assert.Equal("""{"id":"a"}""", (await w.RunAsync("a", timeout, default)).StdOut);
        var failed = await w.RunAsync("bad", timeout, default);
        Assert.Equal((1, "ERROR: [youtube] gone"), (failed.ExitCode, failed.StdErr));
        Assert.Equal("""{"id":"b"}""", (await w.RunAsync("b", timeout, default)).StdOut);
        Assert.False(w.HasExited);
        await Assert.ThrowsAsync<StreamResolveException>(() => w.RunAsync("slow", TimeSpan.FromMilliseconds(300), default));
        await w.FinishAsync();

        var idle = YtDlpWorker.Start(powershell, ["-NoProfile", "-Command", script]);
        await idle.RunAsync("a", timeout, default);
        await idle.FinishAsync().WaitAsync(TimeSpan.FromSeconds(8)); // ends by itself once the input is closed
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task Process_gets_the_address_over_standard_input()
    {
        // findstr "^" repeats what it reads, like yt-dlp it ends when the input is closed
        var findstr = Path.Combine(Environment.SystemDirectory, "findstr.exe");
        var p = YtDlpProcess.Start(findstr, ["^"]);
        Assert.False(p.HasExited);
        var r = await p.RunAsync("https://example.com/a", TimeSpan.FromSeconds(10), CancellationToken.None);
        Assert.Equal("https://example.com/a", r.StdOut);
        await p.FinishAsync();
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task Process_without_an_address_ends_by_itself()
    {
        var p = YtDlpProcess.Start(Path.Combine(Environment.SystemDirectory, "findstr.exe"), ["^"]);
        await p.FinishAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class FakeProcess(IReadOnlyList<string> args, Func<FakeProcess, string, ProcessRunner.Result> answer) : IYtDlpProcess
    {
        public IReadOnlyList<string> Args => args;
        public string? Url { get; private set; }
        public string? Cookies { get; private set; }
        public bool Finished { get; private set; }
        public bool HasExited { get; set; }
        public bool IsFast => args.Contains(YtDlpResolver.FastArguments);
        public bool HasCookies => args.Contains("--cookies");

        public Task<ProcessRunner.Result> RunAsync(string url, TimeSpan timeout, CancellationToken ct)
        {
            Url = url;
            if (HasCookies) Cookies = File.ReadAllText(args[args.ToList().IndexOf("--cookies") + 1]);
            return Task.FromResult(answer(this, url));
        }

        public Task FinishAsync()
        {
            Finished = true;
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryStore : ISessionStore
    {
        public CookieSession? Load() => null;
        public void Save(CookieSession session) { }
        public void Delete() { }
    }
}
