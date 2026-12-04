namespace ForesTycoon.Tests;

public class ForestCalendarSpeedTests
{
    [Fact]
    public void SpeedsAreTransportTycoonSteps() => Assert.Equal([1, 4, 16, 48], ForestCalendar.Speeds);

    [Fact]
    public void LegacyFastSaveLoadsAtTopSpeed()
    {
        Assert.Equal(48, new ForestCalendar(300).ClampSpeed().Speed);
        Assert.Equal(4, new ForestCalendar(8).ClampSpeed().Speed);
        Assert.Equal(1, new ForestCalendar(2).ClampSpeed().Speed);
    }
}
