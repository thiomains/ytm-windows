using YtmWindows.Core.Reports;

namespace YtmWindows.Core.Tests;

public class ProblemReportTests
{
    private static string Clean(string text) => LogScrubber.Clean(text, ["Max Mustermann", "max", "MAX-PC"]);

    [Theory]
    // Songs, lists and artists
    [InlineData("Track dQw4w9WgXcQ \"My \"secret\" song\" (3/25, autoplay left: 0)", "Track <id> \"…\" (3/25, autoplay left: 0)")]
    [InlineData("Resolved abcdefghijk in 550 ms (webm/opus, fast, warm)", "Resolved <id> in 550 ms (webm/opus, fast, warm)")]
    [InlineData("Something about abcdeFghijk and ABCDE12FGH3", "Something about <id> and <id>")]
    [InlineData("Preloading Abcdefghijk under the pointer", "Preloading <id> under the pointer")]
    [InlineData("Volume normalisation -bCdE_gHiJk: -3.1 dB → gain 0.70", "Volume normalisation <id>: -3.1 dB → gain 0.70")]
    [InlineData("Retrying dQw4w9WgXcQ (full): [youtube] dQw4w9WgXcQ: Video unavailable", "Retrying <id> (full): [youtube] <id>: Video unavailable")]
    [InlineData("Could not load mix RDAMVMdQw4w9WgXcQ: failed", "Could not load mix <id>: failed")]
    [InlineData("Could not resolve link to UCuAXFkgsw1L7xaCfnd5JJOw: failed", "Could not resolve link to <id>: failed")]
    [InlineData("Could not load chip \"Für Max\": failed", "Could not load chip \"…\": failed")]
    [InlineData("Titel „Lied“ und “song”", "Titel \"…\"")]
    // Folders and names
    [InlineData(@"Could not find file 'C:\Users\Max Mustermann\AppData\Local\YtmWindows\streams.json'.", "Could not find file '<path>'.")]
    [InlineData(@"Access to C:\Users\max\x y\a.txt", "Access to <path>")]
    [InlineData(@"Access to C:/Users/max/a.txt", "Access to <path>")]
    [InlineData(@"No access to \\MAX-PC\music\a.txt", "No access to <path>")]
    [InlineData("MAX MUSTERMANN on max-pc asks Maximum", "<name> on <name> asks Maximum")]
    [InlineData("Sent to max.mustermann@example.com", "Sent to <mail>")]
    // Addresses, with the sign-in data of a stream
    [InlineData("GET https://rr4---sn-4g5e6nsy.googlevideo.com/videoplayback?expire=1&ip=1.2.3.4&sig=AOq0QJ8 failed", "GET <address at googlevideo.com> failed")]
    [InlineData("GET https://max:pw@music.youtube.com/watch?v=dQw4w9WgXcQ", "GET <address at music.youtube.com>")]
    [InlineData("GET http://nas.local:8080/x", "GET <address>")]
    [InlineData("GET https://evil-youtube.com/x", "GET <address>")]
    [InlineData("No such host is known. (music.youtube.com:443)", "No such host is known. (music.youtube.com:443)")]
    [InlineData("No such host is known. (rr4---sn-4g5e6nsy.googlevideo.com:443)", "No such host is known. (googlevideo.com:443)")]
    [InlineData("The proxy tunnel (proxy.firma.example:3128) failed", "The proxy tunnel (<server>:3128) failed")]
    [InlineData("Refused by 192.168.178.21:443", "Refused by <ip>:443")]
    [InlineData("Refused by [2a02:810d:1234::17]:443 and fe80::1%12", "Refused by [<ip>]:443 and <ip>")]
    // Cookies and keys
    [InlineData("Cookie: SAPISID=abc/def; HSID=xyz", "Cookie=<hidden>")]
    [InlineData("__Secure-3PAPISID=abc.def", "__Secure-3PAPISID=<hidden>")]
    [InlineData("a pairingCode=123-456&theme=m", "a pairingCode=<hidden>&theme=m")]
    [InlineData("loungeToken: AGdO5p_abc", "loungeToken=<hidden>")]
    [InlineData("hash 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08", "hash <id>")]
    [InlineData("file cookies-0f8fad5b-d9cb-469f-a165-70867728950e.txt", "file <id>.txt")]
    public void Nothing_personal_is_left(string line, string expected) => Assert.Equal(expected, Clean(line));

    [Theory]
    [InlineData("2026-12-26 21:34:44.401 INFO MediaOpened, duration 00:04:00.1234567")]
    [InlineData("2026-12-26 21:34:44.401 INFO Start 0.9.0")]
    [InlineData("INFO JavaScript runtime: Node.js 24.0.0")]
    [InlineData("INFO yt-dlp -U: Latest version: stable@2026.12.12 from yt-dlp/yt-dlp")]
    [InlineData("INFO Downloading Deno")]
    [InlineData("INFO From the phone: setPlaylist")]
    [InlineData("INFO Installing 0.9.1 after exit, x86_64")]
    [InlineData("INFO Told the phone: onLoopModeChanged, onHasPreviousNextChanged, loopMode=LOOP shuffle=False")]
    [InlineData("INFO Preloading pauses for 10 minutes after 3 failures in a row")]
    [InlineData("INFO Volume normalisation is off")]
    [InlineData("INFO YouTube answered browse liked_playlists as if nobody was signed in")]
    [InlineData("INFO YouTube answered browse library_corpus_track_artists with 500")]
    [InlineData("INFO YouTube answered playlist/get_add_to_playlist with 401")]
    [InlineData("INFO No entries for Playlists in the library, the answer has: singleColumnBrowseResultsRenderer, tabRenderer, musicTwoRowItemRenderer, lockupViewModel")]
    [InlineData("ERROR Could not renew session: System.Net.Http.HttpRequestException: Response status code does not indicate success: 503 (Service Unavailable).")]
    [InlineData("ERROR Could not save settings: System.IO.IOException: There is not enough space on the disk.")]
    [InlineData("ERROR Playback error: MediaPlayer SourceNotSupported 80070002")]
    [InlineData(" ---> System.Net.Sockets.SocketException (10060): A connection attempt failed")]
    [InlineData("   at YtmWindows.Core.Streams.RangedHttpStream.<ReadAsync>d__21.MoveNext()")]
    [InlineData("--- End of stack trace from previous location ---")]
    public void What_helps_stays(string line) => Assert.Equal(line, Clean(line));

    [Fact]
    public void A_stack_trace_keeps_the_file_of_the_code_and_the_line_but_not_the_folder() =>
        Assert.Equal("   at YtmWindows.Core.Log.Read() in Log.cs:line 12",
            Clean(@"   at YtmWindows.Core.Log.Read() in C:\Users\Max Mustermann\src\YtmWindows.Core\Log.cs:line 12"));

    private const string Time = "2026-12-26 12:00:00.000 ";

    private static string Report(string log) => new ProblemReport
    {
        AppVersion = "0.9.0",
        Facts = [("Windows", "11 (26100), X64"), ("Design", "Islands")],
        Log = log,
    }.ToString();

    [Fact]
    public void The_report_begins_with_the_versions_and_ends_with_the_log() => Assert.Equal(
        $"YTM for Windows 0.9.0\nWindows: 11 (26100), X64\nDesign: Islands\n\nEnd of the log:\n{Time}INFO Start 0.9.0\n{Time}INFO Signed in",
        Report($"{Time}INFO Start 0.9.0\r\n{Time}INFO Signed in\r\n"));

    [Fact]
    public void Without_a_log_there_is_still_a_report() => Assert.EndsWith("End of the log:\n(empty)", Report(""));

    [Fact]
    public void Only_entries_of_this_version_count()
    {
        var log = $"{Time}INFO Start\n{Time}INFO Titel a\n{Time}INFO Start 0.8.0\n{Time}INFO b\n more of b\n{Time}INFO Start 0.9.0\n{Time}INFO c\n";
        Assert.Equal([$"{Time}INFO Start 0.9.0", $"{Time}INFO c"], ProblemReport.LastEntries(log, "0.9.0"));
        Assert.Empty(ProblemReport.LastEntries(log, "1.0.0"));
        // The file is started afresh when it gets too large, then the start is missing
        Assert.Equal([$"{Time}INFO c"], ProblemReport.LastEntries($"{Time}INFO c\n", "0.9.0"));
        Assert.Equal([$"{Time}INFO Start 0.9.0"], ProblemReport.LastEntries($"{Time}INFO old\n{Time}INFO Start 0.9.0\n", "0.9.0"));
        // Two starts of the same version in a row
        Assert.Equal(3, ProblemReport.LastEntries($"{Time}INFO Start 0.9.0\n{Time}INFO c\n{Time}INFO Start 0.9.0\n", "0.9.0").Count);
    }

    [Fact]
    public void Errors_from_further_up_come_along_and_long_ones_are_cut()
    {
        var log = $"{Time}INFO Start 0.9.0\n"
            + string.Concat(Enumerable.Range(0, 8).Select(i => $"{Time}ERROR e{i}\n" + string.Concat(Enumerable.Repeat("   at X.Y()\n", 30))))
            + string.Concat(Enumerable.Range(0, 100).Select(i => $"{Time}INFO i{i}\n"));
        var lines = ProblemReport.LastEntries(log, "0.9.0");
        Assert.Equal(["e3", "e4", "e5", "e6", "e7"], lines.Where(l => l.Contains("ERROR")).Select(l => l[^2..]));
        Assert.Equal($"{Time}INFO i60", lines[^ProblemReport.MaxEntries]);
        Assert.Equal(ProblemReport.MaxErrors * (ProblemReport.MaxLinesPerEntry + 1) + 1 + ProblemReport.MaxEntries, lines.Count);
    }
}
