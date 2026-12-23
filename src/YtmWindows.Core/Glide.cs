namespace YtmWindows.Core;

/// <summary>
/// A movement that starts quickly and runs out softly, never beyond its end. It can be turned round on the way and keeps
/// its place and its speed then. Times in seconds.
/// </summary>
public readonly record struct Glide(double From, double To, double Speed = 0)
{
    /// <summary>Time after which what is left of the movement is too small to see.</summary>
    public const double Duration = 0.35;

    // A spring that is damped just enough not to swing; two thirds of the way are over after a tenth of a second
    private const double Pull = 26;

    private double Rush => Speed + Pull * (From - To);

    public double At(double time) => time >= Duration ? To : To + Math.Exp(-Pull * time) * (From - To + Rush * time);

    /// <summary>The same movement, turned to another end after <paramref name="time"/>.</summary>
    public Glide Turn(double time, double to) =>
        time >= Duration ? new(To, to) : new(At(time), to, Math.Exp(-Pull * time) * (Speed - Pull * Rush * time));
}
