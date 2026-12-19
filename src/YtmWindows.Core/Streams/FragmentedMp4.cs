using System.Buffers.Binary;

namespace YtmWindows.Core.Streams;

/// <summary>
/// Korrigiert den Kopf von fragmentierten MP4-Dateien (DASH-m4a von YouTube), damit Media Foundation sie abspielt.
/// YouTube schreibt in die Edit-List (moov/trak/edts/elst) die volle Titeldauer. Weil das moov eines
/// fragmentierten MP4 selbst keine Samples enthält, bildet Media Foundation das Edit auf eine leere Spur ab:
/// Es meldet MediaOpened mit voller Dauer und sofort danach MediaEnded, ohne Ton.
/// Segmentdauer 0 heißt laut ISO/IEC 14496-12 bei fragmentierten Dateien „bis zum Ende aller Fragmente“;
/// der Startversatz (media_time, Encoder-Vorlauf) bleibt erhalten. Ausprobiert am 2026-12-19 mit
/// YouTube-Music-Uploads (nur m4a/mp4a.40.2): Original endet sofort, korrigiert läuft und spult normal.
/// </summary>
public static class FragmentedMp4
{
    /// <summary>
    /// Setzt in <paramref name="head"/> (die ersten Bytes der Datei) die Segmentdauer aller Edits auf 0,
    /// falls die Datei ein fragmentiertes MP4 ist (moov mit mvex). Gibt zurück, ob etwas geändert wurde.
    /// Andere Formate (WebM usw.) und unvollständige Köpfe bleiben unverändert.
    /// </summary>
    public static bool FixEditLists(Span<byte> head)
    {
        if (!TryFindBox(head, "ftyp", out _, out _)) return false;
        if (!TryFindBox(head, "moov", out var moovStart, out var moovEnd)) return false;
        var moov = head[moovStart..moovEnd];
        if (!TryFindBox(moov, "mvex", out _, out _)) return false;

        var changed = false;
        foreach (var (trakStart, trakEnd) in Boxes(moov, "trak"))
        {
            var trak = moov[trakStart..trakEnd];
            foreach (var (edtsStart, edtsEnd) in Boxes(trak, "edts"))
            {
                var edts = trak[edtsStart..edtsEnd];
                foreach (var (elstStart, elstEnd) in Boxes(edts, "elst"))
                    changed |= ClearSegmentDurations(edts[elstStart..elstEnd]);
            }
        }
        return changed;
    }

    /// <summary>elst-Inhalt: Version/Flags (4), Anzahl (4), je Eintrag Dauer, media_time (v0: je 4, v1: je 8), Rate (4).</summary>
    private static bool ClearSegmentDurations(Span<byte> elst)
    {
        if (elst.Length < 8) return false;
        var version = elst[0];
        if (version > 1) return false;
        var count = BinaryPrimitives.ReadUInt32BigEndian(elst[4..]);
        var field = version == 1 ? 8 : 4;
        var entrySize = 2 * field + 4;
        if (count > (uint)((elst.Length - 8) / entrySize)) return false;

        var changed = false;
        for (var i = 0; i < (int)count; i++)
        {
            var entry = elst.Slice(8 + i * entrySize, entrySize);
            var duration = entry[..field];
            var mediaTime = version == 1
                ? BinaryPrimitives.ReadInt64BigEndian(entry[field..])
                : BinaryPrimitives.ReadInt32BigEndian(entry[field..]);
            if (mediaTime < 0) continue; // leeres Edit (Pause am Anfang) behält seine Dauer
            if (duration.IndexOfAnyExcept((byte)0) < 0) continue;
            duration.Clear();
            changed = true;
        }
        return changed;
    }

    private static bool TryFindBox(ReadOnlySpan<byte> data, string type, out int contentStart, out int end)
    {
        foreach (var (s, e) in Boxes(data, type))
        {
            contentStart = s;
            end = e;
            return true;
        }
        contentStart = end = 0;
        return false;
    }

    /// <summary>Inhaltsbereiche (ohne Kopf) aller vollständig enthaltenen Boxen eines Typs auf dieser Ebene.</summary>
    private static List<(int Start, int End)> Boxes(ReadOnlySpan<byte> data, string type)
    {
        var result = new List<(int, int)>();
        var pos = 0;
        while (pos + 8 <= data.Length)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            var header = 8;
            if (size == 1)
            {
                if (pos + 16 > data.Length) break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(data[(pos + 8)..]);
                header = 16;
            }
            else if (size == 0) size = data.Length - pos; // reicht bis zum Ende
            if (size < header || pos + size > data.Length) break; // kaputt oder nicht ganz im Puffer

            if (data[pos + 4] == type[0] && data[pos + 5] == type[1] && data[pos + 6] == type[2] && data[pos + 7] == type[3])
                result.Add((pos + header, pos + (int)size));
            pos += (int)size;
        }
        return result;
    }
}
