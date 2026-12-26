using System.Collections.ObjectModel;

namespace YtmWindows.Core.Playback;

/// <summary>
/// Brings a displayed list in line with a target order without rebuilding it: existing rows stay
/// (including the scroll position), only what is missing is inserted, what is surplus removed, what has moved is moved.
/// Keys are compared by identity so that the same song may occur several times.
/// </summary>
public static class ListSync
{
    public static void Apply<TRow, TKey>(ObservableCollection<TRow> rows, IReadOnlyList<TKey> target,
        Func<TRow, TKey> keyOf, Func<TKey, TRow> create) where TKey : class
    {
        var wanted = new HashSet<TKey>(target, ReferenceEqualityComparer.Instance);
        var known = new Dictionary<TKey, TRow>(ReferenceEqualityComparer.Instance);
        var kept = 0;
        foreach (var row in rows)
            if (wanted.Contains(keyOf(row))) kept++;

        // Another list was started: clearing it once is faster than a thousand single removals
        if (kept == 0) rows.Clear();
        else
            for (var i = rows.Count - 1; i >= 0; i--)
                if (!wanted.Contains(keyOf(rows[i]))) rows.RemoveAt(i);
        foreach (var row in rows) known[keyOf(row)] = row;

        for (var i = 0; i < target.Count; i++)
        {
            if (i < rows.Count && ReferenceEquals(keyOf(rows[i]), target[i])) continue;
            if (!known.TryGetValue(target[i], out var row))
            {
                rows.Insert(i, create(target[i]));
                continue;
            }
            // A single row has moved down: move that row, not all the ones after it
            if (i + 1 < rows.Count && ReferenceEquals(keyOf(rows[i + 1]), target[i]))
            {
                var moved = keyOf(rows[i]);
                var to = i + 1;
                while (to < target.Count - 1 && !ReferenceEquals(target[to], moved)) to++;
                rows.Move(i, Math.Min(to, rows.Count - 1));
                if (ReferenceEquals(keyOf(rows[i]), target[i])) continue;
            }
            rows.Move(rows.IndexOf(row), i);
        }
    }
}
