namespace ForesTycoon.Tests;

public class AnimationTimelineTests
{
    [Fact]
    public void RejectsNonFiniteStateAndSampling()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationTimeline(double.PositiveInfinity));
        var timeline = new AnimationTimeline(1).Advance(double.MaxValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.Advance(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.SampleTime(float.NaN));
    }

    [Fact]
    public void Once_ClampsAndCompletes()
    {
        AnimationTimeline timeline = new AnimationTimeline(1.0).Advance(1.5);

        Assert.True(timeline.IsComplete);
        Assert.Equal(1.0, timeline.SampleTime(1f), 6);
        Assert.Equal(1f, timeline.SampleProgress(1f), 6);
    }

    [Fact]
    public void Sample_InterpolatesBetweenFixedSimulationStates()
    {
        AnimationTimeline timeline = new AnimationTimeline(4.0).Advance(1.0).Advance(1.0);

        Assert.Equal(1.25, timeline.SampleTime(0.25f), 6);
    }
}
