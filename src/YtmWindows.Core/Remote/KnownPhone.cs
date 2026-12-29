namespace YtmWindows.Core.Remote;

/// <summary>A phone the user has decided about.</summary>
/// <param name="Id">The YouTube Music app on the phone names itself with it. It says nothing about the account.</param>
/// <param name="Name">As the phone called itself at that time; may be empty.</param>
public sealed record KnownPhone(string Id, string Name, bool IsAllowed);

/// <summary>A phone that is connected right now.</summary>
public readonly record struct ConnectedPhone(string Id, string Name);

public enum PhoneAccess
{
    /// <summary>Nobody has decided yet: it waits, and the app asks.</summary>
    Unknown,
    Allowed,
    /// <summary>It is ignored, and the app does not ask again.</summary>
    Blocked,
}
