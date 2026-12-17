using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[SpeciesBook]
public class ForestRailTests
{
    private const int Landing = 99, Mill = 195;

    [Theory]
    [InlineData(136, 168)] // across a ramp, on a level foundation
    [InlineData(135, 137)] // along a ramp
    public void TrackUsesTheRoadEarthworkWithoutAddingRoadAccess(int start, int end)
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

    private const string CrossingRule = "Utat csak egyenes, sík szakaszon, derékszögben keresztezhet a sín.";

    private static GameWorld Flat()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        return world;
    }

    private static void BuildTrack(GameWorld world, int start, int end)
    {
        var plan = world.Logistics.PlanTrack(start, end);
        Assert.Null(plan.Problem);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
    }

    [Fact]
    public void TrackCrossesStraightFlatRoadAtRightAngles()
    {
        using var world = Flat();
        Assert.Equal(3, world.Map.BuildRoadTilePath(136, 168).Length);
        BuildTrack(world, 151, 153);
        void Check()
        {
            Assert.True(world.Map.IsLevelCrossing(152));
            Assert.False(world.Map.IsLevelCrossing(151));
            Assert.Equal(3, world.Map.RoadCount);
        }
        Check();
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        Check();
    }

    [Theory]
    [InlineData(120, 184, false, 136)] // runs along the road
    [InlineData(151, 168, true, 152)] // turns on the road tile
    public void TrackCannotRunAlongOrTurnOnARoad(int start, int end, bool vFirst, int obstacle)
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(136, 168);
        var plan = world.Logistics.PlanTrack(start, end, vFirst ? RoadBend.VFirst : RoadBend.Natural);
        Assert.Equal(CrossingRule, plan.Problem);
        Assert.Equal(obstacle, plan.Obstacle);
    }

    [Fact]
    public void TrackCannotEndOnARoad()
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(136, 168);
        var plan = world.Logistics.PlanTrack(151, 152);
        Assert.Equal(CrossingRule, plan.Problem);
        Assert.Equal(152, plan.Obstacle);
    }

    [Fact]
    public void RoadCannotEndOnATrack()
    {
        using var world = Flat();
        BuildTrack(world, 151, 153);
        world.Map.BuildRoadTilePath(136, 152);
        Assert.False(world.Map.IsRoadTile(152));
    }

    [Fact]
    public void RoadCanBeDrawnAcrossTrack()
    {
        using var world = Flat();
        BuildTrack(world, 151, 153);
        world.Map.BuildRoadTilePath(150, 154);
        Assert.False(world.Map.IsRoadTile(151));
        Assert.Equal(3, world.Map.BuildRoadTilePath(136, 168).Length);
        Assert.True(world.Map.IsLevelCrossing(152));
    }

    [Fact]
    public void RoadDemolitionThroughCrossingKeepsTrack()
    {
        using var world = Flat();
        BuildTrack(world, 151, 153);
        var bed = world.Map.Capture().RoadHeights;
        var edges = world.Map.GetRailEdges(152);
        world.Map.BuildRoadTilePath(136, 168);
        Assert.Equal(3, world.Map.RemoveRoadTilePath(136, 168).Length);
        Assert.Equal(0, world.Map.RoadCount);
        Assert.False(world.Map.IsLevelCrossing(152));
        Assert.Equal(edges, world.Map.GetRailEdges(152));
        Assert.Equal(bed, world.Map.Capture().RoadHeights);
    }

    [Theory]
    [InlineData(136, 152)]
    [InlineData(152, 136)]
    public void RoadRemovalUpToACrossingClearsItAndTheSaveStillLoads(int start, int end)
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(136, 168);
        BuildTrack(world, 151, 153);
        var edges = world.Map.GetRailEdges(152);
        world.Map.RemoveRoadTilePath(start, end);
        Assert.False(world.Map.IsRoadTile(152)); // no dead-end stub left on the track
        Reload(world);
        Assert.False(world.Map.IsLevelCrossing(152));
        Assert.Equal(edges, world.Map.GetRailEdges(152));
        Assert.True(world.Map.IsRoadTile(168));
    }

    private static GameWorld Estate()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(world.Logistics.PlaceDepot(67));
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
        Assert.Equal(2,l.Tracks.Count(p => !p.Complete));
        Assert.NotNull(l.PlanStation(115,Landing).Problem);
        Lay(131,163);
        var track = Assert.Single(l.Tracks);
        Assert.Equal(5,track.Tiles.Length);
        Assert.All(track.Tiles, id => Assert.True(world.Map.HasGroundReservation(id)));
        Assert.Null(l.PlanTrack(147,149).Problem); // a switch off the middle
        Assert.NotNull(l.PlanTrack(147,163).Problem); // not along the track itself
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
        Assert.Single(l.Tracks, p => !p.Complete);
        Assert.NotNull(l.PlanTrack(loadingFirst ? 115 : 179, loadingFirst ? 116 : 180).Problem);
        if (loadingFirst) Assert.False(l.RemoveStack(Landing));
        var last = loadingFirst ? l.PlanStation(179,Mill) : l.PlanStation(115,Landing);
        Assert.Null(last.Problem);
        world.QueueRailBuild(last);
        world.QueueRailBuild(last);
        Reload();
        Assert.DoesNotContain(l.Tracks, p => !p.Complete);
        var line = Assert.Single(l.Railways);
        Assert.Equal(new[]{115,131,147,163,179},line.Route);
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
        Assert.DoesNotContain(l.Tracks, p => !p.Complete);
        var train = Assert.Single(l.Railways);
        Assert.Equal(Landing,train.From);
        Assert.Equal(Mill,train.To);
        Assert.False(train.Running);
        Assert.Equal(new[]{115,131,147,163,179},train.Route);
    }

    private const string NoFacility = "A pályavég mellé rakodó, telephely, erdőrészlet vagy ipari üzem kell.";

    [Fact]
    public void StationCanServeDepot()
    {
        using var world = Estate();
        var l = world.Logistics;
        var depot = Assert.Single(l.Depots);
        int end = depot.Footprint.Max() + 1;
        BuildTrack(world, end, end + 2);
        var plan = l.PlanStation(end, depot.TileId);
        Assert.Null(plan.Problem);
        Assert.Equal(depot.TileId, plan.From);
        Assert.Null(l.PlanStation(end, depot.Footprint.Max()).Problem);
    }

    [Fact]
    public void StationCanServeAnyIndustry()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueRoadPath(34, 210, false);
        world.QueuePlaceDepot(67);
        world.QueuePlaceIndustry(Mill, ForestIndustry.PowerPlant);
        world.ExecutePendingCommands();
        var l = world.Logistics;
        var plant = Assert.Single(l.Mills);
        Assert.Equal(0, plant.Recipe.Wood);
        BuildTrack(world, 179, 163);
        Span<int> targets = stackalloc int[4];
        Assert.Equal(1, l.StationTargets(179, -1, -1, targets));
        Assert.Equal(plant.TileId, targets[0]);
        Assert.Null(l.PlanStation(179, Mill).Problem);
    }

    [Fact]
    public void CompartmentStationPlacesALanding()
    {
        using var world = Flat();
        var l = world.Logistics;
        Assert.True(l.DefineCompartment([164, 180, 181, 165]));
        var parcel = l.Compartments[0];
        // A free tile outside the compartment with a second one beyond it, in line away from the compartment.
        var c = parcel.Tiles.SelectMany(t => new[] { 1, -1 }.Select(d => (Tile: t, End: t + d, Beyond: t + 2 * d)))
            .First(c => l.CompartmentAt(c.End) == null && l.CompartmentAt(c.Beyond) == null &&
                c.End / 16 == c.Tile / 16 && c.Beyond / 16 == c.Tile / 16 && c.Beyond % 16 > 2);
        (int tile, int end) = (c.Tile, c.End);
        BuildTrack(world, end, c.Beyond);
        var plan = l.PlanStation(end, tile);
        Assert.Null(plan.Problem);
        Assert.Equal(tile, plan.From);
        Assert.Null(l.StackAt(tile));
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.NotNull(l.StackAt(tile));
        Assert.Equal(tile, Assert.Single(l.Tracks).From);
    }

    [Fact]
    public void StationNeedsAFacility()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        BuildTrack(world, 131, 115);
        Assert.Equal(NoFacility, world.Logistics.PlanStation(115, Landing).Problem);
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
        Assert.Equal(plan.Tiles, line.Route);
        Assert.False(line.Running);
        Assert.All(line.Route, tile => Assert.True(world.Map.HasGroundReservation(tile)));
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
        Assert.True(line.Route.Length >= 3);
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
        Assert.Empty(first.Route.Intersect(other.Route));
        for (int i = 0; i < 60 && first.Position == 0; i++) world.Update(1d / 30);
        Assert.Equal(.65 * world.Tuning[Tune.VehicleTimeScale] / 30, first.Position, 6);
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

    [Fact]
    public void BarrierFollowsTrainDistance()
    {
        using var world = Flat();
        var l = world.Logistics;
        var line = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Running = true, Cargo = 1 };
        l.Railways.Add(line);
        const int crossing = 152, at = 5;
        for (double p = 0; p <= 10; p += .25) {
            line.Position = p;
            Assert.Equal(Math.Abs(at - p) <= 2, l.BarrierDown(crossing));
        }
        line.Position = at;
        line.Running = false;
        Assert.True(l.BarrierDown(crossing)); // a stopped train over the crossing keeps it closed
        line.Position = 0;
        Assert.False(l.BarrierDown(crossing));
    }

    [Fact]
    public void TrainWaitsForStalledTruckOnCrossing()
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(136, 168);
        BuildTrack(world, 147, 157);
        const int crossing = 152, at = 5;
        Assert.True(world.Map.IsLevelCrossing(crossing));
        var l = world.Logistics;
        var line = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Running = true, Cargo = 1 };
        l.Railways.Add(line);
        bool stalled = true;
        world.Map.MobileOccupied = t => stalled && t == crossing;
        for (int i = 0; i < 900; i++) l.Update(1d / 30);
        Assert.True(line.Position > at - 2 && line.Position < at - .5, line.Position.ToString());
        Assert.True(l.BarrierDown(crossing));
        stalled = false;
        for (int i = 0; i < 900; i++) l.Update(1d / 30);
        Assert.Equal(10, line.Position);
    }

    [Fact]
    public void IdleTrainAtTheLandingLeavesTheBarrierUp()
    {
        using var world = Flat();
        var l = world.Logistics;
        var line = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Running = true };
        l.Railways.Add(line);
        const int crossing = 150;
        Assert.False(l.BarrierDown(crossing)); // waiting for cargo
        Assert.True(l.BarrierDown(148)); // the idle engine stands over index 1
        line.Cargo = 1;
        line.Dwell = .5;
        Assert.False(l.BarrierDown(crossing)); // loading
        Assert.True(l.BarrierDown(148));
        for (int i = 0; i < 300 && line.Position < 1; i++) l.Update(1d / 30);
        Assert.True(line.Position >= 1);
        Assert.True(l.BarrierDown(crossing));
    }

    [Fact]
    public void TrainWaitsForBrokenRigWhoseTrailerCoversTheCrossing()
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(120, 184);
        BuildTrack(world, 147, 157);
        const int crossing = 152, at = 5;
        var l = world.Logistics;
        var truck = l.Vehicles.SpawnTransit([120, 136, 152, 168, 184]);
        for (int i = 0; i < 3000 && truck.RoutePosition < 3; i++) l.Vehicles.Update(1d / 30);
        Assert.InRange(truck.RoutePosition, 3, 3.3);
        truck.Broken = true;
        Assert.False(world.Map.HasMobileObject(crossing)); // the cab is past it
        var line = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Running = true, Cargo = 1 };
        l.Railways.Add(line);
        for (int i = 0; i < 900; i++) l.Update(1d / 30);
        Assert.True(line.Position < at - .5, line.Position.ToString());
        truck.Broken = false;
        for (int i = 0; i < 3000 && !truck.TransitArrived; i++) l.Vehicles.Update(1d / 30);
        for (int i = 0; i < 900; i++) l.Update(1d / 30);
        Assert.Equal(10, line.Position);
    }

    [Fact]
    public void TrainPastTheHoldPointStillWaitsBeforeEnteringAnOccupiedCrossing()
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(136, 168);
        BuildTrack(world, 147, 157);
        const int crossing = 152, at = 5;
        var l = world.Logistics;
        var line = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Running = true, Cargo = 1, Position = at - 1 };
        l.Railways.Add(line);
        world.Map.MobileOccupied = t => t == crossing;
        for (int i = 0; i < 300; i++) l.Update(1d / 30);
        Assert.Equal(at - 1, line.Position);
    }

    private static void Reload(GameWorld world)
    {
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        world.ExecutePendingCommands();
    }

    private static void Build(GameWorld world, RailPlan plan)
    {
        Assert.Null(plan.Problem);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
    }

    [Fact]
    public void BranchJoinsMidTrackAsSwitch()
    {
        using var world = Flat();
        BuildTrack(world, 147, 157);
        var plan = world.Logistics.PlanTrack(152, 200);
        Assert.Equal(new[] { (152, false) }, plan.Junctions);
        Build(world, plan);
        void Check()
        {
            var l = world.Logistics;
            Assert.Equal(2, l.Tracks.Count);
            Assert.Equal(3, TerrainMap.CountEdges(world.Map.GetRailEdges(152)));
            Assert.True(world.Map.IsRailJunction(152));
            Assert.Null(l.FreeEnd(152)); // the switch takes no station
            Assert.Contains(l.Tracks, p => p.Tiles[0] == 152 || p.Tiles[^1] == 152);
        }
        Check();
        Reload(world);
        Check();
        // A switch takes no second branch, and a branch cannot set off along the track.
        Assert.NotNull(world.Logistics.PlanTrack(152, 136).Problem);
        Assert.NotNull(world.Logistics.PlanTrack(150, 148).Problem);
    }

    [Fact]
    public void StrokeAcrossTrackMakesDiamond()
    {
        using var world = Flat();
        BuildTrack(world, 147, 157);
        var plan = world.Logistics.PlanTrack(120, 184);
        Assert.Equal(new[] { (152, true) }, plan.Junctions);
        Build(world, plan);
        Assert.Equal(4, TerrainMap.CountEdges(world.Map.GetRailEdges(152)));
        Reload(world);
        Assert.True(world.Map.IsRailJunction(152));
        Assert.Equal(2, world.Logistics.Tracks.Count);
        // Trains cannot turn at a diamond, so joining the free ends of the two tracks is no loop.
        Assert.Null(world.Logistics.PlanTrack(157, 184, RoadBend.UFirst).Problem);
    }

    [Fact]
    public void LoopIsRejected()
    {
        using var world = Flat();
        BuildTrack(world, 147, 157);
        BuildTrack(world, 152, 200);
        Assert.Equal("A pálya nem zárható hurokká.", world.Logistics.PlanTrack(200, 157).Problem);
        Assert.Equal("A pálya nem zárható hurokká.", world.Logistics.PlanTrack(149, 200).Problem);
        Assert.Null(world.Logistics.PlanTrack(200, 203).Problem);
    }

    private static RailService Trunk(GameWorld world)
    {
        var l = world.Logistics;
        Build(world, l.PlanTrack(179, 115));
        Build(world, l.PlanStation(115, Landing));
        Build(world, l.PlanStation(179, Mill));
        return Assert.Single(l.Railways);
    }

    [Fact]
    public void TwoLandingsShareOneMillOverTrunk()
    {
        using var world = Estate();
        var l = world.Logistics;
        SharedTrunk(world);
        void Check()
        {
            Assert.Equal(2, l.Railways.Count);
            var first = l.Railways.Single(r => r.From == Landing);
            var branch = l.Railways.Single(r => r.From == SecondLanding);
            Assert.Equal(TrunkRoute, first.Route);
            Assert.Equal(BranchRoute, branch.Route);
            Assert.All(new[] { first, branch }, r => Assert.Equal(Mill, r.To));
            Assert.True(l.SharedRailTile(152));
            Assert.False(l.SharedRailTile(120));
            Assert.Equal(2, l.Tracks.Count);
        }
        Check();
        Reload(world);
        l = world.Logistics;
        Check();
    }

    [Fact]
    public void OldSingleLineSaveLoadsAsService()
    {
        using var world = Estate();
        var l = world.Logistics;
        l.StackAt(Landing).Add(6, 90);
        Build(world, l.PlanRailway(Landing, Mill));
        world.QueueRailService(Landing, true);
        world.ExecutePendingCommands();
        var line = Assert.Single(l.Railways);
        for (int i = 0; i < 900 && line.Position < 1; i++) world.Update(1d / 30);
        Assert.True(line.Position >= 1 && line.Cargo > 0);
        // One record per line, holding both stations and the train: the shape saves had before the network.
        var captured = l.Capture();
        var saved = Assert.Single(captured.Railways);
        Assert.Equal(new RailCheckpoint(Landing, Mill, line.Route, true, false, line.Position, line.Cargo, line.Value,
            line.Grades, 0, line.Dwell), saved with { Tiles = line.Route });
        Assert.Equal(line.Route, saved.Tiles);
        l.Restore(captured with { Railways = [new RailCheckpoint(Landing, Mill, saved.Tiles, true, false, saved.Position,
            saved.Cargo, saved.Value, saved.Grades, 0, saved.Dwell)] });
        var restored = Assert.Single(l.Railways);
        Assert.NotSame(line, restored);
        Assert.Equal(saved.Tiles, restored.Route);
        Assert.Equal((Landing, Mill, true, saved.Position, saved.Cargo), (restored.From, restored.To, restored.Running, restored.Position, restored.Cargo));
        Assert.Equal(saved.Tiles, Assert.Single(l.Tracks).Tiles);
        for (int i = 0; i < 2400 && restored.Delivered == 0; i++) world.Update(1d / 30);
        Assert.Equal(6, restored.Delivered, 4);
    }

    [Fact]
    public void AddingBranchKeepsRunningTrainState()
    {
        using var world = Estate();
        var l = world.Logistics;
        // A long way round to the mill's south side.
        Build(world, l.PlanTrack(115, 119));
        Build(world, l.PlanTrack(119, 183));
        Build(world, l.PlanTrack(183, 180));
        Build(world, l.PlanStation(115, Landing));
        Build(world, l.PlanStation(180, Mill));
        var service = Assert.Single(l.Railways);
        Assert.Equal(12, service.Route.Length);
        l.StackAt(Landing).Add(6, 90);
        world.QueueRailService(Landing, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 900 && service.Position < 2; i++) world.Update(1d / 30);
        var (position, cargo, route) = (service.Position, service.Cargo, service.Route);
        Assert.True(position >= 2 && cargo > 0);

        // A spur elsewhere leaves the route, and so the train, as it was.
        Build(world, l.PlanTrack(135, 137, RoadBend.VFirst));
        Assert.Same(service, Assert.Single(l.Railways));
        Assert.Same(route, service.Route);
        Assert.Equal((position, cargo, true), (service.Position, service.Cargo, service.Running));

        // A shorter way to the mill: the train keeps its load and starts again from the landing.
        Build(world, l.PlanTrack(118, 166));
        Build(world, l.PlanTrack(166, 179, RoadBend.VFirst));
        Assert.Equal(12, service.Route.Length);
        Build(world, l.PlanStation(179, Mill));
        Assert.Same(service, Assert.Single(l.Railways));
        Assert.Equal(new[] { 115, 116, 117, 118, 134, 150, 166, 165, 164, 163, 179 }, service.Route);
        Assert.Equal((0d, cargo, false, true), (service.Position, service.Cargo, service.Returning, service.Running));
        for (int i = 0; i < 2400 && service.Delivered == 0; i++) world.Update(1d / 30);
        Assert.Equal(6, service.Delivered, 4);
    }

    [Fact]
    public void ServiceKeepsItsMillWhenANearerMillJoins()
    {
        using var world = Estate();
        var l = world.Logistics;
        world.Map.BuildRoadTilePath(44, 220, RoadPaving.Macadam);
        const int near = 138;
        Assert.True(l.PlaceMill(near), l.Status);
        Build(world, l.PlanTrack(115, 119));
        Build(world, l.PlanTrack(119, 183));
        Build(world, l.PlanTrack(183, 180));
        Build(world, l.PlanStation(115, Landing));
        Build(world, l.PlanStation(180, Mill));
        var service = Assert.Single(l.Railways);
        l.StackAt(Landing).Add(6, 90);
        world.QueueRailService(Landing, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 3000 && service.Position < 8; i++) world.Update(1d / 30);
        Assert.True(service.Position >= 8, service.Position.ToString());
        var (position, route) = (service.Position, service.Route);
        // A second mill now lies on a spur off the trunk, nearer than the train's own.
        Build(world, l.PlanTrack(118, 102));
        Build(world, l.PlanTrack(102, 105));
        Build(world, l.PlanTrack(105, 137));
        Build(world, l.PlanStation(137, near));
        Assert.Same(service, Assert.Single(l.Railways));
        Assert.Equal((Mill, position), (service.To, service.Position));
        Assert.Same(route, service.Route);
        Reload(world);
        var loaded = Assert.Single(world.Logistics.Railways);
        Assert.Equal((Mill, position), (loaded.To, loaded.Position));
        Assert.Equal(route, loaded.Route);
    }

    [Fact]
    public void UngradeableLegacyLineKeepsItsTrainOnLoad()
    {
        using var source = Estate();
        source.QueueRailBuild(source.Logistics.PlanRailway(Landing, Mill));
        source.ExecutePendingCommands();
        source.Logistics.StackAt(Landing).Add(6, 90);
        source.QueueRailService(Landing, true);
        source.ExecutePendingCommands();
        var line = Assert.Single(source.Logistics.Railways);
        for (int i = 0; i < 900 && line.Position < 1; i++) source.Update(1d / 30);
        Assert.True(line.Position >= 1 && line.Cargo > 0);
        var saved = source.Logistics.Capture();
        using var world = Estate();
        // A machine parked on the line keeps its old bed from being graded again.
        world.Map.MobileOccupied = t => t == line.Route[2];
        world.Logistics.Restore(saved);
        Assert.False(world.Map.HasRailBed(line.Route[2]));
        var loaded = Assert.Single(world.Logistics.Railways);
        Assert.Equal(line.Route, loaded.Route);
        Assert.Equal((line.Position, line.Cargo, true), (loaded.Position, loaded.Cargo, loaded.Running));
    }

    [Fact]
    public void LoopedSaveIsRejected()
    {
        using var source = Flat();
        BuildTrack(source, 147, 151);
        var saved = source.Logistics.Capture();
        // Two switches joined by a second track close a ring that the planner never allows.
        var ring = new RailCheckpoint(-1, -1, [148, 132, 133, 134, 150], false, false, 0, 0, 0, default, 0, 0, true);
        using var world = Flat();
        Assert.ThrowsAny<Exception>(() => world.Logistics.Restore(saved with { Railways = [.. saved.Railways, ring] }));
        using var open = Flat();
        open.Logistics.Restore(saved with { Railways = [.. saved.Railways, ring with { Tiles = [148, 132, 133, 134] }] });
        Assert.Equal(2, open.Logistics.Tracks.Count);
    }
    private const int SecondLanding = 51;
    private static readonly int[] TrunkRoute = [100, 101, 102, 103, 104, 120, 136, 152, 168, 184, 183, 182, 181, 180];
    private static readonly int[] BranchRoute = [52, 53, 54, 55, 56, 57, 58, 74, 90, 106, 122, 138, 137, 136, 152, 168, 184, 183, 182, 181, 180];

    // Two landings feeding one mill; the branch joins the trunk at a switch on 136, well clear of every station.
    private static (RailService First, RailService Branch) SharedTrunk(GameWorld world, float wood = 400)
    {
        var l = world.Logistics;
        Assert.True(l.PlaceStack(SecondLanding), l.Status);
        Build(world, l.PlanTrack(100, 104));
        Build(world, l.PlanTrack(104, 184));
        Build(world, l.PlanTrack(184, 180));
        Build(world, l.PlanStation(100, Landing));
        Build(world, l.PlanStation(180, Mill));
        var trunk = Assert.Single(l.Railways);
        Build(world, l.PlanTrack(52, 58));
        Build(world, l.PlanTrack(58, 138));
        Build(world, l.PlanTrack(138, 136));
        Assert.Single(l.Railways);
        Build(world, l.PlanStation(52, SecondLanding));
        Assert.Same(trunk, l.Railways.Single(r => r.From == Landing));
        l.StackAt(Landing).Add(wood, wood * 15);
        l.StackAt(SecondLanding).Add(wood, wood * 15);
        return (trunk, l.Railways.Single(r => r.From == SecondLanding));
    }

    // Whether the drawn trains overlap on any tile of both routes.
    private static bool Meet(RailService a, RailService b)
    {
        var (bodyA, bodyB) = (ForestryLogistics.TrainBody(a, a.Position), ForestryLogistics.TrainBody(b, b.Position));
        return a.Route.Any(t => Array.IndexOf(b.Route, t) is int j and >= 0 &&
            ForestryLogistics.Covers(bodyA, Array.IndexOf(a.Route, t)) && ForestryLogistics.Covers(bodyB, j));
    }

    // One run checks both: the trains never meet on shared track, and neither starves the other.
    [Fact]
    public void TrainsShareTheTrunkWithoutMeetingAndBothKeepDelivering()
    {
        using var world = Estate();
        var (first, branch) = SharedTrunk(world);
        world.QueueRailService(Landing, true);
        world.QueueRailService(branch.From, true);
        world.ExecutePendingCommands();
        bool waited = false;
        for (int i = 0; i < 8000; i++) {
            world.Update(1d / 30);
            Assert.False(Meet(first, branch), $"tick {i}: {first.Position} / {branch.Position}");
            waited |= first.Waiting || branch.Waiting;
        }
        Assert.True(waited);
        Assert.True(first.Delivered >= 2 * RailService.Capacity && branch.Delivered >= 2 * RailService.Capacity, $"{first.Delivered} / {branch.Delivered}");
    }

    [Fact]
    public void WaitingTrainProceedsAfterRelease()
    {
        using var world = Estate();
        var l = world.Logistics;
        var (first, branch) = SharedTrunk(world);
        world.QueueRailService(branch.From, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 3000 && branch.Position < 15; i++) world.Update(1d / 30);
        Assert.True(branch.Position >= 15);
        world.QueueRailService(Landing, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 120 && !first.Waiting; i++) world.Update(1d / 30);
        Assert.True(first.Waiting);
        Assert.True(branch.Position > 12);
        double held = first.Position;
        // Held with the drawn front on the edge of the switch tile (route index 6).
        Assert.Equal(5.5, ForestryLogistics.TrainBody(first, held).Front, 6);
        // Reservations are not saved: they come back from the positions.
        Reload(world);
        l = world.Logistics;
        first = l.Railways.Single(r => r.From == Landing);
        branch = l.Railways.Single(r => r.From == SecondLanding);
        world.Update(1d / 30);
        Assert.True(first.Waiting);
        Assert.Equal(held, first.Position, 6);
        for (int i = 0; i < 6000 && first.Delivered == 0; i++) {
            world.Update(1d / 30);
            Assert.False(Meet(first, branch));
        }
        Assert.True(first.Delivered > 0);
        Assert.False(first.Waiting);
    }

    [Fact]
    public void TrainHeldForTrackLeavesTheCrossingBeyondOpen()
    {
        using var world = Flat();
        world.Map.BuildRoadTilePath(136, 168);
        BuildTrack(world, 147, 157);
        const int crossing = 152;
        var l = world.Logistics;
        var held = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Running = true, Cargo = 1 };
        // A paused train on the far stretch holds 152-157.
        var other = new RailService { From = -1, To = -1, Route = Enumerable.Range(152, 6).Reverse().ToArray(), Cargo = 1 };
        l.Railways.AddRange([held, other]);
        l.RebuildReservations();
        for (int i = 0; i < 300; i++) l.Update(1d / 30);
        Assert.Equal(4.5, ForestryLogistics.TrainBody(held, held.Position).Front, 6); // the crossing is index 5
        Assert.True(held.Waiting);
        Assert.False(l.BarrierDown(crossing));
        l.Railways.Remove(other);
        l.RebuildReservations();
        for (int i = 0; i < 900 && held.Position < 5; i++) l.Update(1d / 30);
        Assert.True(held.Position >= 5);
    }

    [Fact]
    public void NoJunctionWithinTwoTilesOfAStation()
    {
        using var world = Estate();
        var l = world.Logistics;
        Trunk(world); // 115 (landing) … 179 (mill)
        foreach (int tile in new[] { 131, 147, 163 }) {
            var plan = l.PlanTrack(tile, tile + 2);
            Assert.Equal("Kitérő és vágánykeresztezés nem lehet két csempén belül az állomástól.", plan.Problem);
            Assert.Equal(tile, plan.Obstacle);
        }
        // A station cannot go in beside an existing switch either.
        using var bare = Estate();
        l = bare.Logistics;
        Build(bare, l.PlanTrack(179, 115));
        Build(bare, l.PlanTrack(131, 134));
        Assert.Equal("Kitérő és vágánykeresztezés nem lehet két csempén belül az állomástól.", l.PlanStation(115, Landing).Problem);
    }

    private const string CrossingNearStation = "Vasúti átjáró nem lehet két csempén belül az állomástól.";

    // The estate road runs down column 2, beside the landing at 99; a track west from 131 crosses it on 130.
    [Fact]
    public void NoLevelCrossingWithinTwoTilesOfAStation()
    {
        using (var world = Estate()) {
            var l = world.Logistics;
            Build(world, l.PlanTrack(115, 131));
            Build(world, l.PlanStation(115, Landing));
            var plan = l.PlanTrack(131, 129);
            Assert.Equal(CrossingNearStation, plan.Problem);
            Assert.Equal(130, plan.Obstacle);
        }
        using (var world = Estate()) {
            var l = world.Logistics;
            Build(world, l.PlanTrack(131, 129));
            Build(world, l.PlanTrack(115, 131));
            Assert.True(world.Map.IsLevelCrossing(130));
            Assert.Equal(CrossingNearStation, l.PlanStation(115, Landing).Problem);
        }
        using (var world = Estate()) {
            var l = world.Logistics;
            Trunk(world); // 115 (landing) … 179 (mill)
            world.Map.BuildRoadTilePath(130, 132);
            Assert.False(world.Map.IsRoadTile(131));
            Assert.Equal(CrossingNearStation, l.CrossingProblem(131));
            Assert.Null(l.CrossingProblem(132));
        }
    }

    // Services processed in either order: a run that now reaches another train must not be handed over under it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RebuiltReservationsNeverPutATrainThroughAnother(bool branchFirst)
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] trunk = [.. Enumerable.Range(200, 10)];
        // A runs on the trunk to the mill. A new landing C joined B's branch at 103, so B's branch and the trunk are one run.
        var a = new RailService { From = -1, To = -1, Route = [300, 301, 302, .. trunk], Running = true, Cargo = 1, Position = 9 };
        var b = new RailService { From = -1, To = -1, Route = [100, 101, 102, 103, 104, 105, .. trunk], Running = true, Cargo = 1, Position = 4 };
        var c = new RailService { From = -1, To = -1, Route = [400, 401, 402, 103, 104, 105, .. trunk] };
        Assert.False(Meet(a, b));
        l.Railways.AddRange(branchFirst ? [b, a, c] : [a, b, c]);
        l.RebuildReservations();
        bool waited = false;
        for (int i = 0; i < 600; i++) {
            l.Update(1d / 30);
            Assert.False(Meet(a, b), $"tick {i}: {a.Position} / {b.Position}");
            waited |= b.Waiting;
        }
        Assert.True(waited);
        Assert.Equal(a.Route.Length - 1, a.Position);
    }

    // The drawn mesh, read off RailwayRenderer.StandIn: the engine's lamps reach .368 ahead of its frame, the wagon .36 behind.
    [Theory]
    [InlineData(0d)]
    [InlineData(.5)]
    [InlineData(1d)]
    public void ModelledTrainBodyCoversTheDrawnTrain(double progress)
    {
        using var world = Flat();
        BuildTrack(world, 147, 157);
        var line = new RailService { From = -1, To = -1, Route = Enumerable.Range(147, 11).ToArray(), Position = progress * 10 };
        using var terrain = new Terrain(world.Map, deferGeometry: true);
        var (engine, wagon) = new RailwayTrack(terrain, line.Route).Train(line.Position);
        Assert.True(world.Map.TryGetTileCenter(147, out var first));
        Assert.True(world.Map.TryGetTileCenter(148, out var second));
        var step = second - first;
        double Index(Vector3 p) => Vector3.Dot(p - first, step) / step.LengthSquared;
        double front = Index(Vector3.TransformPosition(new(.368f, 0, 0), engine));
        double rear = Index(Vector3.TransformPosition(new(-.36f, 0, 0), wagon));
        var body = ForestryLogistics.TrainBody(line, line.Position);
        // The model may reach a little further (room for the coupling to open on bends), never less.
        Assert.InRange(front, body.Front - .1, body.Front);
        Assert.InRange(rear, body.Rear, body.Rear + .1);
    }
}
