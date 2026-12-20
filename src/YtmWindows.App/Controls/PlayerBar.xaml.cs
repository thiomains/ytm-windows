using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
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
    private double _volumeBeforeMute = 80;

    public PlaybackService Player { get; } = App.Services.GetRequiredService<PlaybackService>();
    private readonly LikeService _likes = App.Services.GetRequiredService<LikeService>();

    /// <summary>Elemente, die in der Titelleiste anklickbar bleiben müssen.</summary>
    public IEnumerable<FrameworkElement> InteractiveElements => [Transport, Lcd, VolumePanel];

    public PlayerBar()
    {
        InitializeComponent();
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _dragging = true), true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndDrag()), true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndDrag()), true);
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

    private void Queue_Click(object sender, RoutedEventArgs e) => ShellPage.Current?.ToggleQueue();
    private void Cover_Click(object sender, RoutedEventArgs e) => ShellPage.Current?.ToggleNowPlaying();

    /// <summary>Knopf rot, solange das Warteschlangen-Panel offen ist.</summary>
    public void ShowQueueOpen(bool open) => QueueIcon.Foreground = Ui.ActiveBrush(open);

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
        LikeIcon.Foreground = Ui.ActiveBrush(status == LikeStatus.Like);
        DislikeIcon.Foreground = Ui.ActiveBrush(status == LikeStatus.Dislike);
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
        if (Player.Current is { } t) ContextMenus.ForTrack(t).ShowAt((FrameworkElement)sender);
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if (Player.Volume > 0) { _volumeBeforeMute = Player.Volume; Player.Volume = 0; }
        else Player.Volume = _volumeBeforeMute;
    }
}
