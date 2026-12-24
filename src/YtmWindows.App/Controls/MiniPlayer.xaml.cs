using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Controls;

/// <summary>
/// Content of the miniplayer window: cover, song and progress; buttons and time only while <see cref="ShowControls"/> says so.
/// Uses the same <see cref="PlaybackService"/> as the main window.
/// </summary>
public sealed partial class MiniPlayer : UserControl
{
    private bool _updatingSlider;
    private bool _dragging;
    private bool _controls;

    public PlaybackService Player { get; } = App.Services.GetRequiredService<PlaybackService>();
    private readonly LikeService _likes = App.Services.GetRequiredService<LikeService>();

    public FrameworkElement TitleBarArea => DragArea;

    /// <summary>What takes the pointer itself; everywhere else it moves the window.</summary>
    public FrameworkElement[] Clickable => [Buttons, CloseButton, SeekSlider];

    public MiniPlayer()
    {
        InitializeComponent();
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _dragging = true), true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndDrag()), true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndDrag()), true);
        Loaded += (_, _) =>
        {
            Player.PropertyChanged += OnPlayerChanged;
            _likes.Changed += OnLikeChanged;
            UpdateTrack();
        };
        Unloaded += (_, _) =>
        {
            Player.PropertyChanged -= OnPlayerChanged;
            _likes.Changed -= OnLikeChanged;
        };
    }

    /// <summary>
    /// Fades buttons and time in or out; a change on the way turns it round. They take clicks from the first moment, hidden ones take none:
    /// a tap would hit something nobody saw.
    /// </summary>
    public void ShowControls(bool show)
    {
        if (show == _controls) return;
        _controls = show;
        foreach (var part in (UIElement[])[Controls, CloseButton])
        {
            part.IsHitTestVisible = show;
            if (IsLoaded) Fade.To(part, show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 120 : 180));
            else part.Opacity = show ? 1 : 0;
        }
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaybackService.Current)) { UpdateTrack(); return; }
        if (e.PropertyName != nameof(PlaybackService.PositionSeconds) || _dragging) return;
        _updatingSlider = true;
        SeekSlider.Value = Player.PositionSeconds;
        _updatingSlider = false;
    }

    private void UpdateTrack()
    {
        Cover.Source = Ui.SquareCover(Player.Current?.Thumbnails, 96);
        UpdateRating();
    }

    private void UpdateRating()
    {
        var status = Player.Current is { } t ? _likes.Get(t.VideoId) : null;
        LikeIcon.IsOn = status == LikeStatus.Like;
        DislikeIcon.IsOn = status == LikeStatus.Dislike;
    }

    private void OnLikeChanged(object? sender, LikeChangedEventArgs e)
    {
        if (e.VideoId == Player.Current?.VideoId) UpdateRating();
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        Player.Seek(SeekSlider.Value);
    }

    private void Seek_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingSlider || _dragging) return;
        if (Math.Abs(e.NewValue - Player.PositionSeconds) > 1.5) Player.Seek(e.NewValue);
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => Player.TogglePlayPause();
    private void Previous_Click(object sender, RoutedEventArgs e) => Player.Previous();
    private void Next_Click(object sender, RoutedEventArgs e) => Player.Next();

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        if (Player.Current is { } t) _ = _likes.ToggleLikeAsync(t.VideoId);
    }

    // As in the player bar: on to the next song, unless the click takes the thumbs down back
    private void Dislike_Click(object sender, RoutedEventArgs e)
    {
        if (Player.Current is not { } t) return;
        var wasDisliked = _likes.Get(t.VideoId) == LikeStatus.Dislike;
        _ = _likes.ToggleDislikeAsync(t.VideoId);
        if (!wasDisliked) Player.Next();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => MiniPlayerWindow.CloseMini();
}
