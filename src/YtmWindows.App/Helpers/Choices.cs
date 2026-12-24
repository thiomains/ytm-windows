using YtmWindows.Core.Settings;

namespace YtmWindows.App.Helpers;

/// <summary>
/// What both the settings and the first start offer. Methods instead of fields, because the names change with the
/// language of the app.
/// </summary>
public static class Choices
{
    public static (AppDesign Value, string Name, string Hint)[] Designs() =>
    [
        (AppDesign.YouTube, Loc.Get("Design_YouTube"), Loc.Get("Design_YouTubeHint")),
        (AppDesign.Apple, Loc.Get("Design_Apple"), Loc.Get("Design_AppleHint")),
        (AppDesign.Islands, Loc.Get("Design_Islands"), Loc.Get("Design_IslandsHint")),
    ];

    public static (AudioQuality Value, string Name, string Hint)[] Qualities() =>
    [
        (AudioQuality.High, Loc.Get("Quality.High"), Loc.Get("Quality.HighHint")),
        (AudioQuality.Normal, Loc.Get("Quality.Normal"), Loc.Get("Quality.NormalHint")),
        (AudioQuality.Low, Loc.Get("Quality.Low"), Loc.Get("Quality.LowHint")),
    ];

    /// <summary>Without a tag: the language of Windows.</summary>
    public static (string? Tag, string Name)[] UiLanguages() =>
        [(null, Loc.Get("Settings_FollowWindows")), .. Loc.Supported.Select(s => ((string?)s.Tag, s.Name))];
}
