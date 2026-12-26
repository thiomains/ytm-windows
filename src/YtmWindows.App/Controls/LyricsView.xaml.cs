using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core;
using YtmWindows.Core.Models;
using YtmWindows.Core.Settings;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using VirtualKey = Windows.System.VirtualKey;

namespace YtmWindows.App.Controls;

/// <summary>
/// Lyrics of the current song. Synced ones follow it: the line being sung rests at a fixed height and stands out, the other
/// lines are dimmed. How it stands out is up to the design (<see cref="Look"/>). A click on a line jumps there.
/// What moves runs in the compositor, so it stays smooth while the UI thread is busy.
/// Loads only while <see cref="IsActive"/> is set.
/// </summary>
public sealed partial class LyricsView : UserControl
{
    /// <summary>Height of the current line in the view, as a share from the top.</summary>
    private const double Anchor = 0.36;
    /// <summary>Seconds a line lights up early, so that it is fully there when it is sung.</summary>
    private const double Lead = 0.2;
    /// <summary>Milliseconds the view is left alone after the user has scrolled.</summary>
    private const int BrowseTime = 4000;
    private static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(650);
    private static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(150);

    /// <summary>What <c>YtmLyricsLook</c> of a design can be.</summary>
    private enum Look
    {
        /// <summary>All lines have the same size, the one being sung is brighter.</summary>
        Plain,
        /// <summary>The line being sung is larger and lies in a shape that travels with it (<see cref="LyricsMark"/>).</summary>
        Mark,
        /// <summary>The other lines get the more blurred the further away they are, and follow one after the other.</summary>
        Depth,
    }

    private sealed class Line(LyricsLine source, Button button, FrameworkElement content, PlayingBars? bars)
    {
        public double Start => source.Start.TotalSeconds;
        public Button Button => button;
        public FrameworkElement Content => content;
        /// <summary>Bouncing bars of an instrumental part, shown while it is the current "line".</summary>
        public PlayingBars? Bars => bars;
        public Visual Visual { get; } = ElementCompositionPreview.GetElementVisual(content);
        /// <summary>For what moves the whole line, the blurred text too.</summary>
        public Visual Moves { get; } = ElementCompositionPreview.GetElementVisual(button);
        /// <summary>The same text in the colour of <see cref="LyricsMark"/>, if there is one.</summary>
        public TextBlock? Twin { get; init; }
        public Border? TwinPlace { get; init; }
        public bool IsBreak => source.Text.Length == 0;
        /// <summary>The blurred line. Windows has no blur for text, but it blurs shadows: this is one in the colour of the text.</summary>
        public SpriteVisual? Haze;
        public DropShadow? Shadow;

        private readonly SlideMove[] _moves = new SlideMove[3];
        private double _shift, _scale = 1;
        private CompositeTransform? _place;

        /// <summary>Puts the line where it belongs below the one being sung. The twin lies in a box of the same size and goes along.</summary>
        public void Go(double shift, double scale, bool glides, Func<double, double, Spring> spring)
        {
            if (_place is null)
            {
                if (shift == 0 && scale == 1) return;
                button.RenderTransform = _place = new CompositeTransform();
                if (TwinPlace is not null) TwinPlace.RenderTransform = _place;
                string[] properties = [nameof(_place.TranslateY), nameof(_place.ScaleX), nameof(_place.ScaleY)];
                for (var i = 0; i < 3; i++) _moves[i] = new SlideMove(_place, properties[i], spring: spring);
            }
            // The text begins at the same edge in every size
            (_place.CenterX, _place.CenterY) = (button.Padding.Left, button.ActualHeight / 2);
            Move(_moves[0], _shift, shift, 0.2);
            Move(_moves[1], _scale, scale, 0.0005);
            Move(_moves[2], _scale, scale, 0.0005);
            (_shift, _scale) = (shift, scale);

            void Move(SlideMove move, double from, double to, double rest)
            {
                if (!glides) move.Set(to);
                else if (from != to) move.Go(from, to, rest: rest);
            }
        }
        public float Opacity = -1, Blur; // last targets
        public bool Hovered;
    }

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly TrackPages _pages = App.Services.GetRequiredService<TrackPages>();
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly Look _look = Enum.Parse<Look>(Designs.Get<string>("YtmLyricsLook"));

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
    private bool _browsing, _pressed;
    private long _followAfter; // TickCount64 until which the user's own scrolling is left alone
    private bool _scrollPending;
    private TimeSpan _glide = Glide;
    private double _size; // of the text of the line being sung
    private readonly DispatcherQueueTimer _nextLine; // fires exactly when the next line starts
    private readonly DispatcherQueueTimer _ringDelay;

    private readonly Compositor _compositor = CompositionTarget.GetCompositorForCurrentThread();
    private readonly CompositionEasingFunction _ease;
    private readonly CompositionPropertySet _room; // Down: how far the lines after the one being sung have made way
    private readonly ValueMove _down;

    public LyricsView()
    {
        InitializeComponent();
        _room = _compositor.CreatePropertySet();
        _room.InsertScalar("Down", 0);
        _down = new ValueMove(_room, "Down");
        if (_look == Look.Mark)
        {
            Mark.Fill = Ui.AppBrush("YtmPrimaryBrush");
            Mark.Visibility = Visibility.Visible;
            ElementCompositionPreview.SetIsTranslationEnabled(Mark, true);
        }
        _ease = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0), new Vector2(0.1f, 1));

        _nextLine = DispatcherQueue.CreateTimer();
        _nextLine.IsRepeating = false;
        _nextLine.Tick += (_, _) => Follow();
        // Most answers are there before anyone could tell that a ring was turning
        _ringDelay = DispatcherQueue.CreateTimer();
        _ringDelay.IsRepeating = false;
        _ringDelay.Interval = TimeSpan.FromMilliseconds(350);
        _ringDelay.Tick += (_, _) => Ring.IsActive = true;

        Loaded += (_, _) =>
        {
            _playback.PropertyChanged += OnPlaybackChanged;
            _settings.Changed += OnSettingsChanged;
        };
        Unloaded += (_, _) =>
        {
            _playback.PropertyChanged -= OnPlaybackChanged;
            _settings.Changed -= OnSettingsChanged;
        };
        Scroller.SizeChanged += (_, _) => FitToView();
        Lines.SizeChanged += (_, _) => QueueMeasure();
        Below.SizeChanged += (_, _) => QueueMeasure();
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
                Mark.Stop();
                return;
            }
            Fade.In(this);
            _browsing = _pressed = _entered = false;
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
        _ringDelay.Stop();
        Mark.Stop();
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
        Mark.Lines.Children.Clear();
        foreach (var line in _lines)
        {
            Lines.Children.Add(line.Button);
            if (line.TwinPlace is not null) Mark.Lines.Children.Add(line.TwinPlace);
        }
        Synced.Visibility = Ui.Visible(_synced is not null);
        PlainText.Text = _synced is null ? lyrics?.Text ?? "" : "";
        PlainText.Visibility = Ui.Visible(_synced is null);
        // The song scrolls synced lyrics; wheel, touch, keys and clicks on lines work without a bar
        Scroller.VerticalScrollBarVisibility = _synced is not null ? ScrollingScrollBarVisibility.Hidden : ScrollingScrollBarVisibility.Auto;
        Source.Text = _synced is not null ? Loc.Get("Queue_LyricsFromLrcLib") : lyrics?.Source ?? "";
        Scroller.ScrollTo(0, 0, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
        FitToView();
        if (_synced is null && lyrics is not null) Fade.In(PlainText);
    }

    private Line Create(LyricsLine source)
    {
        PlayingBars? bars = null;
        TextBlock? twin = null;
        Path? note = null;
        FrameworkElement content;
        if (source.Text.Length > 0)
        {
            var style = Designs.Get<Style>("LyricsLineTextStyle");
            content = new TextBlock { Text = source.Text, Style = style };
            if (_look == Look.Mark) twin = new TextBlock
            {
                Text = source.Text,
                Style = style,
                Foreground = Ui.AppBrush("YtmOnPrimaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (twin is not null) AutomationProperties.SetAccessibilityView(twin, AccessibilityView.Raw); // read once is enough
        }
        else if (_look == Look.Mark)
        {
            // Only while it plays: the shape shows the twin, and the line itself is just its room
            content = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            note = Note();
        }
        else if (_look == Look.Depth) content = new LyricsDots();
        else
        {
            var pause = new Grid { Height = 24, MinWidth = 24, HorizontalAlignment = HorizontalAlignment.Left };
            pause.Children.Add(new TextBlock { Text = "\u266A", FontSize = 20, LineHeight = 24, Foreground = Ui.AppBrush("YtmTextBrush") });
            pause.Children.Add(bars = new PlayingBars { Height = 20, HorizontalAlignment = HorizontalAlignment.Left });
            content = pause;
        }
        var tag = source.Text.Length > 0 ? null : LyricsPanel.Break;
        var button = new Button { Style = (Style)Resources["LyricsLineStyle"], Content = content, Tag = tag };
        AutomationProperties.SetName(button, source.Text.Length > 0 ? source.Text : Loc.Get("Lyrics_Instrumental"));
        ElementCompositionPreview.SetIsTranslationEnabled(button, true);
        var line = new Line(source, button, content, bars)
        {
            Twin = twin,
            TwinPlace = _look == Look.Mark ? new Border { Child = (UIElement?)twin ?? note, Tag = tag } : null,
        };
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

    /// <summary>A note as heavy as the text; those of the symbol fonts are too thin for it.</summary>
    private static Path Note()
    {
        var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
        shape.Children.Add(new EllipseGeometry { Center = new Point(4, 14), RadiusX = 4, RadiusY = 4 });
        shape.Children.Add(new RectangleGeometry { Rect = new Rect(5, 0, 3, 14) });
        shape.Children.Add(new RectangleGeometry { Rect = new Rect(5, 0, 7, 4) });
        return new Path
        {
            Data = shape,
            Fill = Ui.AppBrush("YtmOnPrimaryBrush"),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    // ---------- Layout ----------

    /// <summary>Text size from the width; space above and below, so that the first and the last line reach the anchor too.</summary>
    private void FitToView()
    {
        double width = Scroller.ActualWidth, height = Scroller.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var largest = Designs.Get<double>("YtmLyricsLargest");
        var size = _size = Math.Round(Math.Clamp(width * largest / 600, 20, largest));
        if (_synced is not null)
        {
            var (row, left, right) = (Math.Round(size * 1.3), 20.0, 24.0);
            Lines.Spacing = new(1, 18, 18, 42, 42);
            if (_look == Look.Mark)
            {
                // The shape begins below the tabs, and the text of every line in it
                var edge = Designs.Get<Thickness>("YtmTabsMargin").Left;
                (row, left, right) = (Math.Round(size * 1.22), edge + Inset, edge + Inset);
                Lines.Spacing = Mark.Lines.Spacing = new(OtherLines, 0.62 * size, 1.62 * size, 0.8 * size, 2 * size);
                Mark.Fit((row + 2 * InsetAbove) / 2);
            }
            if (_look == Look.Depth)
            {
                row = Math.Round(size * 1.24);
                Lines.Spacing = new(OtherLines, 22, 22, 22, 64);
            }
            foreach (var line in _lines)
            {
                line.Button.Padding = new Thickness(left, 0, right, 0);
                if (line.TwinPlace is not null) line.TwinPlace.Padding = line.Button.Padding;
                if (line.TwinPlace?.Child is Path note)
                {
                    note.Height = Math.Round(0.7 * size);
                    note.Margin = new Thickness(InsetNote, 0, 0, 0);
                    (line.Content.Width, line.Content.Height) = (Math.Round(note.Height * 12 / 18), note.Height);
                }
                if (line.Content is not TextBlock text) continue;
                (text.FontSize, text.LineHeight) = (size, row);
                Balance(text, width - left - right);
                if (line.Twin is { } twin) (twin.FontSize, twin.LineHeight, twin.MaxWidth) = (size, row, text.MaxWidth);
            }
            Synced.Margin = new Thickness(0, Math.Max(0, height * Anchor - size), 0, 0);
            Source.Margin = new Thickness(left, 28, right, Math.Max(28, height * (1 - Anchor) - 80));
            QueueMeasure();
            return;
        }
        Source.Margin = new Thickness(20, 20, 20, 24);
    }

    /// <summary>Size of the lines that are not sung.</summary>
    private double OtherLines => _look switch { Look.Mark => 0.78, Look.Depth => 0.965, _ => 1 };

    /// <summary>From the left and the upper edge of the shape to its text.</summary>
    private double Inset => Math.Round(0.75 * _size);
    private double InsetAbove => Math.Round(0.46 * _size);
    /// <summary>The same for the note of an instrumental part, whose small pill itself begins where the text does.</summary>
    private double InsetNote => Math.Round(0.6 * _size);
    private double InsetAboveNote => Math.Round(0.3 * _size);

    /// <summary>Makes the rows of a long line equally long, so that no single word is left for the last one.</summary>
    private static void Balance(TextBlock text, double width)
    {
        text.MaxWidth = double.PositiveInfinity;
        var rows = Rows(width);
        if (rows <= text.LineHeight * 1.5) return;
        var (small, large) = (width / 2, width);
        while (large - small > 4)
        {
            var middle = (small + large) / 2;
            if (Rows(middle) > rows) small = middle;
            else large = middle;
        }
        text.MaxWidth = Math.Ceiling(large);

        double Rows(double limit)
        {
            text.Measure(new Size(limit, double.PositiveInfinity));
            return text.DesiredSize.Height;
        }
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
        // The places are still those of the last song if its lines have only just been exchanged
        if (Lines.Rows.Count != _lines.Count) Lines.UpdateLayout();
        // Transparent towards the upper and lower edge, worked out on the GPU while scrolling. A player bar that floats over the
        // view is such an edge, too
        var bar = PlayerSpace.Size.ToString("0.0", CultureInfo.InvariantCulture);
        string Fade(string y, string lower) =>
            $"Clamp(({y} - view.Position.Y) / 70, 0, 1) * Clamp((view.Viewport.Y - {bar} - {lower} + view.Position.Y) / 100, 0, 1)";
        // The lines at the lower edge have made way for the one being sung
        var fade = Fade("y", _look == Look.Plain ? "y" : "(y + room.Down)");
        for (var i = 0; i < _lines.Count; i++)
        {
            var edge = _compositor.CreateExpressionAnimation(fade);
            edge.SetScalarParameter("y", (float)(Synced.ActualOffset.Y + Lines.Rows.RestCenter(i)));
            edge.SetReferenceParameter("view", view);
            if (_look != Look.Plain) edge.SetReferenceParameter("room", _room);
            _lines[i].Moves.StartAnimation("Opacity", edge);
        }
        if (_look == Look.Mark) Squeeze(view);
        if (_look == Look.Depth) foreach (var line in _lines) MakeHaze(line);
        _measured = _scrollPending = true;
        _glide = TimeSpan.Zero; // another size: everything moves along at once
        if (_entered) Place(glides: false);
        Follow();
    }

    /// <summary>Height of a line at the very edge, as a share of its own.</summary>
    private const double Flattest = 0.68;

    /// <summary>
    /// Islands: towards the upper and lower edge the lines get flatter and move closer together, as if they rolled over it. What
    /// would lie just outside of the view comes in that way, so the last lines are squeezed instead of cut off.
    /// </summary>
    private void Squeeze(CompositionPropertySet view)
    {
        // Over this length of the text its height goes down evenly to Flattest. It takes less room then, so this begins less far from
        // the edge, and the last line keeps a little away from it
        var length = 4 * _size;
        var zone = length * (1 + Flattest) / 2 + 0.25 * _size;
        FormattableString Upper(string y) => $"Clamp({zone:0.0} - {y} + view.Position.Y, 0, {length:0.0})";
        FormattableString Lower(string y) => $"Clamp({zone:0.0} - view.Viewport.Y + {PlayerSpace.Size:0.0} + {y} - view.Position.Y, 0, {length:0.0})";
        for (var i = 0; i < _lines.Count; i++)
        {
            var place = Synced.ActualOffset.Y + Lines.Rows.RestCenter(i);
            Start(_lines[i].Moves, Upper("y"), Lower("(y + room.Down)"), "half", "room.Down", edge =>
            {
                edge.SetScalarParameter("y", (float)place);
                edge.SetScalarParameter("half", _lines[i].Button.ActualSize.Y / 2);
                edge.SetReferenceParameter("room", _room);
            });
        }
        const string middle = "(clip.Top + clip.Bottom) / 2";
        Start(ElementCompositionPreview.GetElementVisual(Mark), Upper($"(top + {middle})"), Lower($"(top + {middle})"), middle, "0", edge =>
        {
            edge.SetScalarParameter("top", Synced.ActualOffset.Y);
            edge.SetReferenceParameter("clip", Mark.Shape);
        });

        void Start(Visual visual, FormattableString upper, FormattableString lower, string center, string moved, Action<ExpressionAnimation> set)
        {
            var (up, down) = (FormattableString.Invariant(upper), FormattableString.Invariant(lower));
            Run("Opacity", FormattableString.Invariant($"Clamp(2 - 2 * ({up} + {down}) / {length:0.0}, 0, 1)"));
            Run("Scale", FormattableString.Invariant($"Vector3(1, 1 - {1 - Flattest:0.00} * ({up} + {down}) / {length:0.0}, 1)"));
            // Around a point further inside than its middle: that is what moves the line there. The lines below have already been
            // moved by their transform when this scale comes
            Run("CenterPoint", $"Vector3(0, {center} + ({down} > 0 ? {moved} : 0) + ({up} - {down}) / 2, 0)");

            void Run(string property, string expression)
            {
                var edge = _compositor.CreateExpressionAnimation(expression);
                edge.SetReferenceParameter("view", view);
                set(edge);
                visual.StartAnimation(property, edge);
            }
        }
    }

    /// <summary>Lays the blurred line over the sharp one; <see cref="Dim"/> decides how much of both there is.</summary>
    private void MakeHaze(Line line)
    {
        if (line.Content is not TextBlock text || line.Haze?.Size == text.ActualSize) return;
        if (line.Haze is null)
        {
            line.Shadow = _compositor.CreateDropShadow();
            line.Shadow.Color = Designs.Get<Color>("YtmTextColor");
            line.Haze = _compositor.CreateSpriteVisual();
            line.Haze.Shadow = line.Shadow;
            line.Haze.Opacity = 0;
            ElementCompositionPreview.SetElementChildVisual(line.Button, line.Haze);
        }
        line.Haze.Size = text.ActualSize;
        line.Haze.Offset = new Vector3((float)line.Button.Padding.Left, (line.Button.ActualSize.Y - text.ActualSize.Y) / 2, 0);
        line.Shadow!.Mask = text.GetAlphaMask();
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
            Place(glides: !entering);
            if (entering) Enter();
            else foreach (var line in _lines) Dim(line, _glide);
        }
        if (index >= 0 && _lines[index].Content is LyricsDots dots)
            dots.Show((position + Lead - _lines[index].Start) / Math.Max(0.1, end - _lines[index].Start), _playback.IsPlaying);

        if (_scrollPending && !_browsing)
        {
            _scrollPending = false;
            var target = Synced.ActualOffset.Y + Lines.Rows.Center(Math.Max(0, _current), _current) - Scroller.ViewportHeight * Anchor;
            Scroller.ScrollTo(0, Math.Clamp(target, 0, Scroller.ScrollableHeight), new ScrollingScrollOptions(
                Motion.IsOn && _glide > TimeSpan.Zero ? ScrollingAnimationMode.Enabled : ScrollingAnimationMode.Disabled));
        }
        if (_glide == TimeSpan.Zero) _glide = Glide;

        // The player reports its position four times a second; the next line should not wait for that
        _nextLine.Stop();
        var wait = end - Lead - position;
        if (!_playback.IsPlaying || index + 1 >= _lines.Count || wait > 0.4) return;
        _nextLine.Interval = TimeSpan.FromSeconds(Math.Max(0.01, wait + 0.005));
        _nextLine.Start();
    }

    /// <summary>Gives the line being sung its size and its room, and lets the others make way.</summary>
    private void Place(bool glides)
    {
        if (_look == Look.Plain) return;
        var rows = Lines.Rows;
        for (var i = 0; i < _lines.Count; i++)
            _lines[i].Go(rows.Shift(i, _current), i == _current ? 1 : OtherLines, glides && Math.Abs(i - _current) < 16, TextSpring);
        var down = rows.Shift(rows.Count, _current);
        if (glides) _down.Go(down, TextSpring(0, 0));
        else _down.Set(down);
        if (_look != Look.Mark) return;
        // Nothing to lie around before the first line
        Mark.Visibility = Ui.Visible(_current >= 0);
        if (_current < 0) return;
        var line = _lines[_current];
        var size = line.Content.DesiredSize;
        var (text, center) = (line.Button.Padding.Left, rows.Center(_current, _current));
        if (line.IsBreak) Mark.Go(text, center, size.Width + 2 * InsetNote, size.Height + 2 * InsetAboveNote, glides, Hurry);
        else Mark.Go(text - Inset, center, size.Width + 2 * Inset, size.Height + 2 * InsetAbove, glides, Hurry);
    }

    /// <summary>Above 1 when the next line follows so soon that the springs would come too late.</summary>
    private double Hurry => Math.Clamp(Glide / _glide, 1, 2.5);

    // Islands: a little calmer than Google's spring for large things (200), because it moves all of the text
    private Spring TextSpring(double from, double to) => new(from, to, (_look == Look.Mark ? 140 : 110) * Hurry * Hurry, _look == Look.Mark ? 0.92 : 1);

    // Slower than the shape in Islands: it runs ahead to the next line and then comes back up with the text
    private Spring ScrollSpring(double from, double to) => new(from, to, (_look == Look.Mark ? 120 : 90) * Hurry * Hurry, 0.95);

    private static void ShowBars(Line line, bool show)
    {
        if (!show && line.Content is LyricsDots dots) dots.Rest();
        if (line.Bars is null) return;
        line.Bars.IsActive = show;
        ((Grid)line.Content).Children[0].Visibility = Ui.Visible(!show);
    }

    /// <summary>The lines around the current one appear one after the other when the lyrics have just come in.</summary>
    private void Enter()
    {
        var first = Math.Max(0, _current) - 3;
        if (_look == Look.Mark && Motion.IsOn)
        {
            var delay = TimeSpan.FromMilliseconds(35 * 3); // like the line in it
            Rise(ElementCompositionPreview.GetElementVisual(Mark), delay);
            Mark.Appear(TimeSpan.FromMilliseconds(500), delay, _ease);
        }
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            line.Opacity = -1;
            var place = i - first;
            if (!Motion.IsOn || place is < 0 or > 14)
            {
                Dim(line, TimeSpan.Zero);
                continue;
            }
            var delay = TimeSpan.FromMilliseconds(35 * place);
            foreach (var visual in new[] { line.Visual, line.Haze })
            {
                visual?.StopAnimation("Opacity");
                visual?.Opacity = 0;
            }
            Dim(line, TimeSpan.FromMilliseconds(500), delay);
            Rise(line.Moves, delay);
        }

        void Rise(Visual visual, TimeSpan delay)
        {
            var rise = _compositor.CreateVector3KeyFrameAnimation();
            rise.InsertKeyFrame(0, new Vector3(0, 18, 0));
            rise.InsertKeyFrame(1, Vector3.Zero, _ease);
            rise.Duration = Glide;
            rise.DelayTime = delay;
            rise.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            visual.StartAnimation("Translation", rise);
        }
    }

    /// <summary>Opacity of a line: white while it is sung, dimmed otherwise; brighter while the user looks around.</summary>
    private void Dim(Line line, TimeSpan duration, TimeSpan delay = default)
    {
        if (!_measured) return;
        var distance = _lines.IndexOf(line) - _current;
        var opacity = _look switch
        {
            // Smaller than the line being sung and below it, so they can be brighter; the next one can be read ahead
            Look.Mark => distance == 0 || line.Hovered ? 1f : _browsing ? 0.8f : distance < 0 ? 0.42f : distance == 1 ? 0.86f : distance == 2 ? 0.7f : 0.58f,
            Look.Depth => distance == 0 ? 1f : line.IsBreak ? 0f : line.Hovered ? 0.9f : _browsing ? 0.75f : distance < 0 ? 0.42f : 0.62f,
            _ => distance == 0 ? 1f : line.Hovered ? 0.85f : _browsing ? 0.65f : distance < 0 ? 0.4f : 0.5f,
        };
        var blur = _look != Look.Depth || distance == 0 || line.Hovered || _browsing || line.Haze is null ? 0f : MathF.Min(12, 3.2f * Math.Abs(distance));
        if (opacity == line.Opacity && blur == line.Blur) return;
        (line.Opacity, line.Blur) = (opacity, blur);
        Set(line.Visual, "Opacity", blur > 0 ? 0 : opacity, duration, delay);
        if (line.Haze is null) return;
        Set(line.Haze, "Opacity", blur > 0 ? opacity : 0, duration, delay);
        Set(line.Shadow!, "BlurRadius", blur, duration, delay);
    }

    private void Jump(Line line)
    {
        _browsing = _pressed = false;
        _scrollPending = true;
        foreach (var other in _lines) Dim(other, Glide);
        _playback.Seek(line.Start);
        Follow();
    }

    private void WatchScrolling()
    {
        // The view's own scrolling starts gently and ends softly instead of the short default
        Scroller.ScrollAnimationStarting += (_, e) =>
        {
            var animation = _compositor.CreateVector3KeyFrameAnimation();
            if (_look == Look.Plain)
            {
                animation.InsertKeyFrame(1, new Vector3(e.EndPosition, 0), _ease);
                animation.Duration = _glide > TimeSpan.Zero ? _glide : Glide;
            }
            else
            {
                var way = ScrollSpring(e.StartPosition.Y, e.EndPosition.Y);
                animation.Duration = TimeSpan.FromSeconds(Motion.Frames(way, 0.2, (time, y) =>
                    animation.InsertKeyFrame(time, new Vector3(e.EndPosition.X, y, 0), _compositor.CreateLinearEasingFunction())));
                if (_look == Look.Depth) Trail(way);
            }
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

    /// <summary>
    /// Lets the lines below follow the view one after the other: each is held back by as much as the view has gone since the moment
    /// this line belongs to.
    /// </summary>
    private void Trail(Spring way)
    {
        // On a long way back the lines would be torn apart
        if (Math.Abs(way.To - way.From) > Scroller.ViewportHeight / 2) return;
        for (var i = Math.Max(0, _current - 1); i < _lines.Count; i++)
        {
            var late = Math.Min(7, i - _current + 1) * 0.028 / Hurry;
            if (late <= 0) continue;
            if (i > _current + 12) break; // out of sight
            var over = way.Duration(0.2) + late;
            var hold = _compositor.CreateVector3KeyFrameAnimation();
            for (var time = 0.0; time < over; time += 1 / 60.0)
                hold.InsertKeyFrame((float)(time / over), new Vector3(0, (float)(way.At(time) - way.At(Math.Max(0, time - late))), 0), _compositor.CreateLinearEasingFunction());
            hold.InsertKeyFrame(1, Vector3.Zero, _compositor.CreateLinearEasingFunction());
            hold.Duration = TimeSpan.FromSeconds(over);
            _lines[i].Moves.StartAnimation("Translation", hold);
        }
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

    // ---------- Composition helpers ----------

    // Without a first key frame an animation starts at the present value, also in the middle of another one

    private void Set(CompositionObject target, string property, float value, TimeSpan duration, TimeSpan delay = default)
    {
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1, value, _ease);
        Start(target, property, animation, duration, delay);
    }

    private void Start(CompositionObject target, string property, KeyFrameAnimation animation, TimeSpan duration, TimeSpan delay = default)
    {
        // One millisecond is the shortest there is; also used for everything if Windows animations are off
        animation.Duration = Motion.IsOn && duration > TimeSpan.Zero ? duration : TimeSpan.FromMilliseconds(1);
        animation.DelayTime = Motion.IsOn ? delay : TimeSpan.Zero;
        target.StartAnimation(property, animation);
    }
}
