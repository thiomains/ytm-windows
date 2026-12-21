using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using YtmWindows.App.Views;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Klickbare Künstler- und Albumnamen in einem TextBlock (2F.7). Namen ohne Seite, die die App zeigen kann
/// (ohne Browse-ID, hochgeladene Titel), bleiben reiner Text.
/// </summary>
public static class NameLinks
{
    /// <summary>„Künstler • Album“ eines Titels (Player-Leiste, Playlist-Zeilen).</summary>
    public static readonly DependencyProperty TrackProperty = Register("Track");

    /// <summary>Alle Künstler, durch Komma getrennt (IReadOnlyList&lt;ArtistRef&gt;).</summary>
    public static readonly DependencyProperty ArtistsProperty = Register("Artists");

    /// <summary>Das Album (<see cref="AlbumRef"/>).</summary>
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
