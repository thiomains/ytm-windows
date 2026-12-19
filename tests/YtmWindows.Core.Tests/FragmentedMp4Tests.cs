using System.Buffers.Binary;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public class FragmentedMp4Tests
{
    /// <summary>ftyp + moov eines echten DASH-m4a von YouTube Music (Upload, nur mp4a.40.2), Dauer 214 s.</summary>
    internal static byte[] DashHead() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "dash_m4a_head.bin"));

    private static int Find(byte[] data, string type) =>
        data.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(type)) - 4;

    [Fact]
    public void Clears_edit_list_duration_of_dash_m4a_and_keeps_the_rest()
    {
        var original = DashHead();
        var head = (byte[])original.Clone();
        var elst = Find(head, "elst");
        Assert.Equal(0x00900ea0u, BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(elst + 16))); // volle Dauer: daran scheitert Media Foundation

        Assert.True(FragmentedMp4.FixEditLists(head));

        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(elst + 16)));
        Assert.Equal(1600, BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(elst + 20))); // Encoder-Vorlauf bleibt
        var changed = Enumerable.Range(0, head.Length).Where(i => head[i] != original[i]).ToArray();
        Assert.All(changed, i => Assert.InRange(i, elst + 16, elst + 19));
        Assert.False(FragmentedMp4.FixEditLists(head)); // zweiter Aufruf ändert nichts mehr
    }

    [Fact]
    public void Leaves_non_fragmented_mp4_alone()
    {
        var head = DashHead();
        var mvex = Find(head, "mvex");
        "free"u8.CopyTo(head.AsSpan(mvex + 4));
        var before = (byte[])head.Clone();

        Assert.False(FragmentedMp4.FixEditLists(head));
        Assert.Equal(before, head);
    }

    [Fact]
    public void Ignores_webm_and_truncated_heads()
    {
        byte[] webm = [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0xF7, 0x81, 0x01];
        Assert.False(FragmentedMp4.FixEditLists(webm));

        var cut = DashHead()[..300]; // moov reicht über das Pufferende hinaus
        var before = (byte[])cut.Clone();
        Assert.False(FragmentedMp4.FixEditLists(cut));
        Assert.Equal(before, cut);

        Assert.False(FragmentedMp4.FixEditLists([]));
    }

    [Fact]
    public void Handles_version_1_edit_list()
    {
        // ftyp + moov(mvex, trak(edts(elst v1 mit einem Eintrag)))
        var elst = new byte[8 + 8 + 8 + 8 + 4];
        BinaryPrimitives.WriteUInt32BigEndian(elst, (uint)elst.Length);
        "elst"u8.CopyTo(elst.AsSpan(4));
        elst[8] = 1; // Version 1
        BinaryPrimitives.WriteUInt32BigEndian(elst.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt64BigEndian(elst.AsSpan(16), 9_440_928);
        BinaryPrimitives.WriteInt64BigEndian(elst.AsSpan(24), 1600);
        BinaryPrimitives.WriteUInt32BigEndian(elst.AsSpan(32), 0x00010000);
        var file = Box("ftyp", "dash"u8.ToArray()).Concat(Box("moov", [.. Box("mvex", []), .. Box("trak", Box("edts", elst))])).ToArray();

        Assert.True(FragmentedMp4.FixEditLists(file));

        var e = Find(file, "elst");
        Assert.Equal(0ul, BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(e + 16)));
        Assert.Equal(1600, BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(e + 24)));
    }

    private static byte[] Box(string type, byte[] content)
    {
        var box = new byte[8 + content.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        content.CopyTo(box, 8);
        return box;
    }
}
