using System.Text;
using System.Text.Json.Nodes;

namespace ForesTycoon.Tests;

public sealed class TrafficCoordinationTests
{
    private static readonly int[] Path = Enumerable.Range(1, 21).Select(x => x * 24 + 6).ToArray();
    private static (TerrainMap Map, VehicleSystem Fleet) Build()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 42), (_, _) => 4);
        map.BuildRoadTilePath(Path[0], Path[^1], RoadPaving.Macadam);
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) {
            Terrain = map, Spec = GameTuning.Default.Truck, TimeScale = 4
        };
        return (map, fleet);
    }

    [Fact]
    public void AStandardWidthBodyFitsWithinTheMacadamCrown()
    {
        var (map, fleet) = Build();
        fleet.TruckModel = TruckGeometry.Standard with { Width = 2.55f };
        var east = fleet.SpawnTransit(Path);
        var west = fleet.SpawnTransit(Path.Reverse().ToArray());
        east.ReplaceRoute(east.Route, east.RoadRoute, 8);
        west.ReplaceRoute(west.Route, west.RoadRoute, 8);
        fleet.Update(1d / 30);
        double offset = east.Meeting * WorldScale.LaneOffset / WorldScale.MetresToWorld;
        Assert.InRange(offset, 1.77, 1.801);
        Assert.True(offset + 2.55 / 2 + .249 < map.RoadWidth(Path[8]) / (2 * WorldScale.MetresToWorld));
    }

    [Fact]
    public void SeparateParallelRoadsDoNotRequestAMeeting()
    {
        var (map, fleet) = Build();
        var parallel = Path.Select(t => t + 2).Reverse().ToArray();
        map.BuildRoadTilePath(parallel[0], parallel[^1], RoadPaving.Macadam);
        var truck = fleet.SpawnTransit(Path);
        fleet.SpawnTransit(parallel);
        for (int i = 0; i < 250; i++) {
            fleet.Update(1d / 30);
            Assert.Equal(0, truck.Meeting);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(48)]
    public void LoadedTruckWinsEqualWaitAtOppositeEndsOfLongNarrowSection(int pace)
    {
        var (_, fleet) = Build();
        fleet.TimeScale = pace;
        fleet.IsNarrow = t => Array.IndexOf(Path, t) is >= 3 and <= 17;
        var empty = fleet.SpawnTransit(Path);
        var loaded = fleet.SpawnTransit(Path.Reverse().ToArray());
        loaded.Load(10);
        fleet.Update(1d / 30);
        Assert.True(empty.TrafficLimit < 3);
        Assert.True(loaded.TrafficLimit > 17);
        for (int i = 1; i < 3984 / pace; i++) {
            fleet.Update(1d / 30);
            Assert.False(empty.RoutePosition is >= 3 and < 18 && loaded.RoutePosition is >= 3 and < 18);
            Assert.False(DrawnRig.Touch(empty, loaded));
            Assert.False(empty.TransitArrived && !loaded.TransitArrived);
        }
        Assert.True(loaded.TransitArrived && empty.TransitArrived);
        Assert.Equal(10, loaded.CargoAmount);
        Assert.Equal(0, empty.CargoAmount);
        Assert.Equal(Path.Length - 1, loaded.RoutePosition, 5);
        Assert.Equal(Path.Length - 1, empty.RoutePosition, 5);
    }

    [Fact]
    public void OpposingMachineAndTruckWaitBeforeEnteringTheSameSingleTrack()
    {
        var (map, fleet) = Build();
        var logistics = new ForestryLogistics(map, new ForestSystem(map)) { Vehicles = fleet };
        fleet.IsNarrow = t => Array.IndexOf(Path, t) is >= 3 and <= 17;
        var truck = fleet.SpawnTransit(Path);
        var machine = new ForestMachine { Id = 1, Kind = ForestMachineKind.Forwarder, Path = Path.Reverse().ToArray(),
            State = ForestMachineState.Driving, Goal = ForestMachineState.Parked, TuningSource = logistics };
        logistics.Machines.Add(machine);
        for (int i = 0; i < 1800 && !(truck.TransitArrived && machine.Arrived); i++) {
            logistics.Update(4d / 30);
            fleet.Update(1d / 30);
            Assert.False(truck.RoutePosition is >= 3 and < 18 && machine.PathPosition is >= 3 and < 18);
        }
        Assert.True(truck.TransitArrived && machine.Arrived, $"{truck.RoutePosition} | {machine.PathPosition}");
    }

    [Fact]
    public void QueuedTruckRemainsOffTheRoadOnTheFirstFrameAfterLoad()
    {
        var (_, fleet) = Build();
        var truck = fleet.SpawnTransit(Path);
        truck.DockQueued = true;
        truck.TrafficReason = "Rakodóra vár";
        var restored = Vehicle.Restore(truck.Capture(), 24 * 24);
        Assert.True(restored.DockQueued);
        Assert.Equal(truck.TrafficReason, restored.TrafficReason);
        restored.BeginTrafficStep();
        Assert.False(restored.DockQueued);
        Assert.Null(restored.TrafficReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TurningTruckWaitsAtTheIntersectionUntilCrossTrafficClears(bool nearbyJunction)
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(Path[0], Path[^1], RoadPaving.Asphalt);
        map.BuildRoadTilePath(centre - 5, centre + 10, RoadPaving.Asphalt);
        if (nearbyJunction)
            map.BuildRoadTilePath(centre + 3 - 24, centre + 3 + 24, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre || nearbyJunction && tile == centre + 3;
        var blocker = fleet.SpawnTransit([.. Enumerable.Range(0, 6).Select(i => centre - 5 + i), .. Path[11..]]);
        for (int i = 0; i < 600 && blocker.RoutePosition < 5; i++) fleet.Update(1d / 30);
        blocker.Broken = true;
        var truck = fleet.SpawnTransit([.. Path[..11], .. Enumerable.Range(1, 10).Select(i => centre + i)]);
        for (int i = 0; i < 600; i++) fleet.Update(1d / 30);
        Assert.Equal(0, truck.CurrentSpeed);
        Assert.InRange(10 - truck.RoutePosition, 1, 1.15);
        blocker.Broken = false;
        for (int i = 0; i < 1200 && !truck.TransitArrived; i++) {
            fleet.Update(1d / 30);
            Assert.False(DrawnRig.Touch(truck, blocker));
        }
        Assert.True(truck.TransitArrived);
    }

    // The one waiting for its exit has to leave the shared arc to the rig that turns into its road.
    [Fact]
    public void ATruckWaitingForItsExitStaysClearOfARigTurningIntoItsRoad()
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(Path[0], Path[^1], RoadPaving.Asphalt);
        map.BuildRoadTilePath(centre - 5, centre + 10, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        bool closed = true;
        fleet.CrossingClosed = tile => closed && tile == Path[12];
        var held = fleet.SpawnTransit(Path);
        var turning = fleet.SpawnTransit([.. Enumerable.Range(0, 11).Select(i => centre + 10 - i), .. Path[..10].Reverse()]);
        for (int i = 0; i < 400; i++) fleet.Update(1d / 30);
        Assert.Equal(0, held.CurrentSpeed);
        double line = 10 - held.RoutePosition;
        closed = false;
        for (int i = 0; i < 1800 && !(turning.TransitArrived && held.TransitArrived); i++) {
            fleet.Update(1d / 30);
            Assert.False(DrawnRig.Touch(held, turning));
        }
        Assert.True(turning.TransitArrived && held.TransitArrived);
        Assert.True(line > VehicleSystem.BendClearance - .05, $"stopped {line} tiles before the junction");
    }

    [Fact]
    public void StoppedTruckAlreadyEnteringABendKeepsItsClearanceUntilItLeaves()
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(centre, centre + 6, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        var truck = fleet.SpawnTransit([.. Path[..11], .. Enumerable.Range(1, 6).Select(i => centre + i)]);
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 8.85);
        Assert.Equal(0, truck.CurrentSpeed);
        var car = new Forester { Id = 1, Tile = Path[14] };
        car.Follow(Path[..15].Reverse().ToArray());
        fleet.CarsOnRoad = () => [(car, 1)];
        fleet.PrepareSharedRoad();
        Assert.Equal(4 - VehicleSystem.CarLine(map.TileWidth / WorldScale.MetresToWorld), fleet.SharedRoadSpace(car, car.Path, 0), 6);
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 14);
        fleet.PrepareSharedRoad();
        Assert.True(double.IsPositiveInfinity(fleet.SharedRoadSpace(car, car.Path, 0)));
    }

    // Both turn at the same junction. The one arriving from the full exit never touches the leg where the other stands.
    [Fact]
    public void ATruckHeldAtTheCurbLetsTheOneFromItsExitTurnFirst()
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(Path[0], Path[^1], RoadPaving.Asphalt);
        map.BuildRoadTilePath(centre, centre + 8, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        int[] exit = Enumerable.Range(1, 8).Select(i => centre + i).ToArray();
        var held = fleet.SpawnTransit([.. Path[..11], .. exit]);
        held.ReplaceRoute(held.Route, held.RoadRoute, 8.95);
        held.TrafficWait = 100;
        var queue = fleet.SpawnTransit([.. Path[..11], .. exit]);
        queue.ReplaceRoute(queue.Route, queue.RoadRoute, 13);
        queue.Broken = true;
        var turning = fleet.SpawnTransit([.. exit.Reverse(), .. Path[10..]]);
        turning.ReplaceRoute(turning.Route, turning.RoadRoute, 5);
        for (int i = 0; i < 900; i++) fleet.Update(1d / 30);
        Assert.True(held.RoutePosition < 9.1, $"held {held.RoutePosition:F2}");
        Assert.True(turning.RoutePosition > 10, $"turning {turning.RoutePosition:F2} '{turning.TrafficReason}'");
    }

    // The truck stands at the curb because a queue fills its exit. The queue may in turn depend on the oncoming cars.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OncomingCarPassesATruckHeldAtTheCurbByAQueueBeyondTheBend(bool queued)
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(centre, centre + 6, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        int[] exit = Enumerable.Range(1, 6).Select(i => centre + i).ToArray();
        var truck = fleet.SpawnTransit([.. Path[..11], .. exit]);
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 8.95);
        truck.TrafficWait = 100;
        var car = new Forester { Id = 1, Tile = Path[14] };
        car.Follow(Path[..15].Reverse().ToArray());
        car.Motion.Place(4 - VehicleSystem.CarLine(map.TileWidth / WorldScale.MetresToWorld));
        car.Tile = car.Path[car.PathIndex];
        var queue = new Forester { Id = 2, Tile = exit[1] };
        queue.Follow([centre, .. exit]);
        queue.Motion.Place(2.3);
        fleet.CarsOnRoad = () => queued ? [(car, 1), (queue, 1)] : [(car, 1)];
        fleet.PrepareSharedRoad();
        Assert.Equal(queued, double.IsPositiveInfinity(fleet.SharedRoadSpace(car, car.Path, car.Motion.Position)));
    }

    [Fact]
    public void QueuedCarKeepsTrailerSpaceEvenWhenAnotherTruckHasPriority()
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(centre - 5, centre + 5, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        var crossing = fleet.SpawnTransit(Enumerable.Range(centre - 5, 11).ToArray());
        crossing.ReplaceRoute(crossing.Route, crossing.RoadRoute, 5);
        var turning = fleet.SpawnTransit([.. Enumerable.Range(centre - 5, 6), .. Path[11..]]);
        turning.ReplaceRoute(turning.Route, turning.RoadRoute, 2.3);
        var car = new Forester { Id = 1, Tile = Path[14] };
        car.Follow(Path[..15].Reverse().ToArray());
        fleet.CarsOnRoad = () => [(car, 1)];
        fleet.PrepareSharedRoad();
        Assert.Equal(4 - 1.75, fleet.SharedRoadSpace(car, car.Path, 0), 6);

        // A late arriving truck cannot claim the bend over a car already queued inside its sweep.
        crossing.ReplaceRoute(crossing.Route, crossing.RoadRoute, 9);
        car.Motion.Place(3.3);
        car.Tile = car.Path[3];
        turning.TrafficWait = 5;
        fleet.PrepareSharedRoad();
        Assert.True(double.IsPositiveInfinity(fleet.SharedRoadSpace(car, car.Path, car.Motion.Position)));
    }

    // The car waits for the queue behind the crossing, or for the very truck that the unusable claim keeps out.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TruckWaitingForAHeldCarReleasesItsApproachForCrossTraffic(bool queued)
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(centre - 5, centre + 8, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        var turning = fleet.SpawnTransit([.. Enumerable.Range(centre - 5, 6), .. Path[11..]]);
        turning.ReplaceRoute(turning.Route, turning.RoadRoute, 5 - 1.75);
        turning.Update(0);
        turning.TrafficWait = 30;
        var cross = fleet.SpawnTransit([.. Path[..11], .. Enumerable.Range(1, 8).Select(i => centre + i)]);
        double start = queued ? 10 - VehicleSystem.BendClearance : 8.95;
        cross.ReplaceRoute(cross.Route, cross.RoadRoute, start);
        cross.Update(0);
        Forester Car(int id, double position) {
            var car = new Forester { Id = id, Tile = Path[14] };
            car.Follow(Path[..15].Reverse().ToArray());
            car.Motion.Place(position);
            car.Tile = car.Path[car.PathIndex];
            return car;
        }
        var car = Car(1, 4 - VehicleSystem.CarLine(map.TileWidth / WorldScale.MetresToWorld));
        var queue = Car(2, 5.2);
        fleet.CarsOnRoad = () => queued ? [(car, 1), (queue, 1)] : [(car, 1)];
        for (int i = 0; i < 30; i++) {
            fleet.PrepareSharedRoad();
            fleet.Update(1d / 30);
            Assert.Equal(5 - 1.75, turning.RoutePosition, 5);
        }
        Assert.True(cross.RoutePosition > start + .2, cross.TrafficReason);
    }

    [Fact]
    public void ANewFireRouteCannotUseThePreviousEntryDecision()
    {
        var (map, fleet) = Build();
        fleet.IsNarrow = tile => Array.IndexOf(Path, tile) is >= 3 and <= 17;
        var truck = fleet.SpawnTransit(Path);
        truck.Load(3);
        var car = new FireTruck { Id = 3, Tile = Path[^1] };
        car.Follow(Path.Reverse().ToArray());
        fleet.CarsOnRoad = () => [(car, 1)];
        fleet.PrepareSharedRoad();
        Assert.InRange(fleet.SharedRoadSpace(car, car.Path, 0), 1.94, 1.96);
        car.Follow(car.Path[2..]);
        Assert.Equal(0, fleet.SharedRoadSpace(car, car.Path, 0));
        car.Follow(Path.Reverse().ToArray());
        fleet.PrepareSharedRoad();
        fleet.Update(1d / 30);
        var dispatched = new FireTruck { Id = 4, Tile = Path[2] };
        dispatched.Follow(Path[2..]);
        Assert.Equal(0, fleet.SharedRoadSpace(dispatched, dispatched.Path, 0));
        map.SetPassingPlace(Path[10], true);
        Assert.Equal(0, fleet.SharedRoadSpace(car, car.Path, 0));
    }

    [Fact]
    public void ServiceCarsMeasureTheRigWhereItStandsAfterItsMove()
    {
        var (map, fleet) = Build();
        var route = Path[..8].Concat(Enumerable.Range(1, 6).Select(i => Path[7] + i)).ToArray();
        map.BuildRoadTilePath(route[7], route[^1], RoadPaving.Macadam);
        var truck = fleet.SpawnTransit(route);
        fleet.SpawnTransit(route); // Following it needs its measures in the traffic step.
        for (int i = 0; i < 900 && truck.RoutePosition < 7.5; i++) fleet.Update(1d / 30);
        double kept = fleet.CarSpacing(truck.MetresPerTile, truck, 0);
        truck.TrafficExtents = null; // As after loading a save.
        Assert.Equal(fleet.CarSpacing(truck.MetresPerTile, truck, 0), kept);
    }

    [Fact]
    public void ATruckTooFastToStopKeepsItsWayThroughTheJunction()
    {
        var (_, fleet) = Build();
        fleet.IsJunction = t => t == Path[10];
        var lead = fleet.SpawnTransit(Path);
        lead.ReplaceRoute(lead.Route, lead.RoadRoute, 5);
        var truck = fleet.SpawnTransit(Path);
        double Stopping() => truck.CurrentSpeed * truck.CurrentSpeed * truck.MetresPerTile / (2 * truck.Spec.Braking);
        for (int i = 0; i < 900 && truck.RoutePosition + Stopping() < 9.1; i++) fleet.Update(1d / 30);
        Assert.InRange(truck.RoutePosition, 5, 9);
        // The exit fills up only now, when the truck behind can no longer stop at the line.
        lead.ReplaceRoute(lead.Route, lead.RoadRoute, 12.5);
        lead.Update(0);
        lead.RouteBlocked = true;
        fleet.Update(1d / 30);
        Assert.True(truck.TrafficLimit > 9.1, $"{truck.RoutePosition} {lead.RoutePosition} {truck.TrafficLimit} {truck.TrafficReason}");
    }

    [Fact]
    public void SeparateExitSpacesLetTwoTrucksUseTheSameDirection()
    {
        var (_, fleet) = Build();
        fleet.IsNarrow = t => Array.IndexOf(Path, t) is >= 3 and <= 14;
        var lead = fleet.SpawnTransit(Path);
        lead.Load(lead.CargoCapacity);
        fleet.RoadState = _ => (RoadSurface.Dirt, 1);
        var tail = fleet.SpawnTransit(Path);
        bool paired = false;
        for (int i = 0; i < 1600 && !tail.TransitArrived; i++) {
            fleet.Update(1d / 30);
            if (tail.RoutePosition >= 3 && lead.RoutePosition < 15) {
                paired = true;
                Assert.False(DrawnRig.Touch(lead, tail));
            }
        }
        Assert.True(paired);
        Assert.True(lead.TransitArrived && tail.TransitArrived);
    }

    // Doors 14 and 15 share an apron. A rig must not stop in the bend for the next door:
    // the truck passing that door needs the same bend before the door can clear.
    [Theory]
    [InlineData(2.0, false)]
    [InlineData(3.0, true)]
    public void AdjacentDoorIsPartOfTheBendReservation(double position, bool insideBend)
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(centre - 5, centre, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        var side = Enumerable.Range(centre - 5, 6).ToArray();
        Vehicle Haul(int[] route) {
            var v = fleet.SpawnLogistics(route, [77], route[^1]);
            v.FleetOwner = new FleetTruck { Id = v.Id, Vehicle = v, Destination = 500, Phase = TruckPhase.Working };
            v.TransportState = VehicleTransportState.Hauling;
            return v;
        }
        var neighbour = Haul(Path[15..].Reverse().ToArray());
        neighbour.ReplaceRoute(neighbour.Route, neighbour.RoadRoute, neighbour.Route.Length - 1);
        neighbour.Update(0);
        if (insideBend) neighbour.TransportState = VehicleTransportState.Returning;
        else {
            neighbour.Load(10);
            neighbour.BeginUnloading();
        }
        var inbound = Haul([.. side, .. Path[11..15]]);
        inbound.Load(10);
        inbound.ReplaceRoute(inbound.Route, inbound.RoadRoute, position);
        inbound.Update(0);
        // Already past both doors, on its way out through the same bend.
        var passing = fleet.SpawnTransit([.. Path[10..19].Reverse(), .. side[..^1].Reverse()]);
        passing.ReplaceRoute(passing.Route, passing.RoadRoute, 5);
        passing.Update(0);
        Assert.True(fleet.ThroughBay(Path[14]));
        fleet.Update(1d / 30);
        if (insideBend) {
            Assert.True(neighbour.DockQueued);
            Assert.True(inbound.TrafficLimit > 5 + VehicleSystem.BendClearance, inbound.TrafficReason);
        } else {
            Assert.True(inbound.TrafficLimit <= 5 - VehicleSystem.BendClearance + .01, $"{inbound.TrafficLimit} {inbound.TrafficReason}");
            Assert.True(passing.TrafficLimit > 8, passing.TrafficReason);
        }
    }

    // Doors 14 and 15 share an apron. An emptied rig lets the loads in first, but not for ever.
    [Theory]
    [InlineData(30, 0, true)]
    [InlineData(70, 0, false)]
    [InlineData(70, 90, true)]
    public void AnEmptiedRigGoesBeforeTheNextLoadForTheNeighbouringDoorAfterAMinute(double heldFor, double loadWaited, bool enters)
    {
        var (map, fleet) = Build();
        int centre = Path[10];
        map.BuildRoadTilePath(centre - 5, centre, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        Vehicle Haul(int[] route) {
            var v = fleet.SpawnLogistics(route, [77], route[^1]);
            v.FleetOwner = new FleetTruck { Id = v.Id, Vehicle = v, Destination = 500, Phase = TruckPhase.Working };
            return v;
        }
        var emptied = Haul(Path[15..].Reverse().ToArray());
        emptied.ReplaceRoute(emptied.Route, emptied.RoadRoute, emptied.Route.Length - 1);
        emptied.Update(0);
        emptied.TransportState = VehicleTransportState.Returning;
        emptied.DockQueued = true;
        emptied.TrafficReason = "Rakodóra vár";
        emptied.TrafficWait = heldFor;
        var load = Haul([.. Enumerable.Range(centre - 5, 6), .. Path[11..15]]);
        load.TransportState = VehicleTransportState.Hauling;
        load.Load(10);
        load.ReplaceRoute(load.Route, load.RoadRoute, 2);
        load.Update(0);
        load.TrafficWait = loadWaited;
        fleet.Update(1d / 30);
        Assert.Equal(enters, load.TrafficLimit > 5 + VehicleSystem.BendClearance);
    }

    // The bend slowdown must not feed back into the next step: a driver who stopped
    // half way round behind a queue crept on at walking pace and held the junction for minutes.
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ATruckStoppedInABendPullsAwayBehindAQueue(int pace)
    {
        var (map, fleet) = Build();
        fleet.TimeScale = pace;
        int centre = Path[10];
        map.BuildRoadTilePath(centre - 5, centre, RoadPaving.Asphalt);
        int[] route = [.. Enumerable.Range(centre - 5, 6), .. Path[11..]];
        var truck = fleet.SpawnTransit(route);
        for (int i = 0; i < 3000 && truck.RoutePosition < 5; i++) fleet.Update(1d / 30);
        truck.Hold();
        var queue = fleet.SpawnTransit(route);
        queue.ReplaceRoute(queue.Route, queue.RoadRoute, 11);
        queue.Broken = true;
        int seconds = 0;
        for (; seconds < 60 && truck.RoutePosition < 7; seconds++)
            for (int i = 0; i < 30 / pace; i++) fleet.Update(1d / 30);
        Assert.True(truck.RoutePosition >= 7, $"{truck.RoutePosition} {truck.CurrentSpeed} {truck.TrafficReason}");
    }

    [Fact]
    public void WaitingAtAnAdjacentGateDoesNotPreemptATruckReadyToLoad()
    {
        var (_, fleet) = Build();
        fleet.SourceLoader = (_, amount) => amount;
        var home = new Depot();
        var gate = new FleetTruck { Home = home, Id = 1, Phase = TruckPhase.ToWork, Vehicle = fleet.SpawnTransit(Path[..2]) };
        var dock = new FleetTruck { Home = home, Id = 2, Phase = TruckPhase.Working,
            Vehicle = fleet.SpawnLogistics(Path[1..], [77], Path[^1]) };
        gate.Vehicle.TrafficWait = 30;
        fleet.Update(1d / 30);
        Assert.True(dock.Vehicle.CargoAmount > 0);
        Assert.True(gate.Vehicle.DockQueued);
        for (int i = 0; i < 900 && !gate.Vehicle.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(gate.Vehicle.TransitArrived);
    }

    [Theory]
    [InlineData(9.6, true)]
    [InlineData(4, false)]
    public void ATruckLeavesTheDepotOnlyBehindTrafficAlreadyPassingTheGate(double position, bool waits)
    {
        var (_, fleet) = Build();
        var gate = new FleetTruck { Home = new Depot(), Id = 1, Phase = TruckPhase.ToWork, Vehicle = fleet.SpawnTransit(Path[10..14]) };
        var passing = fleet.SpawnTransit(Path);
        passing.ReplaceRoute(passing.Route, passing.RoadRoute, position);
        fleet.Update(1d / 30);
        Assert.Equal(waits, gate.Vehicle.DockQueued);
        for (int i = 0; i < 900 && !gate.Vehicle.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(gate.Vehicle.TransitArrived);
    }

    [Fact]
    public void TheThirdConvoyMemberNeedsItsOwnExitSpace()
    {
        var (_, fleet) = Build();
        fleet.IsNarrow = tile => Array.IndexOf(Path, tile) is >= 3 and <= 16;
        foreach (var position in new[] { 12, 7 }) {
            var member = fleet.SpawnTransit(Path);
            member.ReplaceRoute(member.Route, member.RoadRoute, position);
            member.Update(0);
        }
        var third = fleet.SpawnTransit(Path);
        third.ReplaceRoute(third.Route, third.RoadRoute, 1.94);
        third.Update(0);
        fleet.Update(1d / 30);
        Assert.True(third.TrafficLimit < 2, third.TrafficReason);
        for (int i = 0; i < 1400 && !third.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(third.TransitArrived);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(48)]
    public void MarkedPassingPlaceSplitsTheRouteAndKeepsTheMaterial(int pace)
    {
        var (map, _) = Build();
        map.BuildRoadTilePath(Path[2], Path[^3], RoadPaving.Dirt);
        for (int i = 7; i <= 13; i++) map.SetPassingPlace(Path[i], true);
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) {
            Terrain = map, Spec = GameTuning.Default.Truck, TimeScale = pace,
            IsNarrow = t => map.GetRoadPaving(t) == RoadPaving.Dirt && !map.HasPassingWidth(t)
        };
        var east = fleet.SpawnTransit(Path);
        var west = fleet.SpawnTransit(Path.Reverse().ToArray());
        Assert.False(east.RoadRoute.SingleLane[10]);
        Assert.Equal(RoadPaving.Dirt, map.GetRoadPaving(Path[10]));
        bool met = false;
        for (int i = 0; i < 4800 / pace && !(east.TransitArrived && west.TransitArrived); i++) {
            fleet.Update(1d / 30);
            met |= east.RoutePosition is >= 8 and <= 12 && west.RoutePosition is >= 8 and <= 12;
            Assert.False(DrawnRig.Touch(east, west));
        }
        Assert.True(met && east.TransitArrived && west.TransitArrived, $"{east.RoutePosition} | {west.RoutePosition}");
    }

    [Fact]
    public void ALongerTrailerKeepsTheBarrierOccupiedUntilItsTailHasPassed()
    {
        var (_, fleet) = Build();
        var body = TruckGeometry.Standard;
        fleet.TruckModel = body with { Trailer = body.Trailer with { Min = body.Trailer.Min with { X = -38 } } };
        var truck = fleet.SpawnTransit(Path);
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 10.1);
        truck.Update(0);
        Assert.True(fleet.Occupies(Path[8]));
        Assert.False(fleet.Occupies(Path[4]));
    }

    [Fact]
    public void ReplacementTruckFitsTheRecordedWidthAndLengthWithoutStretching()
    {
        var saved = TruckGeometry.Standard;
        var wider = saved with { Width = 2 * saved.Width };
        Assert.Equal(saved.RoadScale, saved.DisplayScale(saved));
        Assert.Equal(saved.RoadScale / 2, wider.DisplayScale(saved));
        var longer = saved with { Trailer = saved.Trailer with { Min = saved.Trailer.Min with { X = -20 } } };
        Assert.True(longer.DisplayScale(saved) < saved.RoadScale);
    }

    [Fact]
    public void TimingNeverAssumesAStoppedVehicleWillVacateTheCrossing()
    {
        var (_, fleet) = Build();
        var truck = fleet.SpawnTransit(Path);
        var stopped = VehicleSystem.CrossingWindow(truck, 3, 5);
        Assert.True(stopped.Enter > 0 && double.IsPositiveInfinity(stopped.Leave));
        for (int i = 0; i < 10; i++) fleet.Update(1d / 30);
        var moving = VehicleSystem.CrossingWindow(truck, 3, 5);
        Assert.True(moving.Enter < stopped.Enter && moving.Leave > moving.Enter && double.IsFinite(moving.Leave));
    }

    [Fact]
    public void TrafficKeepsTheOriginalBodyDimensionsAcrossAnAssetChange()
    {
        var (_, fleet) = Build();
        var original = TruckGeometry.Standard with { Width = 3.45f, Rear = 3.1f };
        fleet.TruckModel = original;
        var truck = fleet.SpawnTransit(Path);
        fleet.Update(.1);
        var boxes = new RigBox[5];
        int count = truck.RoadBoxes(boxes);
        var (_, copy) = Build();
        copy.Restore(fleet.Capture(), 576);
        var restored = new RigBox[5];
        Assert.Equal(count, copy.Find(truck.Id).RoadBoxes(restored));
        Assert.Equal(boxes, restored);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RigCanReverseToRejoinItsGuideOnlyInsideClearedRoadSpace(bool road)
    {
        var (map, fleet) = Build();
        var v = fleet.SpawnTransit(Path);
        v.ReplaceRoute(v.Route, v.RoadRoute, 8);
        v.Update(0);
        var axle = v.Kinematics.Units[0];
        int[] parallel = Path.Select(tile => tile + 2).ToArray();
        map.BuildRoadTilePath(parallel[0], parallel[^1], RoadPaving.Macadam);
        var parked = fleet.SpawnTransit(parallel);
        parked.ReplaceRoute(parked.Route, parked.RoadRoute, 8);
        parked.Update(0);
        parked.Broken = true;
        // An older route edit put the reference point half a tile behind the physical axle.
        double shift = road ? 8 : 24;
        var moved = axle.Axle + PlanPoint.Forward(axle.Yaw) * 8 + PlanPoint.Left(axle.Yaw) * (shift - 8);
        v.SteeringDriver = new(new VehicleKinematics(v.Spec.Geometry, moved, axle.Yaw + (road ? 0 : 2.5)), 1);
        fleet.Update(1d / 30);
        Assert.NotNull(v.SteeringBlockedReason);
        for (int i = 0; i < 15; i++) fleet.Update(1d / 30);
        if (!road) {
            Assert.Equal(moved, v.Kinematics.Units[0].Axle);
            Assert.NotNull(v.SteeringBlockedReason);
            // It closes the road to everybody: in the end it is put back on its lane and goes on.
            for (int i = 0; i < 30 * 700 && v.RoutePosition < 9; i++) fleet.Update(1d / 30);
            Assert.True(v.RoutePosition >= 9, $"{v.RoutePosition:F2} {v.SteeringBlockedReason}");
            return;
        }
        Assert.True(v.Kinematics.Units[0].Axle.X < moved.X - 1);
        var (_, copy) = Build();
        copy.Restore(fleet.Capture(), map.Tiles.Count);
        var restored = copy.Find(v.Id);
        SimulationWork.Complete(restored.RoadRoute.RefreshLanesWork(map, restored.Route));
        for (int i = 0; i < 160 && v.RoutePosition < 9; i++) {
            fleet.Update(1d / 30); copy.Update(1d / 30);
            Assert.Equal(v.Kinematics.Units[0], restored.Kinematics.Units[0]);
        }
        Assert.True(v.RoutePosition >= 9);
        Assert.Null(v.SteeringBlockedReason);
    }

    [Theory]
    [InlineData(20, "forestycoon-simulation/2026-12-19.1")]
    [InlineData(21, "forestycoon-simulation/2026-12-27.1")]
    [InlineData(21, "forestycoon-simulation/2026-12-28.1")]
    [InlineData(21, "forestycoon-simulation/2026-12-28.2")]
    [InlineData(21, "forestycoon-simulation/2026-12-31.1")]
    [InlineData(21, "forestycoon-simulation/2027-01-01.1")]
    [InlineData(21, "forestycoon-simulation/2027-01-01.2")]
    public void KnownOlderCheckpointCanContinueButJournalOnlyNeedsExplicitImport(int version, string rules)
    {
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        using var original = new MemoryStream();
        world.Save(original);
        var json = JsonNode.Parse(original.ToArray())!;
        json["version"] = version;
        json["runtimeRulesVersion"] = rules;
        (json["checkpoint"]!["tuning"]!["SkidderCapacity"], json["checkpoint"]!["tuning"]!["SkidderHourCost"]) = (2.5, .1);
        // The prices of before the career; what the player set himself stays.
        JsonNode Graph(string hook) => json["checkpoint"]!["behaviors"]!["graphs"]!.AsArray().Single(g => (string)g!["hook"]! == hook)!;
        foreach (var (id, old) in new[] { ("n2", 2), ("n4", 8), ("n5", 4) }) Graph("industry.payout")["nodes"]!.AsArray().Single(n => (string)n!["id"]! == id)!["value"] = old;
        if (rules.EndsWith("2027-01-01.1")) Graph("industry.purchaseCost")["nodes"]!.AsArray().Single(n => (string)n!["id"]! == "coal")!["value"] = 70;
        else (Graph("industry.purchaseCost")["output"], Graph("industry.purchaseCost")["nodes"]) = ("n0", JsonNode.Parse($$"""[{"id":"n0","name":"cargo.units","operation":{{(int)ForesTycoon.Rules.BehaviorOperation.Input}},"key":"cargo.units","x":0,"y":0}]"""));
        MemoryStream Read() => new(Encoding.UTF8.GetBytes(json.ToJsonString()));
        using var snapshot = Read();
        var save = WorldSaveSerializer.Read(snapshot);
        Assert.Equal(21, save.Version);
        Assert.Equal(WorldSaveData.CurrentRuntimeRulesVersion, save.RuntimeRulesVersion);
        var tuning = GameTuning.FromOverrides(save.Checkpoint.Tuning);
        // Since 2026-12-31 a skidder has its crew, and these numbers are the player's own.
        Assert.Equal(rules.Contains("/2026-12-31") || rules.Contains("/2027-") ? (2.5, .1) : (7, .15), (tuning[Tune.SkidderCapacity], tuning[Tune.SkidderHourCost]));
        using (var again = Read()) using (var loaded = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false)) {
            loaded.Load(again);
            Assert.Equal(400, loaded.Logistics.Gameplay.Evaluate("industry.payout", 1, 1, 0));
            Assert.Equal(140, loaded.Logistics.Gameplay.Evaluate("industry.purchaseCost", 1, (int)IndustrySupply.Coal));
        }
        json["checkpoint"] = null;
        using var journal = Read();
        Assert.Throws<NotSupportedException>(() => WorldSaveSerializer.Read(journal));
        using var import = Read();
        Assert.Equal(21, WorldSaveSerializer.Read(import, importLegacyJournal: true).Version);
        json["runtimeRulesVersion"] = "unknown";
        using var unknown = Read();
        Assert.Throws<NotSupportedException>(() => WorldSaveSerializer.Read(unknown, importLegacyJournal: true));
    }
}
