using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using YtmWindows.App.Helpers;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace YtmWindows.App.Controls;

/// <summary>
/// What <see cref="LyricsMark"/> shows during an instrumental part: a note, and behind it bars like those of a voice message. They
/// begin as dots and grow one after the other; the next line comes when all of them stand. How high they are is made up, the app
/// does not know the sound.
/// </summary>
/// <remarks>
/// Runs in the compositor, so it goes on evenly between two reports of the position and costs the UI thread nothing. A bar is an
/// area whose <see cref="RectangleClip"/> gets higher; stretching the area itself would spoil its round ends.
/// </remarks>
public sealed partial class LyricsBars : Canvas
{
    private const int Count = 15;
    private const float Turn = 2 * MathF.PI;

    /// <summary>Seconds after which the bars move in the same way again. All of them do whole swings in it.</summary>
    private const double Pace = 10;

    /// <summary>In that time. Nobody sees a difference to one for every frame of a fast screen, which costs more.</summary>
    private const int Steps = 600;

    /// <summary>Seconds in which the bars reach the place they should be at.</summary>
    private const double CatchUp = 0.3;

    private readonly Path _note = Note();
    private readonly List<(Border Area, RectangleClip Clip)> _bars = [];
    private readonly Visual _visual;
    private readonly Compositor _compositor;
    private readonly CompositionPropertySet _values; // Share: how much of the part is over; Time: what the bars swing with
    private bool _shown, _swings;

    public LyricsBars()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _visual = ElementCompositionPreview.GetElementVisual(this);
        _compositor = _visual.Compositor;
        _visual.Opacity = 0;
        _values = _compositor.CreatePropertySet();
        _values.InsertScalar("Share", 0);
        _values.InsertScalar("Time", 0);
        Children.Add(_note);
        for (var i = 0; i < Count; i++)
        {
            var area = new Border { Background = Ui.AppBrush("YtmOnPrimaryBrush") };
            var clip = _compositor.CreateRectangleClip();
            ElementCompositionPreview.GetElementVisual(area).Clip = clip;
            Children.Add(area);
            _bars.Add((area, clip));
        }
        Unloaded += (_, _) => Rest();
    }

    /// <param name="size">Of the text.</param>
    /// <param name="scale">Of the screen: all bars get equally wide only if they begin and end at whole pixels.</param>
    public void Fit(double size, double scale)
    {
        double Snap(double length) => Math.Max(1, Math.Round(length * scale)) / scale;

        _note.Height = Height = Math.Round(0.7 * size);
        _note.Width = Snap(Height * 12 / 18);
        // As far above the note as below it, so that both have the same middle
        var (bar, step, above) = (Snap(size / 7), Snap(size / 4), Snap(0.06 * size));
        var high = Height + 2 * above;
        var left = _note.Width + Snap(0.4 * size);
        Width = left + (Count - 1) * step + bar;
        for (var i = 0; i < Count; i++)
        {
            var (area, clip) = _bars[i];
            (area.Width, area.Height) = (bar, high);
            SetLeft(area, left + i * step);
            SetTop(area, -above);
            (clip.Left, clip.Right) = (0, (float)bar);
            clip.TopLeftRadius = clip.TopRightRadius = clip.BottomLeftRadius = clip.BottomRightRadius = new Vector2((float)bar / 2);

            // The heights of a wave that looks like speech, and swings of their own for each bar
            var most = 0.2 + 0.58 * (0.55 + 0.45 * Math.Pow(Math.Sin(i * 1.7 + 1), 2));
            var grown = FormattableString.Invariant($"(1 - Pow(1 - Clamp((v.Share * {Count} - {i + 0.35:0.00}) * 1.85, 0, 1), 3))");
            var swing = FormattableString.Invariant(
                $"(0.5 + 0.5 * Sin({8 + 2 * (i % 3)} * v.Time + {i * 2.1:0.0}) * Cos({4 + i % 4} * v.Time + {i * 1.3:0.0}))");
            var height = FormattableString.Invariant(
                $"Lerp({bar:0.000}, {0.2 * size:0.000} + {(most - 0.2) * size:0.000} * (0.35 + 0.65 * {swing}), {grown})");
            Run(clip, "Top", FormattableString.Invariant($"({high:0.000} - {height}) / 2"));
            Run(clip, "Bottom", FormattableString.Invariant($"({high:0.000} + {height}) / 2"));
            Run(ElementCompositionPreview.GetElementVisual(area), "Opacity", $"Lerp(0.4, 1, {grown})");
        }

        void Run(CompositionObject target, string property, string expression)
        {
            var way = _compositor.CreateExpressionAnimation(expression);
            way.SetReferenceParameter("v", _values);
            target.StartAnimation(property, way);
        }
    }

    /// <summary>Called again and again while the part plays; in between the bars go on by themselves.</summary>
    /// <param name="share">How much of it is over, from 0 to 1.</param>
    /// <param name="left">Seconds until the next line lights up.</param>
    public void Show(double share, double left, bool plays)
    {
        (share, left) = (Math.Clamp(share, 0, 1), Math.Max(0, left));
        var linear = _compositor.CreateLinearEasingFunction();
        var fill = _compositor.CreateScalarKeyFrameAnimation();
        if (!_shown) fill.InsertKeyFrame(0, (float)share); // the last time may have ended anywhere
        if (!Motion.IsOn) fill.InsertKeyFrame(1, (float)share);
        else if (!plays || left <= CatchUp) fill.InsertKeyFrame(1, plays ? 1 : (float)share, linear);
        else
        {
            var soon = CatchUp / left;
            fill.InsertKeyFrame((float)soon, (float)(share + (1 - share) * soon), linear);
            fill.InsertKeyFrame(1, 1, linear);
        }
        fill.Duration = Time(plays ? left : CatchUp);
        _values.StartAnimation("Share", fill);
        Swing(plays && Motion.IsOn);
        if (_shown) return;
        _shown = true;
        // The shape is on its way and shows nothing but the last line at first
        Fade(1, 0.2, 0.05);
    }

    /// <summary>The next line begins: gone before the shape could cut the bars off.</summary>
    public void Rest()
    {
        Swing(false);
        if (!_shown) return;
        _shown = false;
        Fade(0, 0.12, 0);
    }

    private void Fade(float opacity, double duration, double delay)
    {
        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, opacity, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.6f), new Vector2(0.4f, 1)));
        fade.Duration = Time(duration);
        fade.DelayTime = TimeSpan.FromSeconds(Motion.IsOn ? delay : 0);
        _visual.StartAnimation("Opacity", fade);
    }

    /// <summary>The bars swing on from wherever they are, and run out when the song is paused.</summary>
    private void Swing(bool on)
    {
        if (on == _swings) return;
        _swings = on;
        var run = _compositor.CreateScalarKeyFrameAnimation();
        if (on)
        {
            run.InsertExpressionKeyFrame(0, "this.StartingValue");
            run.InsertExpressionKeyFrame(1, FormattableString.Invariant($"this.StartingValue + {Turn}"), _compositor.CreateStepEasingFunction(Steps));
            run.Duration = TimeSpan.FromSeconds(Pace);
            run.IterationBehavior = AnimationIterationBehavior.Forever;
        }
        else
        {
            // Half as far as they would have come in this time, and evenly slower: begins as fast as they were
            const double over = 0.5;
            run.InsertExpressionKeyFrame(1, FormattableString.Invariant($"this.StartingValue + {over / Pace * Turn / 2}"),
                _compositor.CreateCubicBezierEasingFunction(new Vector2(1 / 3f, 2 / 3f), new Vector2(2 / 3f, 1)));
            run.Duration = Time(over);
        }
        _values.StartAnimation("Time", run);
    }

    /// <summary>One millisecond is the shortest there is; also used for everything if Windows animations are off.</summary>
    private static TimeSpan Time(double seconds) => TimeSpan.FromSeconds(Motion.IsOn ? Math.Max(0.001, seconds) : 0.001);

    /// <summary>A note as heavy as the text; those of the symbol fonts are too thin for it.</summary>
    private static Path Note()
    {
        var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
        shape.Children.Add(new EllipseGeometry { Center = new Point(4, 14), RadiusX = 4, RadiusY = 4 });
        shape.Children.Add(new RectangleGeometry { Rect = new Rect(5, 0, 3, 14) });
        shape.Children.Add(new RectangleGeometry { Rect = new Rect(5, 0, 7, 4) });
        return new Path { Data = shape, Fill = Ui.AppBrush("YtmOnPrimaryBrush"), Stretch = Stretch.Uniform };
    }
}
