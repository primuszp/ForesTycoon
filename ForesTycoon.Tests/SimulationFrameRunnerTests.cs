namespace ForesTycoon.Tests;

public class SimulationFrameRunnerTests
{
    [Fact]
    public void InteractiveBudgetRisesWithinItsCapAndFallsAfterRecoveryWithoutDroppingTime()
    {
        var runner = SimulationFrameRunner.Interactive();
        runner.AdvanceWork(0, () => 0, _ => true);
        Assert.Equal(4, runner.FrameWorkMilliseconds);
        runner.Clock.RequestTime(1);
        runner.AdvanceWork(0, () => 0, _ => true);
        Assert.Equal(7, runner.FrameWorkMilliseconds);
        while (runner.Clock.PendingSimulationSeconds >= runner.Clock.StepSeconds)
            runner.AdvanceWork(0, () => 0, _ => true);
        runner.AdvanceWork(0, () => 0, _ => true);
        Assert.Equal(4, runner.FrameWorkMilliseconds);
        Assert.Equal(0, runner.Clock.DroppedSimulationSeconds);
        Assert.Equal(30UL, runner.Clock.Tick);
    }

    [Fact]
    public void ExpensiveForestTicksCanUseTheCatchUpBudgetAtTheNormalMachinePace()
    {
        var runner = SimulationFrameRunner.Interactive();
        runner.Clock.Speed = ForestCalendar.OperationalPace;
        runner.AdvanceWork(8d / 30, () => 0, _ => false);
        runner.AdvanceWork(0, () => 0, _ => true);
        Assert.Equal(7, runner.FrameWorkMilliseconds);
        // A preempted frame may legitimately yield after the first completed tick.
        runner.AdvanceWork(0, () => 0, _ => true);
        Assert.Equal(2ul, runner.Clock.Tick);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    public void RejectsInvalidCatchUpCap(double cap) => Assert.Throws<ArgumentOutOfRangeException>(
        () => new SimulationFrameRunner(maximumWorkMilliseconds: 4, catchUpWorkMilliseconds: cap));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void RejectsInvalidWorkBudget(double budget)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new SimulationFrameRunner(maximumWorkMilliseconds: budget));

    [Fact]
    public void Advance_AppliesCommandsBeforeFixedTicks()
    {
        SimulationFrameRunner runner = new SimulationFrameRunner(10);
        List<string> events = new();

        int queued = 2;
        SimulationFrameResult result = runner.AdvanceWork(0.1,
            () => { events.Add("commands"); int n = queued; queued = 0; return n; },
            _ => { events.Add("tick"); return true; });

        // The cooperative runner drains commands again before each tick; the first drain comes first.
        Assert.Equal("commands", events[0]); Assert.Equal("tick", events[^1]);
        Assert.Equal(2, result.Commands);
        Assert.Equal(1, result.Ticks);
    }
}
