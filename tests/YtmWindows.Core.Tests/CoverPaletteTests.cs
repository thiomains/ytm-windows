namespace YtmWindows.Core.Tests;

public class CoverPaletteTests
{
    private static byte[] Pixels(params (int Count, byte R, byte G, byte B)[] areas) =>
        [.. areas.SelectMany(a => Enumerable.Repeat(new[] { a.B, a.G, a.R, (byte)255 }, a.Count).SelectMany(p => p))];

    private static double HueOf(Rgb c) { var (_, a, b) = Oklab.From(c); return Oklab.Hue(a, b); }
    private static double Chroma(Rgb c) { var (_, a, b) = Oklab.From(c); return Math.Sqrt(a * a + b * b); }

    private static void Near(double expected, double hue, double by = 15) =>
        Assert.True(Math.Abs((hue - expected + 540) % 360 - 180) <= by, $"hue {hue:0} is not near {expected:0}");

    [Fact]
    public void Surfaces_take_the_main_colour_and_buttons_the_second()
    {
        // Night sky with an orange sun
        var p = CoverPalette.FromPixels(Pixels((200, 40, 45, 110), (40, 255, 125, 105)));
        Near(HueOf(new Rgb(40, 45, 110)), HueOf(p.Container));
        Near(HueOf(new Rgb(40, 45, 110)), HueOf(p.Frame));
        Near(HueOf(new Rgb(255, 125, 105)), HueOf(p.Primary));
    }

    [Fact]
    public void A_cover_in_one_colour_uses_it_for_the_buttons_too()
    {
        var p = CoverPalette.FromPixels(Pixels((100, 20, 120, 60)));
        Near(HueOf(p.Container), HueOf(p.Primary));
    }

    [Fact]
    public void A_few_stray_pixels_do_not_choose_the_button_colour()
    {
        var p = CoverPalette.FromPixels(Pixels((250, 20, 120, 60), (3, 250, 40, 40)));
        Near(HueOf(p.Container), HueOf(p.Primary));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    [InlineData(255)]
    public void Grey_covers_give_grey(byte grey)
    {
        var p = CoverPalette.FromPixels(Pixels((64, grey, grey, grey)));
        Assert.All(new[] { p.Frame, p.Pane, p.Container, p.Primary }, c => Assert.True(Chroma(c) < 0.01));
    }

    [Fact]
    public void An_empty_picture_gives_grey() => Assert.Equal(CoverPalette.From(0, 0, 0, 0), CoverPalette.FromPixels([]));

    [Fact]
    public void Text_is_readable_in_every_hue()
    {
        var white = new Rgb(255, 255, 255);
        for (var hue = 0; hue < 360; hue += 10)
        {
            var p = CoverPalette.From(hue, 0.115, hue + 90, 0.11);
            Assert.True(white.Contrast(p.Container) >= 4.5, $"white on container, hue {hue}");
            Assert.True(p.OnContainer.Contrast(p.Container) >= 4.5, $"container, hue {hue}");
            Assert.True(p.OnPrimary.Contrast(p.Primary) >= 4.5, $"primary, hue {hue}");
            Assert.True(p.TextSecondary.Contrast(p.Raised) >= 4.5, $"secondary on raised, hue {hue}");
            Assert.True(p.TextTertiary.Contrast(p.Pane) >= 4.5, $"tertiary on pane, hue {hue}");
            Assert.True(p.Primary.Contrast(p.Pane) >= 4.5, $"primary on pane, hue {hue}");
        }
    }

    [Fact]
    public void Panes_are_dark_grey_and_never_black()
    {
        for (var hue = 0; hue < 360; hue += 30)
        {
            var (l, _, _) = Oklab.From(CoverPalette.From(hue, 0.115, hue, 0.1).Pane);
            Assert.InRange(l, 0.26, 0.29);
        }
    }
}
