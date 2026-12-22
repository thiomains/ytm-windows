using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using YtmWindows.Core.Models;
using YtmWindows.Core.Streams;

namespace YtmWindows.App.Helpers;

/// <summary>
/// <c>h:Preload.Song="{x:Bind PreloadId}"</c> on the root of a song template reports the song to
/// <see cref="VisibleSongPreloader"/> while it is on screen, and while the pointer is on it. Lists build rows ahead and reuse them, so neither
/// being loaded nor the data context says whether a row can be seen; the effective viewport does.
/// </summary>
public static class Preload
{
    public static readonly DependencyProperty SongProperty = DependencyProperty.RegisterAttached(
        "Song", typeof(string), typeof(Preload), new PropertyMetadata(null, OnSongChanged));

    public static string? GetSong(FrameworkElement element) => (string?)element.GetValue(SongProperty);
    public static void SetSong(FrameworkElement element, string? value) => element.SetValue(SongProperty, value);

    // What was reported for the element; also marks the elements that already have the handlers
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(object), typeof(Preload), new PropertyMetadata(null));

    private sealed class State
    {
        public bool IsVisible { get; set; }
        public string? Shown { get; set; }
        public bool HasPointer { get; set; }
        public string? Hovered { get; set; }
    }

    private static readonly VisibleSongPreloader Preloader = App.Services.GetRequiredService<VisibleSongPreloader>();

    /// <summary>Id of a song that can be prepared.</summary>
    public static string? PreloadId(this Track? track) =>
        track is { IsAvailable: true, VideoId.Length: > 0 } ? track.VideoId : null;

    private static void OnSongChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if (element.GetValue(StateProperty) is not State state)
        {
            state = new State();
            element.SetValue(StateProperty, state);
            element.EffectiveViewportChanged += (_, args) =>
            {
                var view = args.EffectiveViewport;
                // The middle must be visible, a sliver at the edge does not count
                double x = element.ActualWidth / 2, y = element.ActualHeight / 2;
                state.IsVisible = element.IsLoaded && x > 0 && y > 0
                    && x >= view.Left && x <= view.Right && y >= view.Top && y <= view.Bottom;
                Report(element, state);
            };
            element.Unloaded += (_, _) =>
            {
                state.IsVisible = state.HasPointer = false;
                Report(element, state);
            };
            // A touch has no hover, there it would only be the start of a tap or of scrolling
            element.PointerEntered += (_, args) => SetPointer(args.Pointer.PointerDeviceType != PointerDeviceType.Touch);
            element.PointerExited += (_, _) => SetPointer(false);
            element.PointerCanceled += (_, _) => SetPointer(false);
            void SetPointer(bool isOver)
            {
                state.HasPointer = isOver;
                Report(element, state);
            }
        }
        Report(element, state);
    }

    private static void Report(FrameworkElement element, State state)
    {
        var song = state.IsVisible ? GetSong(element) : null;
        if (song != state.Shown)
        {
            if (state.Shown is { } old) Preloader.Hide(old);
            state.Shown = song;
            if (song is not null) Preloader.Show(song);
        }

        var hovered = state.HasPointer ? GetSong(element) : null;
        if (hovered != state.Hovered)
        {
            if (state.Hovered is { } old) Preloader.Unhover(old);
            state.Hovered = hovered;
            if (hovered is not null) Preloader.Hover(hovered);
        }
    }
}
