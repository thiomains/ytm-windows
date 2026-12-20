using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using YtmWindows.Core.Auth;

namespace YtmWindows.Core.Streams;

/// <summary>Lädt yt-dlp.exe von den offiziellen GitHub-Releases, prüft die SHA-256-Summe und hält es aktuell.</summary>
public sealed class YtDlpManager(HttpClient http, string binDirectory)
{
    private const string ReleaseBase = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(1);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string ExePath => Path.Combine(binDirectory, "yt-dlp.exe");
    private string StampPath => Path.Combine(binDirectory, "yt-dlp.lastcheck");

    /// <summary>"node" oder "deno", falls eine JS-Laufzeit im PATH liegt (yt-dlp braucht sie für YouTube).</summary>
    public string? JsRuntime { get; } = FindOnPath("deno.exe") is not null ? "deno"
        : FindOnPath("node.exe") is not null ? "node" : null;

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
        catch (Exception ex) { Log.Error("yt-dlp-Update fehlgeschlagen", ex); }
        finally { _gate.Release(); }
    }

    private async Task DownloadAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(binDirectory);
        var sums = await http.GetStringAsync(ReleaseBase + "SHA2-256SUMS", ct).ConfigureAwait(false);
        var expected = sums.Split('\n')
            .Select(l => l.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p => p.Length == 2 && p[1] == "yt-dlp.exe")?[0];
        if (expected is null) throw new StreamResolveException("Prüfsumme für yt-dlp.exe nicht gefunden.");

        var bytes = await http.GetByteArrayAsync(ReleaseBase + "yt-dlp.exe", ct).ConfigureAwait(false);
        var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new StreamResolveException("yt-dlp.exe: Prüfsumme stimmt nicht überein, Download verworfen.");

        var tmp = ExePath + ".download";
        await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
        File.Move(tmp, ExePath, overwrite: true);
        await File.WriteAllTextAsync(StampPath, DateTime.UtcNow.ToString("O"), ct).ConfigureAwait(false);
        Log.Info($"yt-dlp heruntergeladen ({bytes.Length / 1024} KB)");
    }

    private static string? FindOnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(d => Path.Combine(d.Trim(), exe))
        .FirstOrDefault(File.Exists);
}

/// <summary>Löst eine Video-ID per "yt-dlp -J" in eine direkt abspielbare Audio-URL auf.</summary>
public sealed class YtDlpResolver(YtDlpManager manager, SessionService session, string tempDirectory,
    Func<string>? formatProvider = null) : IStreamResolver
{
    // WebM/Opus zuerst: klingt bei gleicher Größe besser. Das fragmentierte DASH-m4a (z. B. bei Uploads in
    // YouTube Music, die es nur als m4a gibt) spielt Media Foundation erst nach FragmentedMp4.FixEditLists.
    internal const string Format = "bestaudio[ext=webm]/bestaudio[acodec=opus]/bestaudio";

    public async Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
    {
        var exe = await manager.EnsureAsync(ct).ConfigureAwait(false);
        try
        {
            // Angemeldet zuerst mit Cookies: Premium liefert bessere Qualität, und ohne Werbung
            // gilt die Stream-URL sofort (beim anonymen TV-Client erst nach der "Werbezeit").
            return await RunAsync(exe, videoId, useCookies: session.Current is not null, ct).ConfigureAwait(false);
        }
        catch (StreamResolveException first) when (session.Current is not null)
        {
            Log.Info($"Erneuter Versuch ohne Cookies für {videoId}: {first.Message}");
            return await RunAsync(exe, videoId, useCookies: false, ct).ConfigureAwait(false);
        }
    }

    private async Task<StreamInfo> RunAsync(string exe, string videoId, bool useCookies, CancellationToken ct)
    {
        var args = new List<string>
        {
            "-J", "--no-playlist", "--no-warnings", "--no-progress", "--no-cache-dir",
            "-f", formatProvider?.Invoke() ?? Format,
        };
        if (manager.JsRuntime is { } js && js != "deno") args.AddRange(["--js-runtimes", js]);

        string? cookieFile = null;
        if (useCookies && session.Current is { } s)
        {
            Directory.CreateDirectory(tempDirectory);
            cookieFile = Path.Combine(tempDirectory, $"cookies-{Guid.NewGuid():N}.txt");
            await File.WriteAllTextAsync(cookieFile, s.ToNetscapeFormat(), ct).ConfigureAwait(false);
            args.AddRange(["--cookies", cookieFile]);
        }
        args.Add($"https://music.youtube.com/watch?v={videoId}");

        try
        {
            var sw = Stopwatch.StartNew();
            var r = await ProcessRunner.RunAsync(exe, args, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
            if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.StdOut))
                throw new StreamResolveException(ErrorLine(r.StdErr) ?? $"yt-dlp beendet mit Code {r.ExitCode}");
            var info = Parse(videoId, r.StdOut, DateTimeOffset.UtcNow);
            Log.Info($"Aufgelöst {videoId} in {sw.ElapsedMilliseconds} ms ({info.Extension}/{info.Codec}, Cookies: {useCookies})");
            return info;
        }
        finally
        {
            if (cookieFile is not null) try { File.Delete(cookieFile); } catch (IOException) { }
        }
    }

    internal static StreamInfo Parse(string videoId, string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var urlText = root.TryGetProperty("url", out var u) ? u.GetString() : null;
        if (urlText is null && root.TryGetProperty("requested_formats", out var rf) && rf.GetArrayLength() > 0)
            urlText = rf[0].GetProperty("url").GetString();
        if (urlText is null || !Uri.TryCreate(urlText, UriKind.Absolute, out var url))
            throw new StreamResolveException("yt-dlp hat keine Stream-URL geliefert.");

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
            duration, StreamInfo.ExpiryFromUrl(url, now), headers, length);
    }

    private static string? ErrorLine(string stderr) =>
        stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR:"))?[6..].Trim()
        ?? stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
}

internal static class ProcessRunner
{
    public sealed record Result(int ExitCode, string StdOut, string StdErr);

    public static async Task<Result> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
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

        using var p = Process.Start(psi) ?? throw new StreamResolveException("yt-dlp konnte nicht gestartet werden.");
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
            throw new StreamResolveException("yt-dlp hat nicht rechtzeitig geantwortet.");
        }
    }
}
