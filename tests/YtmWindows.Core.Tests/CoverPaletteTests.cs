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

    [Fact]
    public void Dirty_hues_go_to_the_buttons_when_the_cover_has_a_cleaner_one()
    {
        // More green than purple, but dark green is no colour for a window
        var p = CoverPalette.FromPixels(Pixels((120, 150, 245, 0), (80, 180, 60, 250), (56, 255, 255, 255)));
        Near(HueOf(new Rgb(180, 60, 250)), HueOf(p.Frame));
        Near(HueOf(new Rgb(180, 60, 250)), HueOf(p.Container));
        Near(HueOf(new Rgb(150, 245, 0)), HueOf(p.Primary));
    }

    [Theory]
    [InlineData(250, 235, 90)] // yellow
    [InlineData(138, 206, 0)] // lime
    [InlineData(110, 70, 30)] // brown
    public void Covers_in_a_dirty_hue_give_almost_grey_surfaces_and_a_coloured_button(byte r, byte g, byte b)
    {
        var p = CoverPalette.FromPixels(Pixels((250, r, g, b), (6, 0, 0, 0)));
        Assert.All(new[] { p.Frame, p.Pane, p.Surface, p.Raised }, c => Assert.True(Chroma(c) < 0.03));
        Assert.True(Chroma(p.Container) < 0.05);
        Assert.True(Chroma(p.Primary) > Chroma(p.Container));
        Near(HueOf(new Rgb(r, g, b)), HueOf(p.Primary));
    }

    [Fact]
    public void A_small_spot_colours_the_buttons_of_a_grey_cover_only_a_little()
    {
        var spot = CoverPalette.FromPixels(Pixels((250, 20, 20, 20), (6, 216, 30, 44)));
        var half = CoverPalette.FromPixels(Pixels((128, 20, 20, 20), (128, 216, 30, 44)));
        Assert.InRange(Chroma(spot.Primary), 0.01, Chroma(half.Primary) * 0.6);
        Assert.True(Chroma(spot.Frame) < 0.01);
    }

    [Fact]
    public void Frame_and_panes_stay_quiet_on_the_strongest_cover()
    {
        for (var hue = 0; hue < 360; hue += 10)
        {
            var c = Oklab.Fit(0.7, 0.3, hue);
            var p = CoverPalette.FromPixels(Pixels((256, c.R, c.G, c.B)));
            Assert.True(Chroma(p.Frame) < 0.05 && Chroma(p.Pane) < 0.02, $"hue {hue}");
            Assert.True(Chroma(p.Container) < 0.08, $"container, hue {hue}");
        }
    }

    [Fact]
    public void Neighbouring_steps_can_be_told_apart_in_every_hue()
    {
        for (var hue = 0; hue < 360; hue += 10)
            foreach (var chroma in new[] { 0, 0.07 })
            {
                var p = CoverPalette.From(hue, chroma, hue, chroma);
                double[] steps = [.. new[] { p.Pane, p.Surface, p.Raised, p.Container }.Select(c => Oklab.From(c).L)];
                for (var i = 1; i < steps.Length; i++) Assert.True(steps[i] - steps[i - 1] >= 0.045, $"step {i}, hue {hue}");
                Assert.True(Oklab.From(p.Frame).L - steps[0] >= 0.06, $"frame, hue {hue}");
            }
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
            foreach (var strength in new[] { 0, 0.5, 1 })
            {
                var p = CoverPalette.From(hue, 0.07 * strength, (hue + 90) % 360, 0.1 * strength);
                Assert.True(white.Contrast(p.Container) >= 4.5, $"white on container, hue {hue}");
                Assert.True(p.OnContainer.Contrast(p.Container) >= 4.5, $"container, hue {hue}");
                Assert.True(p.TextSecondary.Contrast(p.Container) >= 4.5, $"secondary on container, hue {hue}");
                Assert.True(p.OnPrimary.Contrast(p.Primary) >= 4.5, $"primary, hue {hue}");
                Assert.True(p.OnPrimary.Contrast(p.PrimaryPressed) >= 4.5, $"pressed primary, hue {hue}");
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
            var (l, _, _) = Oklab.From(CoverPalette.From(hue, 0.07, hue, 0.1).Pane);
            Assert.InRange(l, 0.26, 0.29);
        }
    }
}
