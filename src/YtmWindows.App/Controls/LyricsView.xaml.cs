using System.ComponentModel;
using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core;
using YtmWindows.Core.Models;
using YtmWindows.Core.Settings;
using VirtualKey = Windows.System.VirtualKey;

namespace YtmWindows.App.Controls;

/// <summary>
/// Lyrics of the current song. Synced ones follow it: the line being sung is white and rests at a fixed height, a marker
/// beside it, in the colours of the player's progress line, fills up until the next one. The other lines are dimmed.
/// A click on a line jumps there.
/// Everything that moves is a composition animation, so it stays smooth while the UI thread is busy.
/// Loads only while <see cref="IsActive"/> is set.
/// </summary>
public sealed partial class LyricsView : UserControl
{
    /// <summary>Height of the current line in the view, as a share from the top.</summary>
    private const double Anchor = 0.36;
    /// <summary>Seconds a line lights up early, so that it is fully there when it is sung.</summary>
    private const double Lead = 0.2;
    private const float MarkerWidth = 3, MarkerLeft = 18;
    /// <summary>Milliseconds the view is left alone after the user has scrolled.</summary>
    private const int BrowseTime = 4000;
    private static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(650);
    private static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan FillFade = TimeSpan.FromMilliseconds(200);

    private sealed class Line(LyricsLine source, Button button, FrameworkElement content, PlayingBars? bars)
    {
        public double Start => source.Start.TotalSeconds;
        public Button Button => button;
        public FrameworkElement Content => content;
        /// <summary>Bouncing bars of an instrumental part, shown while it is the current "line".</summary>
        public PlayingBars? Bars => bars;
        public Visual Visual { get; } = ElementCompositionPreview.GetElementVisual(content);
        /// <summary>Middle of the line in the scrolled content.</summary>
        public float Center;
        public float Opacity = -1; // last target
        public bool Hovered;
        public float MarkerHeight => Math.Max(20, content.ActualSize.Y - 6);
    }

    /// <summary>One of the bars that make up the marker.</summary>
    private sealed record Bar(ShapeVisual Visual, CompositionRoundedRectangleGeometry Shape);

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly TrackPages _pages = App.Services.GetRequiredService<TrackPages>();
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly bool _motion = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    private bool _active;
    private string? _shownFor; // video ID of the lyrics on show or loading
    private bool _shownSynced; // setting they were loaded with
    private bool _lengthMissing; // the song came without its length, which finding synced lyrics needs
    private int _request;

    private Lyrics? _synced; // time-stamped lyrics on show, null for plain text
    private List<Line> _lines = [];
    private int _current = -1;
    private bool _measureQueued, _measured;
    private bool _entered; // the lines have appeared; before, everything jumps into place
    private bool _marked; // the marker is at the current line
    private bool _refill; // the marker has just come to a line, so its filling starts anew
    private float _filled; // share of the marker that is filled
    private bool _jumping, _seeking; // by a click on a line; in any other way, which hides the marker
    private bool _browsing, _pressed;
    private long _followAfter; // TickCount64 until which the user's own scrolling is left alone
    private bool _scrollPending;
    private TimeSpan _glide = Glide;
    private readonly DispatcherQueueTimer _nextLine; // fires exactly when the next line starts
    private readonly DispatcherQueueTimer _seekRest; // brings the marker back after seeking
    private readonly DispatcherQueueTimer _ringDelay;

    private readonly Compositor _compositor = CompositionTarget.GetCompositorForCurrentThread();
    private readonly CompositionEasingFunction _ease, _linear;
    private readonly ContainerVisual _marker;
    private readonly Bar _track;
    private Bar _fill, _oldFill; // the filling of the line before fades out while the new one starts

    public LyricsView()
    {
        InitializeComponent();
        _ease = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0), new Vector2(0.1f, 1));
        _linear = _compositor.CreateLinearEasingFunction();

        _marker = _compositor.CreateContainerVisual();
        _marker.Opacity = 0;
        _track = AddBar("YtmFill20Color");
        _oldFill = AddBar("YtmRedColor");
        _fill = AddBar("YtmRedColor");
        ElementCompositionPreview.SetElementChildVisual(MarkerHost, _marker);

        _nextLine = DispatcherQueue.CreateTimer();
        _nextLine.IsRepeating = false;
        _nextLine.Tick += (_, _) => Follow();
        _seekRest = DispatcherQueue.CreateTimer();
        _seekRest.IsRepeating = false;
        _seekRest.Interval = TimeSpan.FromMilliseconds(450);
        _seekRest.Tick += (_, _) => EndSeeking();
        // Most answers are there before anyone could tell that a ring was turning
        _ringDelay = DispatcherQueue.CreateTimer();
        _ringDelay.IsRepeating = false;
        _ringDelay.Interval = TimeSpan.FromMilliseconds(350);
        _ringDelay.Tick += (_, _) => Ring.IsActive = true;

        Loaded += (_, _) =>
        {
            _playback.PropertyChanged += OnPlaybackChanged;
            _playback.Seeking += OnSeeking;
            _settings.Changed += OnSettingsChanged;
        };
        Unloaded += (_, _) =>
        {
            _playback.PropertyChanged -= OnPlaybackChanged;
            _playback.Seeking -= OnSeeking;
            _settings.Changed -= OnSettingsChanged;
        };
        Scroller.SizeChanged += (_, _) => FitToView();
        Lines.SizeChanged += (_, _) => QueueMeasure();
        WatchScrolling();
    }

    /// <summary>The view is on screen: load what the current song needs and follow it.</summary>
    public bool IsActive
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            Visibility = Ui.Visible(value);
            if (!value)
            {
                _nextLine.Stop();
                _seekRest.Stop();
                return;
            }
            Fade.In(this);
            _browsing = _pressed = _entered = _seeking = false;
            HideMarker();
            Refresh();
            QueueMeasure();
        }
    }

    /// <summary>For closing the app, see <see cref="Views.ShellPage.StopTimers"/>. Lyrics that still arrive are dropped.</summary>
    public void StopTimers()
    {
        _active = false;
        _request++;
        _nextLine.Stop();
        _seekRest.Stop();
        _ringDelay.Stop();
    }

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_active) return;
        switch (e.PropertyName)
        {
            case nameof(PlaybackService.Current):
                DispatcherQueue.TryEnqueue(Refresh); // length and position still belong to the previous song here
                break;
            case nameof(PlaybackService.PositionSeconds) or nameof(PlaybackService.IsPlaying):
                Follow();
                break;
            case nameof(PlaybackService.DurationSeconds) when _playback.DurationSeconds > 0 && _lengthMissing && _synced is null:
                // The player knows the length now: look for synced lyrics once more
                _shownFor = null;
                Refresh();
                break;
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        if (settings.SyncedLyrics != _shownSynced) Refresh();
    }

    // ---------- Loading ----------

    private void Refresh()
    {
        if (_active) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var videoId = _playback.Current?.VideoId;
        var synced = _settings.Current.SyncedLyrics;
        if (videoId == _shownFor && synced == _shownSynced && videoId is not null) return;
        _shownFor = videoId;
        _shownSynced = synced;
        _lengthMissing = false;
        var request = ++_request;
        Show(null);
        if (videoId is null)
        {
            ShowMessage(Loc.Get("Queue_NothingPlaying"));
            return;
        }
        Message.Visibility = Visibility.Collapsed;
        _ringDelay.Start();
        Lyrics? lyrics = null;
        string? error = null;
        var track = _playback.Current!;
        if (track.Duration is null && _playback.DurationSeconds > 0)
            track = track with { Duration = TimeSpan.FromSeconds(_playback.DurationSeconds) };
        _lengthMissing = synced && track.Duration is null;
        try { lyrics = await _pages.GetLyricsAsync(track, synced); }
        catch (Exception ex)
        {
            Log.Error($"Could not load lyrics for {videoId}", ex);
            error = Loc.Get("Queue_LyricsFailed", Ui.ErrorText(ex));
        }
        if (request != _request) return; // another song is playing by now
        StopRing();
        if (error is not null)
        {
            _shownFor = null; // try again the next time the view is shown
            ShowMessage(error);
        }
        else if (lyrics is null) ShowMessage(Loc.Get("Queue_NoLyrics"));
        else Show(lyrics);
    }

    private void StopRing()
    {
        _ringDelay.Stop();
        Ring.IsActive = false;
    }

    private void ShowMessage(string text)
    {
        StopRing();
        Message.Text = text;
        Message.Visibility = Visibility.Visible;
    }

    private void Show(Lyrics? lyrics)
    {
        _nextLine.Stop();
        _synced = lyrics?.Lines is null ? null : lyrics;
        _current = -1;
        _browsing = _pressed = _measured = _entered = false;
        _lines = _synced?.Lines!.Select(Create).ToList() ?? [];
        Lines.Children.Clear();
        foreach (var line in _lines) Lines.Children.Add(line.Button);
        Lines.Visibility = Ui.Visible(_synced is not null);
        PlainText.Text = _synced is null ? lyrics?.Text ?? "" : "";
        PlainText.Visibility = Ui.Visible(_synced is null);
        // The song scrolls synced lyrics; wheel, touch, keys and clicks on lines work without a bar
        Scroller.VerticalScrollBarVisibility = _synced is not null ? ScrollingScrollBarVisibility.Hidden : ScrollingScrollBarVisibility.Auto;
        Source.Text = _synced is not null ? Loc.Get("Queue_LyricsFromLrcLib") : lyrics?.Source ?? "";
        HideMarker();
        Scroller.ScrollTo(0, 0, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
        FitToView();
        if (_synced is null && lyrics is not null) Fade.In(PlainText);
    }

    private Line Create(LyricsLine source)
    {
        PlayingBars? bars = null;
        FrameworkElement content;
        if (source.Text.Length > 0)
        {
            content = new TextBlock
            {
                Text = source.Text,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = Ui.AppBrush("YtmTextBrush"),
            };
        }
        else
        {
            var pause = new Grid { Height = 24, MinWidth = 24, HorizontalAlignment = HorizontalAlignment.Left };
            pause.Children.Add(new TextBlock { Text = "\u266A", FontSize = 20, LineHeight = 24, Foreground = Ui.AppBrush("YtmTextBrush") });
            pause.Children.Add(bars = new PlayingBars { Height = 20, HorizontalAlignment = HorizontalAlignment.Left });
            content = pause;
        }
        var button = new Button { Style = (Style)Resources["LyricsLineStyle"], Content = content };
        AutomationProperties.SetName(button, source.Text.Length > 0 ? source.Text : Loc.Get("Lyrics_Instrumental"));
        ElementCompositionPreview.SetIsTranslationEnabled(content, true);
        var line = new Line(source, button, content, bars);
        line.Visual.Opacity = 0; // until it has a place
        void SetHovered(bool hovered)
        {
            line.Hovered = hovered;
            Dim(line, Hover);
        }
        button.Click += (_, _) => Jump(line);
        button.PointerEntered += (_, _) => SetHovered(true);
        button.PointerExited += (_, _) => SetHovered(false);
        button.PointerCanceled += (_, _) => SetHovered(false);
        return line;
    }

    // ---------- Layout ----------

    /// <summary>Text size from the width; space above and below, so that the first and the last line reach the anchor too.</summary>
    private void FitToView()
    {
        double width = Scroller.ActualWidth, height = Scroller.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var size = Math.Round(Math.Clamp(width * 0.05, 20, 30));
        foreach (var line in _lines)
            if (line.Content is TextBlock text) (text.FontSize, text.LineHeight) = (size, Math.Round(size * 1.3));
        if (_synced is not null)
        {
            Lines.Margin = new Thickness(0, Math.Max(0, height * Anchor - size), 0, 0);
            Source.Margin = new Thickness(32, 28, 24, Math.Max(28, height * (1 - Anchor) - 80));
            QueueMeasure();
            return;
        }
        Lines.Margin = default;
        Source.Margin = new Thickness(20, 20, 20, 24);
    }

    // Positions are only known after the layout
    private void QueueMeasure()
    {
        if (_measureQueued || _synced is null) return;
        _measureQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, Measure);
    }

    private void Measure()
    {
        _measureQueued = false;
        if (!_active || _synced is null || Lines.ActualHeight <= 0 || Scroller.ExpressionAnimationSources is not { } view) return;
        foreach (var line in _lines)
        {
            line.Center = Lines.ActualOffset.Y + line.Button.ActualOffset.Y + line.Button.ActualSize.Y / 2;
            // Transparent towards the upper and lower edge, worked out on the GPU while scrolling
            var edge = _compositor.CreateExpressionAnimation(
                "Clamp((y - view.Position.Y) / 70, 0, 1) * Clamp((view.Viewport.Y - y + view.Position.Y) / 100, 0, 1)");
            edge.SetScalarParameter("y", line.Center);
            edge.SetReferenceParameter("view", view);
            ElementCompositionPreview.GetElementVisual(line.Button).StartAnimation("Opacity", edge);
        }
        _measured = _scrollPending = true;
        _glide = TimeSpan.Zero; // another size: everything moves along at once
        if (_marked) PlaceMarker(TimeSpan.Zero);
        Follow();
    }

    // ---------- Following the song ----------

    /// <summary>Marks the line that is sung now, keeps it at the anchor and sets the alarm for the next one.</summary>
    private void Follow()
    {
        if (!_active || !_measured || _synced is null) return;
        // While the next song loads, the player still reports the position in the previous one
        var position = _playback.IsResolving ? 0 : _playback.LivePosition;
        var index = _synced.LineAt(TimeSpan.FromSeconds(position + Lead));
        var end = index + 1 < _lines.Count ? _lines[index + 1].Start : Math.Max(_playback.DurationSeconds, position);

        if (_browsing && !_pressed && Environment.TickCount64 >= _followAfter)
        {
            _browsing = false;
            _scrollPending = true;
            foreach (var line in _lines) Dim(line, Glide);
        }
        var entering = !_entered;
        if (index != _current || entering)
        {
            _entered = true;
            // Quick lines get quick moves, otherwise the view would lag behind
            var room = index < 0 ? Glide.TotalSeconds : (end - _lines[index].Start) * 0.8;
            _glide = entering ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Clamp(room, 0.2, Glide.TotalSeconds));
            if (_current >= 0) ShowBars(_lines[_current], false);
            if (index >= 0) ShowBars(_lines[index], true);
            _current = index;
            _scrollPending = true;
            if (entering) Enter();
            else foreach (var line in _lines) Dim(line, _glide);
            MoveMarker();
        }
        else if (!_marked) MoveMarker(); // seeking is over
        ShowProgress(position, end);

        if (_scrollPending && !_browsing)
        {
            _scrollPending = false;
            var target = _lines[Math.Max(0, _current)].Center - Scroller.ViewportHeight * Anchor;
            Scroller.ScrollTo(0, Math.Clamp(target, 0, Scroller.ScrollableHeight), new ScrollingScrollOptions(
                _motion && _glide > TimeSpan.Zero ? ScrollingAnimationMode.Enabled : ScrollingAnimationMode.Disabled));
        }
        if (_glide == TimeSpan.Zero) _glide = Glide;

        // The player reports its position four times a second; the next line should not wait for that
        _nextLine.Stop();
        var wait = end - Lead - position;
        if (!_playback.IsPlaying || index + 1 >= _lines.Count || wait > 0.4) return;
        _nextLine.Interval = TimeSpan.FromSeconds(Math.Max(0.01, wait + 0.005));
        _nextLine.Start();
    }

    private static void ShowBars(Line line, bool show)
    {
        if (line.Bars is null) return;
        line.Bars.IsActive = show;
        ((Grid)line.Content).Children[0].Visibility = Ui.Visible(!show);
    }

    /// <summary>The lines around the current one appear one after the other when the lyrics have just come in.</summary>
    private void Enter()
    {
        var first = Math.Max(0, _current) - 3;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            line.Opacity = -1;
            var place = i - first;
            if (!_motion || place is < 0 or > 14)
            {
                Dim(line, TimeSpan.Zero);
                continue;
            }
            var delay = TimeSpan.FromMilliseconds(35 * place);
            line.Visual.StopAnimation("Opacity");
            line.Visual.Opacity = 0;
            Dim(line, TimeSpan.FromMilliseconds(500), delay);
            var rise = _compositor.CreateVector3KeyFrameAnimation();
            rise.InsertKeyFrame(0, new Vector3(0, 18, 0));
            rise.InsertKeyFrame(1, Vector3.Zero, _ease);
            rise.Duration = Glide;
            rise.DelayTime = delay;
            rise.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            line.Visual.StartAnimation("Translation", rise);
        }
    }

    /// <summary>Opacity of a line: white while it is sung, dimmed otherwise; brighter while the user looks around.</summary>
    private void Dim(Line line, TimeSpan duration, TimeSpan delay = default)
    {
        if (!_measured) return;
        var distance = _lines.IndexOf(line) - _current;
        var opacity = distance == 0 ? 1f : line.Hovered ? 0.85f : _browsing ? 0.65f : distance < 0 ? 0.4f : 0.5f;
        if (opacity != line.Opacity) Set(line.Visual, "Opacity", line.Opacity = opacity, duration, delay);
    }

    private void Jump(Line line)
    {
        _browsing = _pressed = false;
        _scrollPending = true;
        foreach (var other in _lines) Dim(other, Glide);
        _jumping = true; // the marker glides along
        _playback.Seek(line.Start);
        _jumping = false;
        Follow();
    }

    private void WatchScrolling()
    {
        // The view's own scrolling starts gently and ends softly instead of the short default
        Scroller.ScrollAnimationStarting += (_, e) =>
        {
            var animation = _compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(1, new Vector3(e.EndPosition, 0), _ease);
            animation.Duration = _glide > TimeSpan.Zero ? _glide : Glide;
            e.Animation = animation;
        };
        // Wheel and touch show up as states; the scroll bar and keys do not
        Scroller.StateChanged += (_, _) =>
        {
            if (Scroller.State is ScrollingInteractionState.Interaction or ScrollingInteractionState.Inertia) Browse();
        };
        var released = new PointerEventHandler((_, _) =>
        {
            _pressed = false;
            if (_browsing) Browse(); // not after a click on a line: that has just ended the browsing
        });
        Scroller.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { _pressed = true; Browse(); }), handledEventsToo: true);
        Scroller.AddHandler(PointerReleasedEvent, released, handledEventsToo: true);
        Scroller.AddHandler(PointerCaptureLostEvent, released, handledEventsToo: true);
        Scroller.AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Home or VirtualKey.End) Browse();
        }), handledEventsToo: true);
    }

    /// <summary>The reader looks elsewhere: leave the view alone for a while and light up all lines.</summary>
    private void Browse()
    {
        if (!_measured || _synced is null) return;
        _followAfter = Environment.TickCount64 + BrowseTime;
        if (_browsing) return;
        _browsing = true;
        foreach (var line in _lines) Dim(line, Hover);
    }

    // ---------- Marker ----------

    private Bar AddBar(string color)
    {
        var bar = new Bar(_compositor.CreateShapeVisual(), _compositor.CreateRoundedRectangleGeometry());
        bar.Shape.CornerRadius = new Vector2(MarkerWidth / 2);
        var shape = _compositor.CreateSpriteShape(bar.Shape);
        shape.FillBrush = _compositor.CreateColorBrush((Color)Application.Current.Resources[color]);
        bar.Visual.Shapes.Add(shape);
        bar.Visual.Size = new Vector2(MarkerWidth, 600);
        _marker.Children.InsertAtTop(bar.Visual);
        return bar;
    }

    /// <summary>
    /// The marker glides to the current line, as fast as the text scrolls. What it was filled with fades out on the way
    /// while it starts to fill up anew.
    /// </summary>
    private void MoveMarker()
    {
        if (_current < 0 || _seeking)
        {
            if (_marked) Set(_marker, "Opacity", 0f, Hover);
            _marked = false;
            return;
        }
        _refill = true;
        if (_marked)
        {
            (_fill, _oldFill) = (_oldFill, _fill);
            Set(_fill.Visual, "Opacity", 1f, TimeSpan.Zero);
            Set(_oldFill.Visual, "Opacity", 0f, _glide / 2 < FillFade ? _glide / 2 : FillFade); // quick lines, quick fade
            Set(_oldFill.Shape, "Size", new Vector2(MarkerWidth, _lines[_current].MarkerHeight * _filled), _glide); // like the track
            PlaceMarker(_glide);
            return;
        }
        // Coming from nowhere it appears in place
        _marked = true;
        Set(_oldFill.Visual, "Opacity", 0f, TimeSpan.Zero);
        PlaceMarker(TimeSpan.Zero);
        Set(_marker, "Opacity", 1f, Hover);
    }

    private void PlaceMarker(TimeSpan duration)
    {
        var line = _lines[_current];
        Set(_marker, "Offset", new Vector3(MarkerLeft, line.Center - line.MarkerHeight / 2, 0), duration);
        Set(_track.Shape, "Size", new Vector2(MarkerWidth, line.MarkerHeight), duration);
    }

    private void HideMarker()
    {
        _marked = false;
        Set(_marker, "Opacity", 0f, TimeSpan.Zero);
    }

    /// <summary>Seeking several times in a row would make the marker dart around: it hides until that is over.</summary>
    private void OnSeeking()
    {
        if (!_active || _jumping) return;
        _seeking = true;
        MoveMarker();
        _seekRest.Stop();
        _seekRest.Start();
    }

    private void EndSeeking()
    {
        _seeking = false;
        Follow();
    }

    /// <summary>
    /// The marker fills up from the moment the line lights up until the next one does. Aims a moment ahead, so that it
    /// runs evenly between two reports.
    /// </summary>
    private void ShowProgress(double position, double end)
    {
        if (!_marked) return;
        var line = _lines[_current];
        float ShareAt(double time) => end > line.Start ? (float)Math.Clamp((time + Lead - line.Start) / (end - line.Start), 0, 1) : 1;
        var fill = _compositor.CreateVector2KeyFrameAnimation();
        if (_refill) fill.InsertKeyFrame(0, new Vector2(MarkerWidth, line.MarkerHeight * ShareAt(position)));
        _refill = false;
        _filled = ShareAt(_playback.IsPlaying ? position + 0.25 : position);
        fill.InsertKeyFrame(1, new Vector2(MarkerWidth, line.MarkerHeight * _filled), _linear);
        fill.Duration = TimeSpan.FromMilliseconds(260);
        _fill.Shape.StartAnimation("Size", fill);
    }

    // ---------- Composition helpers ----------

    // Without a first key frame an animation starts at the present value, also in the middle of another one

    private void Set(CompositionObject target, string property, float value, TimeSpan duration, TimeSpan delay = default)
    {
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1, value, _ease);
        Start(target, property, animation, duration, delay);
    }

    private void Set(CompositionObject target, string property, Vector2 value, TimeSpan duration)
    {
        var animation = _compositor.CreateVector2KeyFrameAnimation();
        animation.InsertKeyFrame(1, value, _ease);
        Start(target, property, animation, duration);
    }

    private void Set(CompositionObject target, string property, Vector3 value, TimeSpan duration)
    {
        var animation = _compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(1, value, _ease);
        Start(target, property, animation, duration);
    }

    private void Start(CompositionObject target, string property, KeyFrameAnimation animation, TimeSpan duration, TimeSpan delay = default)
    {
        // One millisecond is the shortest there is; also used for everything if Windows animations are off
        animation.Duration = _motion && duration > TimeSpan.Zero ? duration : TimeSpan.FromMilliseconds(1);
        animation.DelayTime = _motion ? delay : TimeSpan.Zero;
        target.StartAnimation(property, animation);
    }
}
