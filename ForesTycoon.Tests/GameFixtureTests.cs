using ForesTycoon.Rules;
namespace ForesTycoon.Tests;

public sealed class GameFixtureTests
{
    private const int Side = 24;
    private static int At(int u, int v) => u * Side + v;

    private static SimulationWorld Estate()
    {
        var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(At(0, 11), At(Side - 1, 11), RoadPaving.Macadam);
        return world;
    }

    [Fact]
    public void AHighSeatIsPaidForKeepsItsTileAndSurvivesASaveUntilTheBulldozerTakesIt()
    {
        using var world = Estate();
        double before = world.Expenses;
        world.QueueGameFixture(At(5, 12), GameFixture.HighSeatClosed, 3); world.ExecutePendingCommands();
        Assert.Equal(new GameFixtureSite(GameFixture.HighSeatClosed, 3), world.Logistics.GameFixtures[At(5, 12)]);
        Assert.Equal(before + GameFixture.HighSeatClosed.Price(), world.Expenses, 6);
        // Nothing else comes on the tile: no stack, no trail, no second fixture, no tree.
        Assert.False(world.Logistics.CanPlaceStack(At(5, 12))); Assert.True(world.Logistics.CanPlaceStack(At(6, 12)));
        Assert.False(world.Map.CanCarrySkidTrail(At(5, 12))); Assert.NotNull(world.Logistics.GameFixtureProblem(At(5, 12)));
        Assert.False(((IForestHabitat)world.Map).CanPlantForest(At(5, 12)));

        using var file = new MemoryStream(); world.Save(file); file.Position = 0;
        using var copy = Estate(); copy.Load(file);
        Assert.Equal(world.Logistics.GameFixtures, copy.Logistics.GameFixtures);
        copy.QueueBulldoze(At(5, 12), At(5, 12), BulldozeFilter.GameFixtures); copy.ExecutePendingCommands();
        Assert.Empty(copy.Logistics.GameFixtures); Assert.True(copy.Logistics.CanPlaceStack(At(5, 12)));
    }

    [Fact]
    public void ItNeedsATreelessTileOffTheRoad()
    {
        using var world = Estate();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [At(8, 14)] = ForestSpecies.Oak });
        double before = world.Expenses;
        world.QueueGameFixture(At(5, 11), GameFixture.SaltLick, 1); world.QueueGameFixture(At(8, 14), GameFixture.SaltLick, 1);
        world.QueueGameFixture(At(9, 14), GameFixture.SaltLick, 9); world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.GameFixtures); Assert.Equal(before, world.Expenses);
    }

    [Fact]
    public void BesideAFeederTheGrazingNeverRunsOut()
    {
        using var world = Estate();
        world.Wildlife.SetForage(At(8, 16), 1); world.Wildlife.SetForage(At(8, 18), 1);
        world.QueueGameFixture(At(8, 15), GameFixture.HighSeatOpen, 1); world.ExecutePendingCommands();
        Assert.Equal(1, world.Wildlife.Forage(At(8, 16)));
        world.QueueGameFixture(At(9, 16), GameFixture.DeerFeeder, 1); world.ExecutePendingCommands();
        Assert.Equal(0, world.Wildlife.Forage(At(8, 16))); Assert.Equal(1, world.Wildlife.Forage(At(8, 18)));
    }
}
