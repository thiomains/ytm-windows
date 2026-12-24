using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using YtmWindows.App.Helpers;
using YtmWindows.Core;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace YtmWindows.App.Controls;

/// <summary>
/// The shape around the line being sung in <see cref="LyricsView"/>, in the accent colour like a selected button. It lies over the
/// lines, holds all of them once more in the colour that goes with the accent and shows only a rounded part of that: so the
/// text changes its colour exactly at the edge while the shape travels to the next line. During an instrumental part it is
/// the loading indicator of Material 3 Expressive (<see cref="LoadingShapes"/>).
/// </summary>
/// <remarks>
/// The way from line to line runs in the compositor. The indicator has no other way than a new outline for every step, made on
/// the UI thread, but only while such a part plays.
/// </remarks>
public sealed partial class LyricsMark : Grid
{
    private const int Points = 240;
    /// <summary>Fast screens would double the work, and nobody sees it.</summary>
    private const double ShortestStep = 1 / 75.0;

    private readonly LyricsPanel _lines = new();
    private readonly Grid _layer = new();
    private readonly RectangleClip _clip;
    private readonly ValueMove _top, _bottom, _right;

    private readonly PathFigure _edge = new() { IsClosed = true };
    private readonly PolyLineSegment _outline = new();
    private readonly TranslateTransform _place = new();
    private readonly Path _indicator;

    private Brush? _fill;
    private double _left, _radius, _size;
    private bool _isBreak, _plays, _draws;
    private Spring _share = new(0, 0, 900, 1); // from the shape of a line, 0, to the indicator, 1
    private double _shareTime, _shareOver, _time;
    private TimeSpan? _last;

    public LyricsMark()
    {
        IsHitTestVisible = false;
        _edge.Segments.Add(_outline);
        var geometry = new PathGeometry();
        geometry.Figures.Add(_edge);
        _indicator = new Path { Data = geometry, RenderTransform = _place, Visibility = Visibility.Collapsed };
        var canvas = new Canvas();
        canvas.Children.Add(_indicator);
        Children.Add(canvas);
        _layer.Children.Add(_lines);
        Children.Add(_layer);

        var visual = ElementCompositionPreview.GetElementVisual(_layer);
        _clip = visual.Compositor.CreateRectangleClip();
        visual.Clip = _clip;
        (_top, _bottom, _right) = (new(_clip, nameof(_clip.Top)), new(_clip, nameof(_clip.Bottom)), new(_clip, nameof(_clip.Right)));
        Loaded += (_, _) => { if (_isBreak) Draw(true); };
        Unloaded += (_, _) => Stop();
    }

    public LyricsPanel Lines => _lines;

    public Brush? Fill
    {
        get => _fill;
        set => _layer.Background = _indicator.Fill = _fill = value;
    }

    /// <summary>The indicator only turns while the song plays.</summary>
    public bool Plays
    {
        get => _plays;
        set
        {
            if (_plays == value) return;
            _plays = value;
            if (value && _isBreak) Draw(true);
        }
    }

    /// <param name="left">Left edge of the shape.</param>
    /// <param name="radius">Its corners. They cannot be animated, so it is half the height of a single row, which then is fully round.</param>
    /// <param name="size">Length of the square the indicator fits in.</param>
    public void Fit(double left, double radius, double size)
    {
        (_left, _radius, _size) = (left, radius, size);
        _clip.Left = (float)left;
        _clip.TopLeftRadius = _clip.TopRightRadius = _clip.BottomLeftRadius = _clip.BottomRightRadius = new Vector2((float)radius);
    }

    /// <summary>Transparent towards the upper and lower edge of the view, like the lines.</summary>
    /// <param name="edge">The fade as an expression with <c>view</c>, <c>clip</c> and <c>top</c>, where this element begins in the view.</param>
    public void Fade(string edge, CompositionPropertySet view, double top)
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        var fade = visual.Compositor.CreateExpressionAnimation(edge);
        fade.SetReferenceParameter("view", view);
        fade.SetReferenceParameter("clip", _clip);
        fade.SetScalarParameter("top", (float)top);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Fades in with the lines when the lyrics have just come.</summary>
    public void Appear(TimeSpan duration, TimeSpan delay, CompositionEasingFunction ease)
    {
        foreach (var part in Children)
        {
            var visual = ElementCompositionPreview.GetElementVisual(part);
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0);
            fade.InsertKeyFrame(1, 1, ease);
            fade.Duration = duration;
            fade.DelayTime = delay;
            fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            visual.StartAnimation("Opacity", fade);
        }
    }

    /// <summary>Goes to a line, or becomes the indicator in the middle of an instrumental part.</summary>
    /// <param name="hurry">Above 1 for lines that follow quickly.</param>
    public void Go(double center, double width, double height, bool isBreak, bool glides, double hurry = 1)
    {
        if (isBreak) (width, height) = (_size, _size);
        var (top, bottom, right) = (center - height / 2, center + height / 2, _left + width);
        glides &= Motion.IsOn;
        var changes = isBreak != _isBreak;
        _isBreak = isBreak;
        if (glides)
        {
            hurry *= hurry;
            // Google's springs for large things (ExpressiveMotionTokens, SpringSlowSpatial: 200) with a little less swing. The
            // edge in front runs ahead, so the shape stretches on its way
            _top.Go(top, new(0, 0, 200 * hurry, 0.86));
            _bottom.Go(bottom, new(0, 0, 300 * hurry, 0.82));
            // The indicator first becomes round again and opens then
            _right.Go(right, new(0, 0, 220 * hurry, 0.76), wait: changes && !isBreak ? 0.07 : 0);
        }
        else
        {
            _top.Set(top);
            _bottom.Set(bottom);
            _right.Set(right);
        }
        if (!changes && !(isBreak && !glides)) return;

        var share = _share.At(Math.Max(0, _shareTime));
        if (isBreak && share < 0.01) _time = 0;
        _share = glides ? new(share, isBreak ? 1 : 0, isBreak ? 200 : 900, 1) : new(isBreak ? 1 : 0, isBreak ? 1 : 0, 900, 1);
        _shareTime = glides && isBreak ? -0.13 : 0;
        _shareOver = _share.Duration(0.002);
        Draw(true);
    }

    /// <summary>For closing the app and while the lyrics are out of sight.</summary>
    public void Stop() => Draw(false);

    private void Draw(bool on)
    {
        if (on) Step();
        if (on == _draws) return;
        _draws = on;
        _last = null;
        if (on) CompositionTarget.Rendering += OnRendering;
        else CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var passed = (now - (_last ?? now)).TotalSeconds;
        if (_last is not null && passed < ShortestStep) return;
        _last = now;
        _shareTime += passed;
        if (_isBreak && _plays && Motion.IsOn) _time += passed;
        Step();
        var moves = _shareTime < _shareOver || _top.IsMoving || _bottom.IsMoving || _right.IsMoving;
        if (!moves && !(_isBreak && _plays && Motion.IsOn)) Draw(false);
    }

    private void Step()
    {
        var share = Math.Clamp(_share.At(Math.Max(0, _shareTime)), 0, 1);
        // Around a line the compositor alone does the work
        var draws = _isBreak || _shareTime < _shareOver && share > 0.002;
        _indicator.Visibility = Ui.Visible(draws);
        _layer.Background = draws ? null : _fill;
        if (!draws) return;
        var (top, bottom, right) = (_top.Value, _bottom.Value, _right.Value);
        (_place.X, _place.Y) = ((_left + right) / 2, (top + bottom) / 2);
        share = share * share * (3 - 2 * share);
        var points = new PointCollection();
        foreach (var (x, y) in LoadingShapes.Outline(_time, share, _size, right - _left, bottom - top, _radius, Points)) points.Add(new Point(x, y));
        _edge.StartPoint = points[0];
        _outline.Points = points;
    }
}
