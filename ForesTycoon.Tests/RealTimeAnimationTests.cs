using ForesTycoon.Rendering;
namespace ForesTycoon.Tests;

public class RealTimeAnimationTests
{
    [Fact]
    public void AnimationSecondsRunInRealTime()
    {
        // A stalled simulation (tick time 2.5) must not hold the animation back.
        var context = new RenderContext(0, 0, 0, 2.5, 75, 0, false, false, 0, 0, 0, 0, 0, 1, 1) { AnimationSeconds = 10 };
        Assert.Equal(10, AnimationClock.Seconds(context), 8);
    }

    [Fact]
    public void FallTakesTheSameRealTimeAtAnyCalendarSpeed()
    {
        Assert.Equal(1.2 * .25 / 225, ForestFall.Years(1, 225), 8);
        Assert.Equal(300 * ForestFall.Years(1, 225), ForestFall.Years(300, 225), 6);
    }
}
