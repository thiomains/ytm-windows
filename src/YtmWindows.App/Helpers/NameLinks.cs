using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using YtmWindows.App.Views;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Clickable artist and album names in a TextBlock (2F.7). Names without a page the app can show
/// (no browse ID, uploaded songs) stay plain text.
/// </summary>
public static class NameLinks
{
    /// <summary>"Artist • Album" of a song (player bar, playlist rows).</summary>
    public static readonly DependencyProperty TrackProperty = Register("Track");

    /// <summary>All artists, separated by commas (IReadOnlyList&lt;ArtistRef&gt;).</summary>
    public static readonly DependencyProperty ArtistsProperty = Register("Artists");

    /// <summary>The album (<see cref="AlbumRef"/>).</summary>
    public static readonly DependencyProperty AlbumProperty = Register("Album");

    private static DependencyProperty Register(string name) => DependencyProperty.RegisterAttached(
        name, typeof(object), typeof(NameLinks), new PropertyMetadata(null, (d, _) => Build((TextBlock)d)));

    public static object? GetTrack(TextBlock block) => block.GetValue(TrackProperty);
    public static void SetTrack(TextBlock block, object? value) => block.SetValue(TrackProperty, value);
    public static object? GetArtists(TextBlock block) => block.GetValue(ArtistsProperty);
    public static void SetArtists(TextBlock block, object? value) => block.SetValue(ArtistsProperty, value);
    public static object? GetAlbum(TextBlock block) => block.GetValue(AlbumProperty);
    public static void SetAlbum(TextBlock block, object? value) => block.SetValue(AlbumProperty, value);

    private static void Build(TextBlock block)
    {
        var track = GetTrack(block) as Track;
        var artists = track?.Artists ?? GetArtists(block) as IReadOnlyList<ArtistRef> ?? [];
        var album = track is null ? GetAlbum(block) as AlbumRef : track.Album;

        block.Inlines.Clear();
        foreach (var artist in artists)
        {
            if (block.Inlines.Count > 0) block.Inlines.Add(new Run { Text = ", " });
            block.Inlines.Add(Part(block, artist.Name, artist.BrowseId));
        }
        if (album is null) return;
        if (block.Inlines.Count > 0) block.Inlines.Add(new Run { Text = " • " });
        block.Inlines.Add(Part(block, album.Name, album.BrowseId));
    }

    private static Inline Part(TextBlock block, string name, string? browseId)
    {
        if (browseId is null || !ShellPage.CanOpenPage(browseId)) return new Run { Text = name };
        var link = new Hyperlink { UnderlineStyle = UnderlineStyle.None, Foreground = block.Foreground };
        link.Inlines.Add(new Run { Text = name });
        link.Click += (_, _) => ShellPage.Current?.OpenName(browseId, name);
        return link;
    }
}
