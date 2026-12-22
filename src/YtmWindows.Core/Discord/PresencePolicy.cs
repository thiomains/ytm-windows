using YtmWindows.Core.Models;

namespace YtmWindows.Core.Discord;

/// <summary>The player at one moment. <paramref name="IsLoading"/>: a song is being resolved or is buffering.</summary>
public readonly record struct PlayerSnapshot(Track? Track, bool IsPlaying, bool IsLoading, double PositionSeconds, double DurationSeconds);

public enum PresenceAction { None, Show, Clear }

/// <summary>
/// Decides when Discord hears about the player. It is asked every half second with the current state, so seeking (in
/// the app or through Windows), repeating and buffering need no events of their own: they all move the moment the
/// song would have started. Not thread-safe.
/// </summary>
public sealed class PresencePolicy
{
    /// <summary>Discord documents no limit for updates; this keeps quick skipping from flooding it. The last state wins.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(4);
    /// <summary>The time bar may be off by this much before it is sent again.</summary>
    public static readonly TimeSpan MaxDrift = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PauseDelay = TimeSpan.FromSeconds(1);
    /// <summary>The previous song stays while the next one loads, so that the profile does not flicker.</summary>
    public static readonly TimeSpan LoadingDelay = TimeSpan.FromSeconds(15);

    private DateTimeOffset _lastSent = DateTimeOffset.MinValue;
    private DateTimeOffset? _silentSince;

    /// <summary>What Discord was last told; null when nothing is shown.</summary>
    public PresenceActivity? Shown { get; private set; }

    public PresenceAction Update(PlayerSnapshot player, DateTimeOffset now, string? buttonLabel)
    {
        if (player is { Track: { } track, IsPlaying: true, IsLoading: false })
        {
            _silentSince = null;
            var next = PresenceActivity.For(track, now - Seconds(player.PositionSeconds), Seconds(player.DurationSeconds), buttonLabel);
            if ((Shown is not null && IsSame(Shown, next)) || TooSoon(now)) return PresenceAction.None;
            Shown = next;
            _lastSent = now;
            return PresenceAction.Show;
        }

        if (Shown is null) return PresenceAction.None;
        _silentSince ??= now;
        var delay = player is { Track: not null, IsLoading: true } ? LoadingDelay : PauseDelay;
        if (now - _silentSince < delay || TooSoon(now)) return PresenceAction.None;
        Shown = null;
        _lastSent = now;
        return PresenceAction.Clear;
    }

    // Duration(): a clock that was set back must not block updates for hours
    private bool TooSoon(DateTimeOffset now) => (now - _lastSent).Duration() < MinInterval;

    private static bool IsSame(PresenceActivity a, PresenceActivity b) =>
        a with { Start = b.Start, End = b.End } == b
        && (a.Start - b.Start).Duration() <= MaxDrift
        && a.End.HasValue == b.End.HasValue
        && (a.End is not { } x || b.End is not { } y || (x - y).Duration() <= MaxDrift);

    private static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(double.IsFinite(value) ? Math.Max(0, value) : 0);
}
