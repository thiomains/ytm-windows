using System.Collections.ObjectModel;

namespace YtmWindows.Core.Playback;

/// <summary>
/// Gleicht eine angezeigte Liste an eine Zielreihenfolge an, ohne sie neu aufzubauen: Vorhandene Zeilen bleiben
/// (samt Scrollposition), nur Fehlendes wird eingefügt, Überzähliges entfernt, Umgestelltes verschoben.
/// Schlüssel werden nach Identität verglichen, damit derselbe Titel mehrfach vorkommen darf.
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

        // Andere Liste gestartet: einmal leeren ist schneller als tausend einzelne Löschungen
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
            // Eine einzelne Zeile ist nach unten gewandert: sie selbst verschieben, nicht alle nach ihr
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
