using YtmWindows.Core.Models;

namespace YtmWindows.Core.Playback;

public enum RepeatMode { Off, All, One }

/// <summary>
/// An entry in the queue. It has an identity of its own so that the same song may occur several times
/// (e.g. "Play next" for a song that comes later anyway).
/// </summary>
public sealed class QueueEntry(Track track, bool isAutoplay = false)
{
    public Track Track { get; } = track;

    /// <summary>
    /// Added by autoplay (like the separate section on the web). As soon as it is the song's turn,
    /// it belongs to the normal list.
    /// </summary>
    public bool IsAutoplay { get; internal set; } = isAutoplay;

    /// <summary>Suggested by YouTube (mix, autoplay), not chosen by the user: a chip replaces such songs.</summary>
    public bool IsSuggested { get; internal set; } = isAutoplay;

    /// <summary>
    /// Queued by the user ("Play next", "Add to queue") and not played yet. Only with
    /// <see cref="PlayQueue.QueueBeforeList"/>: such songs play before the rest of the list.
    /// </summary>
    public bool IsQueued { get; internal set; }

    public override string ToString() => Track.Title;
}

/// <summary>
/// Playback order without a MediaPlayer, so that it stays testable. Keeps the list twice:
/// in the original order and in the playback order (mixed with shuffle). Autoplay songs
/// are always after all of the user's songs and are never shuffled.
/// </summary>
public sealed class PlayQueue(Random? random = null)
{
    private readonly Random _random = random ?? Random.Shared;
    private List<QueueEntry> _original = [];
    private List<QueueEntry> _order = [];
    private int _index = -1;

    /// <summary>After every change to the order, the content or the current song (for the queue panel).</summary>
    public event Action? Changed;

    /// <summary>Playback order (mixed with shuffle).</summary>
    public IReadOnlyList<QueueEntry> Entries => _order;

    public int Index => _index;
    public QueueEntry? CurrentEntry => _index >= 0 && _index < _order.Count ? _order[_index] : null;
    public Track? Current => CurrentEntry?.Track;
    public bool IsEmpty => _order.Count == 0;
    public bool IsShuffle { get; private set; }

    /// <summary>The order comes from the device that <see cref="Follow"/> speaks of, and its changes refer to it.</summary>
    private bool _shuffledThere;
    public RepeatMode Repeat { get; set; }

    /// <summary>
    /// On: "Add to queue" inserts right after the current song and those already queued, so
    /// before the rest of the album, playlist or mix. Off: only after the whole list, just before autoplay.
    /// </summary>
    public bool QueueBeforeList { get; set; }

    /// <summary>Songs after the current one, not counting repeat.</summary>
    public int Remaining => _order.Count == 0 ? 0 : _order.Count - _index - 1;

    /// <summary>Number of autoplay songs that have not been played yet.</summary>
    public int AutoplayCount => _order.Count(e => e.IsAutoplay);

    public bool Contains(string videoId) => _order.Any(e => e.Track.VideoId == videoId);

    /// <summary>
    /// Replaces the queue. Songs that cannot be played are dropped. <paramref name="startIndex"/> &lt; 0
    /// or a first song that cannot be played: a random one with shuffle, otherwise the first playable one.
    /// </summary>
    /// <returns>false if no song is playable (the old queue then stays).</returns>
    public bool Start(IReadOnlyList<Track> tracks, int startIndex = 0, bool shuffle = false, bool suggested = false)
    {
        var entries = new List<QueueEntry>();
        QueueEntry? start = null;
        for (var i = 0; i < tracks.Count; i++)
        {
            if (!tracks[i].IsAvailable) continue;
            var e = new QueueEntry(tracks[i]) { IsSuggested = suggested };
            if (i == startIndex) start = e;
            entries.Add(e);
        }
        if (entries.Count == 0) return false;
        start ??= shuffle ? entries[_random.Next(entries.Count)] : entries[0];

        _original = entries;
        IsShuffle = shuffle;
        _shuffledThere = false;
        _order = shuffle ? Shuffled(start) : [.. entries];
        _index = _order.IndexOf(start);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Another device has changed its copy of the list from <paramref name="before"/> to <paramref name="after"/>: does the
    /// same here. Only the difference counts, so that shuffle, autoplay and the songs queued on this computer stay. The
    /// current song plays on in any case.
    /// </summary>
    /// <param name="asListed">
    /// The whole list was sent anew. In another order it was shuffled there: that is the order to play in, and the one here
    /// comes back when shuffle ends. With other songs it is another list, without shuffle.
    /// </param>
    public void Follow(IReadOnlyList<string> before, IReadOnlyList<Track> after, bool asListed = false)
    {
        if (CurrentEntry is not { } current) return;
        var playable = after.Where(t => t.IsAvailable).ToList();
        if (asListed && !before.SequenceEqual(after.Select(t => t.VideoId)))
        {
            if (before.Order().SequenceEqual(after.Select(t => t.VideoId).Order()))
            {
                if (IsShuffle && !_shuffledThere) _order = [.. _original];
                IsShuffle = _shuffledThere = true;
            }
            else SetShuffle(false);
        }
        after = playable;
        // The order that corresponds to the list there; without shuffle both are the same
        var list = _shuffledThere || !IsShuffle ? _order : _original;

        // Which entry is which song of the old list; the same song can be in it twice
        var free = list.Where(e => !e.IsAutoplay).GroupBy(e => e.Track.VideoId).ToDictionary(g => g.Key, g => new Queue<QueueEntry>(g));
        var old = before.Select(id => free.TryGetValue(id, out var q) && q.TryDequeue(out var e) ? e : null).ToArray();
        // YouTube puts a song that only this computer had into the list by itself as soon as it plays: that one is here already
        QueueEntry? Played(string id) => free.TryGetValue(id, out var q) && q.TryPeek(out var e) && _order.IndexOf(e) <= _index ? q.Dequeue() : null;
        if (old.All(e => e is null))
        {
            // Something else was started here in the meantime: only new songs matter
            var known = before.ToHashSet();
            AddToQueue([.. after.Where(t => !known.Contains(t.VideoId) && Played(t.VideoId) is null)]);
            return;
        }

        var kept = Common(before, [.. after.Select(t => t.VideoId)]);
        var placed = new QueueEntry?[after.Count];
        foreach (var (from, to) in kept) placed[to] = old[from];
        var stays = kept.Select(k => k.From).ToHashSet();
        var goes = kept.Select(k => k.To).ToHashSet();
        var taken = old.Where((e, i) => e is not null && !stays.Contains(i)).Select(e => e!).ToList();
        var wasAt = list.IndexOf(current);
        list.RemoveAll(taken.Contains);
        var next = new HashSet<QueueEntry> { current };

        for (var i = 0; i < after.Count; i++)
        {
            if (goes.Contains(i)) continue;
            var id = after[i].VideoId;
            var entry = taken.Find(e => e.Track.VideoId == id);
            var isNew = entry is null;
            if (entry is not null) taken.Remove(entry);
            else if (before.Contains(id) && before.Count(x => x == id) >= after.Count(t => t.VideoId == id)) continue; // moved there, removed here
            else if (Played(id) is { } played)
            {
                placed[i] = played;
                continue;
            }
            entry ??= new QueueEntry(after[i]);
            var previous = placed[..i].LastOrDefault(e => e is not null);
            placed[i] = entry;
            list.Insert(previous is null ? 0 : list.IndexOf(previous) + 1, entry);
            if (!IsShuffle) continue;
            if (_shuffledThere)
            {
                if (isNew) _original.Insert(previous is null ? 0 : _original.IndexOf(previous) + 1, entry);
                continue;
            }
            // In the shuffled order only "next" has a meaning; other new songs go anywhere, others that moved stay
            var isNext = previous is not null && next.Contains(previous) && next.Add(entry);
            if (ReferenceEquals(entry, current) || !isNew && !isNext) continue;
            if (!isNew)
            {
                _order.Remove(entry);
                _index = _order.IndexOf(current);
            }
            _order.Insert(isNext ? _order.IndexOf(previous!) + 1 : _random.Next(_index + 1, FirstAutoplay(_order) + 1), entry);
        }
        if (taken.Remove(current)) list.Insert(Math.Min(wasAt, list.Count), current);
        if (!IsShuffle) _original = [.. _order];
        else (_shuffledThere ? _original : _order).RemoveAll(taken.Contains);
        if (_shuffledThere && _order.SequenceEqual(_original)) IsShuffle = _shuffledThere = false; // back in order
        _index = _order.IndexOf(current);
        Changed?.Invoke();
    }

    /// <summary>The longest part that both lists have in common, in the same order: pairs of places.</summary>
    private static List<(int From, int To)> Common(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var pairs = new List<(int, int)>();
        int start = 0, endA = a.Count, endB = b.Count;
        while (start < endA && start < endB && a[start] == b[start]) { pairs.Add((start, start)); start++; }
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) pairs.Add((--endA, --endB));
        int n = endA - start, m = endB - start;
        if (n == 0 || m == 0 || (long)n * m > 4_000_000) return pairs; // too large: everything between counts as moved
        var length = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                length[i, j] = a[start + i] == b[start + j] ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
        for (int i = 0, j = 0; i < n && j < m;)
        {
            if (a[start + i] == b[start + j]) pairs.Add((start + i++, start + j++));
            else if (length[i + 1, j] >= length[i, j + 1]) i++;
            else j++;
        }
        return pairs;
    }

    public void Clear()
    {
        _original = [];
        _order = [];
        _index = -1;
        Changed?.Invoke();
    }

    /// <summary>
    /// Shuffle on/off. On: the current song first, all other songs of the user shuffled after it.
    /// Off: back to the original order, the current song goes on.
    /// </summary>
    public void SetShuffle(bool on)
    {
        if (IsShuffle == on) return;
        IsShuffle = on;
        _shuffledThere = false;
        if (CurrentEntry is not { } cur) return;
        _order = on ? Shuffled(cur) : [.. _original];
        _index = Math.Max(0, _order.IndexOf(cur));
        Changed?.Invoke();
    }

    /// <summary>"Play next": right after the current song, also with shuffle.</summary>
    /// <returns>true if the queue was empty and starts anew with these songs.</returns>
    public bool PlayNext(IEnumerable<Track> tracks)
    {
        var entries = NewEntries(tracks, queued: QueueBeforeList);
        if (entries.Count == 0) return false;
        if (CurrentEntry is not { } cur) return StartWith(entries);
        _order.InsertRange(_index + 1, entries);
        _original.InsertRange(_original.IndexOf(cur) + 1, entries);
        Changed?.Invoke();
        return false;
    }

    /// <summary>
    /// "Add to queue". With <see cref="QueueBeforeList"/> after the current song and those already queued,
    /// before the rest of the list; otherwise after the user's songs, before autoplay (at the end with shuffle, too).
    /// </summary>
    /// <returns>true if the queue was empty and starts anew with these songs.</returns>
    public bool AddToQueue(IEnumerable<Track> tracks)
    {
        var entries = NewEntries(tracks, queued: QueueBeforeList);
        if (entries.Count == 0) return false;
        if (CurrentEntry is not { } cur) return StartWith(entries);
        if (QueueBeforeList)
        {
            _order.InsertRange(QueuedEnd(_order, _index), entries);
            _original.InsertRange(QueuedEnd(_original, _original.IndexOf(cur)), entries);
            Changed?.Invoke();
            return false;
        }
        _order.InsertRange(FirstAutoplay(_order), entries);
        _original.InsertRange(FirstAutoplay(_original), entries);
        Changed?.Invoke();
        return false;
    }

    /// <summary>
    /// Extends the list itself (e.g. more songs of a mix). Without shuffle at the end, with shuffle
    /// spread among the user's upcoming songs.
    /// </summary>
    /// <returns>true if the queue was empty and starts anew with these songs.</returns>
    public bool Append(IEnumerable<Track> tracks, bool suggested = false)
    {
        var entries = NewEntries(tracks);
        if (entries.Count == 0) return false;
        foreach (var e in entries) e.IsSuggested = suggested;
        if (CurrentEntry is null) return StartWith(entries);
        _original.InsertRange(FirstAutoplay(_original), entries);
        if (!IsShuffle)
        {
            _order.InsertRange(FirstAutoplay(_order), entries);
            Changed?.Invoke();
            return false;
        }
        foreach (var e in entries)
        {
            // Insert between the current song (and the queued ones) and the autoplay section
            var start = QueueBeforeList ? QueuedEnd(_order, _index) : _index + 1;
            var end = FirstAutoplay(_order);
            _order.Insert(_random.Next(start, end + 1), e);
        }
        Changed?.Invoke();
        return false;
    }

    /// <summary>Appends autoplay songs at the very end in their order.</summary>
    public void AppendAutoplay(IEnumerable<Track> tracks)
    {
        var entries = tracks.Where(t => t.IsAvailable).Select(t => new QueueEntry(t, isAutoplay: true)).ToList();
        if (entries.Count == 0 || CurrentEntry is null) return;
        _order.AddRange(entries);
        _original.AddRange(entries);
        Changed?.Invoke();
    }

    /// <summary>
    /// Replaces the upcoming suggested songs with those of a chip. Played songs, the current song and
    /// those queued by the user stay; what is already in the list does not come twice.
    /// </summary>
    /// <returns>false if the new list brings nothing new (then everything stays as it is).</returns>
    public bool ReplaceUpcoming(IEnumerable<Track> tracks, bool autoplay)
    {
        if (CurrentEntry is null) return false;
        var dropped = _order.Skip(_index + 1).Where(e => e.IsSuggested).ToHashSet();
        var kept = _order.Where(e => !dropped.Contains(e)).Select(e => e.Track.VideoId).ToHashSet();
        var entries = tracks.Where(t => t.IsAvailable && kept.Add(t.VideoId))
            .Select(t => new QueueEntry(t, autoplay) { IsSuggested = true }).ToList();
        if (entries.Count == 0) return false;

        _order.RemoveAll(dropped.Contains);
        _original.RemoveAll(dropped.Contains);
        _order.InsertRange(autoplay ? _order.Count : FirstAutoplay(_order), entries);
        _original.InsertRange(autoplay ? _original.Count : FirstAutoplay(_original), entries);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Removes all autoplay songs that have not been played yet (autoplay switched off).</summary>
    public void ClearAutoplay()
    {
        _order.RemoveAll(e => e.IsAutoplay);
        _original.RemoveAll(e => e.IsAutoplay);
        Changed?.Invoke();
    }

    /// <summary>
    /// Next song. At the end with "repeat all" from the start again, otherwise false (the current song stays).
    /// </summary>
    public bool MoveNext()
    {
        if (_order.Count == 0) return false;
        if (_index + 1 < _order.Count) _index++;
        else if (Repeat == RepeatMode.All) _index = 0;
        else return false;
        _order[_index].IsAutoplay = false;
        _order[_index].IsQueued = false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Previous song; false at the start.</summary>
    public bool MovePrevious()
    {
        if (_index <= 0) return false;
        _index--;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Jumps to this entry (click in the panel). A jump into the autoplay section turns all songs up to it into
    /// normal ones, so that autoplay always stays after the user's songs.
    /// </summary>
    /// <returns>false if the entry is not in the queue (any more).</returns>
    public bool JumpTo(QueueEntry entry)
    {
        var i = _order.IndexOf(entry);
        if (i < 0) return false;
        _index = i;
        for (var k = 0; k <= i; k++) { _order[k].IsAutoplay = false; _order[k].IsQueued = false; }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Moves an entry to <paramref name="toIndex"/> in the playback order. The current song goes
    /// on even if others move past it. Autoplay stays at the end: what gets before one of the user's songs
    /// then belongs to the list itself. With shuffle this only changes the shuffled order.
    /// </summary>
    /// <param name="autoplay">
    /// On which side of the autoplay boundary the entry was dropped; null keeps its kind.
    /// </param>
    /// <returns>false if nothing changes.</returns>
    public bool Move(QueueEntry entry, int toIndex, bool? autoplay = null)
    {
        var from = _order.IndexOf(entry);
        if (from < 0) return false;
        toIndex = Math.Clamp(toIndex, 0, _order.Count - 1);
        var current = CurrentEntry;
        var suggested = (autoplay ?? entry.IsAutoplay) && !ReferenceEquals(entry, current);
        if (toIndex == from && suggested == entry.IsAutoplay) return false;

        entry.IsAutoplay = suggested;
        _order.RemoveAt(from);
        _order.Insert(toIndex, entry);
        if (current is not null) _index = _order.IndexOf(current);

        var lastOwn = _order.FindLastIndex(e => !e.IsAutoplay);
        for (var i = 0; i < lastOwn; i++) _order[i].IsAutoplay = false;
        // Without shuffle both orders are the same, otherwise shuffle on/off would discard the reordering
        _original = IsShuffle
            ? [.. _original.Where(e => !e.IsAutoplay), .. _order.Where(e => e.IsAutoplay)]
            : [.. _order];
        Changed?.Invoke();
        return true;
    }

    /// <summary>Removes an entry. The current song always stays.</summary>
    public bool Remove(QueueEntry entry)
    {
        var i = _order.IndexOf(entry);
        if (i < 0 || i == _index) return false;
        _order.RemoveAt(i);
        _original.Remove(entry);
        if (i < _index) _index--;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Song that would come after the current one (for preloading).</summary>
    public Track? PeekNext() =>
        _index + 1 < _order.Count ? _order[_index + 1].Track
        : Repeat == RepeatMode.All && _order.Count > 0 ? _order[0].Track
        : null;

    private static List<QueueEntry> NewEntries(IEnumerable<Track> tracks, bool queued = false) =>
        tracks.Where(t => t.IsAvailable).Select(t => new QueueEntry(t) { IsQueued = queued }).ToList();

    /// <summary>Place after the song at <paramref name="at"/> and the queued songs directly following it.</summary>
    private static int QueuedEnd(List<QueueEntry> list, int at)
    {
        var i = at + 1;
        while (i < list.Count && list[i].IsQueued) i++;
        return i;
    }

    private bool StartWith(List<QueueEntry> entries)
    {
        // The songs are the list themselves now, nothing left to queue before it
        foreach (var e in entries) e.IsQueued = false;
        _original = entries;
        _order = IsShuffle ? Shuffled(entries[0]) : [.. entries];
        _index = 0;
        Changed?.Invoke();
        return true;
    }

    private static int FirstAutoplay(List<QueueEntry> list)
    {
        var i = list.FindIndex(e => e.IsAutoplay);
        return i < 0 ? list.Count : i;
    }

    private List<QueueEntry> Shuffled(QueueEntry first)
    {
        // Queued songs stay at the front in their order, only the rest of the list is shuffled
        var queued = QueueBeforeList ? _original.Where(e => e.IsQueued && !ReferenceEquals(e, first)).ToArray() : [];
        var rest = _original.Where(e => !ReferenceEquals(e, first) && !e.IsAutoplay && !queued.Contains(e)).ToArray();
        _random.Shuffle(rest);
        return [first, .. queued, .. rest, .. _original.Where(e => e.IsAutoplay && !ReferenceEquals(e, first))];
    }
}
