using System.Globalization;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Playback;

/// <summary>
/// Builds the statistics calls with which music.youtube.com reports a playback (like yt-dlp --mark-watched,
/// plus client details of WEB_REMIX): start ping to videostatsPlaybackUrl, then listening time to
/// videostatsWatchtimeUrl. Both share a random playback ID (cpn).
/// </summary>
public static class PlaybackStats
{
    private const string CpnAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_";

    /// <summary>Random playback ID (16 characters), as the web player creates one for each playback.</summary>
    public static string NewCpn(Random? random = null)
    {
        var r = random ?? Random.Shared;
        return string.Create(16, r, (span, rnd) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = CpnAlphabet[rnd.Next(CpnAlphabet.Length)];
        });
    }

    public static string PlaybackUrl(PlaybackTracking tracking, string cpn) =>
        tracking.PlaybackUrl + Common(cpn) + "&cmt=0";

    /// <summary>Listening time from 0 to <paramref name="playedSeconds"/>; null if the response had no URL.</summary>
    public static string? WatchtimeUrl(PlaybackTracking tracking, string cpn, double playedSeconds)
    {
        if (tracking.WatchtimeUrl is null) return null;
        var t = Math.Max(0, playedSeconds).ToString("0.###", CultureInfo.InvariantCulture);
        return tracking.WatchtimeUrl + Common(cpn) + $"&cmt={t}&st=0&et={t}&state=playing";
    }

    private static string Common(string cpn) =>
        $"&ver=2&cpn={cpn}&c=WEB_REMIX&cver={InnerTubeClient.ClientVersion}";
}

/// <summary>
/// Counts how long a song has really been playing (seeking does not count) and says once per playback
/// when it should be reported. Without a timer and MediaPlayer, so that it is testable.
/// </summary>
public sealed class ListenTracker
{
    /// <summary>Reported after this many seconds of real playback (after half of it for very short songs).</summary>
    public const double ReportAfterSeconds = 10;

    private string? _videoId;
    private double _threshold = ReportAfterSeconds;
    private double _lastPosition;
    private bool _reported;

    public double PlayedSeconds { get; private set; }

    /// <summary>New playback (new song or repeat from the start).</summary>
    public void Begin(string videoId, double? durationSeconds = null)
    {
        _videoId = videoId;
        _threshold = durationSeconds is > 0 ? Math.Min(ReportAfterSeconds, durationSeconds.Value / 2) : ReportAfterSeconds;
        PlayedSeconds = 0;
        _lastPosition = double.NaN;
        _reported = false;
    }

    /// <summary>Call at the interval of the position timer.</summary>
    /// <returns>The videoId as soon as the playback should be reported (once per <see cref="Begin"/>), otherwise null.</returns>
    public string? Tick(double positionSeconds, bool isPlaying)
    {
        var delta = positionSeconds - _lastPosition;
        _lastPosition = positionSeconds;
        if (_videoId is null || _reported) return null;
        // Only small steps forward are listening time; jumps (seeking, change of song) do not count
        if (isPlaying && delta is > 0 and < 2) PlayedSeconds += delta;
        if (PlayedSeconds < _threshold) return null;
        _reported = true;
        return _videoId;
    }
}
