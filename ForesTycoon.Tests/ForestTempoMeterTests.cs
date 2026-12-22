namespace ForesTycoon.Tests;

public class ForestTempoMeterTests
{
    [Fact]
    public void EffectiveSpeedReportsLag()
    {
        var meter = new ForestTempoMeter();
        double day = 225d / 360;   // 2.5 real seconds at 1x
        meter.Sample(0, 0, day, 48);
        Assert.Equal(48, meter.Speed);
        // 48x would finish 38.4 days in two seconds; only 19 completed.
        meter.Sample(2, 19, day, 48);
        Assert.Equal(19 * 2.5 / 2, meter.Speed, 6);
        Assert.True(ForestTempoMeter.Lagging(meter.Speed, 48));
        Assert.False(ForestTempoMeter.Lagging(47, 48));
    }

    [Fact]
    public void AWindowWithoutAFinishedDayIsNotLag()
    {
        var meter = new ForestTempoMeter();
        double day = 900d / 360;   // ten real seconds at 1x
        meter.Sample(0, 0, day, 1);
        meter.Sample(2, 0, day, 1);
        Assert.Equal(1, meter.Speed);
    }
}
