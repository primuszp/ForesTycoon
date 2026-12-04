using System.Text.Json;
namespace ForesTycoon.Tests;

public class ForestDayStreamTests
{
    private static GameWorld World(int speed)
    {
        var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Oak);
        world.QueueCalendarSpeed(speed); world.ExecutePendingCommands();
        return world;
    }

    private static string State(SimulationWorld world) => JsonSerializer.Serialize(world.CaptureCheckpoint());

    [Fact]
    public void MovementTickStaysBoundedAtTopSpeed()
    {
        using var world = WorldLoader.CreateStart(WorldLoader.OpeningScenePath()!, enableRendering: false);
        world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed); world.ExecutePendingCommands();
        world.ForestStreamCapped = true;
        int worst = 0;
        for (int tick = 0; tick < 60; tick++) {
            int units = 0;
            while (!world.ContinueUpdate(1d / 30, 64)) units += world.LastUpdateWorkUnits;
            worst = Math.Max(worst, units + world.LastUpdateWorkUnits);
        }
        // The cap, plus one rule pass the stream started (the opening scene's monthly pass is the largest), plus motion.
        Assert.InRange(worst, 1, SimulationWorld.ForestUnitsPerTick + 100_000);
    }

    [Fact]
    public void NoDayIsSkipped()
    {
        using var world = World(1);
        double start = world.Forest.ForestYear;
        for (int i = 0; i < 600; i++) world.Update(1d / 30);
        Assert.Equal(32, world.DaysRun);   // 600 ticks of 1/30 s at 1x: 20 forest seconds, 32 days of 0.625 s
        Assert.Equal(world.DaysRun / 360d, world.Forest.ForestYear - start, 9);
    }

    [Fact]
    public void LaggingCalendarSlowsButSkipsNoDay()
    {
        using var world = World(ForestCalendar.MaximumSpeed);
        world.ForestAllotmentOverride = 200;
        double start = world.Forest.ForestYear;
        for (int i = 0; i < 300; i++) world.Update(1d / 30);
        double requested = 300d / 30 * ForestCalendar.MaximumSpeed / world.Environment.ForestYearSeconds;
        Assert.InRange(world.Forest.ForestYear - start, 1e-6, requested * .9);
        // A day in flight may have moved the forest clock already: within one day of the completed count.
        Assert.InRange((world.Forest.ForestYear - start) * 360, world.DaysRun - 1, world.DaysRun + 1);
    }

    [Fact]
    public void HeadlessTopSpeedIsDeterministic()
    {
        using var a = World(ForestCalendar.MaximumSpeed);
        using var b = World(ForestCalendar.MaximumSpeed);
        for (int i = 0; i < 120; i++) a.Update(1d / 30);
        for (int i = 0; i < 120; i++) b.Update(1d / 30);
        Assert.Equal(State(a), State(b));
    }

    [Fact]
    public void CheckpointMidDayRoundTrips()
    {
        using var world = World(16);
        world.ForestAllotmentOverride = 50;
        for (int i = 0; i < 40 && !world.ForestDayPending; i++) world.Update(1d / 30);
        Assert.True(world.ForestDayPending);
        using var stream = new MemoryStream(); world.Save(stream);
        Assert.False(world.ForestDayPending);
        using var restored = NaturalDisasterTests.ForestWorld(ForestSpecies.Oak);
        stream.Position = 0; restored.Load(stream);
        restored.ForestAllotmentOverride = 50;
        for (int i = 0; i < 60; i++) { world.Update(1d / 30); restored.Update(1d / 30); }
        Assert.Equal(State(world), State(restored));
    }

    [Fact]
    public void PausedWorldOwesNothing()
    {
        using var world = World(48);
        double debt = world.ForestDebtSeconds; int days = world.DaysRun;
        world.Update(0);
        Assert.Equal(debt, world.ForestDebtSeconds);
        Assert.Equal(days, world.DaysRun);
    }
}
