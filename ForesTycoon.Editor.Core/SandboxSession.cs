using ForesTycoon.Engine;

namespace ForesTycoon.Editor.Core;

/// <summary>Advances the preview world independently of any graph editor or its selection.</summary>
internal sealed class SandboxSession
{
    private readonly SimulationFrameRunner runner = SimulationFrameRunner.Interactive();
    private TerrainMap map;
    private SimulationWorld current;
    private int? requestedSpeed;
    internal SandboxSession()
    {
        runner.Clock.IsPaused = true;
        runner.Clock.Speed = ForestCalendar.OperationalPace;
    }
    internal FixedStepClock Clock => runner.Clock;
    internal bool IsPaused => runner.Clock.IsPaused;
    internal int Speed
    {
        get => requestedSpeed ?? current?.Calendar.Speed ?? 1;
        set => requestedSpeed = System.Math.Clamp(value, 1, ForestCalendar.MaximumSpeed);
    }
    internal void TogglePause() => runner.Clock.IsPaused = !runner.Clock.IsPaused;
    private double? requestedForestYear;
    internal void RequestForestTime(SimulationWorld world, double seconds)
    {
        requestedForestYear = (requestedForestYear ?? world.Forest.ForestYear) + seconds / world.Environment.ForestYearSeconds;
    }
    internal void RequestTime(double seconds) => runner.Clock.RequestTime(seconds);

    internal void Advance(SimulationWorld world, double elapsed)
    {
        Synchronize(world);
        current = world;
        if (requestedSpeed is int speed) {
            world.QueueCalendarSpeed(speed);
            requestedSpeed = null;
        }
        if (requestedForestYear is double target && !world.BoundaryPending && !world.HasQueuedOrRunningCommands) {
            double remaining = (target - world.Forest.ForestYear) * world.Environment.ForestYearSeconds;
            if (remaining <= 1e-8) requestedForestYear = null;
            else if (runner.Clock.PendingSimulationSeconds < runner.Clock.StepSeconds)
                runner.Clock.RequestTime(System.Math.Min(remaining / world.EffectiveCalendarSpeed, runner.Clock.StepSeconds * 16));
        }
        runner.AdvanceWork(elapsed, world);
        Synchronize(world);
    }

    private void Synchronize(SimulationWorld world)
    {
        if (map == world.Map) return;
        requestedForestYear = null;
        map = world.Map; runner.Clock.Reset(world.SimulationTick);
    }
}
