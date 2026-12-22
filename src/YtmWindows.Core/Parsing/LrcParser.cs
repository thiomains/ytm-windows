using System.Globalization;
using System.Text.RegularExpressions;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>Reads lyrics in LRC format: <c>[mm:ss.xx]text</c>, one or more time stamps per line.</summary>
public static partial class LrcParser
{
    /// <summary>A pause at least this long, also before the first line, gets its own (empty) line; shorter ones are left out.</summary>
    private static readonly TimeSpan MinPause = TimeSpan.FromSeconds(4);

    /// <summary>Lines in time order; empty if the text has no usable time stamps.</summary>
    public static IReadOnlyList<LyricsLine> Parse(string? lrc)
    {
        if (string.IsNullOrWhiteSpace(lrc)) return [];
        var lines = new List<LyricsLine>();
        var offset = TimeSpan.Zero;
        foreach (var raw in lrc.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (Offset().Match(line) is { Success: true } o &&
                int.TryParse(o.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ms))
            {
                offset = TimeSpan.FromMilliseconds(ms);
                continue;
            }
            var stamps = new List<TimeSpan>();
            while (Stamp().Match(line) is { Success: true } m)
            {
                stamps.Add(Time(m));
                line = line[m.Length..].TrimStart();
            }
            var text = WordStamp().Replace(line, "").Trim();
            foreach (var stamp in stamps) lines.Add(new LyricsLine(stamp, text));
        }

        // A positive offset shows the lyrics earlier
        var sorted = lines.Select(l => l with { Start = l.Start > offset ? l.Start - offset : TimeSpan.Zero })
            .OrderBy(l => l.Start).ToList();
        while (sorted.Count > 0 && sorted[^1].Text.Length == 0) sorted.RemoveAt(sorted.Count - 1);
        if (sorted.Count > 0) sorted.Insert(0, new LyricsLine(TimeSpan.Zero, ""));
        // The last line always has text here, so an empty one has a successor
        return sorted.Where((l, i) => l.Text.Length > 0 || sorted[i + 1].Start - l.Start >= MinPause).ToList();
    }

    private static TimeSpan Time(Match m)
    {
        var seconds = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60
            + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var fraction = m.Groups[3].Success ? double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
        return TimeSpan.FromSeconds(seconds + fraction);
    }

    [GeneratedRegex(@"^\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.CultureInvariant)]
    private static partial Regex Stamp();

    [GeneratedRegex(@"<\d{1,3}:\d{2}(?:[.:]\d{1,3})?>\s*", RegexOptions.CultureInvariant)]
    private static partial Regex WordStamp();

    [GeneratedRegex(@"^\[offset:\s*([+-]?\d{1,6})\s*\]$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Offset();
}
