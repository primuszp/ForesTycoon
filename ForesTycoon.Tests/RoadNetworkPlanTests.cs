using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class RoadNetworkPlanTests
{
    [Fact]
    public void RemovalCannotCutAcrossTwoSeparateParallelPassingPlaces()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        foreach (int offset in new[] { 0, 1 }) {
            world.Map.BuildRoadTilePath(34 + offset, 210 + offset, RoadPaving.Dirt);
            world.QueuePassingPlace(50 + offset, 146 + offset, false);
        }
        world.ExecutePendingCommands();
        Assert.True(world.Map.HasPassingWidth(82) && world.Map.HasPassingWidth(83));
        world.QueuePassingPlace(82, 83, true);
        world.ExecutePendingCommands();
        Assert.True(world.Map.HasPassingWidth(82) && world.Map.HasPassingWidth(83));
    }

    [Theory]
    [InlineData("rail")]
    [InlineData("trail")]
    [InlineData("road")]
    public void ANewBranchCannotNarrowAnOccupiedPassingPlace(string type)
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        var track = world.Logistics.PlanTrack(80, 85);
        Assert.Null(track.Problem);
        world.QueuePassingPlace(50, 146, false);
        world.ExecutePendingCommands();
        Assert.True(map.HasPassingWidth(98));
        map.MobileOccupied = tile => tile == 98;
        double expenses = world.Expenses;
        if (type == "rail") world.QueueRailBuild(track);
        if (type == "trail") world.QueueSkidTrailPath(83, 86, false);
        if (type == "road") world.QueueRoadPath(83, 86, false, RoadPaving.Dirt);
        world.ExecutePendingCommands();
        Assert.True(map.HasPassingWidth(98));
        Assert.False(map.IsNetworkTile(83) || map.IsRail(83));
        Assert.Equal(expenses, world.Expenses);
    }

    [Fact]
    public void OpeningAndClosingATrailRefreshesPassingLanesBeyondAnApproachingTruck()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        world.QueuePassingPlace(50, 162, false);
        world.ExecutePendingCommands();
        var vehicle = world.VehicleState.SpawnTransit(map.FindNetworkPath(34, 210));
        Assert.False(vehicle.RoadRoute.SingleLane[5]); // tile 114
        world.QueueSkidTrailPath(115, 117, false);
        world.ExecutePendingCommands();
        Assert.False(map.HasPassingWidth(114));
        Assert.True(vehicle.RoadRoute.SingleLane[5]);
        world.QueueSkidTrailPath(115, 117, true);
        world.ExecutePendingCommands();
        Assert.True(map.HasPassingWidth(114));
        Assert.False(vehicle.RoadRoute.SingleLane[5]);
    }

    [Fact]
    public void PassingPlaceEditorStoresOneStrokeAndUndoPreservesRoad()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        var document = new EditorDocument { World = SimulationWorld.DefaultScenario(42, 16) };
        document.World.Roads.Add(new() { From = 34, To = 210, Surface = "Dirt" });
        var ui = new EditorUiState();
        ui.Map.StructureTool = StructureTool.PassingPlace;
        var view = new MapEditorView(new(document.Scene, ui, (_, _) => { }, (_, _) => { }, action => { action(); return true; },
            _ => { }, _ => { }, () => true, () => null, () => ""));
        view.StructureClick(world, 50, null);
        view.StructureClick(world, 146, null);
        var segment = Assert.Single(document.World.PassingPlaces);
        Assert.Equal((50, 146), (segment.From, segment.To));
        document.History.Undo();
        Assert.Empty(document.World!.PassingPlaces);
        Assert.Single(document.World.Roads);
    }

    [Fact]
    public void PassingPlaceFromScenarioWidensExistingRoadAfterConstruction()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var scene = GameWorld.DefaultScenario(42, 16);
        for (int id = 0; id < 17 * 17; id++) scene.HeightPaint[id] = 4;
        scene.Roads.Add(new() { From = 34, To = 210, Surface = "Dirt" });
        scene.PassingPlaces.Add(new() { From = 50, To = 146 });
        world.StartScenario(scene);
        Assert.True(world.Map.HasPassingWidth(66));
        Assert.False(world.Map.HasPassingWidth(50));
        Assert.Equal(0, world.Expenses);
    }

    [Fact]
    public void PassingPlaceChargesOnlyAddedWidthAndPreservesRoadAndWearAcrossReloadAndRemoval()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        map.SetRoadCondition(82, .65f);
        var before = map.Capture();
        var quote = RoadNetworkPlan.PassingPlace(world, 50, 98);
        Assert.Null(quote.Problem);
        Assert.Equal(31.25, quote.UsableMetres, 4);
        Assert.Equal(20.42, quote.RequiredMetres, 4);
        Assert.Equal(3 * .65 * RoadNetworkPlan.StrokeCost(world, 1, RoadPaving.Dirt), quote.Cost, 3);
        var record = new PassingPlaceCommand(98, 50, false).ToRecord(7);
        Assert.Equal(record, WorldCommandFactory.Create(record).ToRecord(7));
        world.ExecuteCommandSynchronously(WorldCommandFactory.Create(record));
        Assert.Equal(quote.Cost, world.Expenses, 6);
        Assert.Equal(.65f, map.GetRoadCondition(82));
        Assert.Equal(RoadPaving.Dirt, map.GetRoadPaving(82));
        Assert.True(map.IsPassingPlace(50));
        Assert.True(map.HasPassingWidth(66));
        Assert.Equal(5.3f * WorldScale.MetresToWorld, map.PavedWidth(50), 5);
        using (var terrain = new Terrain(map, deferGeometry: true)) {
            Assert.Equal(TerrainMap.SurfaceWidth(RoadPaving.Macadam), terrain.RoadEnds(50, false).W, 5);
            Assert.Equal(TerrainMap.SurfaceWidth(RoadPaving.Asphalt), terrain.RoadEnds(50, false).Y, 5);
        }
        ulong revision = map.NavigationVersion;
        world.QueuePassingPlace(50, 98, false);
        world.ExecutePendingCommands();
        Assert.Equal(revision, map.NavigationVersion);
        Assert.Equal(quote.Cost, world.Expenses, 6);
        var saved = map.Capture();
        map.Restore(before);
        Assert.False(map.IsPassingPlace(66));
        map.Restore(saved);
        Assert.True(map.HasPassingWidth(66));
        world.QueuePassingPlace(50, 98, true);
        world.ExecutePendingCommands();
        Assert.Equal(before.Roads, map.Capture().Roads);
    }

    [Fact]
    public void PassingPlaceAndPendingRemovalSurviveWorldSave()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(64, 78, RoadPaving.Macadam);
        world.QueuePassingPlace(66, 75, false);
        world.ExecutePendingCommands();
        Assert.True(world.Map.HasPassingWidth(68));
        world.QueuePassingPlace(72, 75, true);
        using var saved = new MemoryStream();
        world.Save(saved);
        saved.Position = 0;
        using var restored = FoundationPersistenceTests.FlatWorld();
        restored.Load(saved);
        while (restored.ForegroundPending) restored.ContinueCommands(7);
        world.ExecutePendingCommands();
        Assert.Equal(world.Map.Capture().Roads, restored.Map.Capture().Roads);
        Assert.True(restored.Map.HasPassingWidth(68));
        Assert.False(restored.Map.IsPassingPlace(72));
        Assert.Equal(world.Expenses, restored.Expenses);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("bend")]
    [InlineData("rail")]
    [InlineData("occupied")]
    [InlineData("credit")]
    public void InvalidPassingPlaceNeverChargesOrWidensPartOfTheRoad(string reason)
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        if (reason == "rail") map.BuildRailBed([81, 82, 83]);
        if (reason == "occupied") map.MobileOccupied = id => id == 82;
        if (reason == "credit") {
            world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = 1 });
            world.ExecutePendingCommands();
        }
        int end = reason switch { "short" => 50, "bend" => 147, _ => 146 };
        Assert.NotNull(RoadNetworkPlan.PassingPlace(world, 50, end).Problem);
        world.QueuePassingPlace(50, end, false);
        world.ExecutePendingCommands();
        Assert.Equal(0, world.Expenses);
        Assert.DoesNotContain(map.RoadTiles, map.IsPassingPlace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DemolitionCannotRemoveAnOccupiedPassingPlace(bool bulldoze)
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        world.QueuePassingPlace(50, 146, false);
        world.ExecutePendingCommands();
        map.MobileOccupied = id => id == 82;
        var before = map.Capture();
        double expenses = world.Expenses;
        if (bulldoze) world.QueueBulldoze(50, 98, BulldozeFilter.Roads);
        else world.QueueRoadPath(50, 98, true);
        world.ExecutePendingCommands();
        Assert.Equal(before.Roads, map.Capture().Roads);
        Assert.Equal(expenses, world.Expenses);
    }

    [Fact]
    public void PassingPlacesMergeAndShortFragmentsLoseTheirFullWidth()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePassingPlace(50, 98, false);
        world.QueuePassingPlace(114, 162, false);
        world.ExecutePendingCommands();
        Assert.True(map.HasPassingWidth(98));
        Assert.True(map.HasPassingWidth(114));
        map.MobileOccupied = id => id == 98;
        // A single-tile cut turns both neighbours into tapers, including the occupied one.
        world.QueuePassingPlace(82, 82, true);
        world.ExecutePendingCommands();
        Assert.True(map.HasPassingWidth(98));
        world.QueuePassingPlace(82, 98, true);
        world.ExecutePendingCommands();
        Assert.True(map.HasPassingWidth(98));
        map.MobileOccupied = null;
        world.QueuePassingPlace(82, 98, true);
        world.ExecutePendingCommands();
        Assert.False(map.HasPassingWidth(66));
        Assert.False(map.IsPassingPlace(82));
        map.BuildRoadTilePath(130, 146, RoadPaving.Asphalt);
        Assert.False(map.IsPassingPlace(130));
        map.RemoveRoadTilePath(50, 66);
        Assert.False(map.IsPassingPlace(50));
    }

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
