using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.Views;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Controls;

public sealed partial class PlayerBar : UserControl
{
    private bool _updatingSlider;
    private bool _dragging;
    private readonly DispatcherQueueTimer _volumeClose;

    public PlaybackService Player { get; } = App.Services.GetRequiredService<PlaybackService>();
    private readonly LikeService _likes = App.Services.GetRequiredService<LikeService>();

    public PlayerBar()
    {
        InitializeComponent();
        if (Designs.Get<bool>("YtmSeekInSong")) MoveSeekIntoSong();
        if (Designs.Get<bool>("YtmModesByPlay")) MoveModesToPlay();
        if (Designs.Get<string>("YtmNextData") is var next && next != "-") DrawSkipIcons(next);
        if (_timesOnHover)
        {
            SongPanel.PointerEntered += (_, _) => ShowTimes(true);
            SongPanel.PointerExited += (_, _) => ShowTimes(false);
            SongPanel.PointerCanceled += (_, _) => ShowTimes(false);
        }
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _dragging = true), true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndDrag()), true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndDrag()), true);
        _volumeClose = DispatcherQueue.CreateTimer();
        _volumeClose.Interval = TimeSpan.FromMilliseconds(250);
        _volumeClose.IsRepeating = false;
        _volumeClose.Tick += (_, _) => { if (!KeepVolumeOpen) ShowVolume(false); };
        VolumeSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _volumeDragging = true), true);
        VolumeSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndVolumeDrag()), true);
        VolumeSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndVolumeDrag()), true);
        Loaded += (_, _) =>
        {
            Player.PropertyChanged += OnPlayerChanged;
            _likes.Changed += OnLikeChanged;
            UpdateRating();
        };
        Unloaded += (_, _) =>
        {
            Player.PropertyChanged -= OnPlayerChanged;
            _likes.Changed -= OnLikeChanged;
        };
    }

    /// <summary>From the top edge of the whole bar into the row below the names.</summary>
    private void MoveSeekIntoSong()
    {
        foreach (var part in new FrameworkElement[] { SeekSlider, SeekTip })
        {
            Root.Children.Remove(part);
            part.Margin = default;
            Grid.SetColumnSpan(part, 1);
            SeekHost.Children.Add(part);
        }
    }

    /// <summary>Shuffle left of the play buttons and repeat right of them; the speaker then ends the row of the options.</summary>
    private void MoveModesToPlay()
    {
        foreach (var part in new UIElement[] { ShuffleButton, RepeatButton, Speaker }) Options.Children.Remove(part);
        Transport.Children.Insert(0, ShuffleButton);
        Transport.Children.Insert(Transport.Children.IndexOf(TimeText), RepeatButton);
        Options.Children.Add(Speaker);
    }

    /// <summary>The own shape of the design for "next", mirrored for "previous".</summary>
    private void DrawSkipIcons(string data)
    {
        foreach (var button in new[] { PreviousButton, NextButton })
        {
            var shape = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);
            if (button == PreviousButton) shape.Transform = new ScaleTransform { ScaleX = -1, CenterX = 12 };
            button.Content = new Viewbox
            {
                Width = 24,
                Height = 24,
                Child = new PathIcon { Data = shape, Width = 24, Height = 24 },
            };
        }
    }

    private readonly bool _timesOnHover = Designs.Get<bool>("YtmTimesOnHover");

    private void ShowTimes(bool show) => TimeStart.Visibility = TimeEnd.Visibility = Ui.Visible(show && Player.HasTrack);

    // ---------- Narrow windows ----------

    private bool _narrow;

    /// <summary>
    /// Designs with wide buttons make them smaller below <c>YtmPlayerNarrowBelow</c>, so the song keeps its room, and
    /// leave out the times.
    /// </summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < Designs.Get<double>("YtmPlayerNarrowBelow");
        if (narrow == _narrow) return;
        _narrow = narrow;
        var factor = narrow ? 0.76 : 1 / 0.76;
        foreach (var button in Transport.Children.Concat(Rating.Children).Concat(Options.Children).Select(Connected.ButtonOf))
            if (button is not null) button.Width = Math.Round(button.Width * factor);
        foreach (var time in _timesOnHover ? [] : new[] { TimeText, TimeStart, TimeEnd })
        {
            if (narrow) time.Visibility = Visibility.Collapsed;
            else time.ClearValue(VisibilityProperty); // back to what the style says
        }
        // A volume box inside the bar ends 4 after the speaker button; a pane above the buttons keeps
        // its place. Added up, because the buttons only get their new size in the next layout pass.
        if (!VolumeBeside) return;
        var after = Options.Children.Skip(Options.Children.IndexOf(Speaker) + 1).Select(Connected.ButtonOf).Sum(b => (b?.Width ?? 0) + Options.Spacing);
        VolumePanel.Margin = new Thickness(0, 0, Options.Padding.Right + after - 4, 0);
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaybackService.Current))
        {
            UpdateRating();
            return;
        }
        if (e.PropertyName != nameof(PlaybackService.PositionSeconds) || _dragging) return;
        _updatingSlider = true;
        SeekSlider.Value = Player.PositionSeconds;
        _updatingSlider = false;
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        Player.Seek(SeekSlider.Value);
    }

    private void Seek_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        // Tastatur: sofort springen. Maus: erst beim Loslassen (EndDrag).
        if (_updatingSlider || _dragging) return;
        if (Math.Abs(e.NewValue - Player.PositionSeconds) > 1.5) Player.Seek(e.NewValue);
    }

    private void Mini_Click(object sender, RoutedEventArgs e) => MiniPlayerWindow.Toggle();
    private void Queue_Click(object sender, RoutedEventArgs e) => ShellPage.Current?.ToggleQueue();
    private void Cover_Click(object sender, RoutedEventArgs e) => ShellPage.Current?.ToggleNowPlaying();

    /// <summary>Queue button lit while the queue panel is open.</summary>
    public void ShowQueueOpen(bool open)
    {
        QueueButton.Background = Ui.ToggleFill(open);
        Connected.SetIsSelected(QueueButton, open);
        QueueIcon.Foreground = Ui.ToggleIcon(open);
    }

    /// <summary>The arrow on the right points down while the player page is open (click closes it).</summary>
    public void ShowNowPlayingOpen(bool open) => ExpandIcon.Glyph = open ? "\uE70D" : "\uE70E";

    // Time under the pointer above the progress line, as on the web
    private void Seek_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (Player.DurationSeconds <= 0 || SeekSlider.ActualWidth <= 0) return;
        var x = Math.Clamp(e.GetCurrentPoint(SeekSlider).Position.X, 0, SeekSlider.ActualWidth);
        HoverTimeText.Text = Ui.Time(x / SeekSlider.ActualWidth * Player.DurationSeconds);
        HoverTime.Visibility = Visibility.Visible;
        HoverTime.UpdateLayout();
        var width = HoverTime.ActualWidth;
        Canvas.SetLeft(HoverTime, Math.Clamp(x - width / 2, 0, Math.Max(0, SeekSlider.ActualWidth - width)));
    }

    private void Seek_PointerExited(object sender, PointerRoutedEventArgs e) => HoverTime.Visibility = Visibility.Collapsed;

    // ---------- Volume panel ----------

    /// <summary>A box beside the speaker and not a pane above the buttons.</summary>
    private bool VolumeBeside => VolumePanel.HorizontalAlignment == HorizontalAlignment.Right;

    private bool _overVolume;
    private bool _volumeDragging;
    private bool _volumeOpen;

    /// <summary>Focus from a click does not count, otherwise the panel would stay open after using the mouse.</summary>
    private bool KeepVolumeOpen => _overVolume || _volumeDragging
        || VolumeSlider.FocusState is FocusState.Keyboard or FocusState.Programmatic;

    private void Volume_PointerEntered(object sender, PointerRoutedEventArgs e) { _overVolume = true; UpdateVolume(); }
    private void Volume_PointerExited(object sender, PointerRoutedEventArgs e) { _overVolume = false; _wheelDelta = 0; UpdateVolume(); }
    private void Volume_FocusChanged(object sender, RoutedEventArgs e) => UpdateVolume();
    private void EndVolumeDrag() { _volumeDragging = false; UpdateVolume(); }

    private int _wheelDelta;

    // One notch of the wheel is one step. Touchpads send many small deltas, which add up to a notch first.
    private void Volume_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        const int notch = 120;
        var wheel = e.GetCurrentPoint(null).Properties;
        if (wheel.IsHorizontalMouseWheel) return;
        e.Handled = true;
        if (Math.Sign(wheel.MouseWheelDelta) != Math.Sign(_wheelDelta)) _wheelDelta = 0;
        _wheelDelta += wheel.MouseWheelDelta;
        var steps = _wheelDelta / notch;
        if (steps == 0) return;
        _wheelDelta -= steps * notch;
        Player.StepVolume(steps);
    }

    // Opens at once and closes a little later, so a short slip off the panel does not close it
    private void UpdateVolume()
    {
        _volumeClose.Stop();
        if (KeepVolumeOpen) ShowVolume(true);
        else if (_volumeOpen) _volumeClose.Start();
    }

    /// <summary>For closing the app, see <see cref="ShellPage.StopTimers"/>.</summary>
    public void StopTimers() => _volumeClose.Stop();

    private void ShowVolume(bool open)
    {
        if (_volumeOpen == open) return;
        _volumeOpen = open;
        VolumePanel.IsHitTestVisible = open;
        // Out of the speaker: the box beside it from the right, the pane above the buttons from below
        if (open && VolumePanel.Opacity == 0) Motion.Arrive(VolumePanel, x: VolumeBeside ? 12 : 0, y: VolumeBeside ? 0 : 12);
        Fade.To(VolumePanel, open ? 1 : 0);
        // Buttons left of the speaker lie where the box opens and above it: they make way, or they would cover the slider and
        // take its clicks
        if (!VolumeBeside) return;
        foreach (var covered in Options.Children.TakeWhile(part => part != Speaker))
        {
            covered.IsHitTestVisible = !open;
            Fade.To(covered, open ? 0 : 1);
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => Player.TogglePlayPause();
    private void Previous_Click(object sender, RoutedEventArgs e) => Player.Previous();
    private void Next_Click(object sender, RoutedEventArgs e) => Player.Next();
    private void Shuffle_Click(object sender, RoutedEventArgs e) => Player.IsShuffle = !Player.IsShuffle;
    private void Repeat_Click(object sender, RoutedEventArgs e) => Player.CycleRepeat();

    private void OnLikeChanged(object? sender, LikeChangedEventArgs e)
    {
        if (e.VideoId == Player.Current?.VideoId) UpdateRating();
    }

    private void UpdateRating()
    {
        var status = Player.Current is { } t ? _likes.Get(t.VideoId) : null;
        LikeIcon.IsOn = status == LikeStatus.Like;
        LikeButton.Background = Ui.ThumbFill(LikeIcon.IsOn);
        Connected.SetIsSelected(LikeButton, LikeIcon.IsOn);
        DislikeIcon.IsOn = status == LikeStatus.Dislike;
        DislikeButton.Background = Ui.ThumbFill(DislikeIcon.IsOn);
        Connected.SetIsSelected(DislikeButton, DislikeIcon.IsOn);
    }

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        if (Player.Current is { } t) _ = _likes.ToggleLikeAsync(t.VideoId);
    }

    /// <summary>Daumen runter springt wie im Web gleich zum nächsten Titel.</summary>
    private void Dislike_Click(object sender, RoutedEventArgs e)
    {
        if (Player.Current is not { } t) return;
        var wasDisliked = _likes.Get(t.VideoId) == LikeStatus.Dislike;
        _ = _likes.ToggleDislikeAsync(t.VideoId);
        if (!wasDisliked) Player.Next();
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (Player.Current is { } t) ContextMenus.ShowAtButton(ContextMenus.ForTrack(t), sender);
    }

    private void Mute_Click(object sender, RoutedEventArgs e) => Player.ToggleMute();
}
