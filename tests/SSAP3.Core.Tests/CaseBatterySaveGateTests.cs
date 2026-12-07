using SSAP3.Core;

namespace SSAP3.Core.Tests;

public class CaseBatterySaveGateTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 21, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Saves_the_first_live_reading()
    {
        var gate = new CaseBatterySaveGate();

        Assert.True(gate.ShouldSave(90, charging: false, Start));
    }

    [Fact]
    public void Does_not_save_a_repeated_reading_inside_the_refresh_interval()
    {
        var gate = new CaseBatterySaveGate();
        Assert.True(gate.ShouldSave(90, false, Start));

        for (var second = 1; second < 300; second += 2)
        {
            Assert.False(gate.ShouldSave(90, false, Start.AddSeconds(second)));
        }
    }

    [Fact]
    public void Saves_at_once_when_the_level_changes()
    {
        var gate = new CaseBatterySaveGate();
        Assert.True(gate.ShouldSave(90, false, Start));

        Assert.True(gate.ShouldSave(80, false, Start.AddSeconds(1)));
        Assert.False(gate.ShouldSave(80, false, Start.AddSeconds(2)));
    }

    [Fact]
    public void Saves_at_once_when_charging_starts_or_stops()
    {
        var gate = new CaseBatterySaveGate();
        Assert.True(gate.ShouldSave(90, false, Start));

        Assert.True(gate.ShouldSave(90, true, Start.AddSeconds(1)));
        Assert.True(gate.ShouldSave(90, false, Start.AddSeconds(2)));
    }

    [Fact]
    public void Saves_an_unchanged_reading_again_after_the_refresh_interval()
    {
        var gate = new CaseBatterySaveGate(TimeSpan.FromMinutes(5));
        Assert.True(gate.ShouldSave(90, false, Start));

        Assert.False(gate.ShouldSave(90, false, Start.AddMinutes(4.9)));
        Assert.True(gate.ShouldSave(90, false, Start.AddMinutes(5)));
        Assert.False(gate.ShouldSave(90, false, Start.AddMinutes(6)));
    }

    [Fact]
    public void A_clock_that_moves_backwards_counts_as_a_change()
    {
        var gate = new CaseBatterySaveGate();
        Assert.True(gate.ShouldSave(90, false, Start));

        Assert.True(gate.ShouldSave(90, false, Start.AddHours(-1)));
        Assert.False(gate.ShouldSave(90, false, Start.AddHours(-1).AddSeconds(1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Rejects_a_refresh_interval_that_is_not_positive(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaseBatterySaveGate(TimeSpan.FromSeconds(seconds)));
    }
}
