namespace YtmWindows.Core;

/// <summary>
/// Places of lyrics lines below each other. The line being sung may be larger than the others and have more room around it;
/// the lines after it make way then. The layout only knows the places at rest, when no line is sung, and everything else is
/// how far a line has moved from there, so that following the song needs no new layout.
/// </summary>
public sealed class LyricsRows
{
    /// <param name="Scale">Size of the other lines, as a share of the one being sung.</param>
    /// <param name="Around">Room above and below a line, both together.</param>
    /// <param name="AroundCurrent">The same for the line being sung.</param>
    /// <param name="Break">Height of an instrumental part.</param>
    /// <param name="CurrentBreak">The same while it plays.</param>
    public readonly record struct Spacing(double Scale, double Around, double AroundCurrent, double Break, double CurrentBreak);

    private readonly double[] _top, _height, _growth;

    /// <param name="texts">Height of every line in the size it is sung in, null for an instrumental part.</param>
    public LyricsRows(IEnumerable<double?> texts, Spacing spacing)
    {
        var lines = texts.ToList();
        (_top, _height, _growth) = (new double[lines.Count], new double[lines.Count], new double[lines.Count]);
        var y = 0.0;
        for (var i = 0; i < lines.Count; i++)
        {
            _top[i] = y;
            _height[i] = lines[i] is { } text ? text * spacing.Scale + spacing.Around : spacing.Break;
            _growth[i] = (lines[i] is { } sung ? sung + spacing.AroundCurrent : spacing.CurrentBreak) - _height[i];
            y += _height[i];
        }
        Height = y + _growth.Append(0).Max();
    }

    public int Count => _top.Length;

    /// <summary>Enough for all lines, whichever is sung.</summary>
    public double Height { get; }

    public double RestTop(int line) => _top[line];
    public double RestHeight(int line) => _height[line];
    public double RestCenter(int line) => _top[line] + _height[line] / 2;

    /// <summary>How far a line has moved down while <paramref name="current"/> is sung, -1 for none.</summary>
    public double Shift(int line, int current) =>
        current < 0 || line < current ? 0 : line == current ? _growth[current] / 2 : _growth[current];

    public double Center(int line, int current) => RestCenter(line) + Shift(line, current);
}
