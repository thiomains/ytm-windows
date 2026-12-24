namespace YtmWindows.Core;

/// <summary>
/// A movement as if a spring pulled a weight of 1 to its end. With a damping of 1 it never goes beyond the end, with less it
/// swings a little. It can be turned round on the way and keeps its place and its speed then. Times in seconds.
/// </summary>
public readonly record struct Spring(double From, double To, double Stiffness, double Damping, double Speed = 0)
{
    private double Pull => Math.Sqrt(Stiffness);
    private double Swing => Pull * Math.Sqrt(Math.Max(0, 1 - Damping * Damping));

    public double At(double time) => To + Follow(time).Way;

    public double SpeedAt(double time) => Follow(time).Speed;

    /// <summary>The same spring, pulling to another end after <paramref name="time"/>.</summary>
    public Spring Turn(double time, double to) => this with { From = At(time), To = to, Speed = SpeedAt(time) };

    /// <summary>Time after which it stays closer to its end than <paramref name="rest"/>.</summary>
    public double Duration(double rest)
    {
        const double step = 1 / 120.0, longest = 2;
        var time = 0.0;
        for (; time < longest; time += step)
        {
            var (way, speed) = Follow(time);
            // Place and speed together: it is not over when it only passes its end
            if (Math.Abs(way) + Math.Abs(speed) / Pull <= rest) break;
        }
        return time;
    }

    private (double Way, double Speed) Follow(double time)
    {
        var way = From - To;
        if (Damping < 1)
        {
            var slow = Damping * Pull;
            var side = (Speed + slow * way) / Swing;
            var (sin, cos) = Math.SinCos(Swing * time);
            var fade = Math.Exp(-slow * time);
            return (fade * (way * cos + side * sin),
                fade * ((side * Swing - slow * way) * cos - (way * Swing + slow * side) * sin));
        }
        var rush = Speed + Pull * way;
        var end = Math.Exp(-Pull * time);
        return (end * (way + rush * time), end * (rush - Pull * (way + rush * time)));
    }
}
