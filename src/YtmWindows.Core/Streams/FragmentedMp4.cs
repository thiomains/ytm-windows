using System.Buffers.Binary;

namespace YtmWindows.Core.Streams;

/// <summary>
/// Corrects the header of fragmented MP4 files (DASH m4a from YouTube) so that Media Foundation plays them.
/// YouTube writes the full duration of the song into the edit list (moov/trak/edts/elst). Because the moov of a
/// fragmented MP4 contains no samples itself, Media Foundation maps the edit to an empty track:
/// it reports MediaOpened with the full duration and MediaEnded right after it, without sound.
/// According to ISO/IEC 14496-12, segment duration 0 means "until the end of all fragments" in fragmented files;
/// the start offset (media_time, encoder delay) is kept. Tried on 2026-12-19 with
/// YouTube Music uploads (only m4a/mp4a.40.2): the original ends at once, the corrected one plays and seeks normally.
/// </summary>
public static class FragmentedMp4
{
    /// <summary>
    /// Sets the segment duration of all edits in <paramref name="head"/> (the first bytes of the file) to 0
    /// if the file is a fragmented MP4 (moov with mvex). Returns whether something was changed.
    /// Other formats (WebM etc.) and incomplete headers stay unchanged.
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

    /// <summary>elst content: version/flags (4), count (4), per entry duration, media_time (v0: 4 each, v1: 8 each), rate (4).</summary>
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
            if (mediaTime < 0) continue; // an empty edit (pause at the start) keeps its duration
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

    /// <summary>Content ranges (without header) of all completely contained boxes of a type on this level.</summary>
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
            else if (size == 0) size = data.Length - pos; // reaches to the end
            if (size < header || pos + size > data.Length) break; // broken or not completely in the buffer

            if (data[pos + 4] == type[0] && data[pos + 5] == type[1] && data[pos + 6] == type[2] && data[pos + 7] == type[3])
                result.Add((pos + header, pos + (int)size));
            pos += (int)size;
        }
        return result;
    }
}
