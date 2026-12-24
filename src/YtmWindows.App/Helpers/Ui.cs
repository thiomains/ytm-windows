using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using YtmWindows.Core;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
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
        if (!Designs.Get<bool>("YtmUpperCaseTabs")) return;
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
        round ? new(size / 2) : Designs.Get<CornerRadius>(size switch
        {
            >= 100 => "YtmCoverRadius",
            > 40 => "YtmCoverSmallRadius",
            _ => "YtmTinyRadius",
        });

    /// <summary>The mark of the app, where it has another size than in the header.</summary>
    public static CornerRadius MarkRadius(double size) => new(size * Designs.Get<double>("YtmMarkRoundness"));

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

    /// <summary>Everything of this type in the visual tree below <paramref name="root"/>.</summary>
    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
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

    /// <summary>Thumbs in rows and, <paramref name="onFill"/>, on the buttons of the player bar.</summary>
    public static Brush ThumbIcon(bool on, bool onFill) => onFill
        ? AppBrush(on ? "ThumbOnFillBrush" : "ToggleOffIconBrush")
        : AppBrush(on ? "ThumbOnBrush" : "YtmTextSecondaryBrush");

    /// <summary>Fill of a player bar button that can be on (repeat, shuffle, queue).</summary>
    public static Brush ToggleFill(bool on) => AppBrush(on ? "ToggleOnBrush" : "ToggleOffBrush");
    /// <summary>Fill of the thumbs in the player bar.</summary>
    public static Brush ThumbFill(bool on) => AppBrush(on ? "ToggleOnBrush" : "ThumbOffBrush");
    /// <summary>Icon on <see cref="ToggleFill"/> or <see cref="ThumbFill"/>.</summary>
    public static Brush ToggleIcon(bool on) => AppBrush(on ? "ToggleOnIconBrush" : "ToggleOffIconBrush");

    /// <summary>Cover of a playlist in the side bar.</summary>
    public static ImageSource? PlaylistCover(IReadOnlyList<Thumbnail>? thumbnails) => Image(Thumbnails.Best(thumbnails, 120), 48);

    /// <summary>Large cover of the player page, <paramref name="size"/> wide.</summary>
    public static ImageSource? LargeCover(IReadOnlyList<Thumbnail>? thumbnails, int size) => Image(Thumbnails.Best(thumbnails, size), size);

    /// <summary>
    /// Cover that fills a square of <paramref name="size"/>. Pictures of videos are wider than high and lose both sides there,
    /// so they are loaded wide enough for their height.
    /// </summary>
    public static ImageSource? SquareCover(IReadOnlyList<Thumbnail>? thumbnails, double size)
    {
        var shape = thumbnails is [.., { Height: > 0 } last] ? Math.Max(1, (double)last.Width / last.Height) : 1;
        var width = (int)Math.Ceiling(size * shape);
        if (Thumbnails.Best(thumbnails, 2 * width) is not { } url) return null;
        if (_songCover is { } known && known.Url == url && known.Width == width) return known.Picture;
        var picture = Image(url, width);
        _songCover = (url, width, picture);
        return picture;
    }

    private static (string Url, int Width, ImageSource? Picture)? _songCover;

    /// <summary>
    /// The small cover the player bar shows for this song: it is loaded already, so the player page has a picture from the first
    /// moment, and the large one fades in over it.
    /// </summary>
    public static ImageSource? SongCover(IReadOnlyList<Thumbnail>? thumbnails) =>
        _songCover is { } bar && Thumbnails.Best(thumbnails, 2 * bar.Width) == bar.Url ? bar.Picture : null;

    /// <summary>For the note symbol that should not flash between two songs with a cover.</summary>
    public static Visibility VisibleWithoutCover(IReadOnlyList<Thumbnail>? thumbnails) => Visible(thumbnails is not { Count: > 0 });

    // The filled thumbs only exist in Segoe Fluent Icons (Windows 11); Windows 10 keeps the outline in white
    private static readonly bool HasFilledThumbs = Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Thumbs up: filled when liked, outline otherwise.</summary>
    public static string LikeGlyph(bool active) => active && HasFilledThumbs ? "\uF3BF" : "\uE8E1";

    /// <summary>Thumbs down: filled when disliked, outline otherwise.</summary>
    public static string DislikeGlyph(bool active) => active && HasFilledThumbs ? "\uF3C0" : "\uE8E0";

    public static Brush RepeatIcon(RepeatMode mode) => ToggleIcon(mode != RepeatMode.Off);
    public static Brush RepeatFill(RepeatMode mode) => ToggleFill(mode != RepeatMode.Off);
    public static bool Repeats(RepeatMode mode) => mode != RepeatMode.Off;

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
            case StreamResolveException song:
                return ProblemText.For(song.Problem);
            case InnerTubeException:
                return ex.Message;
            default:
                Log.Error("Unexpected error", ex);
                return Loc.Get("Error.Unexpected", ex.Message);
        }
    }
}
