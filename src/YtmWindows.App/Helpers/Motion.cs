using System.Diagnostics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;
using YtmWindows.Core;
using YtmWindows.Core.Demo;

namespace YtmWindows.App.Helpers;

/// <summary>
/// How things move that change their place. The character comes from the design (<c>YtmMoveStiffness</c>,
/// <c>YtmMoveDamping</c>, see <see cref="Spring"/>), the setting "Animation effects" of Windows turns all of it off.
/// </summary>
public static class Motion
{
    private static readonly UISettings System = new();

    public static bool IsOn => !DemoMode.IsStill && System.AnimationsEnabled;

    /// <param name="swings">Large things must not swing beyond their end: a gap would open at the edge of the window.</param>
    public static Spring Way(double from, double to, bool swings = true) =>
        new(from, to, Designs.Get<double>("YtmMoveStiffness"), swings ? Designs.Get<double>("YtmMoveDamping") : 1);

    /// <summary>
    /// Small things that answer a click: SpringFastSpatial of Material 3 Expressive (ExpressiveMotionTokens), as for the shape of a
    /// toggle button.
    /// </summary>
    public static Spring Quick(double from, double to) => new(from, to, 800, 0.6);

    /// <summary>Lets something that appears come from a few pixels away, without a new layout.</summary>
    public static void Arrive(UIElement element, double x = 0, double y = 0)
    {
        if (!IsOn || x == 0 && y == 0) return;
        if (element.RenderTransform is not TranslateTransform move) element.RenderTransform = move = new TranslateTransform();
        if (x != 0) Start(move, nameof(move.X), x, 0);
        if (y != 0) Start(move, nameof(move.Y), y, 0);
    }

    /// <summary>The way of a spring as key frames of the compositor, with their place in the time from 0 to 1.</summary>
    /// <param name="rest">So close to the end nobody sees that it still moves.</param>
    /// <returns>Seconds until it rests.</returns>
    public static double Frames(Spring way, double rest, Action<float, float> add)
    {
        const double step = 1 / 60.0;
        var over = Math.Max(step, way.Duration(rest));
        for (var time = 0.0; time < over - step / 2; time += step) add((float)(time / over), (float)way.At(time));
        add(1, (float)way.To);
        return over;
    }

    /// <summary>Where a movement of <see cref="Start"/> is at the moment; 0 when nothing moves.</summary>
    public static double Offset(Transform? target, string property) =>
        target?.GetValue(MovesProperty) is Dictionary<string, SlideMove> moves && moves.TryGetValue(property, out var move) ? move.Offset : 0;

    private static readonly DependencyProperty MovesProperty = DependencyProperty.RegisterAttached(
        "Moves", typeof(object), typeof(Motion), new PropertyMetadata(null));

    /// <summary>
    /// Starts anew from <paramref name="from"/>. A movement of the same property that still runs ends: two at a time would take
    /// the value away from each other.
    /// </summary>
    public static void Start(Transform target, string property, double from, double to, double rest = 0.4, Func<double, double, Spring>? spring = null)
    {
        if (target.GetValue(MovesProperty) is not Dictionary<string, SlideMove> moves) target.SetValue(MovesProperty, moves = []);
        if (moves.TryGetValue(property, out var running)) running.Set(to);
        (moves[property] = new SlideMove(target, property, spring: spring)).Go(from, to, rest: rest);
    }
}

/// <summary>
/// Moves a measure of the layout: calls back with the next value before every frame, and nothing runs while it stands still.
/// Only for things that have to be laid out anew on the way, like the width of the side bar; what only changes its place
/// is moved by a <see cref="SlideMove"/>, which costs nothing.
/// </summary>
/// <param name="spring">The spring for a way; that of the design if there is none.</param>
public sealed class LayoutMove(double value, Action<double> step, Action? done = null, Func<double, double, Spring>? spring = null)
{
    private const double Rest = 0.002;
    // A frame that comes late (a page is being built) must not make the movement jump
    private const double LongestFrame = 1 / 30.0;

    private Spring _way;
    private double _time, _over;
    private TimeSpan? _last;

    public double Value { get; private set; } = value;
    public double Target { get; private set; } = value;
    public bool IsMoving { get; private set; }

    /// <summary>Goes to <paramref name="to"/>, from wherever it is at the moment.</summary>
    public void Go(double to)
    {
        if (to == Target) return;
        if (!Motion.IsOn)
        {
            Set(to);
            return;
        }
        _way = IsMoving ? _way.Turn(_time, to) : (spring ?? Way)(Value, to);
        Target = to;
        _time = 0;
        _over = _way.Duration(Rest);
        _last = null;
        if (IsMoving) return;
        IsMoving = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private static Spring Way(double from, double to) => Motion.Way(from, to);

    /// <summary>Is there at once.</summary>
    public void Set(double to)
    {
        Stop();
        Target = Value = to;
        step(to);
        done?.Invoke();
    }

    /// <summary>Stands still wherever it is, for closing the app.</summary>
    public void Stop()
    {
        if (!IsMoving) return;
        IsMoving = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        _time += Math.Clamp((now - (_last ?? now)).TotalSeconds, 0, LongestFrame);
        _last = now;
        if (_time >= _over)
        {
            Set(Target);
            return;
        }
        Value = _way.At(_time);
        step(Value);
    }
}

/// <summary>Moves something without a new layout, in the compositor: a property of a transform.</summary>
public sealed class SlideMove(Transform target, string property, bool swings = true, Func<double, double, Spring>? spring = null)
{
    private const double Step = 1 / 60.0;

    private readonly Stopwatch _clock = new();
    private Spring _way;
    private Storyboard? _board;

    /// <summary>What is left of the way.</summary>
    public double Offset => _board is null ? 0 : _way.At(_clock.Elapsed.TotalSeconds) - _way.To;

    /// <param name="rest">So close to the end nobody sees that it still moves; in the unit of the property.</param>
    public void Go(double from, double to, Action? done = null, double rest = 0.4)
    {
        if (!Motion.IsOn)
        {
            Set(to);
            done?.Invoke();
            return;
        }
        // On the way already: keeps its place and speed
        _way = _board is null ? spring?.Invoke(from, to) ?? Motion.Way(from, to, swings) : _way.Turn(_clock.Elapsed.TotalSeconds, to);
        _board?.Stop();
        SetValue(to); // the value that stays when the animation is over

        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        var over = _way.Duration(rest);
        for (var time = 0.0; time < over; time += Step)
            frames.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(time), Value = _way.At(time) });
        frames.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(over), Value = to });
        Storyboard.SetTarget(frames, target);
        Storyboard.SetTargetProperty(frames, property);
        var board = _board = new Storyboard();
        board.Children.Add(frames);
        board.Completed += (_, _) =>
        {
            if (board != _board) return;
            _board = null;
            done?.Invoke();
        };
        _clock.Restart();
        board.Begin();
    }

    public void Set(double value)
    {
        _board?.Stop();
        _board = null;
        SetValue(value);
    }

    private void SetValue(double value)
    {
        switch (target, property)
        {
            case (TranslateTransform move, nameof(TranslateTransform.X)): move.X = value; break;
            case (TranslateTransform move, nameof(TranslateTransform.Y)): move.Y = value; break;
            case (CompositeTransform move, nameof(CompositeTransform.TranslateX)): move.TranslateX = value; break;
            case (CompositeTransform move, nameof(CompositeTransform.TranslateY)): move.TranslateY = value; break;
            case (CompositeTransform move, nameof(CompositeTransform.ScaleX)): move.ScaleX = value; break;
            case (CompositeTransform move, nameof(CompositeTransform.ScaleY)): move.ScaleY = value; break;
            case (ScaleTransform scale, nameof(ScaleTransform.ScaleX)): scale.ScaleX = value; break;
            case (ScaleTransform scale, nameof(ScaleTransform.ScaleY)): scale.ScaleY = value; break;
            default: throw new NotSupportedException(property);
        }
    }
}

/// <summary>
/// Moves a number of the compositor, such as the edge of a clip. The layout knows nothing about it; what has to go along on the UI
/// thread reads <see cref="Value"/>.
/// </summary>
public sealed class ValueMove(CompositionObject target, string property)
{
    private readonly Stopwatch _clock = new();
    private Spring _way;
    private double _over;

    public double Target { get; private set; }
    public bool IsMoving => _clock.IsRunning && _clock.Elapsed.TotalSeconds < _over;
    public double Value => IsMoving ? _way.At(Time) : Target;

    private double Time => _clock.Elapsed.TotalSeconds;

    /// <param name="spring">Its stiffness and damping count; it starts wherever the number is, with the speed it has there.</param>
    public void Go(double to, Spring spring)
    {
        if (to == Target) return;
        if (!Motion.IsOn)
        {
            Set(to);
            return;
        }
        var (from, speed) = (Value, IsMoving ? _way.SpeedAt(Time) : 0);
        _way = spring with { From = from, To = to, Speed = speed };
        Target = to;
        var frames = target.Compositor.CreateScalarKeyFrameAnimation();
        var over = Motion.Frames(_way, 0.2, (time, value) => frames.InsertKeyFrame(time, value, target.Compositor.CreateLinearEasingFunction()));
        frames.Duration = TimeSpan.FromSeconds(over);
        _over = over;
        _clock.Restart();
        target.StartAnimation(property, frames);
    }

    public void Set(double to)
    {
        Target = to;
        _clock.Reset();
        // Shorter than any frame: a plain value would have to wait for an animation that still runs
        var jump = target.Compositor.CreateScalarKeyFrameAnimation();
        jump.InsertKeyFrame(1, (float)to);
        jump.Duration = TimeSpan.FromMilliseconds(1);
        target.StartAnimation(property, jump);
    }
}
