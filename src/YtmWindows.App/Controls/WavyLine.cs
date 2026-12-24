using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using YtmWindows.App.Services;

namespace YtmWindows.App.Controls;

/// <summary>
/// The played part of the progress line, as wide as the space it gets; asks for no width itself. It is the wave of Material 3
/// Expressive: measures, easing and the flat ends are those of Google's <c>LinearWavyProgressIndicator</c>. The slower pace,
/// and that it lies down when the song is paused, come from the media player of Android (<c>SquigglyProgress</c>), because
/// the other one is made for loading.
/// </summary>
/// <remarks>
/// The wave is a line longer than the space, which the compositor pushes along behind a window, so the UI thread has nothing to
/// do while it runs. The window would cut its ends off straight; the round ends are two dots that ride up and down with it.
/// Only lying down and getting up again, half a second each, builds the line anew for every frame.
/// </remarks>
public sealed partial class WavyLine : Panel
{
    private const double Amplitude = 3, Length = 40, Step = 2, Thickness = 4, Cap = Thickness / 2;

    /// <summary>Seconds until the wave has moved by its own length, towards the start.</summary>
    private const double Pace = 2.5;

    /// <summary>In that time. Each is less than half a pixel, so it looks the same as one for every frame of a fast screen, which
    /// costs about twice as much.</summary>
    private const int Steps = 100;

    /// <summary>Share of the song in which there is a wave.</summary>
    private const double From = 0.1, To = 0.95;

    private static readonly KeySpline Rise = new() { ControlPoint1 = new(0.2, 0), ControlPoint2 = new(0, 1) };
    private static readonly KeySpline Fall = new() { ControlPoint1 = new(0.3, 0), ControlPoint2 = new(0.8, 0.15) };

    private static readonly UISettings System = new();

    /// <summary>How high the wave is: from 0, flat, to 1.</summary>
    public static readonly DependencyProperty SwingProperty = DependencyProperty.Register(
        nameof(Swing), typeof(double), typeof(WavyLine), new PropertyMetadata(0.0, (d, _) => ((WavyLine)d).Draw()));

    public double Swing
    {
        get => (double)GetValue(SwingProperty);
        set => SetValue(SwingProperty, value);
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(WavyLine), new PropertyMetadata(0.0, (d, _) => ((WavyLine)d).Update()));

    /// <summary>Position of the slider, and its <see cref="Maximum"/>.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(WavyLine), new PropertyMetadata(0.0, (d, _) => ((WavyLine)d).Update()));

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>Space left free on the right, for the handle.</summary>
    public double Gap { get; set; }

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly Polyline _line = new() { StrokeThickness = Thickness, StrokeLineJoin = PenLineJoin.Round };
    private readonly Canvas _window = new() { Clip = new RectangleGeometry() };
    private readonly Ellipse _start = Dot(), _end = Dot();
    private readonly CompositionPropertySet _values;
    private readonly DoubleAnimationUsingKeyFrames _swing = new() { EnableDependentAnimation = true };
    private readonly DiscreteDoubleKeyFrame _from = new() { KeyTime = TimeSpan.Zero };
    private readonly SplineDoubleKeyFrame _to = new() { KeyTime = TimeSpan.FromSeconds(0.5) };
    private readonly Storyboard _board = new();
    private bool _plays, _wave, _runs;
    private double _drawnLength, _drawnSwing;

    public WavyLine()
    {
        _window.Children.Add(_line);
        Children.Add(_window);
        Children.Add(_start);
        Children.Add(_end);

        var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        _values = compositor.CreatePropertySet();
        _values.InsertScalar("Phase", 0); // how far the wave has run
        _values.InsertScalar("Height", 0);
        _values.InsertScalar("End", 0); // middle of the right dot
        Move(_line, "Vector3(-v.Phase, 0, 0)");
        Move(_start, "Vector3(0, v.Height * Sin((v.Phase + cap) * turn), 0)");
        Move(_end, "Vector3(v.End - cap, v.Height * Sin((v.Phase + v.End) * turn), 0)");

        _swing.KeyFrames.Add(_from);
        _swing.KeyFrames.Add(_to);
        Storyboard.SetTarget(_swing, this);
        Storyboard.SetTargetProperty(_swing, nameof(Swing));
        _board.Children.Add(_swing);
        _board.Completed += (_, _) => { if (!_wave) Stop(); };
        Loaded += (_, _) =>
        {
            _playback.PropertyChanged += OnPlaybackChanged;
            _plays = _playback.IsPlaying || _playback.IsBusy;
            _wave = Waves;
            Rest();
        };
        Unloaded += (_, _) =>
        {
            _playback.PropertyChanged -= OnPlaybackChanged;
            _board.Stop();
            Stop();
        };

        void Move(UIElement part, string way)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(part, true);
            var expression = compositor.CreateExpressionAnimation(way);
            expression.SetReferenceParameter("v", _values);
            expression.SetScalarParameter("cap", (float)Cap);
            expression.SetScalarParameter("turn", (float)(2 * Math.PI / Length));
            ElementCompositionPreview.GetElementVisual(part).StartAnimation("Translation", expression);
        }
    }

    private static Ellipse Dot() => new() { Width = Thickness, Height = Thickness };

    public Brush Stroke
    {
        get => _line.Stroke;
        set => _line.Stroke = _start.Fill = _end.Fill = value;
    }

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PlaybackService.IsPlaying) or nameof(PlaybackService.IsBusy))) return;
        _plays = _playback.IsPlaying || (_playback.IsBusy && _plays); // loading is no pause
        Update();
    }

    private bool Waves => _plays && Maximum > 0 && Value / Maximum is > From and < To;

    private void Update()
    {
        if (!IsLoaded || Waves == _wave) return;
        _wave = !_wave;
        if (!System.AnimationsEnabled)
        {
            Rest();
            return;
        }
        var now = Swing;
        _board.Stop();
        Swing = _from.Value = now;
        _to.Value = _wave ? 1 : 0;
        _to.KeySpline = _wave ? Rise : Fall;
        // The player also stops for a moment when it jumps or changes the song
        _swing.BeginTime = TimeSpan.FromSeconds(_wave ? 0 : 0.2);
        _board.Begin();
        if (_wave) Run();
    }

    /// <summary>High or flat at once.</summary>
    private void Rest()
    {
        _board.Stop();
        Swing = _wave ? 1 : 0;
        if (_wave && System.AnimationsEnabled) Run();
        else Stop();
    }

    private void Run()
    {
        if (_runs) return;
        _runs = true;
        var compositor = _values.Compositor;
        var run = compositor.CreateScalarKeyFrameAnimation();
        run.InsertKeyFrame(0, 0);
        run.InsertKeyFrame(1, (float)Length, compositor.CreateStepEasingFunction(Steps));
        run.Duration = TimeSpan.FromSeconds(Pace);
        run.IterationBehavior = AnimationIterationBehavior.Forever;
        _values.StartAnimation("Phase", run);
    }

    private void Stop()
    {
        if (!_runs) return;
        _runs = false;
        _values.StopAnimation("Phase");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(availableSize);
        return new Size(0, 2 * Amplitude + Thickness);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (width, top) = (Math.Max(0, finalSize.Width - Gap), (finalSize.Height - Thickness) / 2);
        _window.Arrange(new Rect(0, finalSize.Height / 2, width, 0));
        _start.Arrange(new Rect(0, top, Thickness, Thickness));
        _end.Arrange(new Rect(0, top, Thickness, Thickness));
        // Right after the start of a song there is no room yet for a line with two round ends
        _window.Opacity = _start.Opacity = _end.Opacity = width < Thickness ? 0 : 1;
        _window.Clip.Rect = new Rect(Cap, -Amplitude - Thickness, Math.Max(0, width - Thickness), 2 * (Amplitude + Thickness));
        _values.InsertScalar("End", (float)(width - Cap));
        Draw();
        return finalSize;
    }

    /// <summary>The line in whole waves: as many as the space takes, and one more to run in from the right.</summary>
    private void Draw()
    {
        var (length, swing) = ((Math.Ceiling((_window.Clip.Rect.Width + Cap) / Length) + 1) * Length, Swing);
        if (length == _drawnLength && swing == _drawnSwing) return;
        (_drawnLength, _drawnSwing) = (length, swing);
        var points = new PointCollection();
        for (double x = 0; x <= length; x += Step) points.Add(new Point(x, swing * Amplitude * Math.Sin(x / Length * 2 * Math.PI)));
        _line.Points = points;
        _values.InsertScalar("Height", (float)(swing * Amplitude));
    }
}
