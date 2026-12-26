namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class RoadNetworkPlanTests
{
    [Fact]
    public void RemovalPreviewOnlyCountsMatchingArmsAcrossACrossing()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var map = world.Map;
        map.BuildRoadTilePath(34,98);
        map.BuildRoadTilePath(64,70);
        var preview = map.BuildRoadPlan(map.Tiles[18], map.Tiles[130], remove: true);
        var changed = map.RemoveRoadTilePath(18,130);
        Assert.NotEmpty(changed);
        Assert.Equal(changed,preview.Select(step => step.TileId));
        Assert.True(map.IsRoadTile(66));
        Assert.Equal(RoadEdge.None,preview.Single(s => s.TileId == 66).Edges & map.GetNetworkEdges(66));
    }

    [Fact]
    public void SecondApproachNeedsAnotherConnectionAndSharesTheBay()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(world.Logistics.PlaceStack(147));
        Assert.Null(RoadNetworkPlan.AccessOffer.Create(world, 147, false, 146, 144, RoadPaving.Macadam));
        map.BuildRoadTilePath(32, 144, RoadPaving.Macadam);
        var link = RoadNetworkPlan.AccessOffer.Create(world, 147, false, 146, 144, RoadPaving.Macadam);
        Assert.NotNull(link);
        Assert.True(link.Shared);
        Assert.True(link.TryQueue(world));
        world.ExecutePendingCommands();
        Assert.Equal([146], world.Logistics.DestinationDocks(147));
    }

    [Fact]
    public void AdditionalBayIsOnlyBuiltOnFreshConfirmation()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.Forest.Clear();
        Assert.True(world.Logistics.PlaceStack(147));
        Assert.Contains(146, RoadNetworkPlan.AccessTiles(world, 147, false));
        Assert.Contains(163, RoadNetworkPlan.AccessTiles(world, 147, true));
        var offer = RoadNetworkPlan.AccessOffer.Create(world, 147, true, 162, 163, RoadPaving.Macadam);
        Assert.NotNull(offer);
        Assert.False(map.IsRoadTile(163));
        map.BuildRoadTilePath(34, 50, RoadPaving.Asphalt);
        Assert.False(offer.TryQueue(world));
        Assert.False(map.IsRoadTile(163));
        Assert.True(RoadNetworkPlan.AccessOffer.Create(world, 147, true, 162, 163, RoadPaving.Macadam)!.TryQueue(world));
        world.ExecutePendingCommands();
        Assert.Contains(163, world.Logistics.DestinationDocks(147));
    }

    [Fact]
    public void RepaintingTheSameManualStrokeCostsNothingAndDoesNotMutateTheMap()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        var same = RoadNetworkPlan.Inspect(world, 34, 210, RoadPaving.Macadam);
        Assert.Equal(0, same.Cost);
        Assert.Equal(0, same.NewTiles + same.RebuiltTiles);
        Assert.True(same.Connected);
        Assert.Equal(-1, same.InvalidTile);
        var upgrade = RoadNetworkPlan.Inspect(world, 34, 210, RoadPaving.Asphalt);
        Assert.True(upgrade.Cost > 0);
        Assert.Equal(0, upgrade.NewTiles);
        Assert.Equal(map.RoadCount, upgrade.RebuiltTiles);
        Assert.Equal(RoadPaving.Macadam, map.GetRoadPaving(34));
        double before = world.Expenses;
        world.QueueRoadPath(34, 210, false, RoadPaving.Asphalt);
        world.ExecutePendingCommands();
        Assert.Equal(upgrade.Cost, world.Expenses - before, 6);
    }

    [Fact]
    public void ACrossingOnARampFollowsTheGroundInEitherOrder()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (u, _) => u < 4 ? 4 : 5);
        var ramp = map.Tiles.First(t => t.Shape.Kind == TileShapeKind.Ramp);
        var along = RoadEdge.NW | RoadEdge.SE;
        var across = RoadEdge.WS | RoadEdge.EN;
        if (!RoadPlacementRules.IsRampAligned(ramp.Shape, along)) (along, across) = (across, along);
        var slope = new TerrainMap.RoadPlanStep(ramp.Id, along);
        var level = new TerrainMap.RoadPlanStep(ramp.Id, across);
        Assert.True(map.CanBuildRoadStep(slope));
        Assert.True(map.CanBuildRoadStep(level));
        Assert.True(map.CanBuildRoadSequence([slope, level]));
        Assert.True(map.CanBuildRoadSequence([level, slope]));
        Assert.Equal(0, map.RoadCount);
        Assert.Equal(RoadPlacementKind.NaturalSurface, map.AnalyzeRoadPlacement(ramp, along).Kind);
        Assert.Equal(RoadPlacementKind.NaturalSurface, map.AnalyzeRoadPlacement(ramp, along | across).Kind);
    }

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
        var (min, max) = plan.Bounds;
        foreach (var tile in map.Tiles.Where(t => plan.Overlay[t.Id] != 0))
        foreach (var node in new[] { tile.W, tile.S, tile.E, tile.N }) {
            Assert.InRange((float)node.xPos, min.X, max.X);
            Assert.InRange((float)node.yPos, min.Y, max.Y);
            Assert.InRange((float)node.zPos, min.Z, max.Z);
        }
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
    public void ConstructionCannotBlockALaterArmWithItsRecoveredLogs()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        var allowed = new HashSet<int>();
        for (int i = 1; i <= 13; i++) allowed.Add(i * 16 + 6);
        for (int i = 1; i <= 11; i++) { allowed.Add(5 * 16 + i); allowed.Add(9 * 16 + i); }
        world.Map.GroundReserved = id => !allowed.Contains(id) || world.Logistics.StackAt(id) != null;
        world.Forest.IndividualTrees.Create(3 * 16 + 6, new ForestStand(ForestSpecies.Oak, 60, .7f, 1),
            world.Forest.ForestYear, 42, authoredCount: 2);
        var plan = RoadNetworkPlan.Create(world, RoadPaving.Macadam);
        if (plan != null && plan.TryQueue(world)) {
            world.ExecutePendingCommands();
            Assert.Equal(plan.TileCount, world.Map.RoadCount);
            Assert.All(world.Logistics.Stacks, s => Assert.Equal(0u, plan.Overlay[s.Tile]));
        } else {
            Assert.Equal(0, world.Map.RoadCount);
            Assert.True(world.Forest.AvailableTimber(3 * 16 + 6) > 0);
        }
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
