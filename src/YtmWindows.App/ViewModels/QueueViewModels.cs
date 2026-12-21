using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.ViewModels;

/// <summary>Trennzeile vor den Autoplay-Titeln, mit dem Schalter.</summary>
public sealed partial class AutoplayHeaderViewModel(PlaybackService playback) : ObservableObject
{
    public PlaybackService Playback { get; } = playback;

    [ObservableProperty]
    public partial string Hint { get; set; } = "";
}

/// <summary>A line of synced lyrics; a longer instrumental part shows a note.</summary>
public sealed partial class LyricsLineViewModel(LyricsLine line) : ObservableObject
{
    public TimeSpan Start => line.Start;
    public string Text => line.Text.Length > 0 ? line.Text : "\u266A";

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    public override string ToString() => Text; // name of the row for screen readers
}

/// <summary>Eine Zeile im Warteschlangen-Panel.</summary>
public sealed partial class QueueRowViewModel(QueueEntry entry) : ObservableObject
{
    private ImageSource? _cover;

    public QueueEntry Entry { get; } = entry;
    public Track Track => Entry.Track;
    public string Title => Track.Title;
    public string Duration => Ui.Duration(Track.Duration);
    public ImageSource? Cover => _cover ??= Ui.Image(Thumbnails.Best(Track.Thumbnails, 80), 40);

    /// <summary>Der laufende Platz (derselbe Titel kann mehrfach in der Liste stehen).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDuration), nameof(CanRemove))]
    public partial bool IsCurrent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDuration), nameof(CanRemove))]
    public partial bool IsHovered { get; set; }

    public bool ShowDuration => !IsHovered;
    public bool CanRemove => IsHovered && !IsCurrent;
}
