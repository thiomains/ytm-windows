
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics.Imaging;
using Windows.UI;
using YtmWindows.Core;

namespace YtmWindows.App.Controls;

/// <summary>
/// Colour wash at the top of a page, taken from a cover as on music.youtube.com (6D.1): the cover is decoded at 16×16,
/// <see cref="CoverTint"/> picks a dark tone of its main colour, and a gradient runs from it into the page background.
/// A new cover fades in over 300 ms. Without a cover the <see cref="Fallback"/> colour is used, if any.
/// </summary>
public sealed partial class CoverBackdrop : Grid
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Dictionary<string, Color> Cache = [];

    private readonly Rectangle _back = new() { IsHitTestVisible = false };
    private readonly Rectangle _front = new() { IsHitTestVisible = false };
    private Color? _shown;
    private int _request;

    public CoverBackdrop()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        Children.Add(_back);
        Children.Add(_front);
    }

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
        _back.Fill = _front.Fill;
        _back.Opacity = _front.Opacity;
        _front.Fill = color is { } c ? Gradient(c) : null;
        _front.Opacity = 0;
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(300) };
        Storyboard.SetTarget(fade, _front);
        Storyboard.SetTargetProperty(fade, nameof(Opacity));
        var board = new Storyboard();
        board.Children.Add(fade);
        board.Begin();
    }

    /// <summary>The wash: the tone at the top, half strength in the middle, gone at the bottom.</summary>
    public static LinearGradientBrush Gradient(Color c)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0.5, 0), EndPoint = new(0.5, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(235, c.R, c.G, c.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(110, c.R, c.G, c.B), Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, c.R, c.G, c.B), Offset = 1 });
        return brush;
    }

    /// <summary>The wash colour for a cover, from the cache or by decoding it at 16×16.</summary>
    public static async Task<Color?> ColorAsync(string url)
    {
        if (Cache.TryGetValue(url, out var cached)) return cached;
        if (await PixelsAsync(url) is not { } pixels) return null;
        var (r, g, b) = CoverTint.FromPixels(pixels);
        return Cache[url] = Color.FromArgb(255, r, g, b);
    }

    /// <summary>The two strongest colours of a cover (<see cref="CoverTint.Lights"/>).</summary>
    public static async Task<(Color Main, Color Second)?> LightsAsync(string url)
    {
        if (await PixelsAsync(url) is not { } pixels) return null;
        var (a, b) = CoverTint.Lights(pixels);
        return (Color.FromArgb(255, a.R, a.G, a.B), Color.FromArgb(255, b.R, b.G, b.B));
    }

    /// <summary>The cover as 16×16 BGRA pixels.</summary>
    private static async Task<byte[]?> PixelsAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var bytes = uri.IsFile ? await File.ReadAllBytesAsync(uri.LocalPath) : await Http.GetByteArrayAsync(uri);
        using var stream = new MemoryStream(bytes).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = 16, ScaledHeight = 16, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return pixels.DetachPixelData();
    }
}
