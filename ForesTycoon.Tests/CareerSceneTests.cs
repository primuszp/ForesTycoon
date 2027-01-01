namespace ForesTycoon.Tests;

public sealed class CareerSceneTests
{
    private static SimulationWorld Start(string scene = "palyafutas") =>
        WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes", scene + ".project.json"), enableRendering: false);

    [Fact]
    public void TheCareerStartsSmall()
    {
        using var world = Start();
        Assert.Empty(world.SceneProblems);
        Assert.True(Assert.Single(world.Logistics.Machines).Skidder);
        Assert.Equal(TruckKind.Old, Assert.Single(world.Logistics.Trucks).Kind);
        Assert.True(Assert.Single(world.Logistics.Stacks).Loader);
        Assert.Equal(3000, world.Balance);
        Assert.Equal(5000, world.Tuning[Tune.CreditLimit]);
        Assert.All(DevelopmentTree.Nodes, n => Assert.Equal(n.Parent == null, world.Opened(n.Id)));
        // The forest starts with the health its sites and its density allow; above that it would seem to fail in the first year, whatever the player does.
        Assert.InRange(world.ForestStatistics.AverageHealth, .4, .5);
        Assert.InRange(world.ForestStatistics.TotalTimber, 5000, 5300);
    }

    [Theory]
    [InlineData("erdoev")]
    [InlineData("kettos-gerinc")]
    [InlineData("opening")]
    public void TheOtherEstatesHaveEverythingOpen(string scene)
    {
        using var world = Start(scene);
        Assert.Null(world.Career);
        Assert.All(DevelopmentTree.Nodes, n => Assert.Null(world.Locked(n.Id)));
    }

    // The loop's first turn: fell, skid, load, haul, and be paid, with what the player has at the start.
    [Fact]
    public void TheStartingCrewEarnsMoneyFromTheEstatesOwnForest()
    {
        using var world = Start();
        world.QueueSkidTrailPath(37 * 64 + 31, 40 * 64 + 34, false);
        world.QueueHarvestForestArea(38 * 64 + 32, 42 * 64 + 36);
        world.ExecutePendingCommands();
        var site = Assert.Single(world.Logistics.Sites);
        world.QueueDispatchCrew(site.Tiles[0]);
        world.ExecutePendingCommands();
        Assert.NotNull(world.Logistics.Machines[0].Site);
        double before = world.Balance;
        for (int i = 0; i < 12000 && world.DeliveredTimber < 4; i++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber >= 4, $"{world.DeliveredTimber:0.0} m³ · {world.Logistics.Status}");
        Assert.True(world.Balance > before, $"{before:0} → {world.Balance:0}");
    }
}
