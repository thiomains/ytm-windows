using YtmWindows.Core.Models;

namespace YtmWindows.Core;

/// <summary>
/// Seiten zum laufenden Titel aus den Tabs des Players (3A.6/3A.7). Die Browse-IDs stehen in der next-Antwort zum
/// Titel; die Seiten werden erst geladen, wenn ein Tab sie zeigt, und bleiben für die letzten Titel im Speicher.
/// Fehlgeschlagene Abrufe werden nicht gemerkt, der nächste Versuch fragt neu.
/// </summary>
public sealed class TrackPages(YouTubeMusicApi api)
{
    private const int Keep = 20;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<UpNext>> _tabs = [];
    private readonly Dictionary<string, Task<Lyrics?>> _lyrics = [];
    private readonly Dictionary<string, Task<ShelfPage?>> _related = [];
    private readonly LinkedList<string> _order = []; // zuletzt gefragt hinten

    /// <summary>Songtext des Titels; null, wenn es keinen gibt.</summary>
    public Task<Lyrics?> GetLyricsAsync(string videoId) => Cached(_lyrics, videoId, async () =>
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
            _related.Remove(old);
        }
    }
}
