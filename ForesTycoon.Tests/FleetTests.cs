using System.Linq;
using System.Text.Json;

namespace ForesTycoon.Tests;

/// <summary>
/// The timber chain with the starting fleet: processor fells into a stack beside the skid trail, the forwarder carries
/// that stack to the roadside, the truck hauls the roadside stack to the mill, where the wood is sold.
/// </summary>
public partial class FleetTests
{
    private static readonly TerrainSettings Settings = TerrainSettings.Default.WithNodeSize(17, 42);
    private static readonly int[] Stand = { 136, 137, 152, 153 };         // tiles (8..9, 8..9)
    private const int Depot = 67, Mill = 195, ForestStack = 151, RoadStack = 147;

    private sealed record Scene(TerrainMap Map, ForestSystem Forest, ForestryLogistics Logistics, VehicleSystem Vehicles, List<TrafficPassage> Passages, TimberCargoSystem Cargo);

    [Fact]
    public void SelectedSiteAndEmptyPolicySurviveReloadAndLeaveTheOtherStandAlone()
    {
        var scene = Build();
        var l = scene.Logistics;
        l.Sites.Clear();
        SimulationWork.Complete(l.DesignateWork([Stand[0]], new WorkResult<int>()));
        SimulationWork.Complete(l.DesignateWork([Stand[1]], new WorkResult<int>()));
        var m = Processor(scene);
        var result = new WorkResult<bool>();
        SimulationWork.Complete(l.AssignProcessorWork(m, l.StackAt(ForestStack), result, source: Stand[1]));
        Assert.True(result.Value, l.Status);
        m.WaitWhenEmpty = true;
        l.Restore(l.Capture());
        m = Processor(scene);
        Assert.Same(l.SiteAt(Stand[1]), m.Site);
        Assert.True(m.WaitWhenEmpty);
        double original = l.DesignatedTimber(Stand[0]);
        Run(scene, 800);
        Assert.Equal(original, l.DesignatedTimber(Stand[0]));
        Assert.Equal(0, l.DesignatedTimber(Stand[1]));
        Assert.True(m.Working);
        Assert.Equal(0, m.Cargo);
        l.SendHome(m);
        Run(scene, 200);
        Assert.True(m.AtHome);
    }

    [Fact]
    public void WaitingForwarderResumesAfterARefillAndDeliversTheLastPartialLoad()
    {
        var scene = Build();
        var l = scene.Logistics;
        var machine = Forwarder(scene);
        var source = l.StackAt(ForestStack);
        machine.WaitWhenEmpty = true;
        Assert.True(l.AssignForwarder(machine, source, RoadStack), l.Status);
        Run(scene, 120);
        Assert.True(machine.Working);
        source.Add(2, 200);
        Run(scene, 300);
        Assert.Equal(2, l.StackAt(RoadStack).Volume, 4);
        Assert.True(machine.Working);
        machine.WaitWhenEmpty = false;
        Run(scene, 200);
        Assert.True(machine.AtHome);
    }

    [Fact]
    public void ProcessorChecksTheDesignatedSiteBeforeTheReceivingStack()
    {
        var scene = Build();
        var l = scene.Logistics;
        var m = Processor(scene);
        Assert.Null(l.CheckSource(Stand[0], false, m.Tile, m));
        Assert.NotNull(l.CheckSource(ForestStack, false, m.Tile, m));
        Assert.Null(l.CheckDestination(Stand[0], ForestStack, false, m));
        Assert.NotNull(l.CheckDestination(RoadStack, ForestStack, false, m));
    }

    [Fact]
    public void DepotReservesAllNineTilesForFullSizedVehicles()
    {
        var scene = Build();
        var yard = scene.Logistics.Depots.Single();
        Assert.Equal(9, yard.Footprint.Length);
        Assert.All(yard.Footprint, id => Assert.True(scene.Map.IsBuildingTile(id)));
        Assert.True(scene.Map.TryGetTileCenter(Depot + 17, out var centre));
        Assert.Equal(centre, yard.Position);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacyDepotOnlyExpandsIntoVacantLand(bool blocked)
    {
        var scene = Build();
        var yard = scene.Logistics.Depots.Single();
        scene.Map.ClearBuildingFootprint(yard.Footprint);
        yard.Footprint = [67, 83, 68, 84];
        Assert.True(scene.Map.TryGetTileCenter(67, out var first));
        Assert.True(scene.Map.TryGetTileCenter(84, out var last));
        yard.Position = (first + last) * .5f;
        scene.Map.SetBuildingFootprint(yard.Footprint);
        if (blocked) Assert.True(scene.Logistics.PlaceStack(99));
        var snapshot = scene.Logistics.Capture();
        scene.Logistics.Restore(snapshot);
        var loaded = scene.Logistics.Depots.Single();
        Assert.Equal(blocked ? 4 : 9, loaded.Footprint.Length);
        Assert.Equal(!blocked, scene.Map.IsBuildingTile(99));
        Assert.Equal(blocked, scene.Logistics.StackAt(99) != null);
        Assert.Equal(blocked ? -1 : 3, scene.Logistics.ParkingBay(scene.Logistics.Trucks[0]));
        scene.Logistics.Restore(scene.Logistics.Capture());
        Assert.Equal(loaded.Footprint, scene.Logistics.Depots.Single().Footprint);
    }

    [Fact]
    public void HarvesterReturnsThroughTheRoadInsteadOfTheBackOfTheShed()
    {
        var scene = Build();
        var machine = scene.Logistics.Machines.First(m => m.Kind == ForestMachineKind.Harvester);
        Assert.True(scene.Logistics.PlaceStack(51));
        var path = scene.Logistics.PreviewMachinePath(51, Depot, machine);
        Assert.NotNull(path);
        Assert.True(scene.Map.IsNetworkTile(path.Last(id => !scene.Map.IsBuildingTile(id))));
    }

    // Road along v = 2, a skid trail (8, 3) → (8, 7) to the stand, a mill at (12, 3), the depot at (4, 3).
    private static Scene Build(bool stacks = true, bool mixedRoads = false, RoadPaving firstSurface = RoadPaving.Asphalt, int thinningPercent = 0)
    {
        var map = new TerrainMap(Settings, (_, _) => 4);
        var stands = new ForestStand[map.Tiles.Count];
        foreach (int id in Stand) stands[id] = new ForestStand(ForestSpecies.Oak, 60, 0.7f, 1);
        var forest = new ForestSystem(map, stands);
        if (mixedRoads)
        {
            // Separate strokes meet at adjacent endpoints, without repainting an overlap tile.
            map.BuildRoadTilePath(34, 82, firstSurface);
            map.BuildRoadTilePath(98, 130, firstSurface == RoadPaving.Asphalt ? RoadPaving.Macadam : RoadPaving.Asphalt);
            map.BuildRoadTilePath(146, 210, firstSurface);
        }
        else map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        map.MarkSkidTrailPath(130, 135);
        var logistics = new ForestryLogistics(map, forest) { Tuning = ClassicPace.Tuning };
        var cargo = new TimberCargoSystem();
        var vehicles = new VehicleSystem(cargo, route => VehicleRoadRoute.Create(map, route))
        { SourceLoader = logistics.Load, DestinationReceiver = logistics.Deliver, AreConnected = map.AreNetworkNeighbours };
        vehicles.RoadRouteWorkFactory = (path, result) => VehicleRoadRoute.CreateWork(map, path, result);
        logistics.Vehicles = vehicles;
        Assert.True(logistics.PlaceMill(Mill), logistics.Status);
        Assert.True(logistics.PlaceDepot(Depot), logistics.Status);
        SimulationWork.Complete(logistics.DesignateWork(Stand, new WorkResult<int>(), thinningPercent));
        if (stacks)
        {
            Assert.True(logistics.PlaceStack(ForestStack), logistics.Status);
            Assert.True(logistics.PlaceStack(RoadStack), logistics.Status);
        }
        var passages = new List<TrafficPassage>(); logistics.Passage = passages.Add; vehicles.Passage = passages.Add;
        return new Scene(map, forest, logistics, vehicles, passages, cargo);
    }

    private static void Run(Scene s, double seconds)
    {
        for (int i = 0; i < seconds * 30; i++) { s.Logistics.Update(1.0 / 30); s.Vehicles.Update(1.0 / 30); }
    }

    private static ForestMachine Processor(Scene s) => s.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
    private static ForestMachine Forwarder(Scene s) => s.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);

    [Fact]
    public void JunctionDetailsRetainRouteDuringSlicedDeparture()
    {
        var s = Build();
        var l = s.Logistics;
        var t = l.Trucks.Single();
        Assert.True(l.PlaceStack(163));
        var source = l.StackAt(163);
        Assert.True(l.AssignTruck(t, source, Mill));
        t.RepeatHaul = true;
        Run(s, 40);
        var incoming = l.StackAt(ForestStack);
        incoming.Add(4, 400);
        Assert.True(l.AssignForwarder(Forwarder(s), incoming, source.Tile));
        for (int tick = 0; tick < 3000 && !t.YieldingBay; tick++) {
            foreach (int unit in l.UpdateWork(1d / 30))
                foreach (var group in l.Hauls)
                    Assert.All(group, member => Assert.NotNull(member.Vehicle));
            s.Vehicles.Update(1d / 30);
        }
        Assert.True(t.YieldingBay);
    }

    [Fact]
    public void AnEmptyTruckLetsAProcessorToThePileItWaitsAt()
    {
        var s = Build();
        var l = s.Logistics;
        var t = l.Trucks.Single();
        Assert.True(l.PlaceStack(163));
        var source = l.StackAt(163);
        Assert.True(l.AssignTruck(t, source, Mill));
        t.RepeatHaul = true;
        Run(s, 40);
        Assert.Equal(VehicleTransportState.Waiting, t.Vehicle.TransportState);
        // It comes along the road from the other side and turns off across the truck's place.
        var p = Processor(s);
        (p.State, p.Goal, p.Target, p.Cargo, p.Path, p.PathPosition) = (ForestMachineState.Driving, ForestMachineState.Unloading, source, 3, [210, 194, 178, 162, 163], 0);
        Run(s, 120);
        Assert.True(source.Volume + s.Cargo.Delivered + (t.Vehicle?.CargoAmount ?? 0) > 2.9, $"{p.State} at {p.PathPosition:F2}, truck {t.Phase} {t.Vehicle?.RoutePosition:F2} {t.Vehicle?.TrafficReason}");
    }

    [Fact]
    public void AFinishedClearCutTakesAPlant()
    {
        var s = Build();
        SimulationWork.Complete(s.Forest.ClearTerrainTilesWork(Stand));
        Assert.True(s.Logistics.PlaceMill(Stand[0]), s.Logistics.Status);
        Assert.Empty(s.Logistics.Sites);
        s.Logistics.Restore(s.Logistics.Capture());
    }

    // A plant on a marked felling once made a saved game that refused to load.
    [Fact]
    public void APlantKeepsOffAMarkedFellingAndASaveWithOneLoads()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.False(l.PlaceMill(Stand[0]));
        Assert.Contains("Kijelölt", l.Status);
        l.Sites[0].Tiles = [Mill, .. l.Sites[0].Tiles];
        l.Restore(l.Capture());
        Assert.Equal(Stand.Order(), l.Sites[0].Tiles.Order());
        Assert.NotNull(l.MillAt(Mill));
        l.Sites[0].Tiles = [Mill];   // the whole felling lies under the plant
        l.Restore(l.Capture());
        Assert.Empty(l.Sites);
    }

    [Theory]
    [InlineData(45)]    // two rows of logs
    [InlineData(79)]    // three
    public void AForwarderClearsAPileOfSeveralRowsFromInFrontOfIt(float volume)
    {
        var s = Build();
        var l = s.Logistics;
        var pile = l.StackAt(ForestStack);
        pile.Add(volume, volume * 100);
        Assert.True(l.AssignForwarder(Forwarder(s), pile, RoadStack), l.Status);
        for (int i = 0; i < 80 && l.StackAt(RoadStack).Volume < volume - .01f; i++) Run(s, 50);
        Assert.Equal(volume, l.StackAt(RoadStack).Volume, 2);
    }

    [Fact]
    public void PullingOutOfTheDepotIsNotShownAsARoadDelay()
    {
        var s = Build();
        var l = s.Logistics;
        var source = l.StackAt(RoadStack);
        source.Add(20, 2000);
        var truck = l.Trucks.Single();
        Assert.True(l.AssignTruck(truck, source, Mill), l.Status);
        for (int i = 0; i < 300 && truck.Vehicle?.AtDepotGate != true; i++) Run(s, 1);
        var v = truck.Vehicle!;
        Assert.True(v.AtDepotGate);
        (v.TrafficTile, v.TrafficReason, v.TrafficWait, v.DockQueued) = (66, "Szabad útra vár", 16, false);
        v.PublishTraffic();
        Assert.False(v.Traffic.RoadDelay);
    }

    [Fact]
    public void AnEmptyTruckWaitsForAWorthwhileLoadWhileItsSourceIsFedAndThenTakesTheRest()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.True(l.PlaceStack(163));
        var source = l.StackAt(163);
        var pile = l.StackAt(ForestStack);
        source.Add(3, 300);
        pile.Add(30, 3000);
        var truck = l.Trucks.Single();
        Assert.True(l.AssignForwarder(Forwarder(s), pile, source.Tile), l.Status);
        Assert.True(l.AssignTruck(truck, source, Mill), l.Status);
        var loads = new List<float>();
        bool hauling = false;
        for (int i = 0; i < 3000 && loads.Sum() < 32.9f; i++) {
            Run(s, 1);
            bool now = truck.Phase == TruckPhase.Working && truck.Vehicle.TransportState == VehicleTransportState.Hauling;
            if (now && !hauling) loads.Add(truck.Vehicle.CargoAmount);
            hauling = now;
        }
        Assert.All(loads.SkipLast(1), load => Assert.True(load >= 9.9f, string.Join(" ", loads)));
        Assert.Equal(33, loads.Sum(), 2);
    }

    [Fact]
    public void ForwardersExchangeAtAFullSingleBay()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.True(l.PlaceStack(163));
        var target = l.StackAt(163);
        target.Capacity = 2;
        var source = l.StackAt(ForestStack);
        source.Add(4, 400);
        Assert.True(l.AssignForwarder(Forwarder(s), source, 163));
        Run(s, 200);
        Assert.Equal(2, target.Volume, 2);
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Forwarder);
        Assert.True(l.AssignForwarder(l.Machines[^1], target, Mill));
        Run(s, 500);
        Assert.Equal(4, l.Mills.Single().Received, 2);
    }

    [Fact]
    public void SkidderCarriesTheButtsAndDragsTheTailsWithoutInvisibleBunkStakes()
    {
        var scene = Build();
        var map = scene.Map;
        map.TryGetTileCenter(ForestStack, out var centre);
        var front = OpenTK.Mathematics.Matrix4.CreateTranslation(centre);
        float k = TimberHandlingPose.Scale;
        var load = TimberFrames.Dragged(map, front, 0, 2.2f);
        var seat = ForwarderLoading.Slot(2, true);
        OpenTK.Mathematics.Vector3 End(float dx) => OpenTK.Mathematics.Vector3.TransformPosition(
            (seat + new OpenTK.Mathematics.Vector3(dx, 0, -.2f)) * k, load);
        var tail = End(-2.5f);
        var butt = End(2.5f);
        Assert.True(map.TryGetDrivingSurfaceZ(tail.X, tail.Y, out var ground));
        Assert.InRange(tail.Z - ground, -.02f, .02f);
        Assert.True(map.TryGetDrivingSurfaceZ(butt.X, butt.Y, out ground));
        Assert.True(butt.Z - ground > .5f * k);
        var contact = TimberHandlingPose.DragGrip(load, 3 * ForwarderLoading.LogVolume, []);
        var local = OpenTK.Mathematics.Vector3.TransformPosition(contact.Contact, load.Inverted()) / k;
        Assert.Equal(ForwarderLoading.Slot(1, true).Y, local.Y, 3);
        Assert.InRange(local.X - seat.X, 2, 2.45f);
        var obstacles = new TimberObstacles();
        obstacles.Machine(ForestMachineKind.Forwarder, front, front, skidder: true);
        var log = TimberBody.Piece(End(0), load.Row0.Xyz, 1);
        Assert.False(obstacles.Blocks(log));
        obstacles.Add(log);
        Assert.True(obstacles.Blocks(log));
        Assert.Equal(0, VehicleDynamics.SkiddingForce(0, .8));
        Assert.True(VehicleDynamics.SkiddingForce(900, .8) > VehicleDynamics.SkiddingForce(900, 0));
    }

    [Fact]
    public void ClosedRetreatHoldsBayUntilRoadReopens()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.True(l.PlaceStack(163));
        var target = l.StackAt(163);
        var empty = l.Trucks.Single();
        Assert.True(l.AssignTruck(empty, target, Mill));
        empty.RepeatHaul = true;
        Run(s, 40);
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
        var supplier = l.Trucks[^1];
        var source = l.StackAt(RoadStack);
        source.Add(4, 400);
        Assert.True(l.AssignTruck(supplier, source, 163));
        for (int i = 0; i < 3000 && supplier.Phase != TruckPhase.Working; i++) Run(s, 1d / 30);
        Assert.Equal(TruckPhase.Working, supplier.Phase);
        s.Map.RemoveRoadTilePath(82, 114);
        Assert.Empty(s.Map.FindNetworkPath(82, 162));
        Run(s, 50);
        Assert.True(empty.Vehicle.RouteBlocked);
        Assert.Equal(0, target.Volume);
        Assert.Equal(4, supplier.Vehicle.CargoAmount, 2);
        s.Map.BuildRoadTilePath(82, 130, RoadPaving.Macadam);
        Run(s, 200);
        Assert.Equal(4, l.Mills.Single().Received, 2);
    }

    [Fact]
    public void OlderTruckWinsAtForwarderEntry()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.True(l.PlaceStack(163));
        var stock = l.StackAt(163);
        stock.Add(8, 800);
        var truck = l.Trucks.Single();
        Assert.True(l.AssignTruck(truck, stock, Mill));
        var v = truck.Vehicle;
        v.ReplaceRoute(v.Route, v.RoadRoute, v.Route.Length - 1 - 1.05);
        v.TrafficWait = 8;
        var m = Forwarder(s);
        m.Source = stock;
        m.Destination = Mill;
        m.Path = [146,162];
        m.State = ForestMachineState.Driving;
        m.Goal = ForestMachineState.Loading;
        Run(s, .1);
        Assert.Equal(0, m.PathPosition);
        Assert.True(v.RoutePosition > v.Route.Length - 1 - 1.05);
    }

    [Fact]
    public void WaitingTruckReconsidersAnOpenedShortcut()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.True(l.PlaceStack(163));
        var stock = l.StackAt(163);
        stock.Add(5, 500);
        s.Map.BuildRoadTilePath(82, 80, RoadPaving.Macadam);
        s.Map.BuildRoadTilePath(80, 144, RoadPaving.Macadam);
        s.Map.BuildRoadTilePath(144, 146, RoadPaving.Macadam);
        s.Map.RemoveRoadTilePath(98, 130);
        var t = l.Trucks.Single();
        Assert.True(l.AssignTruck(t, stock, Mill));
        l.Update(1d / 30);
        Assert.DoesNotContain(114, t.Vehicle.Route);
        s.Map.BuildRoadTilePath(82, 146, RoadPaving.Macadam);
        t.Vehicle.TrafficWait = 6;
        l.Update(1d / 30);
        Assert.Contains(114, t.Vehicle.Route);
    }

    [Fact]
    public void DispatchUsesLongerFreeApproachToSameBay()
    {
        var s = Build();
        var l = s.Logistics;
        Assert.True(l.PlaceStack(163));
        var stack = l.StackAt(163);
        stack.Add(100, 10000);
        var first = l.Trucks.Single();
        Assert.True(l.AssignTruck(first, stack, Mill));
        var v = first.Vehicle;
        Assert.Contains(114, v.Route);
        v.ReplaceRoute(v.Route, v.RoadRoute, Array.IndexOf(v.Route, 114));
        v.Broken = true;
        s.Map.BuildRoadTilePath(82, 81, RoadPaving.Macadam);
        s.Map.BuildRoadTilePath(81, 145, RoadPaving.Macadam);
        s.Map.BuildRoadTilePath(145, 146, RoadPaving.Macadam);
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
        Assert.True(l.AssignTruck(l.Trucks[1], stack, Mill));
        Assert.Equal(162, l.Trucks[1].Vehicle.Route[^1]);
        Assert.DoesNotContain(114, l.Trucks[1].Vehicle.Route);
    }

    [Fact]
    public void SeparateAccessBalancesConcurrentDispatch()
    {
        var s = Build();
        var l = s.Logistics;
        l.StackAt(RoadStack).Add(500, 500);
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
        foreach (var t in l.Trucks) Assert.True(l.AssignTruck(t, l.StackAt(RoadStack), Mill));
        Assert.NotEqual(l.Trucks[0].Vehicle.Route[^1], l.Trucks[1].Vehicle.Route[^1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void EmptyTruckLeavesSingleBayForSupplyAndResumes(int capacity)
    {
        var s = Build();
        var l = s.Logistics;
        var truck = l.Trucks.Single();
        Assert.True(l.PlaceStack(163));
        var stack = l.StackAt(163);
        stack.Capacity = capacity;
        Assert.Single(s.Map.FindNetworkDocks([stack.Tile]));
        Assert.True(l.AssignTruck(truck, stack, Mill));
        truck.RepeatHaul = true;
        Run(s, 40);
        var incoming = l.StackAt(ForestStack);
        incoming.Add(4, 400);
        Assert.True(l.AssignForwarder(Forwarder(s), incoming, stack.Tile));
        for (int i = 0; i < 12000 && l.Mills.Single().Received < 3.99; i++) {
            Run(s, 1d / 30);
            Assert.False(truck.Vehicle?.TransportState is VehicleTransportState.Loading or VehicleTransportState.Waiting &&
                truck.Phase == TruckPhase.Working && truck.Vehicle.Route[0] == Forwarder(s).Tile &&
                Forwarder(s).State == ForestMachineState.Unloading,
                $"Tick {i}, truck {truck.Vehicle?.TransportState} at {truck.Vehicle?.RoutePosition} with {truck.Vehicle?.CargoAmount}, " +
                $"machine {Forwarder(s).State} at {Forwarder(s).Tile} with {Forwarder(s).Cargo}, stack {stack.StoredVolume}");
        }
        Assert.Equal(4, l.Mills.Single().Received, 2);
        Assert.True(truck.RepeatHaul);
    }

    [Fact]
    public void LastSmallParcelLoadReachesTheMillAfterTheProcessorFinishes()
    {
        var scene = Build();
        var logistics = scene.Logistics;
        var forestStack = logistics.StackAt(ForestStack);
        var landing = logistics.StackAt(RoadStack);
        forestStack.Add(.002f, .11);
        Assert.True(logistics.AssignForwarder(Forwarder(scene), forestStack, RoadStack), logistics.Status);
        Assert.True(logistics.AssignTruck(logistics.Trucks.Single(), landing, Mill), logistics.Status);
        var mill = logistics.Mills.Single();
        for (int i = 0; i < 9000 && mill.Received == 0; i++) Run(scene, 1d / 30);
        Assert.Equal(.002f, mill.Received, 6);
        Assert.Equal(.11, logistics.Income, 5);
        Assert.Equal(0, forestStack.Volume);
        Assert.Equal(0, landing.Volume);
    }

    [Fact]
    public void ThinningMarksSurviveRestoreAndProcessorOnlyDeliversMarkedTimber()
    {
        var s = Build(thinningPercent: 30);
        var site = Assert.Single(s.Logistics.Sites);
        var marks = site.MarkedTrees.ToHashSet();
        Assert.NotEmpty(marks);
        var retained = new HashSet<ulong>();
        foreach (int id in Stand) {
            Assert.True(s.Forest.IndividualTrees.TryGet(id, out var patch));
            var trees = patch.Trees.Take(patch.Count).OrderBy(t => t.Dimensions.Diameter).ThenBy(t => t.Id).ToArray();
            var marked = trees.Where(t => marks.Contains(t.Id)).ToArray();
            Assert.Equal(trees.Take(marked.Length), marked);
            Assert.True(marked.Sum(t => Math.Pow(t.Dimensions.Diameter, 2)) <= .3 * trees.Sum(t => Math.Pow(t.Dimensions.Diameter, 2)));
            retained.UnionWith(trees.Skip(marked.Length).Select(t => t.Id));
        }
        var captured = s.Logistics.Capture();
        s.Logistics.Restore(captured);
        site = Assert.Single(s.Logistics.Sites);
        Assert.True(marks.SetEquals(site.MarkedTrees));
        var stack = s.Logistics.StackAt(ForestStack);
        Assert.True(s.Logistics.AssignProcessor(Processor(s), stack));
        for (int i = 0; i < 900 && stack.Volume < site.InitialVolume - .001; i++) Run(s, 1);
        Assert.Equal(site.InitialVolume, stack.Volume, 3);
        Assert.Equal(0, s.Logistics.Volume(site), 3);
        Assert.True(retained.SetEquals(s.Forest.IndividualTrees.Patches.SelectMany(p => p.Value.Trees.Take(p.Value.Count)).Select(t => t.Id)));
        Assert.True(Processor(s).FuelUsed > 0);
    }

    [Fact]
    public void ControllerHomeActionFinishesHeldLogAndDeliversBeforeReturningToDepot()
    {
        var scene = Build(); var forwarder = Forwarder(scene);
        var source = scene.Logistics.StackAt(ForestStack); var destination = scene.Logistics.StackAt(RoadStack);
        source.Volume = 4; source.Value = 400;
        Assert.True(scene.Logistics.AssignForwarder(forwarder, source, RoadStack));
        for (int i = 0; i < 6000 && forwarder.LogTransferVolume == 0; i++) Run(scene, 1.0 / 30);
        Assert.True(forwarder.LogTransferVolume > 0);
        var controller = new ForesTycoon.Rules.BehaviorController { Id = "home", Kind = "forwarder" };
        controller.States[0].Action = ForesTycoon.Rules.BehaviorAction.ReturnHome;
        scene.Logistics.Controllers = new(new() { Controllers = new() { controller } });
        Run(scene, 240);
        Assert.False(forwarder.Working); Assert.Equal(Depot, forwarder.Tile); Assert.Equal(ForestMachineState.Parked, forwarder.State);
        Assert.True(source.Volume > 0); Assert.True(destination.Volume > 0);
        Assert.Equal(0, forwarder.LogTransferVolume); Assert.Equal(0, forwarder.Cargo);
        Assert.Equal(4, source.Volume + destination.Volume, 4); Assert.Equal(400, source.Value + destination.Value, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProcessorReachesTheFellingOverSeparatelyBuiltMixedSurfaceRoads(bool macadamFirst)
    {
        var s = Build(mixedRoads: true, firstSurface: macadamFirst ? RoadPaving.Macadam : RoadPaving.Asphalt);
        var processor = Processor(s);
        Assert.True(s.Logistics.AssignProcessor(processor, s.Logistics.StackAt(ForestStack)!), s.Logistics.Status);
        // The driver now changes steering lock and lifts the grounded batch before departing.
        for (int tick = 0; tick < 90 * 30 && s.Logistics.StackAt(ForestStack)!.Volume == 0; tick++) Run(s, 1d / 30);
        Assert.True(s.Logistics.StackAt(ForestStack)!.Volume > 0, $"The processor did not reach the felling and deliver timber. {s.Logistics.Status}; path={string.Join(',', processor.Path)}, position={processor.PathPosition}, rig={processor.Kinematics?.Units[0]}, blocked={processor.SteeringDriver?.BlockedReason}");
        Assert.True(processor.FuelUsed > 0);
        Assert.Equal(0, s.Logistics.StackAt(RoadStack)!.Volume);
    }

    [Fact]
    public void FirstDepotHoldsTheStartingFleetAndNothingWorksUntilSent()
    {
        var s = Build();
        Assert.Single(s.Logistics.Trucks);
        Run(s, 20);
        Assert.All(s.Logistics.Machines, m => Assert.Equal(Depot, m.Tile));
        Assert.Equal(TruckPhase.Parked, s.Logistics.Trucks[0].Phase);
        Assert.Empty(s.Vehicles.Vehicles);
    }

    [Fact]
    public void ProcessorCarriesToTheStackItWasSentTo()
    {
        var s = Build(stacks: false);
        Assert.Null(s.Logistics.StackAt(ForestStack));
        Assert.True(s.Logistics.PlaceStack(ForestStack)); Assert.True(s.Logistics.PlaceStack(RoadStack));
        Assert.False(s.Logistics.PlaceStack(Mill), "A stack on the mill was accepted.");
        Assert.True(s.Logistics.AssignProcessor(Processor(s), s.Logistics.StackAt(ForestStack)!), s.Logistics.Status);
        Assert.Same(s.Logistics.StackAt(ForestStack), Processor(s).Target);
        // Steering and worksite manoeuvres take physical time; this checks the selected destination, not throughput.
        for (int i = 0; i < 180 * 30 && s.Logistics.StackAt(ForestStack).Volume <= 1; i++) Run(s, 1d / 30);
        var stack = s.Logistics.StackAt(ForestStack);
        Assert.True(stack.Volume > 1, "The processor did not stack any wood.");
        Assert.Equal(55, stack.UnitValue, 3);                               // oak price per m³
        Assert.Equal(0, s.Logistics.StackAt(RoadStack).Volume);
        Assert.True(Processor(s).FuelUsed > 0 && s.Logistics.RunningCosts > 0);
    }

    [Fact]
    public void FartherStacksCostFuelAndOutput()
    {
        (double Rate, double LitresPerCubicMetre) Fell(int stackTile)
        {
            var s = Build(stacks: false);
            s.Logistics.PlaceStack(stackTile);
            Assert.True(s.Logistics.AssignProcessor(Processor(s), s.Logistics.StackAt(stackTile)!), s.Logistics.Status);
            // Compare equal work. A snapshot during parking can show two complete
            // loads at both stacks even though the next arrivals differ by a minute.
            var stack = s.Logistics.StackAt(stackTile);
            int ticks = 0;
            while (stack.Volume < 12 - .001f && ticks < 600 * 30) {
                Run(s, 1d / 30);
                ticks++;
            }
            Assert.InRange(stack.Volume, 11.999f, 12.001f);
            return (stack.Volume * 30 / ticks, Processor(s).FuelUsed / stack.Volume);
        }
        var near = Fell(ForestStack);
        var far = Fell(RoadStack);
        Assert.True(far.Rate < near.Rate * 0.8f, $"far {far.Rate} vs near {near.Rate}");
        Assert.True(far.LitresPerCubicMetre > near.LitresPerCubicMetre * 1.2, "Carrying farther did not cost more fuel per m³.");
    }

    [Fact]
    public void TruckFuelIsChargedAcrossApproachShuttleAndReturnVehicles()
    {
        var s = Build();
        s.Logistics.Tuning = GameTuning.FromOverrides(new Dictionary<string, double>
        { ["WearPerSecond"] = 0, ["BreakdownHazard"] = 0, ["WearFuelPenalty"] = 0, ["TruckHourCost"] = 0 });
        var truck = s.Logistics.Trucks[0];
        var source = s.Logistics.StackAt(RoadStack)!; source.Add(20, 20 * 30);
        Assert.True(s.Logistics.AssignTruck(truck, source, Mill), s.Logistics.Status);
        var usedVehicles = new HashSet<Vehicle>();
        for (int i = 0; i < 30000 && truck.Phase != TruckPhase.Parked; i++)
        {
            if (truck.Vehicle != null) usedVehicles.Add(truck.Vehicle);
            s.Logistics.Update(1.0 / 30); s.Vehicles.Update(1.0 / 30);
        }
        Assert.Equal(TruckPhase.Parked, truck.Phase); Assert.Equal(3, usedVehicles.Count);
        Assert.All(usedVehicles, v => Assert.True(v.FuelUsed > 0));
        Assert.Equal(usedVehicles.Sum(v => v.FuelUsed) * s.Logistics.Tuning[Tune.DieselPrice], s.Logistics.RunningCosts, 8);
    }

    [Fact]
    public void ForwarderCanTakeAStackStraightToTheMill()
    {
        var s = Build();
        s.Logistics.StackAt(ForestStack)!.Add(20, 20 * 30);
        Assert.True(s.Logistics.AssignForwarder(Forwarder(s), s.Logistics.StackAt(ForestStack), Mill), s.Logistics.Status);
        Run(s, 800); // 32 physical logs need individual loading and unloading crane cycles.
        Assert.Equal(20, s.Logistics.Mills[0].Received, 2);
        Assert.Equal(600, s.Logistics.Income, 1);
        Assert.False(Forwarder(s).Working);
    }

    [Fact]
    public void CalledHomeTheProcessorPutsDownItsLoadAndLeaves()
    {
        var s = Build();
        var processor = Processor(s);
        s.Logistics.AssignProcessor(processor, s.Logistics.StackAt(ForestStack)!);
        Run(s, 40);
        s.Logistics.SendHome(processor);
        Run(s, 80);
        Assert.False(processor.Working); Assert.Equal(Depot, processor.Tile); Assert.Equal(0, processor.Cargo);
        Assert.True(s.Logistics.Volume(s.Logistics.Sites[0]) > 1, "It kept felling.");
    }

    [Fact]
    public void CheckpointKeepsStacksOrdersAndMoney()
    {
        var s = Build();
        s.Logistics.AssignProcessor(Processor(s), s.Logistics.StackAt(ForestStack)!);
        s.Logistics.AssignForwarder(Forwarder(s), s.Logistics.StackAt(ForestStack), RoadStack);
        s.Logistics.AssignTruck(s.Logistics.Trucks[0], s.Logistics.StackAt(RoadStack), Mill);
        Run(s, 200);
        var logistics = JsonSerializer.Deserialize<LogisticsCheckpoint>(JsonSerializer.Serialize(s.Logistics.Capture()))!;
        var vehicles = JsonSerializer.Deserialize<VehiclesCheckpoint>(JsonSerializer.Serialize(s.Vehicles.Capture()))!;
        var copy = Build(stacks: false);
        copy.Logistics.Restore(logistics); copy.Vehicles.Restore(vehicles, copy.Map.Tiles.Count); copy.Logistics.BindVehicles(copy.Vehicles);
        Assert.Equal(JsonSerializer.Serialize(logistics), JsonSerializer.Serialize(copy.Logistics.Capture()));
        Assert.Same(copy.Logistics.StackAt(RoadStack), copy.Logistics.Trucks[0].Source);
    }

    [Fact]
    public void CheckpointResumesAReservedLogWithoutDuplication()
    {
        var s = Build();
        var source = s.Logistics.StackAt(ForestStack)!;
        source.Volume = 3 * ForwarderLoading.LogVolume; source.Value = 300;
        var machine = Forwarder(s);
        Assert.True(s.Logistics.AssignForwarder(machine, source, RoadStack));
        for (int i = 0; i < 6000 && machine.LogTransferVolume == 0; i++) Run(s, 1.0 / 30);
        Assert.True(machine.LogTransferVolume > 0);
        Assert.True(s.Map.IsNetworkTile(machine.Tile));
        var checkpoint = JsonSerializer.Deserialize<LogisticsCheckpoint>(JsonSerializer.Serialize(s.Logistics.Capture()))!;
        var copy = Build(stacks: false); copy.Logistics.Restore(checkpoint);
        var restored = Forwarder(copy);
        Assert.Equal(machine.LogTransferVolume, restored.LogTransferVolume);
        Assert.Equal(machine.LogTransferValue, restored.LogTransferValue);
        Assert.Equal(machine.WorkTime, restored.WorkTime);
        Run(s, 20); Run(copy, 20);
        Assert.Equal(machine.Cargo, restored.Cargo, 4);
        Assert.Equal(machine.CargoValue, restored.CargoValue, 3);
        Assert.Equal(source.Volume, copy.Logistics.StackAt(ForestStack)!.Volume, 4);
        Assert.Equal(3 * ForwarderLoading.LogVolume,
            restored.Cargo + restored.LogTransferVolume + copy.Logistics.StackAt(ForestStack)!.Volume, 4);
    }

    [Fact]
    public void FleetCommandsReplay()
    {
        Assert.IsType<PlaceDepotCommand>(WorldCommandFactory.Create(new PlaceDepotCommand(5).ToRecord(1)));
        var send = new SendVehicleCommand(1, 9, -1, false).ToRecord(1);
        Assert.Equal(0, send.C);
        Assert.IsType<SendVehicleCommand>(WorldCommandFactory.Create(send));
        Assert.IsType<StackSiteCommand>(WorldCommandFactory.Create(new StackSiteCommand(9, true).ToRecord(1)));
        Assert.IsType<SendHomeCommand>(WorldCommandFactory.Create(new SendHomeCommand(1, false).ToRecord(1)));
    }

    [Fact]
    public void EveryPieceOnTheProcessorsBunkKeepsItsOwnTreesDiameter()
    {
        var s = Build();
        var l = s.Logistics;
        var machine = Processor(s);
        Assert.True(l.AssignProcessor(machine, l.StackAt(ForestStack)!), l.Status);
        for (int i = 0; i < 90 * 30 && machine.Pieces.Length < 2; i++) Run(s, 1d / 30);
        Assert.True(machine.Pieces.Length >= 2);
        Assert.Equal(machine.Cargo, machine.Pieces.Sum(p => p.Volume), 4);
        Assert.All(machine.Pieces, piece => {
            Assert.True(piece.Diameter > 0);
            Assert.InRange(piece.Length, .0001f, CutLog.Metres);
            Assert.True(piece.Grades.Total.MeanDiameter >= piece.Diameter);
        });

        var copy = Build();
        copy.Logistics.Restore(l.Capture());
        Assert.Equal(machine.Pieces, Processor(copy).Pieces);
    }
}
