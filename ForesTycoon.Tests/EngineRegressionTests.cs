namespace ForesTycoon.Tests;

public class EngineRegressionTests
{
    [Theory]
    [InlineData(3u)]
    [InlineData(5u)]
    [InlineData(7u)]
    [InlineData(11u)]
    [InlineData(17u)]
    public void TreeVariation_UsesFullRangeAndIsDeterministic(uint channel)
    {
        float min = 1, max = 0;
        for (uint seed = 0; seed < 1000; seed++)
        {
            float value = Terrain.TreeRandom(seed, channel);
            Assert.Equal(value, Terrain.TreeRandom(seed, channel));
            Assert.InRange(value, 0f, 1f);
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        Assert.True(min < 0.05f && max > 0.95f);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Clock_RejectsNonfiniteInputWithoutPoisoningState(double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FixedStepClock(value));
        var clock = new FixedStepClock(10);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(value, _ => { }));
        clock.Speed = value;
        Assert.Throws<InvalidOperationException>(() => clock.Advance(0.1, _ => { }));
        clock.Speed = 1;
        Assert.Equal(1, clock.Advance(0.1, _ => { }));
    }

    [Fact]
    public void Effects_CompactMixedLifetimesInOriginalOrder()
    {
        var effects = new WorldEffectSystem();
        for (int i = 0; i < 10000; i++)
            effects.Spawn(WorldEffectKind.TreePlanted, new OpenTK.Mathematics.Vector3(i, 0, 0), i % 2 == 0 ? 0.1 : 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => effects.Update(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => effects.Update(double.PositiveInfinity));
        effects.Update(0.2);
        Assert.Equal(WorldEffectSystem.MaxActiveEffects / 2, effects.Count);
        Assert.Equal(10000 - WorldEffectSystem.MaxActiveEffects, effects.DroppedEffects);
        for (int i = 0; i < effects.Count; i++)
        {
            Assert.Equal(10000 - WorldEffectSystem.MaxActiveEffects + i * 2 + 1, effects.Active[i].Position.X);
            Assert.Equal(0.2, effects.Active[i].AgeSeconds);
        }
    }
}
