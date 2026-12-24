using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using YtmWindows.App.Helpers;
using YtmWindows.Core;

namespace YtmWindows.App.Controls;

/// <summary>
/// Colour behind the whole window, for designs with <c>YtmWindowWash</c>. An album or playlist tints everything, side bar
/// and header included, in the tones of the left and the right half of its cover; the <see cref="CoverBackdrop"/> of the
/// page hands the cover over instead of drawing itself. Other pages are plain. While the player page is open, the
/// blurred cover of the playing song (<see cref="CoverBlur"/>) lies over that.
/// </summary>
public sealed partial class WindowWash : Grid
{
    /// <summary>The wash of the shell on screen; null in designs without one.</summary>
    public static WindowWash? Current { get; private set; }

    private const int SoftSize = 96;
    private static readonly Dictionary<string, (Color Left, Color Right)> Cache = [];
    private static readonly TimeSpan ClearFade = TimeSpan.FromMilliseconds(300);

    private readonly GradientStop _left, _right;
    private readonly Grid _cover = new() { Opacity = 0 };
    private readonly Color _plain = Designs.Get<Color>("YtmHomeWashColor");
    private Storyboard? _blend;
    private string? _coverUrl;
    private int _request, _coverRequest;
    private bool _pageTinted, _playerOpen;

    /// <summary>A colour is behind the window; symbols in the colour of the app would not stand out from every cover.</summary>
    public event Action<bool>? Tinted;

    public WindowWash()
    {
        IsHitTestVisible = false;
        _left = new GradientStop { Color = _plain, Offset = 0 };
        _right = new GradientStop { Color = _plain, Offset = 1 };
        if (!Designs.Get<bool>("YtmWindowWash"))
        {
            Current = null;
            Visibility = Visibility.Collapsed;
            return;
        }
        Current = this;
        Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0.5), GradientStops = { _left, _right } },
        });
        // Slowly darker towards the bottom, but never back to grey
        var page = Designs.Get<Color>("YtmBackgroundColor");
        Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush
            {
                StartPoint = new(0.5, 0),
                EndPoint = new(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(50, page.R, page.G, page.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(125, page.R, page.G, page.B), Offset = 1 },
                },
            },
        });
        Children.Add(_cover);
        Unloaded += (_, _) => { if (Current == this) Current = null; };
    }

    /// <summary>The cover of the page on screen. Without one yet the window keeps its colours.</summary>
    public void ShowPage(string? url, Color? fallback, TimeSpan fade)
    {
        if (string.IsNullOrEmpty(url) && fallback is null) return;
        _ = TintAsync(url, fallback ?? _plain, fade);
    }

    /// <summary>A page without a cover of its own: no colour.</summary>
    public void Clear() => _ = TintAsync(null, _plain, ClearFade);

    /// <summary>The player page opens, closes or shows another song.</summary>
    public void ShowPlayer(bool open, string? url)
    {
        if (Current != this) return;
        Fade.To(_cover, open ? 1 : 0);
        _playerOpen = open;
        Tinted?.Invoke(_playerOpen || _pageTinted);
        if (open && url != _coverUrl) _ = ShowCoverAsync(url);
    }

    private async Task ShowCoverAsync(string? url)
    {
        _coverUrl = url;
        var request = ++_coverRequest;
        try
        {
            if (string.IsNullOrEmpty(url) || await CoverPixels.LoadAsync(url) is not { } pixels) return;
            var soft = await Task.Run(() => CoverBlur.Soften(pixels, CoverPixels.Size, SoftSize));
            if (request != _coverRequest) return;
            var bitmap = new WriteableBitmap(SoftSize, SoftSize);
            using (var target = bitmap.PixelBuffer.AsStream()) target.Write(soft);
            // The new one fades in over the last one
            while (_cover.Children.Count > 1) _cover.Children.RemoveAt(0);
            var image = new Image { Source = bitmap, Stretch = Stretch.Fill, Opacity = 0 };
            _cover.Children.Add(image);
            Fade.To(image, 1, TimeSpan.FromMilliseconds(600));
        }
        catch (Exception ex)
        {
            _coverUrl = null;
            Log.Info($"Cover not available for the player page: {ex.Message}");
        }
    }

    private async Task TintAsync(string? url, Color fallback, TimeSpan fade)
    {
        var request = ++_request;
        var colors = (fallback, fallback);
        try { if (!string.IsNullOrEmpty(url)) colors = await ColorsAsync(url) ?? colors; }
        catch (Exception ex) { Log.Info($"Cover colours not available: {ex.Message}"); }
        if (request != _request) return;
        Blend(colors, fade);
        _pageTinted = colors != (_plain, _plain);
        Tinted?.Invoke(_playerOpen || _pageTinted);
    }

    private static async Task<(Color, Color)?> ColorsAsync(string url)
    {
        if (Cache.TryGetValue(url, out var cached)) return cached;
        if (await CoverPixels.LoadAsync(url) is not { } pixels) return null;
        var (left, right) = CoverTint.Halves(pixels, CoverPixels.Size);
        return Cache[url] = (Color.FromArgb(255, left.R, left.G, left.B), Color.FromArgb(255, right.R, right.G, right.B));
    }

    // From the colours on screen, also when a blend is still running
    private void Blend((Color Left, Color Right) to, TimeSpan fade)
    {
        var (left, right) = (_left.Color, _right.Color);
        _blend?.Stop();
        _blend = new Storyboard();
        Add(_left, left, to.Left);
        Add(_right, right, to.Right);
        _blend.Begin();

        void Add(GradientStop stop, Color from, Color target)
        {
            var animation = new ColorAnimation
            {
                From = from,
                To = target,
                Duration = Motion.IsOn ? fade : TimeSpan.Zero,
                EnableDependentAnimation = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Storyboard.SetTarget(animation, stop);
            Storyboard.SetTargetProperty(animation, nameof(GradientStop.Color));
            _blend.Children.Add(animation);
        }
    }
}
