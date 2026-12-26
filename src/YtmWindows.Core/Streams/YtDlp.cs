using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Settings;

namespace YtmWindows.Core.Streams;

/// <summary>Lädt yt-dlp.exe von den offiziellen GitHub-Releases, prüft die SHA-256-Summe und hält es aktuell.</summary>
public sealed class YtDlpManager(HttpClient http, string binDirectory)
{
    private const string ReleaseBase = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(1);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string ExePath => Path.Combine(binDirectory, "yt-dlp.exe");
    /// <summary>Folder for <c>--plugin-dirs</c> with the app's own plugin (see ytm_windows.py).</summary>
    public string PluginDirectory => Path.Combine(binDirectory, "plugins");
    private string StampPath => Path.Combine(binDirectory, "yt-dlp.lastcheck");

    /// <summary>Looks for the JavaScript runtime that yt-dlp needs for YouTube; tests put in their own.</summary>
    internal Func<JsRuntimeStatus> DetectJsRuntime { get; init; } = JsRuntimes.Detect;
    private JsRuntimeStatus? _jsRuntime;
    public JsRuntimeStatus JsRuntime => _jsRuntime ?? CheckJsRuntime();

    /// <summary>Looks again, e.g. after the user has installed one. Reads the disk, so not on the UI thread.</summary>
    public JsRuntimeStatus CheckJsRuntime()
    {
        var status = DetectJsRuntime();
        if (status != _jsRuntime) Log.Info($"JavaScript runtime: {status}");
        return _jsRuntime = status;
    }

    public event EventHandler<string>? Status;

    public async Task<string> EnsureAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(ExePath))
            {
                Status?.Invoke(this, "yt-dlp wird heruntergeladen …");
                await DownloadAsync(ct).ConfigureAwait(false);
            }
            return ExePath;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Puts the plugin that comes with this version of the app where yt-dlp finds it.</summary>
    public void InstallPlugin()
    {
        using var resource = typeof(YtDlpManager).Assembly.GetManifestResourceStream("ytm_windows.py")!;
        using var reader = new StreamReader(resource);
        var code = reader.ReadToEnd();
        var path = Path.Combine(PluginDirectory, "ytm-windows", "yt_dlp_plugins", "extractor", "ytm_windows.py");
        if (File.Exists(path) && File.ReadAllText(path) == code) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code);
    }

    /// <summary>Höchstens einmal am Tag "yt-dlp -U" ausführen.</summary>
    public async Task UpdateIfDueAsync(CancellationToken ct = default)
    {
        if (!File.Exists(ExePath)) return;
        if (File.Exists(StampPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(StampPath) < UpdateInterval) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var r = await ProcessRunner.RunAsync(ExePath, ["-U"], TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            Log.Info($"yt-dlp -U: {r.StdOut.Trim()} {r.StdErr.Trim()}");
            await File.WriteAllTextAsync(StampPath, DateTime.UtcNow.ToString("O"), ct).ConfigureAwait(false);
        }
        catch (Exception ex) { Log.Error("yt-dlp update failed", ex); }
        finally { _gate.Release(); }
    }

    private async Task DownloadAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(binDirectory);
        var sums = await http.GetStringAsync(ReleaseBase + "SHA2-256SUMS", ct).ConfigureAwait(false);
        var expected = sums.Split('\n')
            .Select(l => l.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p => p.Length == 2 && p[1] == "yt-dlp.exe")?[0];
        if (expected is null) throw new StreamResolveException("Checksum for yt-dlp.exe not found.");

        var bytes = await http.GetByteArrayAsync(ReleaseBase + "yt-dlp.exe", ct).ConfigureAwait(false);
        var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new StreamResolveException("yt-dlp.exe: checksum mismatch, download discarded.");

        var tmp = ExePath + ".download";
        await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
        File.Move(tmp, ExePath, overwrite: true);
        await File.WriteAllTextAsync(StampPath, DateTime.UtcNow.ToString("O"), ct).ConfigureAwait(false);
        Log.Info($"Downloaded yt-dlp ({bytes.Length / 1024} KB)");
    }
}

/// <summary>
/// Turns a video ID into a directly playable audio URL with "yt-dlp -J". Signed in, a short run that asks only the
/// client with the Premium formats comes first; the full run (web page, all default clients) is the fallback.
/// One process is always started ahead of time and, for the short run, has already loaded everything that does not
/// depend on the song (see ytm_windows.py). A click then only waits for the request for this song.
/// </summary>
public sealed class YtDlpResolver(YtDlpManager manager, SessionService session, string tempDirectory,
    Func<string>? formatProvider = null)
    : IStreamResolver, IBackgroundStreamResolver
{
    // WebM/Opus zuerst: klingt bei gleicher Größe besser. Das fragmentierte DASH-m4a (z. B. bei Uploads in
    // YouTube Music, die es nur als m4a gibt) spielt Media Foundation erst nach FragmentedMp4.FixEditLists.
    internal const string Format = "bestaudio[ext=webm]/bestaudio[acodec=opus]/bestaudio";

    // tv_downgraded is the client yt-dlp takes the Premium formats from. The web page only adds metadata here.
    internal const string FastArguments = "youtube:player_client=tv_downgraded;player_skip=webpage,initial_data";

    /// <summary>After this many short runs in a row that only the full run could make up for …</summary>
    internal const int MaxFastFailures = 3;
    /// <summary>… this many songs go straight to the full run.</summary>
    internal const int SongsWithoutFast = 10;

    /// <summary>The address our plugin answers to; the real one follows over standard input.</summary>
    internal const string PluginAddress = "ytmwindows:";
    /// <summary>The same for a process that resolves many songs, one after the other.</summary>
    internal const string PluginAddressForMany = "ytmwindows:many";
    /// <summary>YouTube changes its player script every few days, each parsed one takes 5 MB.</summary>
    internal const int PlayersToKeep = 3;
    /// <summary>What a process has loaded gets old, e.g. when the PC was asleep.</summary>
    private static readonly TimeSpan MaxSpareAge = TimeSpan.FromHours(12);
    /// <summary>The background process ends when there was nothing to do for this long.</summary>
    internal TimeSpan MaxWorkerIdle { get; init; } = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private Prepared? _spare;
    private bool _preparing;
    private int _fastFailures;
    private int _skipFast;

    private readonly SemaphoreSlim _workerGate = new(1, 1);
    private Prepared? _worker;
    private long _workerRuns;

    /// <summary>Starts yt-dlp; tests put in their own.</summary>
    internal Func<string, IReadOnlyList<string>, IYtDlpProcess> Launcher { get; init; } = YtDlpProcess.Start;
    internal Func<string, IReadOnlyList<string>, IYtDlpProcess> WorkerLauncher { get; init; } = YtDlpWorker.Start;

    private sealed record Attempt(string Name, string Host, bool Cookies, bool Fast, TimeSpan Timeout);

    private sealed record Prepared(string Key, IYtDlpProcess Process, string? CookieFile)
    {
        private readonly long _started = Environment.TickCount64;
        public bool IsUsable(string key) =>
            Key == key && !Process.HasExited && Environment.TickCount64 - _started < MaxSpareAge.TotalMilliseconds;
    }

    private static readonly Attempt Fast = new("fast", "www", Cookies: true, Fast: true, TimeSpan.FromSeconds(20));
    // Signed in first: Premium has better quality, and without ads the stream URL is valid at once
    // (the anonymous client has to wait for the length of the ad).
    private static readonly Attempt Full = new("full", "music", Cookies: true, Fast: false, TimeSpan.FromSeconds(60));
    private static readonly Attempt Anonymous = new("anonymous", "music", Cookies: false, Fast: false, TimeSpan.FromSeconds(60));

    /// <summary>
    /// Starts the first process, so that the first song starts faster. Call it once the session is known: a process
    /// started without the sign-in does not fit the songs of a signed-in user.
    /// </summary>
    public async Task WarmUpAsync(CancellationToken ct = default)
    {
        DeleteLeftoverCookies();
        var exe = await manager.EnsureAsync(ct).ConfigureAwait(false);
        DeleteOldPlayers(exe);
        Prepare(exe);
    }

    public async Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
    {
        var exe = await manager.EnsureAsync(ct).ConfigureAwait(false);
        if (!manager.JsRuntime.IsReady) manager.CheckJsRuntime(); // the user may just have installed one
        var attempts = Attempts(countSong: true);
        var failures = new List<(string, bool, StreamResolveException)>();
        for (var i = 0; ; i++)
        {
            try
            {
                var info = await RunAsync(exe, videoId, attempts[i], ct).ConfigureAwait(false);
                if (attempts[0].Fast) CountFast(succeeded: i == 0);
                return info;
            }
            catch (StreamResolveException ex)
            {
                failures.Add((attempts[i].Name, attempts[i].Cookies, ex));
                if (i + 1 == attempts.Count) throw StreamResolveException.Combine(videoId, manager.JsRuntime, failures);
                Log.Info($"Retrying {videoId} ({attempts[i + 1].Name}): {ex.Message}");
            }
        }
    }

    /// <summary>Only the short run is cheap enough to prepare songs nobody has clicked yet.</summary>
    public bool CanResolveInBackground => Attempts()[0].Fast;

    /// <summary>
    /// Resolves with the short run only, in a process of its own that stays for the next songs. A click meanwhile
    /// has the waiting process for itself.
    /// </summary>
    public async Task<StreamInfo> ResolveInBackgroundAsync(string videoId, CancellationToken ct = default)
    {
        var exe = await manager.EnsureAsync(ct).ConfigureAwait(false);
        await _workerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!CanResolveInBackground) throw new StreamResolveException("The short yt-dlp run is not available.");
            var sw = Stopwatch.StartNew();
            if (_worker is { } old && !old.IsUsable(Key(Fast)))
            {
                _worker = null;
                _ = FinishAsync(old);
            }
            var worker = _worker ??= Launch(exe, Fast, many: true);
            try
            {
                var info = await RunAsync(worker, videoId, Fast, ct).ConfigureAwait(false);
                Log.Info($"Preloaded {videoId} in {sw.ElapsedMilliseconds} ms ({info.Extension}/{info.Codec})");
                return info;
            }
            finally
            {
                if (worker.CookieFile is { } file) DeleteFile(file); // yt-dlp has read it, the next song gets a new one
                _ = EndIdleWorkerAsync(++_workerRuns);
            }
        }
        finally { _workerGate.Release(); }
    }

    private async Task EndIdleWorkerAsync(long run)
    {
        await Task.Delay(MaxWorkerIdle).ConfigureAwait(false);
        await _workerGate.WaitAsync().ConfigureAwait(false);
        Prepared? worker = null;
        try
        {
            if (run == _workerRuns) (worker, _worker) = (_worker, null);
        }
        finally { _workerGate.Release(); }
        if (worker is not null) await FinishAsync(worker).ConfigureAwait(false);
    }

    private List<Attempt> Attempts(bool countSong = false)
    {
        if (session.Current is null) return [Anonymous];
        // Without a JS runtime the short run never finds a format
        if (!manager.JsRuntime.IsReady) return [Full, Anonymous];
        lock (_gate)
        {
            if (_skipFast == 0) return [Fast, Full, Anonymous];
            if (countSong) _skipFast--;
            return [Full, Anonymous];
        }
    }

    /// <summary>
    /// Keeps a client that YouTube has blocked from slowing down every song. A song that cannot be played at all
    /// does not count.
    /// </summary>
    private void CountFast(bool succeeded)
    {
        lock (_gate)
        {
            _fastFailures = succeeded ? 0 : _fastFailures + 1;
            if (_fastFailures < MaxFastFailures) return;
            _fastFailures = 0;
            _skipFast = SongsWithoutFast;
        }
        DeleteFolder(CacheRoot); // in case a broken file in there is the reason
        Log.Info($"Short yt-dlp runs keep failing, the next {SongsWithoutFast} songs use the full run");
    }

    private async Task<StreamInfo> RunAsync(string exe, string videoId, Attempt attempt, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var spare = TakeSpare(attempt);
        var run = spare ?? Launch(exe, attempt);
        try
        {
            var info = await RunAsync(run, videoId, attempt, ct).ConfigureAwait(false);
            Log.Info($"Resolved {videoId} in {sw.ElapsedMilliseconds} ms ({info.Extension}/{info.Codec}, {attempt.Name}, {(spare is null ? "cold" : "warm")})");
            return info;
        }
        finally
        {
            _ = FinishAsync(run);
            _ = Task.Run(() => Prepare(exe), CancellationToken.None); // for the next song; earlier it would slow down this one
        }
    }

    private async Task<StreamInfo> RunAsync(Prepared run, string videoId, Attempt attempt, CancellationToken ct)
    {
        // Written only now: the session may have been renewed since the process was started
        if (run.CookieFile is { } file && session.Current is { } s)
        {
            try
            {
                Directory.CreateDirectory(tempDirectory);
                await File.WriteAllTextAsync(file, s.ToNetscapeFormat(), ct).ConfigureAwait(false);
            }
            catch (IOException ex) when (IsDiskFull(ex))
            {
                throw new StreamResolveException("The cookies for yt-dlp could not be saved: the disk is full.", StreamProblem.NoSpace);
            }
        }
        var url = $"https://{attempt.Host}.youtube.com/watch?v={videoId}";
        var r = await run.Process.RunAsync(url, attempt.Timeout, ct).ConfigureAwait(false);
        if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.StdOut))
            throw new StreamResolveException(ErrorLine(r.StdErr) ?? $"yt-dlp exited with code {r.ExitCode}");
        return Parse(videoId, r.StdOut, DateTimeOffset.UtcNow);
    }

    /// <summary>ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL.</summary>
    internal static bool IsDiskFull(IOException ex) => ex.HResult is unchecked((int)0x80070027) or unchecked((int)0x80070070);

    /// <summary>Starts a process for the next song, unless a suitable one is already waiting.</summary>
    private void Prepare(string exe)
    {
        var attempt = Attempts()[0];
        lock (_gate)
        {
            if (_preparing || (_spare is { } s && s.IsUsable(Key(attempt)))) return;
            _preparing = true;
        }
        Prepared? old = null, fresh = null;
        try { fresh = Launch(exe, attempt); }
        catch (Exception ex) { Log.Error("Could not start yt-dlp ahead of time", ex); }
        finally
        {
            lock (_gate)
            {
                _preparing = false;
                if (fresh is not null) (old, _spare) = (_spare, fresh);
            }
        }
        if (old is not null) _ = FinishAsync(old); // e.g. for the audio quality chosen before
    }

    private Prepared? TakeSpare(Attempt attempt)
    {
        lock (_gate)
        {
            if (_spare is not { } spare || !spare.IsUsable(Key(attempt))) return null;
            _spare = null;
            return spare;
        }
    }

    private Prepared Launch(string exe, Attempt attempt, bool many = false)
    {
        var args = Arguments(attempt);
        // One line of JSON for every song as soon as it is there; go on after a song that cannot be played
        if (many) args = ["-j", "--lazy-playlist", "--ignore-errors", .. args.Skip(1)];
        var cookieFile = attempt.Cookies ? Path.Combine(tempDirectory, $"cookies-{Guid.NewGuid():N}.txt") : null;
        if (cookieFile is not null) args.AddRange(["--cookies", cookieFile]);
        if (attempt.Fast)
        {
            manager.InstallPlugin();
            args.AddRange(["--plugin-dirs", manager.PluginDirectory, "--cache-dir", CacheDirectory(exe),
                many ? PluginAddressForMany : PluginAddress]);
        }
        else args.AddRange(["--no-cache-dir", "-a", "-"]); // reads the address from standard input before it starts
        return new Prepared(Key(attempt), (many ? WorkerLauncher : Launcher)(exe, args), cookieFile);
    }

    private string Key(Attempt attempt) => $"{attempt.Name}\n{string.Join('\n', Arguments(attempt))}";

    private List<string> Arguments(Attempt attempt)
    {
        var args = new List<string>
        {
            "-J", "--no-playlist", "--no-warnings", "--no-progress",
            "-f", formatProvider?.Invoke() ?? Format,
        };
        // With the path: the PATH that yt-dlp gets from us may be older than the runtime
        if (manager.JsRuntime is { IsReady: true, Runtime: { } js }) args.AddRange(["--js-runtimes", $"{js.Name}:{js.Path}"]);
        if (attempt.Fast) args.AddRange(["--extractor-args", FastArguments]);
        return args;
    }

    /// <summary>A full run writes the cookies back when it ends, so the file is deleted only after that.</summary>
    private static async Task FinishAsync(Prepared run)
    {
        try { await run.Process.FinishAsync().ConfigureAwait(false); }
        catch (Exception ex) { Log.Error("yt-dlp did not end cleanly", ex); }
        if (run.CookieFile is not null) DeleteFile(run.CookieFile);
    }

    /// <summary>
    /// A cookie file with the sign-in stays behind when the app is closed while yt-dlp is loading a song.
    /// </summary>
    private void DeleteLeftoverCookies()
    {
        if (!Directory.Exists(tempDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(tempDirectory, "cookies-*.txt"))
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(5)) DeleteFile(file);
    }

    private string CacheRoot => Path.Combine(tempDirectory, "yt-dlp");

    /// <summary>One folder per yt-dlp version: another version may not understand the parsed player scripts.</summary>
    private string CacheDirectory(string exe) => Path.Combine(CacheRoot, $"{File.GetLastWriteTimeUtc(exe).Ticks:x}");

    private void DeleteOldPlayers(string exe)
    {
        var current = CacheDirectory(exe);
        if (!Directory.Exists(CacheRoot)) return;
        foreach (var folder in Directory.GetDirectories(CacheRoot))
            if (!folder.Equals(current, StringComparison.OrdinalIgnoreCase)) DeleteFolder(folder);
        var players = new DirectoryInfo(Path.Combine(current, "challenge-solver"));
        if (!players.Exists) return;
        foreach (var file in players.GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).Skip(PlayersToKeep))
            DeleteFile(file.FullName);
    }

    private static void DeleteFolder(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static StreamInfo Parse(string videoId, string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var urlText = root.TryGetProperty("url", out var u) ? u.GetString() : null;
        if (urlText is null && root.TryGetProperty("requested_formats", out var rf) && rf.GetArrayLength() > 0)
            urlText = rf[0].GetProperty("url").GetString();
        if (urlText is null || !Uri.TryCreate(urlText, UriKind.Absolute, out var url))
            throw new StreamResolveException("yt-dlp returned no stream URL.");

        var headers = new Dictionary<string, string>();
        if (root.TryGetProperty("http_headers", out var h) && h.ValueKind == JsonValueKind.Object)
            foreach (var p in h.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) headers[p.Name] = p.Value.GetString()!;

        TimeSpan? duration = root.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number
            ? TimeSpan.FromSeconds(d.GetDouble()) : null;

        var length = StreamInfo.LengthFromUrl(url)
            ?? (root.TryGetProperty("filesize", out var fs) && fs.ValueKind == JsonValueKind.Number ? fs.GetInt64() : null);

        return new StreamInfo(videoId, url,
            root.TryGetProperty("ext", out var ext) ? ext.GetString() : null,
            root.TryGetProperty("acodec", out var ac) ? ac.GetString() : null,
            duration, StreamInfo.ExpiryFromUrl(url, now), headers, length)
        {
            // Added by our plugin
            LoudnessDb = root.TryGetProperty("ytm_windows_lkfs", out var lkfs) && lkfs.ValueKind == JsonValueKind.Number
                ? lkfs.GetDouble() - Loudness.TargetLkfs : null,
        };
    }

    private static string? ErrorLine(string stderr) =>
        stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR:"))?[6..].Trim()
        ?? stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
}

internal static class ProcessRunner
{
    public sealed record Result(int ExitCode, string StdOut, string StdErr);

    public static ProcessStartInfo StartInfo(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        return psi;
    }

    public static async Task<Result> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        using var p = Process.Start(StartInfo(exe, args)) ?? throw new StreamResolveException("Could not start yt-dlp.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var stdout = p.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderr = p.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await p.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return new Result(p.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            throw new StreamResolveException("yt-dlp timed out.");
        }
    }
}
