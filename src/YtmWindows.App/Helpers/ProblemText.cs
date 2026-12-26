using YtmWindows.Core.Streams;

namespace YtmWindows.App.Helpers;

/// <summary>A song that cannot be played, in words for the user.</summary>
/// <param name="Title">Empty if the message says it all.</param>
/// <param name="Details">Technical text behind "Details"; null if there is nothing more to say.</param>
public sealed record PlaybackError(string Title, string Message, string? Details, StreamProblem Problem)
{
    public PlaybackError(string message) : this("", message, null, StreamProblem.Other) { }

    /// <summary>The user can fix it, so the notice stays until it is closed.</summary>
    public bool NeedsJsRuntime => Problem is StreamProblem.NoJsRuntime or StreamProblem.OldJsRuntime;
}

public static class ProblemText
{
    public static string For(StreamProblem problem) => Loc.Get(problem switch
    {
        StreamProblem.NoJsRuntime => "Problem_NoJsRuntime",
        StreamProblem.OldJsRuntime => "Problem_OldJsRuntime",
        StreamProblem.RateLimited => "Problem_RateLimited",
        StreamProblem.Private => "Problem_Private",
        StreamProblem.Unavailable => "Problem_Unavailable",
        StreamProblem.TimedOut => "Problem_TimedOut",
        StreamProblem.NoSpace => "Problem_NoSpace",
        _ => "Problem_Other",
    });
}
