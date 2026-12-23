using System.Globalization;
using System.Text;

namespace YtmWindows.Core;

/// <summary>
/// The way from a play triangle to two pause bars. The triangle is cut along its middle, from the back to the tip. While
/// both halves turn clockwise by a quarter, they part and their corners move to those of the bars, so the picture is the
/// same on both sides of the cut at any time. Every step is built again from straight edges and arcs that touch them, so
/// none has a kink. Pure functions like <see cref="CoverTint"/>.
/// </summary>
public sealed class PlayPauseShape
{
    /// <summary>Length of the square both shapes are drawn in.</summary>
    public const double Box = 24;

    private const double Middle = Box / 2;

    /// <summary>A corner of a piece and the radius of its rounding.</summary>
    public readonly record struct Corner(double X, double Y, double Radius);

    private readonly Corner[][] _play, _pause;

    private PlayPauseShape(Corner[][] play, Corner[][] pause) => (_play, _pause) = (play, pause);

    /// <summary>
    /// Reads both ends, each as pieces separated by <c>|</c> with corners written as <c>x,y,radius</c> and going clockwise.
    /// They need the same pieces with the same number of corners, each in the place where the quarter turn takes it.
    /// </summary>
    public static PlayPauseShape Parse(string play, string pause)
    {
        Corner[][] from = Pieces(play), to = Pieces(pause);
        if (!from.Select(p => p.Length).SequenceEqual(to.Select(p => p.Length)))
            throw new FormatException("Play and pause need the same pieces and corners");
        return new(from, to);

        static Corner[][] Pieces(string text) =>
            [.. text.Split('|').Select(piece => piece.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Read).ToArray())];

        static Corner Read(string corner) =>
            corner.Split(',') is [var x, var y, var radius] ? new(Number(x), Number(y), Number(radius)) : throw new FormatException(corner);

        static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// To which end the icon goes and how many seconds it waits before that. The player also stops when a song starts, while
    /// it changes to the next one and while data is missing. The bars stay then, or the icon would twitch each time.
    /// </summary>
    /// <param name="wasBusy">It has just finished loading: usually it plays a moment later.</param>
    /// <param name="progress">Where the icon is now. A song that ends stops shortly before the next one loads.</param>
    public static (double End, double Wait) Aim(bool playing, bool busy, bool wasBusy, double progress) =>
        playing ? (1, 0) : busy ? (progress > 0.5 ? 1 : 0, 0) : (0, wasBusy ? 0.2 : 0);

    /// <summary>The pieces on the way: 0 is play, 1 is pause.</summary>
    /// <param name="pixel">
    /// Length of a pixel of the screen in the square, 0 for none. The upright edges of both shapes then lie on whole pixels,
    /// or they would look blurred.
    /// </param>
    public Corner[][] At(double progress, double pixel = 0)
    {
        progress = Math.Clamp(progress, 0, 1);
        var (sin, cos) = Math.SinCos(progress * Math.PI / 2);
        var way = progress * progress * (3 - 2 * progress); // the halves part a little after the turn has begun
        return [.. _play.Zip(_pause, (from, to) => from.Zip(to, (a, b) =>
        {
            // Where the corner of the bar was before the turn
            double x = Mix(OnPixel(a.X) - Middle, OnPixel(b.Y) - Middle, way), y = Mix(a.Y - Middle, Middle - OnPixel(b.X), way);
            return new Corner(Middle + x * cos - y * sin, Middle + x * sin + y * cos, Mix(a.Radius, b.Radius, way));
        }).ToArray())];

        // The same on both sides of the middle, also for what lies half-way between two pixels
        double OnPixel(double value) =>
            pixel <= 0 ? value : value > Middle ? Box - OnPixel(Box - value) : Math.Round(value / pixel) * pixel;
    }

    /// <summary>SVG path data of a step, for a square with sides of <paramref name="size"/>.</summary>
    /// <param name="pixel">Length of a pixel of the screen, measured like <paramref name="size"/>.</param>
    public string Path(double progress, double size = Box, double pixel = 0)
    {
        var scale = size / Box;
        var path = new StringBuilder("F1 "); // the halves of the triangle touch
        foreach (var piece in At(progress, pixel / scale)) Append(path, piece, scale);
        return path.ToString();
    }

    private static void Append(StringBuilder path, Corner[] corners, double scale)
    {
        var count = corners.Length;
        var next = new (double X, double Y, double Length)[count]; // direction and distance of the next corner
        for (var i = 0; i < count; i++)
        {
            Corner a = corners[i], b = corners[(i + 1) % count];
            double x = b.X - a.X, y = b.Y - a.Y, length = Math.Sqrt(x * x + y * y);
            next[i] = (x / length, y / length, length);
        }

        // How much of its two edges each rounding takes
        double[] tangent = new double[count], cut = new double[count];
        for (var i = 0; i < count; i++)
        {
            var before = next[(i + count - 1) % count];
            var turn = Math.Atan2(before.X * next[i].Y - before.Y * next[i].X, before.X * next[i].X + before.Y * next[i].Y);
            tangent[i] = Math.Tan(Math.Abs(turn) / 2);
            cut[i] = corners[i].Radius * tangent[i];
        }

        for (var i = 0; i < count; i++)
        {
            int before = (i + count - 1) % count, after = (i + 1) % count;
            // Neighbours share an edge that is too short for both
            var length = cut[i] * Math.Min(Room(before, next[before].Length), Room(after, next[i].Length));
            var (x, y, _) = corners[i];
            path.Append(i == 0 ? 'M' : 'L');
            Point(x - next[before].X * length, y - next[before].Y * length);
            if (length < 1e-4) continue;
            path.Append('A');
            Point(length / tangent[i], length / tangent[i]);
            path.Append("0 0 1 ");
            Point(x + next[i].X * length, y + next[i].Y * length);

            double Room(int other, double edge) => Math.Min(1, edge / (cut[i] + cut[other]));
        }
        path.Append("Z ");

        void Point(double x, double y) => path.Append(CultureInfo.InvariantCulture, $"{x * scale:0.###},{y * scale:0.###} ");
    }

    private static double Mix(double from, double to, double t) => from + (to - from) * t;
}
