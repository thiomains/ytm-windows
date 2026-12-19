using System.Globalization;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Playback;

/// <summary>
/// Baut die Statistik-Aufrufe, mit denen music.youtube.com eine Wiedergabe meldet (wie yt-dlp --mark-watched,
/// ergänzt um Client-Angaben von WEB_REMIX): Start-Ping auf videostatsPlaybackUrl, danach Hörzeit auf
/// videostatsWatchtimeUrl. Beide teilen eine zufällige Wiedergabe-ID (cpn).
/// </summary>
public static class PlaybackStats
{
    private const string CpnAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_";

    /// <summary>Zufällige Wiedergabe-ID (16 Zeichen), wie der Web-Player sie je Wiedergabe erzeugt.</summary>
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

    /// <summary>Hörzeit von 0 bis <paramref name="playedSeconds"/>; null, wenn die Antwort keine URL hatte.</summary>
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
/// Zählt, wie lange ein Titel wirklich gelaufen ist (Spulen zählt nicht), und sagt einmal je Wiedergabe,
/// wann sie gemeldet werden soll. Ohne Timer und MediaPlayer, damit testbar.
/// </summary>
public sealed class ListenTracker
{
    /// <summary>Gemeldet wird nach so vielen Sekunden echter Wiedergabe (bei sehr kurzen Titeln nach der Hälfte).</summary>
    public const double ReportAfterSeconds = 10;

    private string? _videoId;
    private double _threshold = ReportAfterSeconds;
    private double _lastPosition;
    private bool _reported;

    public double PlayedSeconds { get; private set; }

    /// <summary>Neue Wiedergabe (neuer Titel oder Wiederholung von vorn).</summary>
    public void Begin(string videoId, double? durationSeconds = null)
    {
        _videoId = videoId;
        _threshold = durationSeconds is > 0 ? Math.Min(ReportAfterSeconds, durationSeconds.Value / 2) : ReportAfterSeconds;
        PlayedSeconds = 0;
        _lastPosition = double.NaN;
        _reported = false;
    }

    /// <summary>Im Takt des Positions-Timers aufrufen.</summary>
    /// <returns>Die videoId, sobald die Wiedergabe gemeldet werden soll (einmal je <see cref="Begin"/>), sonst null.</returns>
    public string? Tick(double positionSeconds, bool isPlaying)
    {
        var delta = positionSeconds - _lastPosition;
        _lastPosition = positionSeconds;
        if (_videoId is null || _reported) return null;
        // Nur kleine Schritte vorwärts sind gehörte Zeit; Sprünge (Spulen, Titelwechsel) zählen nicht
        if (isPlaying && delta is > 0 and < 2) PlayedSeconds += delta;
        if (PlayedSeconds < _threshold) return null;
        _reported = true;
        return _videoId;
    }
}
