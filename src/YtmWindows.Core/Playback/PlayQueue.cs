using YtmWindows.Core.Models;

namespace YtmWindows.Core.Playback;

public enum RepeatMode { Off, All, One }

/// <summary>
/// Ein Platz in der Warteschlange. Eigene Identität, damit derselbe Titel mehrfach vorkommen darf
/// (z. B. „Als Nächstes abspielen“ für einen Titel, der später ohnehin kommt).
/// </summary>
public sealed class QueueEntry(Track track, bool isAutoplay = false)
{
    public Track Track { get; } = track;

    /// <summary>
    /// Von Autoplay angehängt (wie der abgesetzte Bereich im Web). Sobald der Titel an der Reihe ist,
    /// gehört er zur normalen Liste.
    /// </summary>
    public bool IsAutoplay { get; internal set; } = isAutoplay;

    /// <summary>Von YouTube vorgeschlagen (Mix, Autoplay), nicht selbst ausgesucht: ein Chip ersetzt solche Titel.</summary>
    public bool IsSuggested { get; internal set; } = isAutoplay;

    /// <summary>
    /// Selbst eingereiht („Als Nächstes“, „In die Wiedergabeliste“) und noch nicht dran. Nur mit
    /// <see cref="PlayQueue.QueueBeforeList"/>: Solche Titel laufen vor dem Rest der Liste.
    /// </summary>
    public bool IsQueued { get; internal set; }

    public override string ToString() => Track.Title;
}

/// <summary>
/// Reihenfolge der Wiedergabe ohne MediaPlayer, damit sie testbar bleibt. Hält die Liste zweimal:
/// in der ursprünglichen Reihenfolge und in der Abspielreihenfolge (mit Zufall gemischt). Autoplay-Titel
/// stehen immer hinter allen eigenen Titeln und werden nie gemischt.
/// </summary>
public sealed class PlayQueue(Random? random = null)
{
    private readonly Random _random = random ?? Random.Shared;
    private List<QueueEntry> _original = [];
    private List<QueueEntry> _order = [];
    private int _index = -1;

    /// <summary>Nach jeder Änderung an Reihenfolge, Inhalt oder aktuellem Titel (für das Warteschlangen-Panel).</summary>
    public event Action? Changed;

    /// <summary>Abspielreihenfolge (bei Zufall gemischt).</summary>
    public IReadOnlyList<QueueEntry> Entries => _order;

    public int Index => _index;
    public QueueEntry? CurrentEntry => _index >= 0 && _index < _order.Count ? _order[_index] : null;
    public Track? Current => CurrentEntry?.Track;
    public bool IsEmpty => _order.Count == 0;
    public bool IsShuffle { get; private set; }
    public RepeatMode Repeat { get; set; }

    /// <summary>
    /// An: „In die Wiedergabeliste“ reiht direkt hinter den laufenden und die schon eingereihten Titel ein, also
    /// vor den Rest von Album, Playlist oder Mix. Aus: erst hinter der ganzen Liste, nur vor Autoplay.
    /// </summary>
    public bool QueueBeforeList { get; set; }

    /// <summary>Titel nach dem aktuellen, ohne Wiederholen gerechnet.</summary>
    public int Remaining => _order.Count == 0 ? 0 : _order.Count - _index - 1;

    /// <summary>Anzahl der Autoplay-Titel, die noch nicht dran waren.</summary>
    public int AutoplayCount => _order.Count(e => e.IsAutoplay);

    public bool Contains(string videoId) => _order.Any(e => e.Track.VideoId == videoId);

    /// <summary>
    /// Ersetzt die Warteschlange. Nicht abspielbare Titel fallen weg. <paramref name="startIndex"/> &lt; 0
    /// oder ein nicht abspielbarer Starttitel: mit Zufall ein zufälliger, sonst der erste abspielbare.
    /// </summary>
    /// <returns>false, wenn kein Titel abspielbar ist (die alte Warteschlange bleibt dann).</returns>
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
        _order = shuffle ? Shuffled(start) : [.. entries];
        _index = _order.IndexOf(start);
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        _original = [];
        _order = [];
        _index = -1;
        Changed?.Invoke();
    }

    /// <summary>
    /// Zufall an/aus. An: aktueller Titel zuerst, alle übrigen eigenen Titel gemischt dahinter.
    /// Aus: zurück zur ursprünglichen Reihenfolge, der aktuelle Titel läuft weiter.
    /// </summary>
    public void SetShuffle(bool on)
    {
        if (IsShuffle == on) return;
        IsShuffle = on;
        if (CurrentEntry is not { } cur) return;
        _order = on ? Shuffled(cur) : [.. _original];
        _index = Math.Max(0, _order.IndexOf(cur));
        Changed?.Invoke();
    }

    /// <summary>„Als Nächstes abspielen“: direkt hinter den aktuellen Titel, auch bei Zufall.</summary>
    /// <returns>true, wenn die Warteschlange leer war und mit diesen Titeln neu beginnt.</returns>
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
    /// „In die Wiedergabeliste“. Mit <see cref="QueueBeforeList"/> hinter den laufenden und die schon eingereihten
    /// Titel, vor den Rest der Liste; sonst hinter die eigenen Titel, vor Autoplay (auch bei Zufall am Ende).
    /// </summary>
    /// <returns>true, wenn die Warteschlange leer war und mit diesen Titeln neu beginnt.</returns>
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
    /// Verlängert die Liste selbst (z. B. weitere Titel eines Mixes). Ohne Zufall hinten an, mit Zufall
    /// verteilt unter die kommenden eigenen Titel.
    /// </summary>
    /// <returns>true, wenn die Warteschlange leer war und mit diesen Titeln neu beginnt.</returns>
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
            // Zwischen dem aktuellen Titel (und den eingereihten) und dem Autoplay-Bereich einsortieren
            var start = QueueBeforeList ? QueuedEnd(_order, _index) : _index + 1;
            var end = FirstAutoplay(_order);
            _order.Insert(_random.Next(start, end + 1), e);
        }
        Changed?.Invoke();
        return false;
    }

    /// <summary>Hängt Autoplay-Titel in ihrer Reihenfolge ganz hinten an.</summary>
    public void AppendAutoplay(IEnumerable<Track> tracks)
    {
        var entries = tracks.Where(t => t.IsAvailable).Select(t => new QueueEntry(t, isAutoplay: true)).ToList();
        if (entries.Count == 0 || CurrentEntry is null) return;
        _order.AddRange(entries);
        _original.AddRange(entries);
        Changed?.Invoke();
    }

    /// <summary>
    /// Tauscht die kommenden vorgeschlagenen Titel gegen die eines Chips. Gespieltes, der laufende Titel und
    /// selbst Eingereihtes bleiben; was davon schon in der Liste steht, kommt nicht doppelt.
    /// </summary>
    /// <returns>false, wenn die neue Liste nichts Neues bringt (dann bleibt alles, wie es ist).</returns>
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

    /// <summary>Entfernt alle Autoplay-Titel, die noch nicht dran waren (Autoplay ausgeschaltet).</summary>
    public void ClearAutoplay()
    {
        _order.RemoveAll(e => e.IsAutoplay);
        _original.RemoveAll(e => e.IsAutoplay);
        Changed?.Invoke();
    }

    /// <summary>
    /// Nächster Titel. Am Ende mit „Alle wiederholen“ wieder von vorn, sonst false (der aktuelle Titel bleibt).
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

    /// <summary>Vorheriger Titel; am Anfang false.</summary>
    public bool MovePrevious()
    {
        if (_index <= 0) return false;
        _index--;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Springt zu diesem Platz (Klick im Panel). Ein Sprung in den Autoplay-Bereich macht alle Titel bis dahin zu
    /// normalen, damit Autoplay immer hinter den eigenen Titeln bleibt.
    /// </summary>
    /// <returns>false, wenn der Eintrag nicht (mehr) in der Warteschlange steht.</returns>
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
    /// Zieht einen Platz an die Stelle <paramref name="toIndex"/> der Abspielreihenfolge. Der laufende Titel läuft
    /// weiter, auch wenn andere an ihm vorbeiwandern. Autoplay bleibt hinten: Was vor einen eigenen Titel gerät,
    /// gehört danach selbst zur Liste. Bei Zufall ändert das nur die gemischte Reihenfolge.
    /// </summary>
    /// <param name="autoplay">
    /// Auf welcher Seite der Autoplay-Grenze der Platz abgelegt wurde; null behält seine Art.
    /// </param>
    /// <returns>false, wenn sich nichts ändert.</returns>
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
        // Ohne Zufall sind beide Reihenfolgen gleich, sonst würde Zufall an/aus das Umsortieren verwerfen
        _original = IsShuffle
            ? [.. _original.Where(e => !e.IsAutoplay), .. _order.Where(e => e.IsAutoplay)]
            : [.. _order];
        Changed?.Invoke();
        return true;
    }

    /// <summary>Entfernt einen Platz. Der laufende Titel bleibt immer stehen.</summary>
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

    /// <summary>Titel, der nach dem aktuellen käme (zum Vorladen).</summary>
    public Track? PeekNext() =>
        _index + 1 < _order.Count ? _order[_index + 1].Track
        : Repeat == RepeatMode.All && _order.Count > 0 ? _order[0].Track
        : null;

    private static List<QueueEntry> NewEntries(IEnumerable<Track> tracks, bool queued = false) =>
        tracks.Where(t => t.IsAvailable).Select(t => new QueueEntry(t) { IsQueued = queued }).ToList();

    /// <summary>Platz hinter dem Titel an <paramref name="at"/> und den direkt folgenden eingereihten Titeln.</summary>
    private static int QueuedEnd(List<QueueEntry> list, int at)
    {
        var i = at + 1;
        while (i < list.Count && list[i].IsQueued) i++;
        return i;
    }

    private bool StartWith(List<QueueEntry> entries)
    {
        // Die Titel sind jetzt selbst die Liste, nichts mehr davor einzureihen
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
        // Eingereihte Titel bleiben in ihrer Reihenfolge vorn, gemischt wird nur der Rest der Liste
        var queued = QueueBeforeList ? _original.Where(e => e.IsQueued && !ReferenceEquals(e, first)).ToArray() : [];
        var rest = _original.Where(e => !ReferenceEquals(e, first) && !e.IsAutoplay && !queued.Contains(e)).ToArray();
        _random.Shuffle(rest);
        return [first, .. queued, .. rest, .. _original.Where(e => e.IsAutoplay && !ReferenceEquals(e, first))];
    }
}
