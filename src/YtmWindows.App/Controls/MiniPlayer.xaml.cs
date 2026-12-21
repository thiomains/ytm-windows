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

/// <summary>Inhalt des Miniplayer-Fensters: Cover, Titel, Steuerung, Position. Nutzt denselben <see cref="PlaybackService"/>.</summary>
public sealed partial class MiniPlayer : UserControl
{
    private bool _updatingSlider;
    private bool _dragging;

    public PlaybackService Player { get; } = App.Services.GetRequiredService<PlaybackService>();
    private readonly LikeService _likes = App.Services.GetRequiredService<LikeService>();

    public FrameworkElement TitleBarArea => DragArea;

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
        Cover.Source = Ui.Image(Thumbnails.Best(Player.Current?.Thumbnails, 192), 96);
        UpdateRating();
    }

    private void UpdateRating()
    {
        var status = Player.Current is { } t ? _likes.Get(t.VideoId) : null;
        LikeIcon.Foreground = Ui.ActiveBrush(status == LikeStatus.Like);
        LikeIcon.Glyph = Ui.LikeGlyph(status == LikeStatus.Like);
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

    private void Expand_Click(object sender, RoutedEventArgs e) => MiniPlayerWindow.CloseMini();
}
