using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// The shape around the line being sung in <see cref="LyricsView"/>, in the accent colour like a selected button. It lies over the
/// lines, holds all of them once more in the colour that goes with the accent and shows only a rounded part of that: so the
/// text changes its colour exactly at the edge while the shape travels to the next line. During an instrumental part it is a
/// small pill around a note, and stays still: a shape that keeps moving looks as if something was loading.
/// </summary>
/// <remarks>
/// The way from line to line runs in the compositor. Only the corners cannot be animated there: the UI thread sets them while the
/// shape changes its height.
/// </remarks>
public sealed partial class LyricsMark : Grid
{
    private readonly LyricsPanel _lines = new();
    private readonly Grid _layer = new();
    private readonly RectangleClip _clip;
    private readonly ValueMove _left, _top, _right, _bottom;

    private double _radius;
    private float _round = -1;
    private bool _follows;

    public LyricsMark()
    {
        IsHitTestVisible = false;
        _layer.Children.Add(_lines);
        Children.Add(_layer);

        var visual = ElementCompositionPreview.GetElementVisual(_layer);
        _clip = visual.Compositor.CreateRectangleClip();
        visual.Clip = _clip;
        (_left, _top) = (new(_clip, nameof(_clip.Left)), new(_clip, nameof(_clip.Top)));
        (_right, _bottom) = (new(_clip, nameof(_clip.Right)), new(_clip, nameof(_clip.Bottom)));
        Unloaded += (_, _) => Stop();
    }

    public LyricsPanel Lines => _lines;

    public Brush? Fill
    {
        get => _layer.Background;
        set => _layer.Background = value;
    }

    /// <param name="radius">Its corners, at most: half the height of a single row, which then is fully round.</param>
    public void Fit(double radius)
    {
        _radius = radius;
        Round();
    }

    /// <summary>Where the shape is, for animations that depend on it.</summary>
    public CompositionObject Shape => _clip;

    /// <summary>Fades in with the lines when the lyrics have just come.</summary>
    public void Appear(TimeSpan duration, TimeSpan delay, CompositionEasingFunction ease)
    {
        var visual = ElementCompositionPreview.GetElementVisual(_layer);
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, ease);
        fade.Duration = duration;
        fade.DelayTime = delay;
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Goes to a line.</summary>
    /// <param name="hurry">Above 1 for lines that follow quickly.</param>
    public void Go(double left, double center, double width, double height, bool glides, double hurry = 1)
    {
        var (top, bottom, right) = (center - height / 2, center + height / 2, left + width);
        if (glides && Motion.IsOn)
        {
            hurry *= hurry;
            // Google's springs for large things (ExpressiveMotionTokens, SpringSlowSpatial: 200) with a little less swing. The
            // edge in front runs ahead, so the shape stretches on its way
            _left.Go(left, new(0, 0, 220 * hurry, 0.86));
            _top.Go(top, new(0, 0, 200 * hurry, 0.86));
            _bottom.Go(bottom, new(0, 0, 300 * hurry, 0.82));
            // The swing at the end of a long way would make the small pill narrower than it is high
            _right.Go(right, new(0, 0, 220 * hurry, width < 2 * _radius ? 0.95 : 0.76));
        }
        else
        {
            _left.Set(left);
            _top.Set(top);
            _bottom.Set(bottom);
            _right.Set(right);
        }
        Round();
        if (_follows || !_top.IsMoving && !_bottom.IsMoving) return;
        _follows = true;
        CompositionTarget.Rendering += OnRendering;
    }

    /// <summary>For closing the app and while the lyrics are out of sight.</summary>
    public void Stop()
    {
        if (!_follows) return;
        _follows = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        Round();
        if (!_top.IsMoving && !_bottom.IsMoving) Stop();
    }

    /// <summary>Corners larger than half the height would leave the shape with a point at both sides.</summary>
    private void Round()
    {
        var round = (float)Math.Clamp((_bottom.Value - _top.Value) / 2, 0, _radius);
        if (round == _round) return;
        _round = round;
        _clip.TopLeftRadius = _clip.TopRightRadius = _clip.BottomLeftRadius = _clip.BottomRightRadius = new Vector2(round);
    }
}
