namespace YtmWindows.Core.Tests;

public class LoadingShapesTests
{
    private const int Points = 360;

    private static List<double> Radii(double time, double share, double width = 100, double height = 100, double radius = 50) =>
        [.. LoadingShapes.Outline(time, share, 100, width, height, radius, Points).Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y))];

    /// <summary>How often the edge goes out and in again on the way round.</summary>
    private static int Peaks(List<double> radii) =>
        Enumerable.Range(0, Points).Count(i => radii[i] > radii[(i + Points - 1) % Points] && radii[i] >= radii[(i + 1) % Points]
            && radii[i] - Enumerable.Range(1, 17).Min(k => radii[(i + k) % Points]) > 0.5);

    [Theory]
    [InlineData(0, 10)] // soft burst
    [InlineData(1, 9)] // cookie with 9 sides
    [InlineData(2, 5)] // pentagon
    [InlineData(4, 8)] // sun
    [InlineData(5, 4)] // cookie with 4 sides
    [InlineData(7, 10)] // from the beginning
    public void Goes_through_the_shapes_in_the_order_of_Google(int beat, int corners) =>
        Assert.Equal(corners, Peaks(Radii((beat + 0.98) * LoadingShapes.Beat, 1)));

    [Fact]
    public void Fits_into_its_square_and_never_jumps()
    {
        List<double>? before = null;
        for (var time = 0.0; time < 8 * LoadingShapes.Beat; time += 1 / 240.0)
        {
            var radii = Radii(time, 1);
            Assert.All(radii, r => Assert.InRange(r, 20, 66)); // corners of a square of 100 are 71 away
            for (var i = 0; i < Points; i++) Assert.InRange(Math.Abs(radii[i] - radii[(i + 1) % Points]), 0, 4);
            if (before is not null) Assert.InRange(radii.Zip(before, (a, b) => Math.Abs(a - b)).Max(), 0, 6);
            before = radii;
        }
    }

    [Fact]
    public void Begins_as_a_rounded_rectangle()
    {
        var edge = LoadingShapes.Outline(0.3, 0, 100, 300, 80, 38, 720).ToList();

        Assert.Equal(150, edge.Max(p => p.X), 6);
        Assert.Equal(40, edge.Max(p => p.Y), 1);
        // On the round corner: 38 away from its middle
        Assert.All(edge.Where(p => p is { X: > 113, Y: > 3 }), p => Assert.Equal(38, Math.Sqrt(Math.Pow(p.X - 112, 2) + Math.Pow(p.Y - 2, 2)), 6));
        Assert.All(Radii(2, 0), r => Assert.Equal(50, r, 6)); // as wide as high: a circle
    }
}
