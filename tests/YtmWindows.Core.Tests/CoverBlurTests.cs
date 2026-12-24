namespace YtmWindows.Core.Tests;

public class CoverBlurTests
{
    private static byte[] Cover(Func<int, int, (byte R, byte G, byte B)> color, int size = 16)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var (r, g, b) = color(x, y);
                (pixels[(y * size + x) * 4], pixels[(y * size + x) * 4 + 1], pixels[(y * size + x) * 4 + 2], pixels[(y * size + x) * 4 + 3]) = (b, g, r, 255);
            }
        return pixels;
    }

    [Fact]
    public void One_colour_stays_one_colour()
    {
        var soft = CoverBlur.Soften(Cover((_, _) => (60, 20, 20)), 16, 40);
        Assert.Equal(40 * 40 * 4, soft.Length);
        for (var i = 0; i < soft.Length; i += 4) Assert.Equal(soft.AsSpan(0, 4), soft.AsSpan(i, 4));
        Assert.Equal(255, soft[3]);
        Assert.True(soft[2] > soft[1] && soft[1] == soft[0]);
    }

    [Fact]
    public void White_gets_dark_enough_for_white_text() =>
        Assert.All(CoverBlur.Soften(Cover((_, _) => (255, 255, 255)), 16, 32).Where((_, i) => i % 4 != 3),
            v => Assert.InRange(v, 90, (byte)Math.Round(255 * CoverBlur.MaxLightness)));

    [Fact]
    public void A_hard_edge_becomes_a_long_way_without_steps()
    {
        const int to = 64;
        var soft = CoverBlur.Soften(Cover((x, _) => x < 8 ? ((byte)120, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)120)), 16, to);
        var red = Enumerable.Range(0, to).Select(x => (int)soft[(to / 2 * to + x) * 4 + 2]).ToArray();
        Assert.True(red[0] > 110 && red[^1] < 10);
        for (var x = 1; x < to; x++) Assert.InRange(red[x - 1] - red[x], 0, 10);
    }

    [Fact]
    public void Another_size_than_said_is_refused() =>
        Assert.Throws<ArgumentException>(() => CoverBlur.Soften(new byte[12], 16, 32));
}
