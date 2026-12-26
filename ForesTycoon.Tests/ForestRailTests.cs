namespace ForesTycoon.Tests;

[SpeciesBook]
public class ForestRailTests
{
    private const int Landing = 99, Mill = 195;

    [Fact]
    public void TrackPreviewNamesTheSkidTrailOrTimberStackThatBlocksTheLine()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Asphalt);
        world.Map.MarkSkidTrailPath(130, 135);
        Assert.True(world.Logistics.PlaceStack(147));
        var trail = world.Logistics.PlanTrack(116, 148);
        Assert.Equal(132, trail.Obstacle);
        Assert.Contains("közelítőnyom", trail.Problem);
        var stack = world.Logistics.PlanTrack(147, 149);
        Assert.Equal(147, stack.Obstacle);
        Assert.Contains("sarang", stack.Problem);
    }

    // Across a ramp the two differ on purpose: the road follows the ground, the track gets a level foundation
    // (TerrainMapTests.RailOverOneRaisedCornerRampsUpOnAnInclinedFoundationAndIsCharged).
    [Theory]
    [InlineData(135, 137)] // along a ramp
    public void TrackMatchesTheRoadSurfaceWithoutAddingRoadAccess(int start, int end)
    {
        static TerrainMap Hillside() => new(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4);
        var road = Hillside();
        road.BuildRoadTilePath(start, end, RoadPaving.Macadam);
        Assert.Equal(3, road.RoadCount);
        using var world = new GameWorld(Hillside());
        world.Forest.Clear();
        var plan = world.Logistics.PlanTrack(start, end);
        Assert.Null(plan.Problem);
        Assert.Empty(world.Map.Capture().RoadHeights);
        foreach (var corner in road.Capture().RoadHeights)
            Assert.Equal(corner.Height, plan.BedHeights[corner.NodeId]);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        void Check()
        {
            Assert.Equal(0, world.Map.RoadCount);
            Assert.All(plan.Tiles, id => Assert.False(world.Map.IsNetworkTile(id)));
            Assert.Equal(road.Capture().RoadHeights, world.Map.Capture().RoadHeights);
            using var terrain = new Terrain(world.Map, deferGeometry: true);
            foreach (bool curved in new[] { false, true }) {
                terrain.SetCurvedEstate(curved);
                foreach (int id in plan.Tiles) {
                    Assert.True(road.TryGetRoadTileCenter(id, out var center));
                    Assert.True(terrain.TryGetVisualGround(center.X, center.Y, out var z));
                    Assert.Equal(center.Z, z, 4);
                    Assert.Equal(center.Z, terrain.SelectionPoint(id, .5f, .5f).Z, 4);
                }
            }
        }
        Check();
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        Check();
    }

    // The player's own flow: raise one corner, then build a road and a rail across it with the queued commands.
    [Fact]
    public void ARaisedCornerStopsARoadButARailRampsOverItForAFoundationPrice()
    {
        static GameWorld Raised()
        {
            var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
            world.Forest.Clear();
            world.QueueElevationEdit(world.Map.GetNode(8, 9).Id, 1, 0, 1);
            world.ExecutePendingCommands();
            return world;
        }
        int Tile(GameWorld w, int u) => w.Map.GetTile(u, 8).Id;

        using (var world = Raised()) {
            world.QueueRoadPath(Tile(world, 4), Tile(world, 12), false, RoadPaving.Macadam);
            world.ExecutePendingCommands();
            Assert.False(world.Map.IsNetworkTile(Tile(world, 7)));
            Assert.False(world.Map.IsNetworkTile(Tile(world, 8)));
            Assert.All(world.Map.RoadTiles, id => Assert.False(world.Map.HasEarthwork(world.Map.Tiles[id])));
        }
        using (var world = Raised()) {
            var plan = world.Logistics.PlanTrack(Tile(world, 4), Tile(world, 12));
            Assert.Null(plan.Problem);
            Assert.Equal(world.Tuning[Tune.MacadamBuild] * 1.5 * 9 + 2 * world.Tuning[Tune.RailFoundationCost], plan.Cost, 6);
            double before = world.Expenses;
            world.QueueRailBuild(plan);
            world.ExecutePendingCommands();
            Assert.True(world.Map.HasRailBed(Tile(world, 7)) && world.Map.HasRailBed(Tile(world, 8)));
            Assert.True(world.Map.HasEarthwork(world.Map.Tiles[Tile(world, 8)]));
            Assert.Equal(plan.Cost, world.Expenses - before, 6);
        }
    }

    [Fact]
    public void AdjacentRoadDemolitionPreservesRailBedAndSharedCorners()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4));
        world.Forest.Clear();
        world.QueueRailBuild(world.Logistics.PlanTrack(136, 168));
        world.ExecutePendingCommands();
        var map = world.Map;
        var bed = map.Capture().RoadHeights;
        Assert.NotEmpty(bed);
        Assert.Equal(3, map.BuildRoadTilePath(137, 169).Length);
        Assert.Equal(3, map.RemoveRoadTilePath(137, 169).Length);
        Assert.Equal(bed, map.Capture().RoadHeights);
        Assert.True(map.HasRailBed(152));
        Assert.False(map.IsNetworkTile(152));
    }

    [Fact]
    public void TurningOnAnExistingRampIsRejectedWithoutMovingTheTrack()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4));
        world.Forest.Clear();
        world.QueueRailBuild(world.Logistics.PlanTrack(135, 136));
        world.ExecutePendingCommands();
        var bed = world.Map.Capture().RoadHeights;
        var turn = world.Logistics.PlanTrack(136, 168);
        Assert.NotNull(turn.Problem);
        Assert.Equal(136, turn.Obstacle);
        Assert.Equal(bed, world.Map.Capture().RoadHeights);
        Assert.Null(world.Logistics.PlanTrack(136, 137).Problem);
    }

    private static GameWorld Estate()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(world.Logistics.PlaceDepot(51));
        Assert.True(world.Logistics.PlaceMill(Mill), world.Logistics.Status);
        Assert.True(world.Logistics.PlaceStack(Landing));
        return world;
    }

    [Fact]
    public void BareTrackCanPrecedeFacilitiesAndJoinInEitherDirection()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        var l = world.Logistics;
        void Lay(int a, int b) {
            var plan = l.PlanTrack(a, b);
            Assert.Null(plan.Problem);
            world.QueueRailBuild(plan);
            world.ExecutePendingCommands();
        }
        Lay(131,115);
        Lay(179,163);
        Assert.Empty(l.Railways);
        Assert.Equal(2,l.UnfinishedTracks.Count);
        Assert.NotNull(l.PlanStation(115,Landing).Problem);
        Lay(131,163);
        var track = Assert.Single(l.UnfinishedTracks);
        Assert.Equal(5,track.Tiles.Length);
        Assert.All(track.Tiles, id => Assert.True(world.Map.HasGroundReservation(id)));
        Assert.Null(l.PlanTrack(147,149).Problem); // a switch off the middle of the bare track
        Assert.NotNull(l.PlanTrack(115,179).Problem);
        Assert.Equal(5 * 1.5 * world.Tuning[Tune.MacadamBuild],world.Expenses,5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TrackThenTwoStationsSurviveSaveAndOnlyRunOnRequest(bool loadingFirst)
    {
        using var world = Estate();
        var l = world.Logistics;
        var price = l.PlanRailway(Landing, Mill).Cost;
        Assert.NotNull(l.PlanStation(115, Landing).Problem);
        Assert.NotNull(l.PlanTrack(99,179).Problem);
        Assert.NotNull(l.PlanTrack(114,178).Problem);
        var plan = l.PlanTrack(179,115);
        Assert.Null(plan.Problem);
        world.QueueRailBuild(plan);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.Equal(plan.Cost,world.Expenses,5);
        Assert.NotNull(l.PlanStation(147,Landing).Problem);
        Assert.NotNull(l.PlanStation(115,Mill).Problem);
        var first = loadingFirst ? l.PlanStation(115,Landing) : l.PlanStation(179,Mill);
        Assert.Null(first.Problem);
        world.QueueRailBuild(first);
        void Reload() {
            using var save = new MemoryStream();
            world.Save(save);
            save.Position = 0;
            world.Load(save);
            world.ExecutePendingCommands();
            l = world.Logistics;
        }
        Reload();
        Assert.Empty(l.Railways);
        Assert.Single(l.UnfinishedTracks);
        Assert.NotNull(l.PlanTrack(loadingFirst ? 115 : 179, loadingFirst ? 116 : 180).Problem);
        if (loadingFirst) Assert.False(l.RemoveStack(Landing));
        var last = loadingFirst ? l.PlanStation(179,Mill) : l.PlanStation(115,Landing);
        Assert.Null(last.Problem);
        world.QueueRailBuild(last);
        world.QueueRailBuild(last);
        Reload();
        Assert.Empty(l.UnfinishedTracks);
        var line = Assert.Single(l.Railways);
        Assert.Equal(new[]{115,131,147,163,179},line.Tiles);
        Assert.False(line.Running);
        Assert.Equal(price,world.Expenses,5);
        l.StackAt(Landing).Add(6,90);
        world.QueueRailService(Landing,true);
        world.ExecutePendingCommands();
        for (int i=0;i<1200 && line.Delivered==0;i++) world.Update(1d/30);
        Assert.Equal(6,line.Delivered);
    }

    [Fact]
    public void JoiningTracksWithOppositeStationsCompletesOnePausedShuttle()
    {
        using var world = Estate();
        var l = world.Logistics;
        Span<int> targets = stackalloc int[4];
        Assert.Equal(1, l.StationTargets(115,-1,-1,targets));
        Assert.Equal(Landing,targets[0]);
        Assert.Equal(1, l.StationTargets(179,-1,-1,targets));
        Assert.Equal(Mill,targets[0]);
        Assert.Equal(0, l.StationTargets(147,-1,-1,targets));
        void Build(RailPlan plan) {
            Assert.Null(plan.Problem);
            world.QueueRailBuild(plan);
            world.ExecutePendingCommands();
        }
        Build(l.PlanTrack(115,131));
        Build(l.PlanTrack(179,163));
        Build(l.PlanStation(115,Landing));
        Build(l.PlanStation(179,Mill));
        Assert.Empty(l.Railways);
        Build(l.PlanTrack(163,131));
        Assert.Empty(l.UnfinishedTracks);
        var train = Assert.Single(l.Railways);
        Assert.Equal(Landing,train.From);
        Assert.Equal(Mill,train.To);
        Assert.False(train.Running);
        Assert.Equal(new[]{115,131,147,163,179},train.Tiles);
    }

    [Fact]
    public void ApprovedLineReservesItsTrackAndRejectsDuplicateSpending()
    {
        using var world = Estate();
        var l = world.Logistics;
        var plan = l.PlanRailway(Landing, Mill);
        Assert.Null(plan.Problem);
        Assert.True(plan.Tiles.Length >= 2 && plan.Cost > 0);
        Assert.Empty(l.Railways);
        double before = world.Expenses;
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        var line = Assert.Single(l.Railways);
        Assert.Equal(plan.Tiles, line.Tiles);
        Assert.False(line.Running);
        Assert.All(line.Tiles, tile => Assert.True(world.Map.HasGroundReservation(tile)));
        Assert.False(l.RemoveStack(Landing));
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.Single(l.Railways);
        Assert.Equal(before + plan.Cost, world.Expenses, 5);
    }

    [Fact]
    public void ConstructionNeverSubstitutesANewRouteAfterConfirmation()
    {
        using var world = Estate();
        var plan = world.Logistics.PlanRailway(Landing, Mill);
        Assert.Null(plan.Problem);
        int tile = plan.Tiles[1];
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [tile] = ForestSpecies.Oak });
        var changed = world.Logistics.PlanRailway(Landing, Mill);
        Assert.Null(changed.Problem);
        Assert.DoesNotContain(tile, changed.Tiles);
        double before = world.Expenses;
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Railways);
        Assert.Equal(before, world.Expenses);
    }

    [Fact]
    public void RailDraftRetainsTheLineAndAsksOnlyForTheSourceBeforeReview()
    {
        using var world = WorldLoader.CreateStart(
            Path.Combine(AppContext.BaseDirectory, "Content/Scenes/erdoev.project.json"), enableRendering: false);
        var l = world.Logistics;
        var line = Assert.Single(l.Railways);
        var draft = new TimberHaulDraft();
        draft.Begin(l, line);
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.NotNull(draft.Pick(l, 136));
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        Assert.Null(draft.Pick(l, 136));
        Assert.Equal(HaulStop.Review, draft.Next);
        Assert.Equal(l.StackAt(line.From).Id, draft.Order.StackId);
        Assert.Equal(draft.Order.StackId, draft.Order.CarrierId);
        Assert.Equal(line.To, draft.Order.MillTile);
        Assert.Equal(FleetVehicleType.Train, draft.Order.Carrier);
        draft.Back();
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.Null(draft.Pick(l, 136));
        Assert.False(line.Running);
        Assert.Equal(0, l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).SourceCompartment);
        world.QueueTimberHaul(draft.Order);
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        Assert.True(line.Running);
        draft.Begin(l);
        Assert.Null(draft.Pick(l, 136));
        Assert.Null(draft.Pick(l, line.From));
        Assert.Equal(FleetVehicleType.Train, draft.ToMill(l, l.MillAt(line.To)).Carrier);
        Assert.Null(draft.Pick(l, line.To));
        draft.Back();
        Assert.True(l.PlaceMill(176), l.Status);
        Assert.Equal(FleetVehicleType.Truck, draft.ToMill(l, l.MillAt(176)).Carrier);
        draft.SelectCarrier(FleetVehicleType.Truck, l.Trucks.Single().Id);
        Assert.Null(draft.Pick(l, line.To));
        Assert.Equal(FleetVehicleType.Truck, draft.Order.Carrier);
    }

    [Fact]
    public void ShippedForestYearLetsThePlayerChooseTheTrainForRealThinning()
    {
        using var world = WorldLoader.CreateStart(
            Path.Combine(AppContext.BaseDirectory, "Content/Scenes/erdoev.project.json"), enableRendering: false);
        var l = world.Logistics;
        var line = Assert.Single(l.Railways);
        Assert.False(line.Running);
        Assert.True(line.Tiles.Length >= 3);
        Assert.Empty(world.SceneProblems);
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var stack = l.StackAt(line.From);
        var order = new TimberHaulOrder(1, stack.Id, line.To, processor.Id, FleetVehicleType.Train, stack.Id);
        world.QueueTimberHaul(order);
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        Assert.True(l.HaulInService(order));
        for (int tick = 0; tick < 3600 && line.Delivered == 0; tick++) world.Update(1d / 30);
        Assert.True(line.Delivered > 0 && line.Delivered <= site.ExtractedVolume + .01, l.Status);
        Assert.Equal(line.Delivered, world.DeliveredTimber, 4);
        Assert.Equal(TruckPhase.Parked, l.Trucks.Single().Phase);
    }

    [Fact]
    public void IndependentLinesSurviveQueuedSaveAndUseTheSharedVehicleClockOnce()
    {
        using var world = Estate();
        const int north = 49, sawmill = 176;
        var l = world.Logistics;
        Assert.True(l.PlaceStack(north), l.Status);
        Assert.True(l.PlaceMill(sawmill), l.Status);
        foreach (var (from, to) in new[] { (Landing, Mill), (north, sawmill) }) {
            var plan = l.PlanRailway(from, to);
            Assert.Null(plan.Problem);
            l.StackAt(from).Add(6, 90);
            world.QueueRailBuild(plan);
            world.QueueRailService(from, true);
        }
        using var data = new MemoryStream();
        world.Save(data);
        data.Position = 0;
        world.Load(data);
        world.ExecutePendingCommands();
        l = world.Logistics;
        Assert.Equal(2, l.Railways.Count);
        var first = l.Railways.Single(r => r.From == Landing);
        var other = l.Railways.Single(r => r.From == north);
        Assert.Empty(first.Tiles.Intersect(other.Tiles));
        for (int i = 0; i < 60 && first.Position == 0; i++) world.Update(1d / 30);
        // The first step only pulls away.
        Assert.InRange(first.Position, 1e-6, .3 * world.Tuning[Tune.TrainEmptySpeed] * world.Tuning[Tune.VehicleTimeScale] / 30);
        Assert.Equal(first.Position, other.Position);
        world.QueueRailService(north, false);
        world.ExecutePendingCommands();
        for (int i = 0; i < 300; i++) world.Update(1d / 30);
        Assert.Equal(6, first.Delivered);
        Assert.Equal(6, other.Cargo);
        Assert.Equal(6, world.DeliveredTimber, 4);
        world.QueueRailService(north, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 300; i++) world.Update(1d / 30);
        Assert.Equal(6, other.Delivered);
        Assert.Equal(12, world.DeliveredTimber, 4);
    }

    [Fact]
    public void ATrainSharesRealStockAndReloadsMidJourneyWithoutDuplicatePayment()
    {
        using var world = Estate();
        var l = world.Logistics;
        var stack = l.StackAt(Landing);
        stack.Add(9, 180);
        world.QueueRailBuild(l.PlanRailway(Landing, Mill));
        world.ExecutePendingCommands();
        var line = Assert.Single(l.Railways);
        world.Update(1d / 30);
        Assert.Equal(9, stack.Volume);
        stack.Take(2);
        double income = world.Income;
        world.QueueRailService(Landing, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 900 && line.Position == 0; i++) world.Update(1d / 30);
        Assert.True(line.Position > 0 && line.Cargo > 0);
        Assert.Equal(7, line.Cargo + stack.Volume, 4);
        Assert.Equal(7, l.PublishedRemaining, 4);
        Assert.Equal(income, world.Income);
        using var data = new MemoryStream();
        world.Save(data);
        data.Position = 0;
        world.Load(data);
        var saved = Assert.Single(world.Logistics.Railways);
        Assert.Equal(line.Position, saved.Position);
        Assert.Equal(line.Cargo, saved.Cargo);
        for (int i = 0; i < 2400; i++) world.Update(1d / 30);
        Assert.Equal(7, world.DeliveredTimber, 4);
        Assert.Equal(7, world.Logistics.MillAt(Mill).Received, 4);
        Assert.Equal(0, saved.Cargo);
        Assert.True(world.Income > income && world.Logistics.RunningCosts > 0);
        Assert.Equal(0, saved.Position);
    }
}
