namespace ForesTycoon.Tests;

public sealed class ForestCalendarTests
{
    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(48)]
    public void OperationalTicksAdvanceOnlyTheForestByTheChosenMultiplier(int speed)
    {
        using var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), false);
        ProcessorPickupProbe.Prepare(world);
        using var baseline = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), false);
        ProcessorPickupProbe.Prepare(baseline);
        for (int i = 0; i < 3; i++) baseline.Update(1d / 30);
        var normal = baseline.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var sandbox = new SandboxSession { Speed = speed };
        sandbox.Advance(world, 0);
        double start = world.Forest.ForestYear;
        var machine = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        double workStart = machine.WorkTime;
        var axle = machine.Kinematics.Units[0].Axle;
        sandbox.TogglePause();
        for (ulong tick = 1; tick <= 3; tick++) {
            sandbox.Advance(world, 2d / 15);
            for (int i = 0; i < 10000 && sandbox.Clock.Tick < tick; i++) sandbox.Advance(world, 0);
            Assert.Equal(tick, sandbox.Clock.Tick);
        }
        Assert.Equal(3ul, sandbox.Clock.Tick);
        // The forest advances in whole rule steps: at most one step of the requested time may still be pending.
        Assert.InRange(world.Forest.ForestYear - start, (speed / 10d - world.DaySeconds) / 900 - 1e-9, speed / 10d / 900 + 1e-9);
        // The machine's existing wear model slightly reduces the work delivered in 0.4 real seconds.
        Assert.InRange(machine.WorkTime - workStart, .399, .4);
        Assert.Equal(normal.WorkTime, machine.WorkTime, 6);
        Assert.Equal(normal.Presentation.Current.State.Units[0].Axle, machine.Presentation.Current.State.Units[0].Axle);
        Assert.NotEqual(axle, machine.Presentation.Current.State.Units[0].Axle);
        Assert.Equal(2d / 30, sandbox.Clock.PresentationTimeSeconds, 8);
        sandbox.TogglePause();
        double pausedYear = world.Forest.ForestYear;
        sandbox.Advance(world, 1);
        Assert.Equal(pausedYear, world.Forest.ForestYear);
        Assert.Equal(3ul, sandbox.Clock.Tick);
    }
}
