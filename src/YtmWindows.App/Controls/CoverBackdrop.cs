
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using YtmWindows.App.Helpers;
using YtmWindows.Core;

namespace YtmWindows.App.Controls;

/// <summary>
/// Colour wash at the top of a page, taken from a cover as on music.youtube.com (6D.1): the cover is decoded at 16×16,
/// <see cref="CoverTint"/> picks a dark tone of its main colour, and a gradient runs from it into the page background.
/// A new cover blends over from the colour on screen within <see cref="FadeTime"/>. Without a cover the
/// <see cref="Fallback"/> colour is used, if any.
/// </summary>
/// <remarks>
/// The colour is one solid fill with a fixed gradient of the page background on top, not a gradient of the colour itself:
/// a solid brush can blend from any colour to any other, also when the next cover comes in halfway.
/// In designs with a wash behind the whole window it stays invisible and hands its cover to <see cref="WindowWash"/>.
/// </remarks>
public sealed partial class CoverBackdrop : Grid
{
    private static readonly Dictionary<string, Color> Cache = [];

    private Color _page = Designs.Get<Color>("YtmBackgroundColor");
    private readonly SolidColorBrush _fill;
    private readonly LinearGradientBrush _shade;
    private Storyboard? _blend;
    private Color? _shown;
    private int _request;

    public CoverBackdrop()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        _fill = new SolidColorBrush(_page);
        _shade = Shade(_page);
        if (WindowWash.Current is not null)
        {
            Opacity = 0;
            Loaded += (_, _) => Update(); // also when the page comes back from the cache of the frame
            return;
        }
        Children.Add(new Rectangle { IsHitTestVisible = false, Fill = _fill });
        Children.Add(new Rectangle { IsHitTestVisible = false, Fill = _shade });
        Loaded += (_, _) => { LivePalette.Changed += OnColorsChanged; if (_page != Designs.Get<Color>("YtmBackgroundColor")) OnColorsChanged(TimeSpan.Zero); };
        Unloaded += (_, _) => LivePalette.Changed -= OnColorsChanged;
    }

    // The gradient ends in the page background, so it has to follow it
    private void OnColorsChanged(TimeSpan duration)
    {
        _page = Designs.Get<Color>("YtmBackgroundColor");
        var board = new Storyboard();
        foreach (var stop in _shade.GradientStops)
        {
            var from = stop.Color;
            stop.Color = Color.FromArgb(from.A, _page.R, _page.G, _page.B);
            if (duration > TimeSpan.Zero) board.Children.Add(LivePalette.Animation(stop, from, stop.Color, duration));
        }
        board.Begin();
        if (_shown is null) Show(null);
    }

    /// <summary>How long the wash takes to blend over to the colour of a new cover.</summary>
    public TimeSpan FadeTime { get; set; } = TimeSpan.FromMilliseconds(300);

    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(
        nameof(Url), typeof(string), typeof(CoverBackdrop), new PropertyMetadata(null, (d, _) => ((CoverBackdrop)d).Update()));

    /// <summary>Cover to take the colour from (any size; a small one loads fastest). http(s) or file URL.</summary>
    public string? Url
    {
        get => (string?)GetValue(UrlProperty);
        set => SetValue(UrlProperty, value);
    }

    public static readonly DependencyProperty FallbackProperty = DependencyProperty.Register(
        nameof(Fallback), typeof(Color?), typeof(CoverBackdrop), new PropertyMetadata(null, (d, _) => ((CoverBackdrop)d).Update()));

    /// <summary>Colour used while there is no cover or it cannot be read; null shows no wash.</summary>
    public Color? Fallback
    {
        get => (Color?)GetValue(FallbackProperty);
        set => SetValue(FallbackProperty, value);
    }

    private async void Update()
    {
        if (WindowWash.Current is { } window)
        {
            if (IsLoaded) window.ShowPage(Url, Fallback, FadeTime);
            return;
        }
        var request = ++_request;
        var url = Url;
        Color? color = Fallback;
        if (!string.IsNullOrEmpty(url))
        {
            try { color = await ColorAsync(url) ?? Fallback; }
            catch (Exception ex) { Log.Info($"Cover colour not available: {ex.Message}"); }
        }
        if (request != _request || color == _shown) return;
        Show(color);
    }

    private void Show(Color? color)
    {
        _shown = color;
        // Start from the colour on screen, which lies between two covers while a blend is still running
        var from = _fill.Color;
        _blend?.Stop();
        _fill.Color = from;
        var blend = new ColorAnimation
        {
            From = from,
            To = color ?? _page,
            Duration = Motion.IsOn ? FadeTime : TimeSpan.Zero,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(blend, _fill);
        Storyboard.SetTargetProperty(blend, nameof(SolidColorBrush.Color));
        _blend = new Storyboard();
        _blend.Children.Add(blend);
        _blend.Begin();
    }

    /// <summary>Page background over the fill: lets the colour through at the top, less than half in the middle, nothing at the bottom.</summary>
    private static LinearGradientBrush Shade(Color page)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0.5, 0), EndPoint = new(0.5, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(20, page.R, page.G, page.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(145, page.R, page.G, page.B), Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, page.R, page.G, page.B), Offset = 1 });
        return brush;
    }

    /// <summary>The wash colour for a cover, from the cache or by decoding it at 16×16.</summary>
    public static async Task<Color?> ColorAsync(string url)
    {
        if (Cache.TryGetValue(url, out var cached)) return cached;
        if (await CoverPixels.LoadAsync(url) is not { } pixels) return null;
        var (r, g, b) = CoverTint.FromPixels(pixels);
        var color = Color.FromArgb(255, r, g, b);
        Cache[url] = color;
        return color;
    }
}
