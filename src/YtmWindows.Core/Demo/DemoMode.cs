using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Demo;

/// <summary>
/// Demo mode for screenshots and UI work without a Google account: with <c>YTM_DEMO=&lt;folder&gt;</c> the app answers
/// every YouTube Music request from JSON files in that folder (made by <c>tools/Demo/make_demo.py</c>) and plays
/// silence. Nothing is sent to YouTube or Google.
/// </summary>
public static class DemoMode
{
    public static string? Folder { get; } =
        Environment.GetEnvironmentVariable("YTM_DEMO") is { Length: > 0 } dir ? Path.GetFullPath(dir) : null;

    public static bool IsOn => Folder is not null;

    /// <summary><c>YTM_DEMO_DELAY=&lt;ms&gt;</c> holds every demo answer back, to see loading states.</summary>
    public static TimeSpan Delay { get; } =
        int.TryParse(Environment.GetEnvironmentVariable("YTM_DEMO_DELAY"), out var ms) && ms > 0 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;

    /// <summary><c>YTM_DEMO_NET=&lt;file&gt;</c>: what is wrong with the network is in this file and can change at any time, see <see cref="DemoNet"/>.</summary>
    public static DemoNet? Net { get; } =
        IsOn && Environment.GetEnvironmentVariable("YTM_DEMO_NET") is { Length: > 0 } net ? new DemoNet(net) : null;

    /// <summary>
    /// <c>YTM_DEMO_PAGE=&lt;name&gt;</c> opens this page after the start: <c>settings</c>, <c>search</c>, <c>artist</c>,
    /// <c>album</c>, <c>onboarding</c>, <c>login</c> or an entry of the side bar. For pictures of pages that need a click
    /// otherwise.
    /// </summary>
    public static string? Page { get; } = Environment.GetEnvironmentVariable("YTM_DEMO_PAGE") is { Length: > 0 } page ? page : null;

    /// <summary><c>YTM_DEMO_STILL=1</c> behaves as if the animation effects of Windows were off, without changing them for everybody.</summary>
    public static bool IsStill { get; } = IsOn && Environment.GetEnvironmentVariable("YTM_DEMO_STILL") == "1";

    /// <summary>
    /// <c>YTM_DEMO_WINDOWS=10</c> takes the symbols and fonts that Windows 10 has. The rest, such as the corners of the windows,
    /// stays as on this computer.
    /// </summary>
    public static bool IsWindows10 { get; } = IsOn && Environment.GetEnvironmentVariable("YTM_DEMO_WINDOWS") == "10";

    /// <summary><c>YTM_DEMO_PHONE=&lt;name&gt;</c> shows a phone with this name as connected while the setting is on.</summary>
    public static string? Phone { get; } = IsOn && Environment.GetEnvironmentVariable("YTM_DEMO_PHONE") is { Length: > 0 } phone ? phone : null;

    /// <summary><c>YTM_DEMO_NEW_PHONE=&lt;name&gt;</c> lets a phone with this name ask for permission while the setting is on.</summary>
    public static string? NewPhone { get; } = IsOn && Environment.GetEnvironmentVariable("YTM_DEMO_NEW_PHONE") is { Length: > 0 } phone ? phone : null;

    /// <summary>
    /// <c>YTM_DEMO_TRAY=&lt;what&gt;</c> opens the <c>menu</c> of the symbol in the notification area or the <c>hint</c> of the first
    /// time a few seconds after the start, or closes the window (<c>hide</c>). Turns the setting on.
    /// </summary>
    public static string? Tray { get; } = IsOn && Environment.GetEnvironmentVariable("YTM_DEMO_TRAY") is { Length: > 0 } tray ? tray : null;

    /// <summary><c>YTM_DEMO_PROBLEM=&lt;name&gt;</c> (a <see cref="StreamProblem"/>) makes every song fail, to see the notices; with <c>NoSound</c> only the player does.</summary>
    public static StreamProblem? Problem { get; } =
        Enum.TryParse<StreamProblem>(Environment.GetEnvironmentVariable("YTM_DEMO_PROBLEM"), ignoreCase: true, out var problem) ? problem : null;

    /// <summary>
    /// <c>YTM_DEMO_DOWNLOAD</c> says how the download of Deno goes with the problem <c>NoJsRuntime</c> or <c>OldJsRuntime</c>:
    /// a number stops there for good (per cent), <c>100</c> arrives after a few seconds, <c>full</c> finds no space on the
    /// disk, <c>blocked</c> is a file that Windows does not start. Otherwise there is no connection.
    /// </summary>
    private static readonly string? Download = Environment.GetEnvironmentVariable("YTM_DEMO_DOWNLOAD");
    private static volatile bool _runtimeArrived;

    internal static async Task DownloadRuntimeAsync(IProgress<DownloadProgress> progress)
    {
        const long size = 46_000_000;
        if (Download == "full") throw new StreamResolveException("Deno could not be unpacked: the disk is full.", StreamProblem.NoSpace);
        if (Download == "blocked") throw new StreamResolveException("Windows does not let Deno start.");
        if (!int.TryParse(Download, out var end)) throw new HttpRequestException("No connection in demo mode.");
        for (var percent = 0; percent <= Math.Min(end, 100); percent++)
        {
            progress.Report(new DownloadProgress(size * percent / 100, size));
            if (end >= 100) await Task.Delay(50).ConfigureAwait(false);
        }
        if (end < 100) await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
        _runtimeArrived = true;
    }

    internal static JsRuntimeStatus JsRuntime => Problem switch
    {
        _ when _runtimeArrived => new(JsRuntimeState.Ready, new("deno", "deno.exe", new(2, 9, 10))),
        StreamProblem.NoJsRuntime => JsRuntimeStatus.Missing,
        StreamProblem.OldJsRuntime => new(JsRuntimeState.Outdated, new("node", "node.exe", new(18, 20, 4))),
        _ => new(JsRuntimeState.Ready, new("node", "node.exe", new(24, 0, 0))),
    };
}

/// <summary>
/// A network with faults, to try them out without pulling a cable. The file says <c>ok</c> (also if it is missing), <c>off</c>
/// (every request fails at once), <c>hang</c> (no answer ever), <c>403</c> (the servers for songs refuse, as after a change of the
/// address) or a number: kilobytes per second. Songs then come over HTTP instead of from the disk.
/// </summary>
public sealed class DemoNet(string file)
{
    private string State
    {
        get
        {
            try { return File.Exists(file) ? File.ReadAllText(file).Trim() : "ok"; }
            catch (IOException) { return "ok"; } // is being written
        }
    }

    public bool IsOff => State == "off";
    public bool RefusesSongs => State == "403";

    /// <summary>Before an answer.</summary>
    public async Task PassAsync(CancellationToken ct)
    {
        if (State == "hang") await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        if (IsOff) throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known. (music.youtube.com:443)");
    }

    /// <summary>An answer that comes at the speed of the moment, or stops coming.</summary>
    public Stream Slow(byte[] bytes) => new SlowStream(this, bytes);

    private sealed class SlowStream(DemoNet net, byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await net.PassAsync(ct).ConfigureAwait(false);
            if (!int.TryParse(net.State, out var kilobytes) || kilobytes == 403) return await base.ReadAsync(buffer, ct).ConfigureAwait(false);
            await Task.Delay(100, ct).ConfigureAwait(false);
            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, Math.Max(1, kilobytes * 1024 / 10))], ct).ConfigureAwait(false);
        }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken ct) => CopyAsync(destination, ct);

        private async Task CopyAsync(Stream destination, CancellationToken ct)
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Serves InnerTube requests and synced lyrics from the demo folder and refuses every other request.</summary>
public sealed class DemoHandler(string folder) : HttpMessageHandler
{
    private async Task<HttpResponseMessage> SongAsync(DemoNet net, Uri uri, CancellationToken ct)
    {
        if (net.RefusesSongs) return new HttpResponseMessage(HttpStatusCode.Forbidden);
        var range = System.Web.HttpUtility.ParseQueryString(uri.Query)["range"]!.Split('-').Select(long.Parse).ToArray();
        await using var song = File.OpenRead(Path.Combine(folder, DemoStreamResolver.FileName));
        var bytes = new byte[range[1] - range[0] + 1];
        song.Position = range[0];
        await song.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(net.Slow(bytes)) };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        const string prefix = "/youtubei/v1/";
        if (DemoMode.Net is { } net)
        {
            await net.PassAsync(ct).ConfigureAwait(false);
            if (uri.Host == DemoStreamResolver.Host) return await SongAsync(net, uri, ct).ConfigureAwait(false);
        }
        if (uri.Host == "lrclib.net")
        {
            var synced = Path.Combine(folder, "lrclib.json");
            if (uri.AbsolutePath != "/api/get" || !File.Exists(synced)) return new HttpResponseMessage(HttpStatusCode.NotFound);
            var answer = JsonNode.Parse(await File.ReadAllTextAsync(synced, ct).ConfigureAwait(false))!;
            // One file for all songs: the length is always the one asked for
            var length = uri.Query.Split('&').FirstOrDefault(p => p.StartsWith("duration=", StringComparison.Ordinal))?["duration=".Length..];
            answer["duration"] = int.TryParse(length, out var seconds) ? seconds : 0;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString()) };
        }
        if (uri.Host != "music.youtube.com" || !uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
            return new HttpResponseMessage(uri.AbsolutePath.Contains("stats", StringComparison.Ordinal)
                ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);

        if (DemoMode.Delay > TimeSpan.Zero) await Task.Delay(DemoMode.Delay, ct).ConfigureAwait(false);
        var endpoint = uri.AbsolutePath[prefix.Length..];
        JsonNode? body = null;
        if (request.Content is not null)
        {
            var text = await request.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (text.Length > 0) body = JsonNode.Parse(text);
        }
        var file = FileFor(endpoint, body, uri.Query);
        var path = file is null ? null : Path.Combine(folder, file);
        var json = path is not null && File.Exists(path) ? await File.ReadAllTextAsync(path, ct).ConfigureAwait(false) : "{}";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = DemoMode.Net is { } speed ? new StreamContent(speed.Slow(Encoding.UTF8.GetBytes(json)))
                : new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>Which demo file answers a request; null gives an empty response.</summary>
    internal static string? FileFor(string endpoint, JsonNode? body, string query)
    {
        // Continuations (more shelves, more songs) end the list.
        if (body?["continuation"] is not null || query.Contains("ctoken=", StringComparison.Ordinal)) return null;
        if (endpoint != "browse") return endpoint.Replace('/', '_') + ".json";

        var id = body?["browseId"]?.GetValue<string>() ?? "";
        return id switch
        {
            "FEmusic_home" => "home.json",
            "FEmusic_explore" => "explore.json",
            "FEmusic_liked_playlists" => "library_playlists.json",
            "FEmusic_history" => "history.json",
            _ when id.StartsWith("MPRE", StringComparison.Ordinal) => "album.json",
            _ when id.StartsWith("VL", StringComparison.Ordinal) => "playlist.json",
            _ when id.StartsWith("MPLY", StringComparison.Ordinal) => "lyrics.json",
            _ when id.StartsWith("MPTR", StringComparison.Ordinal) => "related.json",
            _ when id.StartsWith("UC", StringComparison.Ordinal) => "artist.json",
            _ => "browse_" + string.Concat(id.Where(char.IsAsciiLetterOrDigit)) + ".json",
        };
    }
}

/// <summary>A signed-in session that only exists in memory; the demo handler never sends it anywhere.</summary>
public sealed class DemoSessionStore : ISessionStore
{
    public CookieSession? Load() => new()
    {
        Cookies = [new SessionCookie("SAPISID", "demo", ".youtube.com")],
    };

    public void Save(CookieSession session) { }
    public void Delete() { }
}

/// <summary>Plays a silent WAV file for every song.</summary>
public sealed class DemoStreamResolver(string folder) : IStreamResolver
{
    internal const string FileName = "silence.wav";
    internal const string Host = "demo.googlevideo.com";
    private static readonly TimeSpan Length = TimeSpan.FromMinutes(4);

    public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
    {
        if (DemoMode.Net is { } net) return ResolveAsync(videoId, net, ct);
        if (DemoMode.Problem is { } problem and not StreamProblem.NoSound && !(problem is StreamProblem.NoJsRuntime or StreamProblem.OldJsRuntime && DemoMode.JsRuntime.IsReady))
            return Task.FromException<StreamInfo>(new StreamResolveException("Demo error", problem,
                $"Song: {videoId}\nfull, signed in: [youtube] {videoId}: Requested format is not available.\n"
                + $"anonymous, not signed in: [youtube] {videoId}: Private video.\nJavaScript runtime: {DemoMode.JsRuntime}"));
        return Task.FromResult(new StreamInfo(videoId, new Uri(EnsureFile()), "wav", "pcm", Length,
            DateTimeOffset.UtcNow.AddYears(1), new Dictionary<string, string>()));
    }

    private string EnsureFile()
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) WriteSilence(path, Length);
        return path;
    }

    /// <summary>Takes about as long as yt-dlp and fails with its words.</summary>
    private async Task<StreamInfo> ResolveAsync(string videoId, DemoNet net, CancellationToken ct)
    {
        await Task.Delay(net.IsOff ? 2000 : 500, ct).ConfigureAwait(false);
        if (net.IsOff)
            throw new StreamResolveException($"[youtube] {videoId}: Unable to download API page: HTTPSConnection(host='www.youtube.com', port=443): "
                + "Failed to resolve 'www.youtube.com' ([Errno 11001] getaddrinfo failed)");
        await net.PassAsync(ct).ConfigureAwait(false);
        var size = new FileInfo(EnsureFile()).Length;
        // Changes with every run, as the real address does
        var url = new Uri($"https://{Host}/videoplayback?itag=1&lmt=1&clen={size}&n={Environment.TickCount64}");
        return new StreamInfo(videoId, url, "wav", "pcm", Length, DateTimeOffset.UtcNow.AddHours(6), new Dictionary<string, string>(), size);
    }

    /// <summary>8 kHz, 8-bit mono: four minutes are under 2 MB.</summary>
    private static void WriteSilence(string path, TimeSpan length)
    {
        const int rate = 8000;
        var samples = (int)(rate * length.TotalSeconds);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate); w.Write((short)1); w.Write((short)8);
        w.Write("data"u8); w.Write(samples);
        w.Write(Enumerable.Repeat((byte)128, samples).ToArray());
    }
}
