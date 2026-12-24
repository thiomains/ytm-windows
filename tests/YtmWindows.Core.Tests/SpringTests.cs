namespace YtmWindows.Core.Tests;

public class SpringTests
{
    private static readonly Spring Calm = new(0, 1, 676, 1);
    private static readonly Spring Lively = new(0, 1, 380, 0.8);

    public static TheoryData<Spring> Both => [Calm, Lively];

    [Theory]
    [MemberData(nameof(Both))]
    public void Starts_at_the_beginning_and_rests_at_the_end(Spring spring)
    {
        Assert.Equal(0, spring.At(0), 6);
        Assert.Equal(0, spring.SpeedAt(0), 6);
        Assert.Equal(1, spring.At(1.5), 4);
        Assert.Equal(0, spring.SpeedAt(1.5), 3);
    }

    [Theory]
    [MemberData(nameof(Both))]
    public void Speed_is_the_change_of_the_place(Spring spring)
    {
        const double tiny = 1e-6;
        foreach (var time in new[] { 0.02, 0.08, 0.2, 0.4 })
            Assert.Equal((spring.At(time + tiny) - spring.At(time - tiny)) / (2 * tiny), spring.SpeedAt(time), 3);
    }

    [Fact]
    public void Swings_beyond_its_end_only_with_little_damping()
    {
        var times = Enumerable.Range(0, 200).Select(i => i / 100.0).ToList();

        Assert.True(times.Max(Calm.At) <= 1);
        Assert.InRange(times.Max(Lively.At), 1.01, 1.02);
    }

    [Theory]
    [MemberData(nameof(Both))]
    public void Keeps_place_and_speed_when_it_turns_round(Spring spring)
    {
        var back = spring.Turn(0.08, 0);

        Assert.Equal(spring.At(0.08), back.At(0), 6);
        Assert.Equal(spring.SpeedAt(0.08), back.SpeedAt(0), 6);
        Assert.True(back.At(0.01) > back.At(0)); // still on its way
        Assert.Equal(0, back.At(1.5), 4);
    }

    [Theory]
    [MemberData(nameof(Both))]
    public void Is_over_once_it_stays_close_to_its_end(Spring spring)
    {
        var over = spring.Duration(0.002);

        Assert.InRange(over, 0.2, 0.5);
        for (var time = over; time < 2; time += 0.01) Assert.InRange(spring.At(time), 0.998, 1.002);
    }
}
