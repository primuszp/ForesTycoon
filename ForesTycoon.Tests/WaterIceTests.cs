namespace ForesTycoon.Tests;

public class WaterIceTests
{
    private static float Run(float ice, double celsius, double seconds)
    {
        for (int i = 0; i < seconds * 10; i++) ice = WaterIce.Step(ice, celsius, .1);
        return ice;
    }

    [Fact]
    public void FrostFreezesPuddlesBeforePonds()
    {
        float ice = Run(0, -6, 15);
        Assert.True(WaterIce.Frozen(ice, deep: false), $"ice {ice}");
        Assert.False(WaterIce.Frozen(ice, deep: true), $"ice {ice}");
        Assert.True(WaterIce.Frozen(Run(ice, -6, 40), deep: true));
    }

    [Fact]
    public void ThawMeltsAndMildWeatherNeverFreezes()
    {
        Assert.Equal(0, Run(1, 8, 30));
        Assert.Equal(0, Run(0, 2, 60));
    }
}
