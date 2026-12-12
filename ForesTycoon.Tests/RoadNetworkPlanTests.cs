namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public sealed class RoadNetworkPlanTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreviewIsReadOnlyAndConfirmedRoadsFormOneUsableNetwork(bool flat)
    {
        using var world = new SimulationWorld(flat
            ? new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4)
            : new TerrainMap(TerrainSettings.Default));
        var map = world.Map;
        double before = world.Expenses;
        var plan = RoadNetworkPlan.Create(world, RoadPaving.Macadam);
        Assert.NotNull(plan);
        Assert.Equal(0, map.RoadCount);
        Assert.Equal(before, world.Expenses);
        Assert.True(plan.TryQueue(world));
        Assert.Equal(0, map.RoadCount);
        world.ExecutePendingCommands();
        Assert.Equal(plan.TileCount, map.RoadCount);
        Assert.Equal(plan.Cost, world.Expenses - before, 3);
        int[] neighbours = new int[4];
        Assert.True(map.RoadTiles.Count(id => map.GetNetworkNeighbours(id, neighbours) == 4) >= 2);
        var reached = new HashSet<int>();
        var pending = new Queue<int>();
        pending.Enqueue(map.RoadTiles.First());
        while (pending.TryDequeue(out int tile)) {
            if (!reached.Add(tile)) continue;
            Assert.NotEqual(0u, plan.Overlay[tile]);
            int count = map.GetNetworkNeighbours(tile, neighbours);
            for (int i = 0; i < count; i++) pending.Enqueue(neighbours[i]);
        }
        Assert.Equal(map.RoadCount, reached.Count);
    }

    [Fact]
    public void RejectsChangedOrOccupiedTerrainBeforeQueueing()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        var plan = RoadNetworkPlan.Create(world, RoadPaving.Dirt);
        Assert.NotNull(plan);
        world.Map.BuildRoadTilePath(0, 1);
        Assert.False(plan.TryQueue(world));
        world.Map.GroundReserved = _ => true;
        Assert.Null(RoadNetworkPlan.Create(world, RoadPaving.Dirt));
        world.ExecutePendingCommands();
        Assert.Equal(2, world.Map.RoadCount);
        Assert.Equal(0, world.Expenses);
    }

    [Fact]
    public void ASecondPlanExtendsTheNetworkInsteadOfSubmittingIdenticalRoads()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        Assert.True(RoadNetworkPlan.Create(world, RoadPaving.Macadam).TryQueue(world));
        world.ExecutePendingCommands();
        int count = world.Map.RoadCount;
        var next = RoadNetworkPlan.Create(world, RoadPaving.Macadam);
        Assert.True(next.TryQueue(world));
        world.ExecutePendingCommands();
        Assert.True(world.Map.RoadCount > count);
    }

    [Fact]
    public void PrefersExistingLandingAndPreservesIt()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(17, 33);
        Assert.True(world.Logistics.PlaceStack(34));
        world.Map.RemoveRoadTilePath(17, 33);
        Assert.Empty(world.Map.FindNetworkDocks([34]));
        var plan = RoadNetworkPlan.Create(world, RoadPaving.Asphalt);
        Assert.True(plan.TryQueue(world));
        world.ExecutePendingCommands();
        Assert.False(world.Map.IsRoadTile(34));
        Assert.NotEmpty(world.Map.FindNetworkDocks([34]));
    }
}
