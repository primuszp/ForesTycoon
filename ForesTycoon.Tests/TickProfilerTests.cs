namespace ForesTycoon.Tests;

public sealed class TickProfilerTests
{
    private sealed class ManualClock : TimeProvider
    {
        public long Milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    [Fact]
    public void PhaseTransitionsOwnTheirFirstWorkAndSuspendedTimeIsExcluded()
    {
        var clock = new ManualClock();
        var profiler = new TickProfiler(clock);
        profiler.BeginTick(true);
        profiler.Resume();
        clock.Milliseconds += 3;
        profiler.Enter(TickPhase.Rules);
        clock.Milliseconds += 7;
        profiler.Suspend();
        clock.Milliseconds += 500;
        profiler.Resume();
        clock.Milliseconds += 2;
        profiler.Enter(TickPhase.Presentation);
        clock.Milliseconds += 4;
        profiler.Suspend();
        var measured = profiler.Snapshot();
        Assert.Equal(3, measured.DynamicsMs);
        Assert.Equal(9, measured.RulesMs);
        Assert.Equal(4, measured.PresentationMs);
        Assert.Equal(0, measured.SystemsMs);
    }
}
