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

    /// <summary>Name of the row for screen readers (the type name otherwise).</summary>
    public override string ToString() => Loc.Get("Autoplay.Text");
}

/// <summary>Eine Zeile im Warteschlangen-Panel.</summary>
public sealed partial class QueueRowViewModel(QueueEntry entry) : HoverViewModel
{
    private ImageSource? _cover;

    public QueueEntry Entry { get; } = entry;
    public Track Track => Entry.Track;
    public string Title => Track.Title;
    public string? PreloadId => Track.PreloadId();

    /// <summary>Name of the row for screen readers (the type name otherwise).</summary>
    public override string ToString() => Track.ArtistsText.Length > 0 ? $"{Title}, {Track.ArtistsText}" : Title;
    public string Duration => Ui.Duration(Track.Duration);
    public ImageSource? Cover => _cover ??= Ui.Image(Thumbnails.Best(Track.Thumbnails, 80), 40);

    /// <summary>Der laufende Platz (derselbe Titel kann mehrfach in der Liste stehen).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDuration), nameof(CanRemove))]
    public partial bool IsCurrent { get; set; }

    protected override void OnHoverChanged()
    {
        OnPropertyChanged(nameof(ShowDuration));
        OnPropertyChanged(nameof(CanRemove));
    }

    public bool ShowDuration => !IsHovered;
    public bool CanRemove => IsHovered && !IsCurrent;
}
