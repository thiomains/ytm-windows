using YtmWindows.Core.Models;

namespace YtmWindows.Core;

/// <summary>
/// Seiten zum laufenden Titel aus den Tabs des Players (3A.6/3A.7). Die Browse-IDs stehen in der next-Antwort zum
/// Titel; die Seiten werden erst geladen, wenn ein Tab sie zeigt, und bleiben für die letzten Titel im Speicher.
/// Fehlgeschlagene Abrufe werden nicht gemerkt, der nächste Versuch fragt neu.
/// </summary>
public sealed class TrackPages(YouTubeMusicApi api, LrcLibClient lrclib)
{
    private const int Keep = 20;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<UpNext>> _tabs = [];
    private readonly Dictionary<string, Task<Lyrics?>> _lyrics = [];
    private readonly Dictionary<string, Task<Lyrics?>> _synced = [];
    private readonly Dictionary<string, Task<ShelfPage?>> _related = [];
    private readonly LinkedList<string> _order = []; // zuletzt gefragt hinten

    /// <summary>
    /// Lyrics of a song: with <paramref name="synced"/> the time-stamped ones from LRCLIB if there are any, otherwise
    /// the plain text from YouTube Music. Null if neither has them.
    /// </summary>
    public async Task<Lyrics?> GetLyricsAsync(Track track, bool synced)
    {
        if (synced)
        {
            try
            {
                // An unknown length is not remembered as "no lyrics": the player may know it by the next call
                if (await LengthAsync(track).ConfigureAwait(false) is { } length
                    && await Cached(_synced, track.VideoId, () => LoadSyncedAsync(track, length)).ConfigureAwait(false) is { } lyrics) return lyrics;
            }
            catch (Exception ex) { Log.Error($"Could not load synced lyrics for {track.VideoId}", ex); }
        }
        return await GetPlainLyricsAsync(track.VideoId).ConfigureAwait(false);
    }

    // Tiles and artist pages carry no length; the player tabs usually do
    private async Task<TimeSpan?> LengthAsync(Track track) =>
        track.Duration ?? (await TabsAsync(track.VideoId).ConfigureAwait(false))
            .Tracks.FirstOrDefault(t => t.VideoId == track.VideoId)?.Duration;

    private async Task<Lyrics?> LoadSyncedAsync(Track track, TimeSpan length)
    {
        if (track.Artists.Count == 0) return null;
        var lines = await lrclib.FindAsync(track.Title, track.Artists[0].Name, length).ConfigureAwait(false);
        return lines is null ? null : new Lyrics(string.Join('\n', lines.Select(l => l.Text)), null, lines);
    }

    private Task<Lyrics?> GetPlainLyricsAsync(string videoId) => Cached(_lyrics, videoId, async () =>
        await TabsAsync(videoId).ConfigureAwait(false) is { LyricsBrowseId: { } id }
            ? await api.GetLyricsAsync(id).ConfigureAwait(false)
            : null);

    /// <summary>Regale aus „Ähnliche Titel“ (Titel, Playlists, Künstler); null, wenn der Tab fehlt.</summary>
    public Task<ShelfPage?> GetRelatedAsync(string videoId) => Cached(_related, videoId, async () =>
        await TabsAsync(videoId).ConfigureAwait(false) is { RelatedBrowseId: { } id }
            ? await api.GetShelfPageAsync(id).ConfigureAwait(false)
            : null);

    private Task<UpNext> TabsAsync(string videoId) => Cached(_tabs, videoId, () => api.GetUpNextAsync(videoId));

    private Task<T> Cached<T>(Dictionary<string, Task<T>> cache, string videoId, Func<Task<T>> load)
    {
        lock (_gate)
        {
            Touch(videoId);
            if (cache.TryGetValue(videoId, out var task) && !task.IsFaulted && !task.IsCanceled) return task;
            return cache[videoId] = load();
        }
    }

    private void Touch(string videoId)
    {
        _order.Remove(videoId);
        _order.AddLast(videoId);
        while (_order.Count > Keep)
        {
            var old = _order.First!.Value;
            _order.RemoveFirst();
            _tabs.Remove(old);
            _lyrics.Remove(old);
            _synced.Remove(old);
            _related.Remove(old);
        }
    }
}
