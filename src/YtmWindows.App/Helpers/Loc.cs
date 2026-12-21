using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.Windows.Globalization;

namespace YtmWindows.App.Helpers;

/// <summary>
/// UI strings from <c>Strings/&lt;language&gt;/Resources.resw</c>. English (en-US) is the default; a missing key in another
/// language falls back to it. Text in XAML uses <c>x:Uid</c>, text built in code uses <see cref="Get"/>.
/// </summary>
public static class Loc
{
    /// <summary>Languages the app is translated into (BCP-47 tag, name in its own language).</summary>
    public static readonly (string Tag, string Name)[] Supported = [("en-US", "English"), ("de-DE", "Deutsch")];

    private static Lazy<ResourceLoader> Loader = new(() => new ResourceLoader());

    /// <summary>Applies the chosen language (null = Windows language, English if that is not translated). Call before any window exists.</summary>
    public static void Apply(string? tag)
    {
        var chosen = tag ?? ResolveSystem();
        Loader = new Lazy<ResourceLoader>(() => new ResourceLoader());
        try { ApplicationLanguages.PrimaryLanguageOverride = chosen; }
        catch (Exception ex) { YtmWindows.Core.Log.Error("UI language could not be set", ex); }
    }

    /// <summary>The first Windows display language the app has a translation for, else English.</summary>
    public static string ResolveSystem()
    {
        foreach (var lang in Windows.System.UserProfile.GlobalizationPreferences.Languages)
        {
            var match = Supported.FirstOrDefault(s => string.Equals(s.Tag, lang, StringComparison.OrdinalIgnoreCase)
                || s.Tag.StartsWith(lang.Split('-')[0] + "-", StringComparison.OrdinalIgnoreCase));
            if (match.Tag is not null) return match.Tag;
        }
        return "en-US";
    }

    /// <summary>Text for <paramref name="key"/> (dots as in the .resw, e.g. "Settings.Title"); the key itself if it is missing.</summary>
    public static string Get(string key)
    {
        try
        {
            var text = Loader.Value.GetString(key.Replace('.', '/'));
            return string.IsNullOrEmpty(text) ? key : text;
        }
        catch (Exception) { return key; }
    }

    /// <summary>Like <see cref="Get(string)"/> with <see cref="string.Format(string, object[])"/> arguments.</summary>
    public static string Get(string key, params object?[] args) => string.Format(Get(key), args);
}
