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

    [Trait("Category", "Slow")]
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

    [Trait("Category", "Slow")]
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

    [Trait("Category", "Slow")]
    [Fact]
    public void HeadlessTopSpeedIsDeterministic()
    {
        using var a = World(ForestCalendar.MaximumSpeed);
        using var b = World(ForestCalendar.MaximumSpeed);
        for (int i = 0; i < 120; i++) a.Update(1d / 30);
        for (int i = 0; i < 120; i++) b.Update(1d / 30);
        Assert.Equal(State(a), State(b));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void PausedWorldOwesNothing()
    {
        using var world = World(48);
        double debt = world.ForestDebtSeconds; int days = world.DaysRun;
        world.Update(0);
        Assert.Equal(debt, world.ForestDebtSeconds);
        Assert.Equal(days, world.DaysRun);
    }

    private static GameWorld InFlight(int speed = 16)
    {
        var world = World(speed);
        world.ForestStreamCapped = true; world.ForestAllotmentOverride = 50;
        for (int i = 0; i < 60 && !world.ForestDayPending; i++) world.ContinueUpdate(1d / 30, int.MaxValue);
        Assert.True(world.ForestDayPending);
        return world;
    }

    [Fact]
    public void CommandsWaitForTheDayInFlightAndThenRun()
    {
        using var world = InFlight();
        int tile = Enumerable.Range(0, world.Map.Tiles.Count).First(world.Forest.Habitat.CanPlantForest);
        world.QueuePlantForest(tile, ForestSpecies.Oak);
        Assert.Equal(0, world.ContinueCommands());
        Assert.False(world.ForegroundPending);
        world.ForestAllotmentOverride = null; world.ForestStreamCapped = false;
        for (int i = 0; i < 10 && world.HasQueuedOrRunningCommands; i++) { world.ContinueUpdate(1d / 30, int.MaxValue); world.ContinueCommands(); }
        Assert.False(world.HasQueuedOrRunningCommands);
        Assert.True(world.Forest.IndividualTrees.TryGet(tile, out _));
    }

    [Fact]
    public void AnEventRuleThatEndsDuringTheRefreshOfTheForestDayLeavesItAlone()
    {
        using var world = World(1);
        var forest = world.Forest; double year = forest.ForestYear;
        int[] tiles = [.. forest.IndividualTrees.Patches.Select(p => p.Key).Take(4)];
        bool under = true;
        for (int stop = 1; under; stop += 7) {   // suspended while it reads its tiles, its trees, and while it writes its rates
            foreach (int id in tiles) forest.NotifyCompetitionRuleEdit(id);
            using var day = forest.CompleteRuleEditsWork(year).GetEnumerator();
            for (int i = 0; i < stop && under; i++) under = day.MoveNext();
            SimulationWork.Complete(forest.CompleteRuleEditsWork(year));
            while (under && day.MoveNext()) { }
        }
        forest.NotifyCompetitionRuleEdit(forest.IndividualTrees.Patches.First().Key);
        Assert.NotEmpty(forest.CompleteRuleEditsWork(year));   // and the next one runs again
    }

    [Fact]
    public void EditorSnapshotAskedForDuringADayDoesNotHoldTheGameForever()
    {
        using var world = InFlight();
        System.Threading.Tasks.Task<string>? catalog = null;
        world.RequestRuleWorldExport("teszt", null, task => catalog = task);
        for (int i = 0; i < 100_000 && world.RuleExportPending; i++) world.ContinueCommands(256);
        Assert.False(world.RuleExportPending);
        Assert.NotNull(catalog);
        ulong tick = world.SimulationTick;
        for (int i = 0; i < 100 && world.SimulationTick == tick; i++) world.ContinueUpdate(1d / 30, int.MaxValue);
        Assert.True(world.SimulationTick > tick);
    }

    [Fact]
    public void OrdersGivenWhilePausedRunWithoutATick()
    {
        using var world = InFlight();
        int tile = Enumerable.Range(0, world.Map.Tiles.Count).First(world.Forest.Habitat.CanPlantForest);
        ulong tick = world.SimulationTick;
        world.CompleteForestDayForCommands();
        Assert.True(world.ForestDayPending); // Without an order the day may wait.
        world.QueuePlantForest(tile, ForestSpecies.Oak);
        world.CompleteForestDayForCommands();
        for (int i = 0; i < 1000 && world.HasQueuedOrRunningCommands; i++) world.ContinueCommands(256);
        Assert.True(world.Forest.IndividualTrees.TryGet(tile, out _));
        Assert.Equal(tick, world.SimulationTick);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void NoStemMovesWhileADayIsInFlight()
    {
        using var world = InFlight();
        int tile = world.Forest.IndividualTrees.PatchTiles.First();
        world.Forest.IndividualTrees.TryGet(tile, out var patch);
        int count = patch.Count;
        var result = new ForesTycoon.Engine.WorkResult<float>();
        ForesTycoon.Engine.SimulationWork.Complete(world.Forest.ExtractTimberWork(tile, 5, result));
        Assert.Equal(0, result.Value);
        Assert.Equal(count, patch.Count);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void SlowingDownFromALaggingTopSpeedLeavesAtMostOneDay()
    {
        using var world = World(ForestCalendar.MaximumSpeed);
        world.ForestStreamCapped = true; world.ForestAllotmentOverride = 50;
        for (int i = 0; i < 120; i++) world.ContinueUpdate(1d / 30, int.MaxValue);
        world.QueueCalendarSpeed(1); world.ExecutePendingCommands();
        world.ContinueUpdate(1d / 30, int.MaxValue);
        Assert.InRange(world.ForestDebtSeconds, 0, world.DaySeconds + 2d / 30 + 1e-9);
    }
}
