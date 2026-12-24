namespace YtmWindows.Core.Tests;

public class LyricsRowsTests
{
    // Two lines, an instrumental part, one line in two rows
    private static readonly double?[] Texts = [40, 40, null, 80];
    private static readonly LyricsRows Plain = new(Texts, new(1, 18, 18, 42, 42));
    private static readonly LyricsRows Grown = new(Texts, new(0.75, 20, 50, 26, 120));

    [Fact]
    public void Nothing_moves_when_all_lines_have_one_size()
    {
        for (var current = -1; current < Plain.Count; current++)
            for (var line = 0; line < Plain.Count; line++)
                Assert.Equal(0, Plain.Shift(line, current));
        Assert.Equal([29, 87, 137, 207], Enumerable.Range(0, 4).Select(Plain.RestCenter));
        Assert.Equal(256, Plain.Height);
    }

    [Fact]
    public void Lines_after_the_current_one_make_way_for_it()
    {
        // 40 * 0.75 + 20 = 50 high at rest, 90 while it is sung
        Assert.Equal([0, 20, 40, 40], Enumerable.Range(0, 4).Select(line => Grown.Shift(line, 1)));
        Assert.All(Enumerable.Range(0, 4), line => Assert.Equal(0, Grown.Shift(line, -1)));
    }

    [Theory]
    [InlineData(0, 90)]
    [InlineData(1, 90)]
    [InlineData(2, 120)]
    [InlineData(3, 130)]
    public void Current_line_gets_its_room_between_its_neighbours(int current, double room)
    {
        if (current > 0)
            Assert.Equal(room / 2, Grown.Center(current, current) - Grown.Center(current - 1, current) - Grown.RestHeight(current - 1) / 2, 6);
        if (current + 1 < Grown.Count)
            Assert.Equal(room / 2, Grown.Center(current + 1, current) - Grown.Center(current, current) - Grown.RestHeight(current + 1) / 2, 6);
        Assert.True(Grown.Center(current, current) + room / 2 <= Grown.Height);
    }

    [Fact]
    public void No_lines_need_no_room() => Assert.Equal(0, new LyricsRows([], new(1, 18, 18, 42, 42)).Height);
}
