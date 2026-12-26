namespace YtmWindows.Core.Streams;

/// <summary>Why a song cannot be played, as far as the app can explain it to the user.</summary>
public enum StreamProblem
{
    Other,
    /// <summary>Neither Deno nor Node.js on this PC, so the sign-in is of no use for playback.</summary>
    NoJsRuntime,
    OldJsRuntime,
    /// <summary>YouTube wants fewer requests from this account or address.</summary>
    RateLimited,
    Private,
    Unavailable,
    TimedOut,
    /// <summary>yt-dlp unpacks itself into the temp folder for every run, which fails on a full disk.</summary>
    NoSpace,
}

/// <param name="problem">Only if it is known better than <paramref name="message"/> says it.</param>
/// <param name="details">Technical text for a bug report; the message if there is nothing more to say.</param>
public class StreamResolveException(string message, StreamProblem? problem = null, string? details = null) : Exception(message)
{
    public StreamProblem Problem { get; } = problem ?? Classify(message);
    public string Details { get; } = details ?? message;

    /// <summary>YouTube wants fewer requests from this account or address ("rate-limited", "not a bot").</summary>
    public bool IsRateLimit => Problem == StreamProblem.RateLimited;

    internal static StreamProblem Classify(string message)
    {
        bool Has(string text) => message.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("No space left on device") || Has("Failed to extract entry")) return StreamProblem.NoSpace;
        if (Has("rate-limit") || Has("rate limit") || Has("HTTP Error 429") || Has("not a bot")) return StreamProblem.RateLimited;
        if (Has("Private video")) return StreamProblem.Private;
        if (Has("Video unavailable") || Has("not available in your country")) return StreamProblem.Unavailable;
        return Has("timed out") ? StreamProblem.TimedOut : StreamProblem.Other;
    }

    /// <summary>One error for a song that no attempt could play.</summary>
    /// <param name="failures">In the order they were made. "Signed in" ones say more: without the sign-in every
    /// private song is just someone else's.</param>
    internal static StreamResolveException Combine(string videoId, JsRuntimeStatus runtime,
        IReadOnlyList<(string Attempt, bool SignedIn, StreamResolveException Error)> failures)
    {
        var wasSignedIn = failures.Any(f => f.SignedIn);
        var main = failures.LastOrDefault(f => f.SignedIn).Error ?? failures[^1].Error;
        StreamProblem? First(StreamProblem problem) => failures.Any(f => f.Error.Problem == problem) ? problem : null;

        var problem = First(StreamProblem.NoSpace) // then nothing else could be tried
            ?? First(StreamProblem.RateLimited)
            ?? (wasSignedIn ? runtime.State switch
            {
                JsRuntimeState.Missing => StreamProblem.NoJsRuntime,
                JsRuntimeState.Outdated => StreamProblem.OldJsRuntime,
                _ => null,
            } : (StreamProblem?)null)
            ?? First(StreamProblem.Private) // signed in, YouTube only calls such a song "unavailable"
            ?? main.Problem;

        var details = failures.Select(f => $"{f.Attempt}{(f.SignedIn ? ", signed in" : ", not signed in")}: {WithoutAdvice(f.Error.Message)}")
            .Prepend($"Song: {videoId}")
            .Append($"JavaScript runtime: {runtime}")
            .Append($"Free space for temporary files: {FreeTempSpace()}");
        return new StreamResolveException(main.Message, problem, string.Join('\n', details));
    }

    /// <summary>Without the path, which contains the name of the user.</summary>
    private static string FreeTempSpace()
    {
        try { return $"{new DriveInfo(Path.GetTempPath()).AvailableFreeSpace / 1024 / 1024} MB"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return "unknown"; }
    }

    /// <summary>yt-dlp explains its command line options at length, which are of no use here.</summary>
    private static string WithoutAdvice(string message)
    {
        var advice = message.IndexOf(" Use --", StringComparison.Ordinal);
        return advice < 0 ? message : message[..advice];
    }
}
