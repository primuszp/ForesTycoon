namespace ForesTycoon.Tests;

public class DailyStepTests
{
    [Trait("Category", "Slow")]
    [Fact]
    public void RulesStepOncePerForestDay()
    {
        using var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Oak);
        Assert.Equal(world.Environment.ForestYearSeconds / 360, world.DaySeconds, 12);
        int start = world.RuleSteps;
        // 190 ticks of 1/30 s at 1x: 6.33 forest seconds, ten days of 0.625 s.
        for (int i = 0; i < 190; i++) world.Update(1d / 30);
        Assert.Equal(10, world.RuleSteps - start);
    }
}
