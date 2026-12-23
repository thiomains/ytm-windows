using System.Text.Json;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

public class CoverTintTests
{
    private static byte[] Pixels(params (byte R, byte G, byte B)[] colors) =>
        colors.SelectMany(c => new[] { c.B, c.G, c.R, (byte)255 }).ToArray();

    [Fact]
    public void Dominant_skips_near_black_and_near_white_pixels()
    {
        var px = Pixels((0, 0, 0), (255, 255, 255), (200, 40, 40), (180, 60, 40));
        Assert.Equal((190, 50, 40), CoverTint.Dominant(px));
    }

    [Fact]
    public void Dominant_falls_back_to_all_pixels_for_black_and_white_covers()
    {
        var px = Pixels((0, 0, 0), (255, 255, 255));
        Assert.Equal((127, 127, 127), CoverTint.Dominant(px));
    }

    [Fact]
    public void Dominant_of_nothing_is_black() => Assert.Equal((0, 0, 0), CoverTint.Dominant([]));

    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(250, 240, 120)]
    [InlineData(10, 10, 60)]
    [InlineData(128, 128, 128)]
    public void Tone_keeps_lightness_and_saturation_in_range(byte r, byte g, byte b)
    {
        var (tr, tg, tb) = CoverTint.Tone(r, g, b);
        var (_, s, l) = CoverTint.ToHsl(tr, tg, tb);
        Assert.InRange(l, CoverTint.MinLightness - 0.01, CoverTint.MaxLightness + 0.01);
        Assert.True(s <= CoverTint.MaxSaturation + 0.01);
    }

    [Fact]
    public void Tone_keeps_the_hue()
    {
        var (h, _, _) = CoverTint.ToHsl(40, 90, 220);
        var (tr, tg, tb) = CoverTint.Tone(40, 90, 220);
        var (th, _, _) = CoverTint.ToHsl(tr, tg, tb);
        Assert.Equal(h, th, 2);
    }

    [Fact]
    public void Grey_stays_grey()
    {
        var (r, g, b) = CoverTint.Tone(200, 200, 200);
        Assert.Equal(r, g);
        Assert.Equal(g, b);
    }

    [Fact]
    public void Halves_takes_each_side_of_the_picture_for_itself()
    {
        var px = Pixels((200, 40, 40), (200, 40, 40), (40, 40, 200), (200, 40, 40), (200, 40, 40), (40, 40, 200));
        var (left, right) = CoverTint.Halves(px, 3); // the middle column of an odd width counts to the right
        Assert.Equal(CoverTint.Tone(200, 40, 40), left);
        Assert.Equal(CoverTint.Tone(120, 40, 120), right);
    }

    [Fact]
    public void Playlist_header_has_description()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "playlist_liked.json")));
        var header = MusicParser.ParseTrackListPage(doc.RootElement).Header!;
        Assert.StartsWith("Hier wird nur Musik", header.Description);
    }

    [Fact]
    public void Album_header_without_description_has_none()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "album.json")));
        var header = MusicParser.ParseTrackListPage(doc.RootElement).Header!;
        Assert.Null(header.Description);
        Assert.Empty(header.AuthorThumbnails);
    }
}
