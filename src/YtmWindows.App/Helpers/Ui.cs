using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using YtmWindows.Core;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Playback;
using YtmWindows.Core.Streams;

namespace YtmWindows.App.Helpers;

/// <summary>Funktionen für x:Bind (statt Konvertern).</summary>
public static class Ui
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIf(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIfNull(object? value) => value is null ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleIfSet(object? value) => value is null ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;

    /// <summary>
    /// Owner of a library playlist for the side bar: the library subtitle reads "Thimo • 457 songs", "YouTube Music"
    /// or "Made for Thimo • 100 songs"; only the part before " • " counts.
    /// </summary>
    public static string Owner(string? subtitle) => subtitle?.Split(" • ")[0].Trim() ?? "";

    public static Visibility OwnerVisibility(string? subtitle) => VisibleIf(Owner(subtitle));
    /// <summary>Unsichtbar, aber weiter klickbar (z. B. Daumen, der erst beim Überfahren erscheint).</summary>
    public static double Opacity(bool visible) => visible ? 1 : 0;

    /// <summary>
    /// Tab labels in upper case as on the web (6C.9). The localized text stays the automation name, so screen
    /// readers do not spell the capitals.
    /// </summary>
    public static void UpperCaseTabs(Panel tabs)
    {
        foreach (var tab in tabs.Children.OfType<RadioButton>())
        {
            if (tab.Content is not string text) continue;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tab, text);
            tab.Content = text.ToUpper(System.Globalization.CultureInfo.CurrentUICulture);
        }
    }

    /// <summary>Light fill of a hovered row (song rows in shelves draw their own hover).</summary>
    public static Brush HoverFill(bool hovered) => AppBrush(hovered ? "YtmFill10Brush" : "TransparentBrush");

    /// <summary>"›" after the title of an album or playlist in the quick picks.</summary>
    public static string CollectionMark(bool collection) => collection ? " \u203A" : "";

    public static Brush ChipBackground(bool selected) => AppBrush(selected ? "ChipSelectedBrush" : "ChipBrush");
    public static Brush ChipForeground(bool selected) =>
        AppBrush(selected ? "ChipSelectedTextBrush" : "TextFillColorPrimaryBrush");

    /// <summary>Erster Knopf einer Karte in Akzentfarbe, die übrigen schlicht.</summary>
    public static Style CardButtonStyle(bool primary) =>
        (Style)Application.Current.Resources[primary ? "PillPrimaryButtonStyle" : "PillButtonStyle"];

    public static Brush AppBrush(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>Künstlerbilder rund, Cover leicht abgerundet.</summary>
    public static CornerRadius CoverRadius(bool round, double size) =>
        new(round ? size / 2 : size >= 100 ? 8 : 4);

    /// <summary>Erstes Element vom Typ <typeparamref name="T"/> im visuellen Baum (z. B. ScrollViewer einer GridView).</summary>
    public static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    public static string Time(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    public static string Remaining(double position, double duration) =>
        duration > 0 ? "-" + Time(Math.Max(0, duration - position)) : "";

    public static string Duration(TimeSpan? d) => d is { } t ? Time(t.TotalSeconds) : "";

    public static string PlayGlyph(bool isPlaying) => isPlaying ? "\uF8AE" : "\uF5B0";

    public static string RepeatGlyph(RepeatMode mode) => mode == RepeatMode.One ? "\uE8ED" : "\uE8EE";

    public static string VolumeGlyph(double volume) => volume switch
    {
        <= 0 => "\uE74F",
        < 34 => "\uE993",
        < 67 => "\uE994",
        _ => "\uE995",
    };

    /// <summary>Icons that can be on (shuffle, repeat, like, queue): white when on, grey when off.</summary>
    public static Brush ActiveBrush(bool active) =>
        (Brush)Application.Current.Resources[active ? "YtmTextBrush" : "YtmTextSecondaryBrush"];

    /// <summary>Line of synced lyrics: white while it is sung, dimmed before and after.</summary>
    public static Brush LyricsBrush(bool current) => AppBrush(current ? "YtmTextBrush" : "YtmTextTertiaryBrush");

    // The filled thumbs only exist in Segoe Fluent Icons (Windows 11); Windows 10 keeps the outline in white
    private static readonly bool HasFilledThumbs = Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Thumbs up: filled when liked, outline otherwise.</summary>
    public static string LikeGlyph(bool active) => active && HasFilledThumbs ? "\uF3BF" : "\uE8E1";

    /// <summary>Thumbs down: filled when disliked, outline otherwise.</summary>
    public static string DislikeGlyph(bool active) => active && HasFilledThumbs ? "\uF3C0" : "\uE8E0";

    public static Brush RepeatBrush(RepeatMode mode) => ActiveBrush(mode != RepeatMode.Off);

    public static ImageSource? Image(string? url, int decodeSize)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        return new BitmapImage(uri) { DecodePixelWidth = decodeSize, DecodePixelType = DecodePixelType.Logical };
    }

    /// <summary>Verständliche Fehlermeldung; abgelaufene Anmeldung führt zurück zum Login.</summary>
    public static string ErrorText(Exception ex)
    {
        switch (ex)
        {
            case AuthExpiredException:
                App.MainWindow.DispatcherQueue.TryEnqueue(() =>
                    App.MainWindow.ShowLogin(Loc.Get("Error.SessionExpired")));
                return Loc.Get("Error.SessionExpired");
            case HttpRequestException:
                return Loc.Get("Error.NoConnection");
            case InnerTubeException or StreamResolveException:
                return ex.Message;
            default:
                Log.Error("Unexpected error", ex);
                return Loc.Get("Error.Unexpected", ex.Message);
        }
    }
}
