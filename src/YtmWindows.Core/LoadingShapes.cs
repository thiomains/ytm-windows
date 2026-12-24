namespace YtmWindows.Core;

/// <summary>
/// The loading indicator of Material 3 Expressive, a shape that turns and becomes another one again and again. Corners, order,
/// springs and times are those of Google's source code (<c>MaterialShapes</c> and <c>LoadingIndicator</c> in Jetpack Compose).
/// All shapes are the distance of their edge from the middle, by angle: that is enough for them and makes every step between two
/// of them simple. Pure functions like <see cref="PlayPauseShape"/>.
/// </summary>
public static class LoadingShapes
{
    /// <summary>Seconds until the next shape.</summary>
    public const double Beat = 0.65;

    /// <summary>Seconds for a full turn, besides the quarter turn of every change.</summary>
    private const double Turn = 4.666;

    private const int Angles = 180;
    private const double Full = 2 * Math.PI;

    private static readonly Spring Change = new(0, 1, 200, 0.6);

    private readonly record struct Corner(double X, double Y, double Radius = 0);

    /// <summary>Soft burst, cookie with 9 sides, pentagon, pill, sun, cookie with 4 sides, oval; each in a square of 1.</summary>
    private static readonly double[][] Shapes =
    [
        Polar(Round(Repeat([new(0.193, 0.277, 0.053), new(0.176, 0.055, 0.053)], 10))),
        Polar(Round(Star(9, 0.8, 0.5, -Math.PI / 2))),
        Polar(Round(Mirror([new(0.5, -0.009, 0.172), new(1.03, 0.365, 0.164), new(0.828, 0.97, 0.169)], 1))),
        Polar(Round(Mirror([new(0.961, 0.039, 0.426), new(1.001, 0.428), new(1, 0.609, 1)], 2))),
        Polar(Round(Star(8, 0.8, 0.15, 0))),
        Polar(Round(Repeat([new(1.237, 1.236, 0.258), new(0.5, 0.918, 0.233)], 4))),
        Polar([.. Enumerable.Range(0, 120).Select(i => Rotate(new(Math.Cos(i * Full / 120), 0.64 * Math.Sin(i * Full / 120)), -Math.PI / 4)).Select(c => (c.X, c.Y))]),
    ];

    /// <summary>The way from a rounded rectangle to the indicator, as the edge around the middle of both.</summary>
    /// <param name="time">Seconds since the indicator has begun.</param>
    /// <param name="share">0 for the rectangle, 1 for the indicator.</param>
    /// <param name="size">Length of the square the indicator fits in.</param>
    /// <param name="points">How many points the edge has.</param>
    public static IEnumerable<(double X, double Y)> Outline(double time, double share, double size, double width, double height, double radius, int points)
    {
        var beat = Math.Max(0, (int)(time / Beat));
        var change = Change.At(Math.Max(0, time - beat * Beat));
        var (from, to) = (Shapes[Math.Max(0, beat - 1) % Shapes.Length], Shapes[beat % Shapes.Length]);
        var turned = (beat + change) * Math.PI / 2 + time / Turn * Full;
        for (var i = 0; i < points; i++)
        {
            var angle = i * Full / points;
            var (sin, cos) = Math.SinCos(angle);
            var shape = size * Mix(At(from, angle - turned), At(to, angle - turned), change);
            var edge = share >= 1 ? shape : Mix(Edge(cos, sin, width / 2, height / 2, radius), shape, share);
            yield return (edge * cos, edge * sin);
        }
    }

    private static double Mix(double a, double b, double share) => a + (b - a) * share;

    private static double At(double[] shape, double angle)
    {
        var place = (angle / Full % 1 + 1) % 1 * Angles;
        var index = (int)place;
        return Mix(shape[index % Angles], shape[(index + 1) % Angles], place - index);
    }

    /// <summary>From the middle of a rounded rectangle to its edge; <paramref name="a"/> and <paramref name="b"/> are half its sides.</summary>
    private static double Edge(double cos, double sin, double a, double b, double radius)
    {
        radius = Math.Min(radius, Math.Min(a, b));
        var (x, y, right, bottom) = (Math.Abs(cos), Math.Abs(sin), a - radius, b - radius);
        if (y * a <= x * bottom) return a / x;
        if (x * b <= y * right) return b / y;
        var near = right * x + bottom * y;
        return near + Math.Sqrt(Math.Max(0, near * near - right * right - bottom * bottom + radius * radius));
    }

    private static Corner Rotate(Corner corner, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return new(corner.X * cos - corner.Y * sin, corner.X * sin + corner.Y * cos, corner.Radius);
    }

    private static List<Corner> Star(int points, double inner, double radius, double turned) =>
        [.. Enumerable.Range(0, 2 * points).Select(i => Rotate(new(i % 2 == 0 ? 1 : inner, 0, radius), i * Math.PI / points + turned))];

    private static IEnumerable<Corner> Centered(IEnumerable<Corner> corners) => corners.Select(c => c with { X = c.X - 0.5, Y = c.Y - 0.5 });

    private static List<Corner> Repeat(Corner[] corners, int times) =>
        [.. Enumerable.Range(0, times).SelectMany(i => Centered(corners).Select(c => Rotate(c, i * Full / times)))];

    /// <summary>Every second time the corners come the other way round, as in a mirror.</summary>
    private static List<Corner> Mirror(Corner[] corners, int times)
    {
        var part = Centered(corners).Select(c => (Angle: Math.Atan2(c.Y, c.X), Far: Math.Sqrt(c.X * c.X + c.Y * c.Y), c.Radius)).ToList();
        var section = Full / times / 2;
        var all = new List<Corner>();
        for (var time = 0; time < 2 * times; time++)
        {
            var back = time % 2 == 1;
            for (var j = 0; j < part.Count; j++)
            {
                var i = back ? part.Count - 1 - j : j;
                if (back && i == 0) continue; // the first corner lies on the mirror
                var angle = section * time + (back ? section - part[i].Angle + 2 * part[0].Angle : part[i].Angle);
                all.Add(new(part[i].Far * Math.Cos(angle), part[i].Far * Math.Sin(angle), part[i].Radius));
            }
        }
        return all;
    }

    /// <summary>The edge with its corners rounded, as a dense line. A side that is too short for both of its corners gives each its share.</summary>
    private static List<(double X, double Y)> Round(List<Corner> corners)
    {
        var count = corners.Count;
        double Length(int i, int k) => Math.Sqrt(Math.Pow(corners[k].X - corners[i].X, 2) + Math.Pow(corners[k].Y - corners[i].Y, 2));
        int Before(int i) => (i + count - 1) % count;
        int After(int i) => (i + 1) % count;
        var half = Enumerable.Range(0, count).Select(i =>
        {
            var (c, a, b) = (corners[i], corners[Before(i)], corners[After(i)]);
            var cos = ((a.X - c.X) * (b.X - c.X) + (a.Y - c.Y) * (b.Y - c.Y)) / Length(i, Before(i)) / Length(i, After(i));
            return Math.Tan(Math.Acos(Math.Clamp(cos, -1, 1)) / 2);
        }).ToList();
        var cut = Enumerable.Range(0, count).Select(i => corners[i].Radius / half[i]).ToList();
        var fits = Enumerable.Range(0, count).Select(i => Math.Min(1, Length(i, After(i)) / Math.Max(1e-9, cut[i] + cut[After(i)]))).ToList();

        var line = new List<(double, double)>();
        for (var i = 0; i < count; i++)
        {
            var corner = corners[i];
            var length = cut[i] * Math.Min(fits[i], fits[Before(i)]);
            if (length < 1e-6)
            {
                line.Add((corner.X, corner.Y));
                continue;
            }
            (double X, double Y) Touch(int k) => (corner.X + (corners[k].X - corner.X) / Length(i, k) * length, corner.Y + (corners[k].Y - corner.Y) / Length(i, k) * length);
            var (start, end, radius) = (Touch(Before(i)), Touch(After(i)), length * half[i]);
            var (x, y) = ((start.X + end.X) / 2 - corner.X, (start.Y + end.Y) / 2 - corner.Y);
            var far = Math.Sqrt(radius * radius + length * length) / Math.Sqrt(x * x + y * y);
            var (middleX, middleY) = (corner.X + x * far, corner.Y + y * far);
            var first = Math.Atan2(start.Y - middleY, start.X - middleX);
            var sweep = Math.IEEERemainder(Math.Atan2(end.Y - middleY, end.X - middleX) - first, Full);
            for (var k = 0; k <= 24; k++)
                line.Add((middleX + radius * Math.Cos(first + sweep * k / 24), middleY + radius * Math.Sin(first + sweep * k / 24)));
        }
        return line;
    }

    /// <summary>Scales the edge into a square of 1 around the middle and reads its distance from there for every angle.</summary>
    private static double[] Polar(List<(double X, double Y)> line)
    {
        double left = line.Min(p => p.X), right = line.Max(p => p.X), top = line.Min(p => p.Y), bottom = line.Max(p => p.Y);
        var size = Math.Max(right - left, bottom - top);
        var points = line.Select(p => (X: (p.X - (left + right) / 2) / size, Y: (p.Y - (top + bottom) / 2) / size)).ToList();
        var far = new double[Angles];
        for (var i = 0; i < Angles; i++)
        {
            var (sin, cos) = Math.SinCos(i * Full / Angles);
            for (var k = 0; k < points.Count; k++)
            {
                var (p, q) = (points[k], points[(k + 1) % points.Count]);
                var across = (q.X - p.X) * sin - (q.Y - p.Y) * cos;
                if (Math.Abs(across) < 1e-12) continue;
                var along = (p.Y * cos - p.X * sin) / across;
                if (along is < -1e-6 or > 1 + 1e-6) continue;
                far[i] = Math.Max(far[i], (p.X + along * (q.X - p.X)) * cos + (p.Y + along * (q.Y - p.Y)) * sin);
            }
        }
        return far;
    }
}
