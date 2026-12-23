using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using YtmWindows.Core.Settings;
using Corner = YtmWindows.Core.PlayPauseShape.Corner;

namespace YtmWindows.Core.Tests;

public partial class PlayPauseShapeTests
{
    private static readonly double[] Steps = [.. Enumerable.Range(0, 101).Select(i => i / 100.0)];

    /// <summary>The designs with shapes of their own.</summary>
    public static TheoryData<AppDesign> Designs => [AppDesign.Islands, AppDesign.Apple];

    private static PlayPauseShape Shape(AppDesign design) => PlayPauseShape.Parse(Value(design, "YtmPlayShape"), Value(design, "YtmPauseShape"));

    private static string Value(AppDesign design, string key, [CallerFilePath] string here = "")
    {
        var file = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "YtmWindows.App", "Styles", "Designs", design + ".xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(file).Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == key).Value;
    }

    [Fact]
    public void The_default_design_keeps_the_symbols_of_Windows()
    {
        Assert.Equal("-", Value(AppDesign.YouTube, "YtmPlayShape"));
        Assert.Equal("-", Value(AppDesign.YouTube, "YtmPauseShape"));
    }

    [Theory]
    [MemberData(nameof(Designs))]
    public void Weight_and_middle_stay_the_same_all_the_way(AppDesign design)
    {
        var shape = Shape(design);
        var (whole, _, _) = Weigh(shape.At(1));
        foreach (var step in Steps)
        {
            var (area, x, y) = Weigh(shape.At(step));
            Assert.InRange(area / whole, 0.93, 1.07);
            Assert.InRange(x, 11.7, 12.3);
            Assert.InRange(y, 11.7, 12.3);
        }
    }

    [Theory]
    [MemberData(nameof(Designs))]
    public void The_halves_part_without_a_dent(AppDesign design)
    {
        var shape = Shape(design);
        var before = double.NegativeInfinity;
        foreach (var step in Steps)
        {
            var pieces = shape.At(step);
            foreach (var piece in pieces)
                for (var i = 0; i < piece.Length; i++)
                    Assert.True(Side(piece[i], piece[(i + 1) % piece.Length], piece[(i + 2) % piece.Length]) > 0, $"dent at {step}");
            var (gap, _) = Cut(pieces);
            Assert.True(gap >= before - 1e-9, $"gap shrinks at {step}");
            before = gap;
            if (step == 0) Assert.InRange(gap, -0.5, 0);
        }
        Assert.InRange(before, 3, 5);
    }

    [Theory]
    [MemberData(nameof(Designs))]
    public void One_step_leads_to_the_next_without_a_jump(AppDesign design)
    {
        var shape = Shape(design);
        for (var i = 1; i < Steps.Length; i++)
        {
            double[] before = Numbers(shape.Path(Steps[i - 1])), after = Numbers(shape.Path(Steps[i]));
            if (before.Length != after.Length) continue; // the corners at the cut begin to be round
            for (var n = 0; n < before.Length; n++) Assert.InRange(after[n] - before[n], -0.5, 0.5);
        }
    }

    [Theory]
    [MemberData(nameof(Designs))]
    public void Upright_edges_lie_on_whole_pixels(AppDesign design)
    {
        foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5 })
        {
            var size = 38 / scale; // 38 pixels
            var pixel = PlayPauseShape.Box / 38;
            foreach (var end in new[] { 0, 1 })
                Assert.All(Shape(design).At(end, pixel).SelectMany(p => p), c => Assert.Equal(Math.Round(c.X / pixel), c.X / pixel, 6));
            var bars = Numbers(Shape(design).Path(1, size, 1 / scale));
            Assert.All(bars, n => Assert.True(double.IsFinite(n)));
        }
    }

    [Fact]
    public void Shapes_with_other_corners_are_refused()
    {
        Assert.Throws<FormatException>(() => PlayPauseShape.Parse("0,0,1 1,0,1 1,1,1", "0,0,1 1,0,1 1,1,1 0,1,1"));
        Assert.Throws<FormatException>(() => PlayPauseShape.Parse("0,0 1,0,1 1,1,1", "0,0,1 1,0,1 1,1,1"));
    }

    /// <summary>What the player reports, and where the icon goes: 1 to the bars, 0 to the triangle.</summary>
    [Theory]
    [InlineData(true, false, false, 0.0, 1)] // it plays
    [InlineData(true, true, false, 0.3, 1)]
    [InlineData(false, false, false, 1.0, 0)] // paused by the user
    [InlineData(false, true, false, 1.0, 1)] // from one song to the next, or data is missing
    [InlineData(false, true, false, 0.98, 1)] // the song has ended a moment ago, now the next one loads
    [InlineData(false, true, false, 0.0, 0)] // a song is chosen while nothing plays
    [InlineData(false, false, true, 1.0, 0)] // loaded, but it does not play
    public void Bars_stay_while_the_player_only_loads(bool playing, bool busy, bool wasBusy, double progress, double end) =>
        Assert.Equal(end, PlayPauseShape.Aim(playing, busy, wasBusy, progress).End);

    [Fact]
    public void Only_after_loading_the_icon_waits()
    {
        Assert.Equal(0, PlayPauseShape.Aim(playing: false, busy: false, wasBusy: false, 1).Wait);
        Assert.Equal(0, PlayPauseShape.Aim(playing: true, busy: false, wasBusy: true, 0).Wait);
        Assert.InRange(PlayPauseShape.Aim(playing: false, busy: false, wasBusy: true, 1).Wait, 0.1, 0.3);
    }

    [Fact]
    public void A_movement_ends_softly_without_a_swing()
    {
        var way = new Glide(0, 1);
        var before = 0.0;
        for (var t = 0.005; t < 0.5; t += 0.005)
        {
            Assert.InRange(way.At(t), before, 1);
            before = way.At(t);
        }
        Assert.InRange(way.At(Glide.Duration - 1e-9), 0.998, 1);
        Assert.Equal(1, way.At(Glide.Duration));
    }

    [Theory]
    [InlineData(0.016)]
    [InlineData(0.05)]
    [InlineData(0.1)]
    [InlineData(0.25)]
    [InlineData(0.6)]
    public void A_movement_turned_on_the_way_keeps_place_and_speed(double time)
    {
        const double instant = 1e-6;
        var way = new Glide(0, 1);
        var back = way.Turn(time, 0);
        Assert.Equal(way.At(time), back.At(0), 9);
        if (time < Glide.Duration) Assert.InRange((way.At(time) - way.At(time - instant)) / instant - back.Speed, -0.01, 0.01);
        for (var t = 0.0; t < 0.5; t += 0.005) Assert.InRange(back.At(t), 0, 1);
        Assert.Equal(0, back.At(Glide.Duration));
    }

    /// <summary>Above 0 when the way over the corners turns clockwise (y goes down).</summary>
    private static double Side(Corner a, Corner b, Corner c) => (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);

    /// <summary>Distance between the halves, below 0 where they overlap, and the length of the cut.</summary>
    private static (double Gap, double Length) Cut(Corner[][] pieces)
    {
        // From the third corner of the upper half to its last, with the lower half beyond it
        var (from, to) = (pieces[0][2], pieces[0][3]);
        var length = Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
        return (-pieces[1].Max(c => Side(from, to, c)) / length, length);
    }

    /// <summary>Area and centre of what is painted.</summary>
    private static (double Area, double X, double Y) Weigh(Corner[][] pieces)
    {
        double area = 0, sumX = 0, sumY = 0;
        foreach (var piece in pieces)
        {
            for (var i = 0; i < piece.Length; i++)
            {
                Corner a = piece[(i + piece.Length - 1) % piece.Length], b = piece[i], c = piece[(i + 1) % piece.Length];
                var cross = b.X * c.Y - c.X * b.Y;
                area += cross / 2;
                sumX += (b.X + c.X) * cross / 6;
                sumY += (b.Y + c.Y) * cross / 6;
                // Between a corner and its arc
                var turn = Math.Atan2(Side(a, b, c), (b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y));
                var off = b.Radius * b.Radius * (Math.Tan(turn / 2) - turn / 2);
                area -= off;
                sumX -= off * b.X;
                sumY -= off * b.Y;
            }
        }
        var (gap, length) = Cut(pieces);
        return (area + Math.Min(0, gap) * length, sumX / area, sumY / area);
    }

    private static double[] Numbers(string path) =>
        [.. Number().Matches(path[2..]).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture))];

    [GeneratedRegex(@"-?\d+(\.\d+)?")]
    private static partial Regex Number();
}
