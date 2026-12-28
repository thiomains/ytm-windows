using System.Text.RegularExpressions;

namespace YtmWindows.Core.Reports;

/// <summary>
/// Takes out of log lines what says something about the user: names, folders, addresses with their sign-in data, cookies,
/// songs and their IDs. Rather too much than too little, as the result is meant to be published.
/// </summary>
public static partial class LogScrubber
{
    /// <summary>These say which service did not answer and nothing about the user. Of the servers for songs even the name tells where they are.</summary>
    private static readonly string[] KnownHosts =
        ["youtube.com", "googlevideo.com", "google.com", "googleapis.com", "ytimg.com", "googleusercontent.com", "ggpht.com", "github.com",
         "githubusercontent.com", "lrclib.net"];

    /// <param name="privateWords">Names that only this computer knows, e.g. of the user.</param>
    public static string Clean(string text, IEnumerable<string>? privateWords = null)
    {
        text = Address().Replace(text, m => $"<address{HostSuffix(m.Groups["host"].Value)}>");
        text = Folder().Replace(text, m => SourceFile().Match(m.Value) is { Success: true } source ? source.Value : "<path>");
        text = Mail().Replace(text, "<mail>");
        foreach (var word in (privateWords ?? []).Select(w => w.Trim()).Where(w => w.Length > 1).OrderByDescending(w => w.Length))
            text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(word)}(?!\w)", "<name>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        text = Secret().Replace(text, "${name}=<hidden>");
        text = Host().Replace(text, m => IsKnown(m.Groups["host"].Value) ? Known(m.Groups["host"].Value) + m.Groups["port"].Value : "<server>" + m.Groups["port"].Value);
        text = Ip4().Replace(text, "<ip>");
        text = Ip6().Replace(text, "<ip>");
        return string.Join('\n', text.Split('\n').Select(CleanLine));
    }

    private static string CleanLine(string line)
    {
        // Only names from the source code and nothing the user has typed
        if (StackFrame().IsMatch(line)) return line;
        line = Quoted().Replace(line, "\"…\""); // from the first to the last: titles contain quotes themselves
        line = IdAfterWord().Replace(line, "<id>");
        return Token().Replace(line, m => LooksLikeId(m.Value) ? "<id>" : m.Value);
    }

    /// <summary>Songs have 11 characters, lists, artists, keys and checksums more.</summary>
    private static bool LooksLikeId(string token)
    {
        if (PartOfAnswer().IsMatch(token)) return false;
        if (token.All(char.IsAsciiLetter)) return token.Length == 11 && token.Skip(1).Any(char.IsAsciiLetterUpper) && !CodeName().IsMatch(token);
        return (token.Any(char.IsAsciiLetterUpper) && token.Any(char.IsAsciiLetterLower)) || (token.Any(char.IsAsciiDigit) && token.Any(char.IsAsciiLetter));
    }

    private static string HostSuffix(string host) => IsKnown(host) ? $" at {Known(host)}" : "";
    private static bool IsKnown(string host) => KnownHosts.Any(k => IsPartOf(host, k));
    private static bool IsPartOf(string host, string domain) =>
        host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    /// <summary>The subdomain helps for YouTube itself, but not for the servers with the songs: they are named after their place.</summary>
    private static string Known(string host) => IsPartOf(host, "googlevideo.com") ? "googlevideo.com" : host.ToLowerInvariant();

    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]*://(?:[^\s/@""'<>]*@)?(?<host>[^\s/:?#""'<>)]*)[^\s""'<>]*", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    /// <summary>Up to a quote, a bracket or a colon, as folders contain spaces.</summary>
    [GeneratedRegex(@"(?:\b[A-Za-z]:[\\/]|\\\\[\w.?-]+\\|%\w+%\\)[^\r\n""'<>|*?:“”‘’»]*")]
    private static partial Regex Folder();

    /// <summary>The file of our own code in a stack trace.</summary>
    [GeneratedRegex(@"(?<=[\\/])\w+(\.xaml|\.g|\.g\.i)*\.cs$")]
    private static partial Regex SourceFile();

    [GeneratedRegex(@"[\w.+-]+@([\w-]+\.)+[A-Za-z]{2,}\b")]
    private static partial Regex Mail();

    [GeneratedRegex(@"\b(?<name>set-cookie|cookies?|authorization|\w*sapisid\w*|__secure-\w+|h?sid|ssid|apisid|login_info|\w*token|\w*key|\w*secret|pairingcode|sig|signature|lsig|pot|cpn|visitordata)\b\s*[=:]\s*[^\r\n&]+", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    /// <summary>With a port, as Windows and .NET write it when a connection fails.</summary>
    [GeneratedRegex(@"(?<![\w.-])(?<host>(?:[\w-]+\.)*[A-Za-z][\w-]*)(?<port>:\d{2,5})(?![\w.:])")]
    private static partial Regex Host();

    [GeneratedRegex(@"(?<![\w.])\d{1,3}(\.\d{1,3}){3}(?![\w.])")]
    private static partial Regex Ip4();

    [GeneratedRegex(@"(?<![\w:])(?=[0-9a-f:]*:[0-9a-f]*:)(?:[0-9a-f]{1,4}(?::[0-9a-f]{1,4}){7}|(?:[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*)?::(?:[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*)?)(?:%\w+)?(?![\w:])", RegexOptions.IgnoreCase)]
    private static partial Regex Ip6();

    [GeneratedRegex(@"^\s+at [\w.<>`+\[\]]+")]
    private static partial Regex StackFrame();

    [GeneratedRegex(@"[""“„«].*[""”“»]")]
    private static partial Regex Quoted();

    /// <summary>Where our own messages name a song or a list, whatever it looks like.</summary>
    [GeneratedRegex(@"(?<=(?:\b(?:Track|Resolved|Preloaded|Preloading|Retrying|normalisation|error|resolve|prefetch|preload|delete|edit|save|of|for|to|Song:)|\[[\w:]+\]) )(?=[\w-]*[\w-]{10})[\w-]+(?=$|[\s:,.)])")]
    private static partial Regex IdAfterWord();

    [GeneratedRegex(@"(?<![\w-])[\w-]{11,}(?![\w-]|=<hidden>)")]
    private static partial Regex Token();

    /// <summary>messageRenderer, musicResponsiveListItemRenderer</summary>
    [GeneratedRegex(@"^[a-z]{3,}([A-Z][a-z]+)*(Renderer|ViewModel)$")]
    private static partial Regex PartOfAnswer();

    /// <summary>MediaOpened, IOException, setPlaylist</summary>
    [GeneratedRegex(@"^(?:[A-Z]{1,4}[a-z]{2,}|on|get|set)([A-Z][a-z]{2,})*$")]
    private static partial Regex CodeName();
}
