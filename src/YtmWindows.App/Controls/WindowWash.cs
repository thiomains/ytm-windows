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
/// Colour wash behind the whole window, for designs with <c>YtmWindowWash</c>: the tones of the left and the right half
/// of a cover, blended into each other and into the background further down. The <see cref="CoverBackdrop"/> of the
/// page on screen hands its cover over instead of drawing itself, so that the colour also lies behind the header and
/// the side bar. While the player page is open, the playing cover takes over.
/// </summary>
public sealed partial class WindowWash : Grid
{
    /// <summary>The wash of the shell on screen; null in designs without one.</summary>
    public static WindowWash? Current { get; private set; }

    private static readonly Dictionary<string, (Color Left, Color Right)> Cache = [];
    private static readonly TimeSpan PlayerFade = TimeSpan.FromMilliseconds(500);

    private readonly GradientStop _left, _right;
    private readonly Rectangle _shade;
    private Storyboard? _blend;
    private string? _pageUrl, _playerUrl;
    private Color _fallback;
    private bool _player;
    private int _request;

    public WindowWash()
    {
        IsHitTestVisible = false;
        if (!Designs.Get<bool>("YtmWindowWash"))
        {
            Current = null;
            Visibility = Visibility.Collapsed;
            _left = _right = new GradientStop();
            _shade = new Rectangle();
            return;
        }
        Current = this;
        var page = Designs.Get<Color>("YtmBackgroundColor");
        _fallback = Designs.Get<Color>("YtmHomeWashColor");
        _left = new GradientStop { Color = _fallback, Offset = 0.1 };
        _right = new GradientStop { Color = _fallback, Offset = 0.95 };
        Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0.35), GradientStops = { _left, _right } },
        });
        Children.Add(_shade = new Rectangle
        {
            Fill = new LinearGradientBrush
            {
                StartPoint = new(0.5, 0),
                EndPoint = new(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(40, page.R, page.G, page.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(165, page.R, page.G, page.B), Offset = 0.4 },
                    new GradientStop { Color = Color.FromArgb(255, page.R, page.G, page.B), Offset = 0.85 },
                },
            },
        });
        Unloaded += (_, _) => { if (Current == this) Current = null; };
    }

    /// <summary>The cover of the page on screen. It stays until the next page has one, so that settings and lists keep the mood.</summary>
    public void ShowPage(string? url, Color? fallback, TimeSpan fade)
    {
        if (string.IsNullOrEmpty(url) && fallback is null) return;
        _pageUrl = url;
        _fallback = fallback ?? _fallback;
        if (!_player) _ = UpdateAsync(url, fade);
    }

    /// <summary>The player page opens, closes or shows another song. Its colour reaches further down.</summary>
    public void ShowPlayer(bool open, string? url)
    {
        if (Current != this || open == _player && url == _playerUrl) return;
        if (open != _player) Fade.To(_shade, open ? 0.55 : 1);
        _player = open;
        _playerUrl = url;
        _ = UpdateAsync(open ? url : _pageUrl, PlayerFade);
    }

    private async Task UpdateAsync(string? url, TimeSpan fade)
    {
        var request = ++_request;
        var colors = (_fallback, _fallback);
        try { if (!string.IsNullOrEmpty(url)) colors = await ColorsAsync(url) ?? colors; }
        catch (Exception ex) { Log.Info($"Cover colours not available: {ex.Message}"); }
        if (request == _request) Blend(colors, fade);
    }

    private static async Task<(Color, Color)?> ColorsAsync(string url)
    {
        if (Cache.TryGetValue(url, out var cached)) return cached;
        if (await CoverPixels.LoadAsync(url) is not { } pixels) return null;
        var (left, right) = CoverTint.Halves(pixels, width: 16);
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
                Duration = fade,
                EnableDependentAnimation = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Storyboard.SetTarget(animation, stop);
            Storyboard.SetTargetProperty(animation, nameof(GradientStop.Color));
            _blend.Children.Add(animation);
        }
    }
}
