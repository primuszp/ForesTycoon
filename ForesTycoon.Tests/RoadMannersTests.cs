namespace ForesTycoon.Tests;

/// <summary>Trucks and forest machines share a road without driving through each other; the surface sets the pace.</summary>
public sealed class RoadMannersTests
{
    private const int Side = 24;
    private static readonly int[] Road = Enumerable.Range(1, 21).Select(x => x * Side + 7).ToArray();
    private static readonly int[] Cross = Enumerable.Range(1, 21).Select(y => 11 * Side + y).ToArray();

    private static (ForestryLogistics Logistics, VehicleSystem Fleet, TerrainMap Map) Build(RoadPaving paving = RoadPaving.Macadam)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4);
        Assert.NotEmpty(map.BuildRoadTilePath(Road[0], Road[^1], surface: paving));
        Assert.NotEmpty(map.BuildRoadTilePath(Cross[0], Cross[^1], surface: paving));
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) { Terrain = map, Spec = GameTuning.Default.Truck, TimeScale = 4,
            IsJunction = tile => map.GetNetworkNeighbours(tile, stackalloc int[4]) > 2 };
        return (new ForestryLogistics(map, new ForestSystem(map)) { Vehicles = fleet }, fleet, map);
    }

    private static ForestMachine Machine(ForestryLogistics l, int[] path, ForestMachineKind kind = ForestMachineKind.Forwarder)
    {
        var m = new ForestMachine { Id = l.Machines.Count + 1, Kind = kind, Path = path, State = ForestMachineState.Driving, Goal = ForestMachineState.Parked, TuningSource = l };
        l.Machines.Add(m);
        return m;
    }

    [Fact]
    public void AForwarderSteersAroundAStationaryProcessorAndReturnsToItsLane()
    {
        var (logistics, _, _) = Build();
        var parked = Machine(logistics, Road[..6], ForestMachineKind.Harvester);
        for (int i = 0; i < 1500 && !parked.Arrived; i++) logistics.Update(4d / 30);
        Assert.True(parked.Arrived);
        var moving = Machine(logistics, Road);
        double closest = double.PositiveInfinity;
        for (int i = 0; i < 1500 && !moving.Arrived; i++) {
            logistics.Update(4d / 30);
            if (moving.Kinematics != null)
                closest = Math.Min(closest, (moving.Kinematics.Units[0].Axle - parked.Kinematics.Units[0].Axle).Length);
        }
        Assert.InRange(closest, 3, 4.5);
        Assert.True(moving.Arrived);
        Assert.Null(moving.Passing);
    }

    [Fact]
    public void MachinesLeaveTheirParkingBaysOneAtATime()
    {
        var (logistics, _, _) = Build();
        var home = new Depot { TileId = Road[0] };
        var first = Machine(logistics, Road);
        var second = Machine(logistics, Road);
        first.Home = second.Home = home;
        for (int i = 0; i < 1500 && !second.Arrived; i++) {
            logistics.Update(4d / 30);
            if (first.PathPosition < 1.1) Assert.Equal(0, second.PathPosition);
        }
        Assert.True(first.Arrived && second.Arrived);
    }

    // One that had to wait in its yard stands there as it came in. Every step of the turn used to cost a whole drive out of the bay.
    [Fact]
    public void AMachineThatFacesIntoItsYardTurnsRoundOnce()
    {
        var (logistics, _, _) = Build();
        var m = Machine(logistics, Road[..6].Reverse().ToArray());
        m.Home = new Depot { TileId = Road[0], Footprint = [Road[0]] };
        for (int i = 0; i < 1500 && !m.AtHome; i++) logistics.Update(4d / 30);
        Assert.True(m.AtHome);
        (m.Path, m.PathPosition, m.State) = (Road[..6], 0, ForestMachineState.Driving);
        for (int i = 0; i < 900 && !m.Arrived; i++) logistics.Update(4d / 30);
        Assert.True(m.Arrived, $"{m.PathPosition:F2} turning {m.Kinematics.Turning}");
    }

    private static double Gap(Vehicle v, ForestMachine m)
    {
        if (m.Kinematics == null || v.TransitArrived) return 9;
        double best = 9;
        for (double b = -.5; b <= 1.45; b += .05)
            foreach (var unit in m.Kinematics.Units) best = Math.Min(best, (v.BodyPoint(b) - unit.Axle).Length / v.MetresPerTile);
        return best;
    }

    private static double Drive((ForestryLogistics Logistics, VehicleSystem Fleet, TerrainMap Map) s, Vehicle truck, ForestMachine machine, int ticks = 1500)
    {
        double closest = 9;
        for (int i = 0; i < ticks && !(truck.TransitArrived && machine.Arrived); i++) {
            s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30);
            closest = Math.Min(closest, Gap(truck, machine));
        }
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2} {truck.TrafficReason}");
        Assert.True(machine.Arrived, $"machine {machine.PathPosition:F2} yields to {machine.YieldsTo}");
        return closest;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATruckAndAMachinePassEachOtherInTheirOwnLanes(bool processor)
    {
        var s = Build();
        var machine = Machine(s.Logistics, Road.Reverse().ToArray(), processor ? ForestMachineKind.Harvester : ForestMachineKind.Forwarder);
        Assert.InRange(Drive(s, s.Fleet.SpawnTransit(Road), machine) * s.Logistics.TileMetres, 3.3, 4);
    }

    [Fact]
    public void ATruckKeepsToTheSideForARigStillTurningAtItsDoor()
    {
        var s = Build();
        // The door is on the side road, five tiles beyond the junction, and not on the other truck's route.
        int[] haul = Cross[1..12];
        var turning = s.Fleet.SpawnLogistics(haul, [haul[0]], haul[^1]);
        turning.Load(1);
        turning.TransportState = VehicleTransportState.Hauling;
        for (int i = 0; i < 1500 && turning.Kinematics?.Turning != true; i++) s.Fleet.Update(1d / 30);
        Assert.Equal(VehicleTransportState.Returning, turning.TransportState);
        var approaching = s.Fleet.SpawnTransit(Road[6..]);
        s.Fleet.Update(1d / 30);
        Assert.True(turning.Kinematics!.Turning);
        Assert.True(approaching.Meeting > .5, $"meeting {approaching.Meeting}");
    }

    [Fact]
    public void OncomingTrucksMoveApartOnMacadamAndReturnToTheMiddle()
    {
        var s = Build();
        var a = s.Fleet.SpawnTransit(Road);
        var b = s.Fleet.SpawnTransit(Road.Reverse().ToArray());
        double closest = 9;
        for (int i = 0; i < 1500 && !(a.TransitArrived || b.TransitArrived); i++) {
            s.Fleet.Update(1d / 30);
            Assert.Equal(a.Meeting, b.Meeting, 6);
            closest = Math.Min(closest, (a.Kinematics.Units[0].Axle - b.Kinematics.Units[0].Axle).Length / a.MetresPerTile);
        }
        Assert.True(a.TransitArrived && b.TransitArrived);
        Assert.InRange(closest * a.MetresPerTile, 3.3, 4);
        Assert.Equal(0, a.Meeting);
        Assert.Equal(0, b.Meeting);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TruckWaitsForOncomingTrafficBeforeGoingRoundAnIdleMachine(bool queue)
    {
        var s = Build();
        var idle = Machine(s.Logistics, Road[..8]);
        for (int i = 0; i < 1500 && !idle.Arrived; i++) s.Logistics.Update(4d / 30);
        var truck = s.Fleet.SpawnTransit(Road);
        var oncoming = s.Fleet.SpawnTransit(Road[..15].Reverse().ToArray());
        for (int i = 0; queue && i < 200 && truck.RoutePosition < 2.5; i++) s.Fleet.Update(1d / 30);
        var last = queue ? s.Fleet.SpawnTransit(Road) : truck;
        bool waited = false;
        for (int i = 0; i < 1500 && !last.TransitArrived; i++) {
            s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30);
            waited |= truck.TrafficReason == "Kikerülésre vár" && truck.CurrentSpeed == 0;
            foreach (var v in s.Fleet.Vehicles)
                if (v.Kinematics != null)
                    foreach (var unit in v.Kinematics.Units)
                        foreach (var axle in idle.Kinematics.Units)
                            Assert.True((unit.Axle - axle.Axle).Length >= 3.2);
        }
        Assert.True(waited);
        Assert.True(truck.TransitArrived && last.TransitArrived);
        Assert.True(oncoming.TransitArrived);
    }

    [Fact]
    public void ATruckFollowsASlowerMachineInItsLane()
    {
        var s = Build();
        var machine = Machine(s.Logistics, Road[3..]);
        Assert.InRange(Drive(s, s.Fleet.SpawnTransit(Road[..^4]), machine), .3, 3);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void CrossingTrafficWaits(int start)
    {
        var s = Build();
        var machine = Machine(s.Logistics, Cross[start..]);
        Assert.True(Drive(s, s.Fleet.SpawnTransit(Road), machine) > .28);
    }

    private static Vehicle Breakdown(VehicleSystem fleet, int[] path)
    {
        var truck = fleet.SpawnTransit(path);
        for (int i = 0; i < 400 && truck.RoutePosition < 8; i++) fleet.Update(1d / 30);
        Assert.InRange(truck.RoutePosition, 8, 8.5);
        truck.Broken = true;
        return truck;
    }

    [Fact]
    public void MachinesBrakeAndQueueUntilThePassingLaneClears()
    {
        var s = Build(RoadPaving.Asphalt);
        var broken = s.Fleet.SpawnTransit(Road);
        var opposite = s.Fleet.SpawnTransit(Road[..17].Reverse().ToArray());
        for (int i = 0; i < 400 && broken.RoutePosition < 8; i++) s.Fleet.Update(1d / 30);
        broken.Broken = opposite.Broken = true;
        var lead = Machine(s.Logistics, Road);
        var next = Machine(s.Logistics, Road[..^3], ForestMachineKind.Harvester);
        next.State = ForestMachineState.Parked;
        double tile = s.Logistics.TileMetres;
        for (int i = 0; i < 500; i++) {
            if (i == 45) next.State = ForestMachineState.Driving;
            s.Logistics.Update(4d / 30);
            s.Fleet.Update(1d / 30);
            Assert.True(Gap(broken, lead) * tile >= 3.2);
            if (next.PathPosition > 0) Assert.True(lead.PathPosition - next.PathPosition > 1);
        }
        Assert.InRange(lead.PathPosition, 3, 5);
        Assert.Equal(0, lead.SteeringDriver.AppliedSpeed);
        Assert.Equal(0, next.SteeringDriver.AppliedSpeed);
        s.Fleet.Remove(opposite);
        for (int i = 0; i < 1500 && !next.Arrived; i++) {
            s.Logistics.Update(4d / 30);
            s.Fleet.Update(1d / 30);
            Assert.True(Math.Min(Gap(broken, lead), Gap(broken, next)) * tile >= 3.2);
        }
        Assert.True(lead.Arrived && next.Arrived);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void OncomingTrafficAndAPassingForwarderClearTheBreakdownInOrder(int arrival)
    {
        var s = Build(RoadPaving.Asphalt);
        var broken = Breakdown(s.Fleet, Road);
        var m = Machine(s.Logistics, Road);
        for (int i = 0; i < 400 && m.PathPosition < arrival; i++) s.Logistics.Update(4d / 30);
        var opposite = s.Fleet.SpawnTransit(Road[..16].Reverse().ToArray());
        double closest = Drive(s, opposite, m);
        Assert.True(closest * s.Logistics.TileMetres >= 3.2, $"oncoming clearance {closest * s.Logistics.TileMetres:F2} m");
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void RepairDuringAPassDoesNotSendTheForwarderBackThroughTheTrailer(int at)
    {
        var s = Build(RoadPaving.Asphalt);
        // Keep the truck exit clear of the forwarder's final parking place.
        var broken = Breakdown(s.Fleet, Road[..^4]);
        var m = Machine(s.Logistics, Road);
        for (int i = 0; i < 400 && m.PathPosition < at; i++) {
            s.Logistics.Update(4d / 30);
            s.Fleet.Update(1d / 30);
        }
        Assert.NotNull(m.Passing);
        if (at == 8) {
            var pass = m.Passing;
            var saved = s.Logistics.Capture() with { NextMachineId = m.Id + 1 };
            s.Logistics.Restore(saved);
            m = Assert.Single(s.Logistics.Machines);
            Assert.Equal(pass, m.Passing);
        }
        broken.Broken = false;
        double position = broken.RoutePosition;
        s.Logistics.Update(4d / 30);
        s.Fleet.Update(1d / 30);
        Assert.Equal(position, broken.RoutePosition, 6);
        double closest = Drive(s, broken, m) * s.Logistics.TileMetres;
        Assert.True(closest >= 3.2, $"repaired truck clearance {closest:F2} m");
    }

    // A loaded truck breaks down as it leaves the landing: the machine whose unloading place is right there waits for it.
    // Once it had begun to go round, neither could move again.
    [Fact]
    public void AMachineDoesNotGoRoundATruckThatStandsAtItsOwnWorkPlace()
    {
        var s = Build();
        var truck = s.Fleet.SpawnTransit(Road[..13].Reverse().ToArray());
        for (int i = 0; i < 400 && truck.RoutePosition < .8; i++) s.Fleet.Update(1d / 30);
        truck.Broken = true;
        var m = Machine(s.Logistics, Road[..13]);
        m.Goal = ForestMachineState.Unloading;
        for (int i = 0; i < 600; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        Assert.Null(m.Passing);
        Assert.Equal(0, m.SteeringDriver.AppliedSpeed);
        truck.Broken = false;
        for (int i = 0; i < 1500 && !truck.TransitArrived; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2}, machine {m.PathPosition:F2}");
    }

    // The truck waits at the mouth of the narrow road until the skidder is out of it, and the skidder has to turn off right beside the truck.
    [Theory]
    [InlineData(3, 8, 6)]
    [InlineData(5, 8, 6)]
    [InlineData(7, 8, 6)]
    [InlineData(3, 7, 6)]
    [InlineData(5, 7, 6)]
    [InlineData(3, 8, 8)]
    [InlineData(3, 7, 8)]
    [InlineData(3, 0, 6)]   // a real dirt road
    [InlineData(3, 0, 8)]
    public void AMachineComesOutOfANarrowRoadPastTheTruckThatWaitsToGoIn(int lead, int mouth, int start)
    {
        var s = Build();
        if (mouth == 0) Assert.NotEmpty(s.Map.BuildRoadTilePath(11 * Side + 7, 11 * Side + 15, surface: RoadPaving.Dirt));
        bool Dirt(int tile) => mouth > 0 ? tile % Side >= mouth : tile % Side > 7 || s.Map.GetRoadPaving(tile) == RoadPaving.Dirt;
        s.Fleet.IsNarrow = tile => tile / Side == 11 && Dirt(tile);
        int[] branch = Enumerable.Range(8, 8).Select(y => 11 * Side + y).ToArray();
        var m = Machine(s.Logistics, [.. branch.Reverse(), .. Road[3..11].Reverse()]);
        (m.Skidder, m.Crew) = (true, new SkidderCrew());
        for (int i = 0; i < 3000 && m.PathPosition < lead; i++) s.Logistics.Update(4d / 30);
        var truck = s.Fleet.SpawnTransit([.. Road[start..11], .. branch]);
        for (int i = 0; i < 4000 && !(m.Arrived && truck.TransitArrived); i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        Assert.True(m.Arrived && truck.TransitArrived, $"machine {m.PathPosition:F2} yields {m.YieldsTo}, truck {truck.RoutePosition:F2} {truck.TrafficReason}");
    }

    // A skidder backs to its stand: its nose points the way the other one goes, but it is no queue to wait behind.
    [Fact]
    public void ALoadedSkidderComesOutPastTheOneThatWaitsToBackIn()
    {
        var s = Build();
        s.Fleet.IsNarrow = tile => tile / Side == 11 && tile % Side >= 7;
        int[] branch = Enumerable.Range(8, 8).Select(y => 11 * Side + y).ToArray();
        ForestMachine Skidder(int[] path) { var m = Machine(s.Logistics, path); (m.Skidder, m.Crew) = (true, new SkidderCrew()); return m; }
        var backs = Skidder([Road[9], Road[8], Road[7]]);
        for (int i = 0; i < 1500 && !backs.Arrived; i++) s.Logistics.Update(4d / 30);
        var loaded = Skidder([.. branch.Reverse(), .. Road[1..11].Reverse()]);
        for (int i = 0; i < 1500 && loaded.PathPosition < 2; i++) s.Logistics.Update(4d / 30);
        (backs.Path, backs.PathPosition, backs.State) = ([.. Road[7..11], .. branch], 0, ForestMachineState.Driving);
        (backs.Crew.Backing, backs.Crew.Stand) = (true, branch[^1]);
        for (int i = 0; i < 3000 && !(loaded.Arrived && backs.Arrived); i++) s.Logistics.Update(4d / 30);
        Assert.True(loaded.Arrived && backs.Arrived, $"loaded {loaded.PathPosition:F2}, the one that backs {backs.PathPosition:F2}");
    }

    // Who waits for whom can close a ring that no rule foresaw: after two minutes they get past each other all the same.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AKnotOfTrucksAndMachinesComesUndone(bool truckWaits)
    {
        var s = NoPassingRoad(false);
        int[] way = [.. Road[..11], .. Enumerable.Range(8, 8).Select(y => 11 * Side + y)];   // in a bend there is no room on the verge either
        var parked = Machine(s.Logistics, way[..11]);
        for (int i = 0; i < 3000 && !parked.Arrived; i++) s.Logistics.Update(4d / 30);
        parked.State = ForestMachineState.Parked;
        var truck = truckWaits ? s.Fleet.SpawnTransit(way) : null!;
        var m = truckWaits ? null! : Machine(s.Logistics, way);
        int ticks = 0;
        for (; ticks < 9000 && !(truckWaits ? truck.TransitArrived : m.Arrived); ticks++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        Assert.True(truckWaits ? truck.TransitArrived : m.Arrived, truckWaits ? $"truck {truck.RoutePosition:F2} {truck.TrafficReason} {truck.TrafficWait:F0}" : $"machine {m.PathPosition:F2} {m.Blocked:F0}");
        Assert.True(ticks > 120 * 30, "they never stood");
    }

    // The truck waits for the timber this skidder is to fetch, and the way round it is taken by one that waits for the skidder to come past.
    [Fact]
    public void AMachineGetsPastATruckThatWaitsForTimberBesideAnotherMachine()
    {
        var s = Build();
        var parked = Machine(s.Logistics, Road[8..14].Reverse().ToArray());
        for (int i = 0; i < 1500 && !parked.Arrived; i++) s.Logistics.Update(4d / 30);
        parked.State = ForestMachineState.Parked;
        var truck = s.Fleet.SpawnTransit(Road[6..12]);
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 2);
        (truck.Transit, truck.TransportState) = (false, VehicleTransportState.Waiting);
        var m = Machine(s.Logistics, Road[..14]);
        int ticks = 0;
        for (; ticks < 9000 && !m.Arrived; ticks++) s.Logistics.Update(4d / 30);
        Assert.True(m.Arrived, $"machine {m.PathPosition:F2} {m.Blocked:F0}");
        Assert.True(ticks > 120 * 30, "it never stood");
    }

    // One lost its turn halfway across the road, in front of the nose of the other.
    [Fact]
    public void TwoTrucksThatBlockEachOtherGetApart()
    {
        var s = Build();
        var straight = s.Fleet.SpawnTransit(Road);
        var across = s.Fleet.SpawnTransit([.. Road.Reverse()]);
        for (int i = 0; i < 6000 && straight.RoutePosition < 4; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        var (axle, yaw) = straight.Kinematics.Units[0];
        across.SteeringDriver = new(new VehicleKinematics(across.Spec.Geometry, axle + PlanPoint.Forward(yaw) * 7.3 + PlanPoint.Left(yaw) * 1.7, yaw + 95 * Math.PI / 180), 1);
        across.ReplaceRoute(across.Route, across.RoadRoute, across.Route.Length - 1 - straight.RoutePosition - .47);
        double held = 0;
        for (int i = 0; i < 9000 && !(straight.TransitArrived && across.TransitArrived); i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); held = Math.Max(held, Math.Min(straight.TrafficWait, across.TrafficWait)); }
        Assert.True(straight.TransitArrived && across.TransitArrived, $"{straight.RoutePosition:F2} {straight.TrafficReason} {straight.TrafficWait:F0} | {across.RoutePosition:F2} {across.TrafficReason} {across.TrafficWait:F0} {across.SteeringBlockedReason}");
        Assert.True(held > 60, $"they never stood: {held:F0} s");
    }

    // The bay lies in the mouth of the trail: the loaded machine waits for the bay, the one that stands there for the trail.
    [Fact]
    public void AForwarderGetsToABayWhereAnotherMachineWaitsForItsTrail()
    {
        var s = Build();
        int x = Enumerable.Range(4, 6).First(u => s.Logistics.CanPlaceStack(u * Side + 6));
        s.Map.MarkSkidTrailPath(x * Side + 7, x * Side + 15);
        int[] trail = Enumerable.Range(7, 9).Select(y => x * Side + y).ToArray();
        Assert.True(s.Logistics.PlaceStack(x * Side + 6), s.Logistics.Status);
        s.Fleet.IsNarrow = s.Map.IsSkidTrail;
        var loaded = Machine(s.Logistics, trail.Reverse().ToArray());
        (loaded.Goal, loaded.Destination, loaded.Cargo) = (ForestMachineState.Unloading, x * Side + 6, 5);
        for (int i = 0; i < 1500 && loaded.PathPosition < 5; i++) s.Logistics.Update(4d / 30);
        var enters = Machine(s.Logistics, [(x - 1) * Side + 7, .. trail]);
        enters.PathPosition = .9;
        bool arrived = false;
        for (int i = 0; i < 9000 && !(arrived |= loaded.Arrived); i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        Assert.True(arrived, $"loaded {loaded.PathPosition:F2} {loaded.WorkTime:F0}, the one that enters {enters.PathPosition:F2}");
    }

    // Three tiles leave room for exactly one truck between two junctions: rounding must not take it away.
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void ATruckGetsPastTwoJunctionsThreeTilesApart(int start)
    {
        var s = Build();
        Assert.NotEmpty(s.Map.BuildRoadTilePath(14 * Side + 1, 14 * Side + 21, surface: RoadPaving.Macadam));
        Assert.NotEmpty(s.Map.BuildRoadTilePath(17 * Side + 1, 17 * Side + 21, surface: RoadPaving.Macadam));
        var truck = s.Fleet.SpawnTransit(Road[start..]);
        for (int i = 0; i < 3000 && !truck.TransitArrived; i++) s.Fleet.Update(1d / 30);
        Assert.True(truck.TransitArrived, $"{truck.RoutePosition:F2} {truck.TrafficReason}");
    }

    // One that pulls out right in front of a truck which has booked the next junction goes through first: the other can only follow.
    [Fact]
    public void ATruckThatPullsOutInFrontOfAnotherDoesNotWaitForTheOneBehindIt()
    {
        var s = Build();
        Assert.NotEmpty(s.Map.BuildRoadTilePath(15 * Side + 1, 15 * Side + 21, surface: RoadPaving.Macadam));
        var behind = s.Fleet.SpawnTransit(Road[5..]);
        for (int i = 0; i < 600 && behind.RoutePosition < 1.4; i++) s.Fleet.Update(1d / 30);
        var ahead = s.Fleet.SpawnTransit(Road[7..]);
        ahead.FleetOwner = new FleetTruck { Id = 1, Phase = TruckPhase.ToHome, Vehicle = ahead };   // it stands at its bay until its way is clear
        for (int i = 0; i < 3000 && !(ahead.TransitArrived && behind.TransitArrived); i++) s.Fleet.Update(1d / 30);
        Assert.True(ahead.TransitArrived && behind.TransitArrived, $"ahead {ahead.RoutePosition:F2} {ahead.TrafficReason}, behind {behind.RoutePosition:F2} {behind.TrafficReason}");
    }

    private static int PileBeside(ForestryLogistics logistics, int bay)
    {
        Assert.True(logistics.PlaceStack(bay + 1), logistics.Status);
        return bay + 1;
    }

    // The stems trail far behind a skidder: pulled over to the pile they would lie across the road.
    [Fact]
    public void ASkidderWaitsForItsBayWhereTheLeavingTruckGetsPast()
    {
        var s = Build();
        int[] way = Road[..10];
        int pile = PileBeside(s.Logistics, way[^1]);
        var truck = s.Fleet.SpawnTransit(way.Reverse().ToArray());
        s.Logistics.Trucks.Add(new FleetTruck { Id = 1, Phase = TruckPhase.ToHome, Vehicle = truck });
        truck.Broken = true;   // it stands in the bay until the skidder has come up
        var m = Machine(s.Logistics, way);
        (m.Skidder, m.Crew, m.Goal, m.Destination, m.Cargo) = (true, new SkidderCrew(), ForestMachineState.Unloading, pile, 5);
        for (int i = 0; i < 900; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); m.State = ForestMachineState.Driving; }
        Assert.InRange(m.PathPosition, 4, way.Length - 4);
        truck.Broken = false;
        for (int i = 0; i < 1500 && !truck.TransitArrived; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2} {truck.TrafficReason}, skidder {m.PathPosition:F2}");
    }

    // A trail that joins the road right before the bay: the machine waits on the trail, not in the junction the truck has to leave through.
    [Theory]
    [InlineData(true, 4)]
    [InlineData(true, 3)]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void AMachineWaitsForItsBayOnTheTrailAndNotInTheJunction(bool skidder, int from)
    {
        var s = Build();
        int join = 10 - from;
        s.Map.MarkSkidTrailPath(join * Side + 7, join * Side + 13);
        int[] way = [.. Enumerable.Range(8, 6).Reverse().Select(y => join * Side + y), .. Enumerable.Range(join, from + 1).Select(x => x * Side + 7)];
        int pile = PileBeside(s.Logistics, way[^1]);
        var truck = s.Fleet.SpawnTransit(Enumerable.Range(1, 10).Reverse().Select(x => x * Side + 7).ToArray());
        s.Logistics.Trucks.Add(new FleetTruck { Id = 1, Phase = TruckPhase.ToHome, Vehicle = truck });
        truck.Broken = true;   // it stands in the bay until the machine has come up
        var m = Machine(s.Logistics, way);
        (m.Skidder, m.Crew, m.Goal, m.Destination, m.Cargo) = (skidder, skidder ? new SkidderCrew() : null, ForestMachineState.Unloading, pile, 5);
        for (int i = 0; i < 900; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); m.State = ForestMachineState.Driving; }
        truck.Broken = false;
        for (int i = 0; i < 1500 && !truck.TransitArrived; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); m.State = ForestMachineState.Driving; }
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2} {truck.TrafficReason}, machine {m.PathPosition:F2}");
    }

    // Halfway round a standing machine it would wait for its bay on the wrong side of the road, where the truck in that bay has to get out.
    [Fact]
    public void ASkidderDoesNotPullOutWhileItsBayIsTaken()
    {
        var s = Build();
        int[] way = Road[9..21].Reverse().ToArray();
        int pile = PileBeside(s.Logistics, way[^1]);
        var parked = Machine(s.Logistics, way[..7]);
        for (int i = 0; i < 1500 && !parked.Arrived; i++) s.Logistics.Update(4d / 30);
        parked.State = ForestMachineState.Parked;
        var truck = s.Fleet.SpawnTransit(way.Reverse().ToArray()[..^2]);
        s.Logistics.Trucks.Add(new FleetTruck { Id = 1, Phase = TruckPhase.ToHome, Vehicle = truck });
        truck.Broken = true;   // it stands in the bay until the skidder has come up
        var m = Machine(s.Logistics, way);
        (m.Skidder, m.Crew, m.Goal, m.Destination, m.Cargo) = (true, new SkidderCrew(), ForestMachineState.Unloading, pile, 5);
        for (int i = 0; i < 900; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); m.State = ForestMachineState.Driving; }
        truck.Broken = false;
        for (int i = 0; i < 2500 && !truck.TransitArrived; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); m.State = ForestMachineState.Driving; }
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2} {truck.TrafficReason}, skidder {m.PathPosition:F2} {m.Passing}");
    }

    // It pulled out while the bay was free; then a truck reached the bay from the other end. Both used to wait for each other for good.
    [Fact]
    public void ASkidderThatStopsForItsBayHalfwayRoundAMachineLetsTheTruckIn()
    {
        var s = Build();
        int[] way = Road[9..21].Reverse().ToArray();
        int pile = PileBeside(s.Logistics, way[^1]);
        var parked = Machine(s.Logistics, way[..9]);
        for (int i = 0; i < 1500 && !parked.Arrived; i++) s.Logistics.Update(4d / 30);
        parked.State = ForestMachineState.Parked;
        var m = Machine(s.Logistics, way);
        (m.Skidder, m.Crew, m.Goal, m.Destination, m.Cargo) = (true, new SkidderCrew(), ForestMachineState.Unloading, pile, 5);
        for (int i = 0; i < 1500 && !(m.Passing != null && m.PathPosition > 7); i++) s.Logistics.Update(4d / 30);
        Assert.NotNull(m.Passing);
        var truck = s.Fleet.SpawnTransit(Road[1..10]);
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 6.9);
        s.Logistics.Trucks.Add(new FleetTruck { Id = 1, Phase = TruckPhase.ToWork, Vehicle = truck, Source = s.Logistics.StackAt(pile) });
        s.Logistics.StackAt(pile).Add(10, 300);
        for (int i = 0; i < 1500 && !truck.TransitArrived; i++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); m.State = ForestMachineState.Driving; }
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2} {truck.TrafficReason} {truck.TrafficWait:F0}, skidder {m.PathPosition:F2} {m.Passing} waits {m.AwaitsBay}");
    }

    // On a short trail the skidder has its bay from the first tile on: a truck that comes later waits for it, never both for each other.
    [Fact]
    public void ASkidderOnItsWayToTheBayKeepsItFromALaterTruck()
    {
        var s = Build();
        int pile = PileBeside(s.Logistics, Road[9]);
        var m = Machine(s.Logistics, Road[6..10]);
        (m.Skidder, m.Crew, m.Goal, m.Destination, m.Cargo) = (true, new SkidderCrew(), ForestMachineState.Unloading, pile, 5);
        for (int i = 0; i < 300 && m.PathPosition < .3; i++) s.Logistics.Update(4d / 30);
        var truck = s.Fleet.SpawnTransit(Road[9..14].Reverse().ToArray());
        truck.TransportState = VehicleTransportState.Hauling;
        s.Logistics.Trucks.Add(new FleetTruck { Id = 1, Phase = TruckPhase.Working, Vehicle = truck, Source = s.Logistics.StackAt(pile) });
        for (int i = 0; i < 2400 && m.PathPosition < 3; i++) {
            if (m.PathPosition < 1.9) m.WorkTime = 0;
            s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30);
        }
        Assert.True(m.PathPosition >= 3, $"skidder {m.PathPosition:F2}, truck {truck.RoutePosition:F2} {truck.TrafficReason} {truck.TrafficWait:F0}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void MachinesInOppositeDirectionsTakeTurnsAroundABreakdown(int arrival)
    {
        var s = Build(RoadPaving.Asphalt);
        var broken = Breakdown(s.Fleet, Road);
        var m = Machine(s.Logistics, Road);
        for (int i = 0; i < 400 && m.PathPosition < arrival; i++) s.Logistics.Update(4d / 30);
        var opposite = Machine(s.Logistics, Road[..16].Reverse().ToArray(), ForestMachineKind.Harvester);
        double closest = 99;
        for (int i = 0; i < 1200 && (!m.Arrived || !opposite.Arrived); i++) {
            s.Logistics.Update(4d / 30);
            s.Fleet.Update(1d / 30);
            foreach (var unit in m.Kinematics.Units)
                closest = Math.Min(closest, (unit.Axle - opposite.Kinematics.Units[0].Axle).Length);
        }
        Assert.True(m.Arrived && opposite.Arrived, $"positions {m.PathPosition:F2} / {opposite.PathPosition:F2}");
        Assert.True(closest >= 3.2, $"opposing machines {closest:F2} m");
    }

    private static (ForestryLogistics Logistics, VehicleSystem Fleet, TerrainMap Map) NoPassingRoad(bool rail)
    {
        var s = Build(rail ? RoadPaving.Asphalt : RoadPaving.Dirt);
        if (rail) s.Map.BuildRailBed([Road[9] - 1, Road[9], Road[9] + 1]);
        else s.Fleet.IsNarrow = _ => true;
        return s;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ServiceCarsUseTheSameNoPassingZoneAsTheTimberFleet(bool rail)
    {
        var s = NoPassingRoad(rail);
        var broken = Breakdown(s.Fleet, Road);
        ServiceCar car = rail ? new FireTruck() : new Forester();
        car.Tile = Road[0];
        car.Follow(Road);
        for (int i = 0; i < 400; i++) {
            s.Logistics.DriveCar(car, 1.2, 1d / 30, (_, _) => true);
            Assert.Equal(0, car.Aside);
        }
        Assert.InRange(car.Motion.Position, 5, 7);
        Assert.Equal(0, car.Motion.Speed, 3);
        broken.Broken = false;
        for (int i = 0; i < 900 && !car.AtEnd; i++) {
            s.Fleet.Update(1d / 30);
            s.Logistics.DriveCar(car, 1.2, 1d / 30, (_, _) => true);
        }
        Assert.True(car.AtEnd);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MachineWaitsOnANarrowRoadOrNearARailCrossing(bool rail)
    {
        var s = NoPassingRoad(rail);
        var broken = Breakdown(s.Fleet, Road);
        var m = Machine(s.Logistics, Road);
        for (int i = 0; i < 500; i++) {
            s.Logistics.Update(4d / 30);
            s.Fleet.Update(1d / 30);
        }
        Assert.InRange(m.PathPosition, 5, 7);
        Assert.Equal(0, m.SteeringDriver.AppliedSpeed);
        broken.Broken = false;
        Assert.True(Drive(s, broken, m) * s.Logistics.TileMetres >= 3.2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TruckWaitsOnANarrowRoadOrNearARailCrossing(bool rail)
    {
        var s = NoPassingRoad(rail);
        var idle = Machine(s.Logistics, Road[..8]);
        for (int i = 0; i < 1500 && !idle.Arrived; i++) s.Logistics.Update(4d / 30);
        var truck = s.Fleet.SpawnTransit(Road);
        for (int i = 0; i < 500; i++) {
            s.Fleet.Update(1d / 30);
            Assert.True(Gap(truck, idle) * s.Logistics.TileMetres >= 3.2);
        }
        Assert.InRange(truck.RoutePosition, 4, 6.5);
        Assert.Equal(0, truck.CurrentSpeed);
        s.Logistics.Machines.Remove(idle);
        for (int i = 0; i < 500 && !truck.TransitArrived; i++) s.Fleet.Update(1d / 30);
        Assert.True(truck.TransitArrived);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    public void BothMachinesBrakeBeforeEnteringTheArcAndAccelerateOnExit(bool processor, bool left, bool loaded)
    {
        var s = Build(RoadPaving.Asphalt);
        var road = Road[..11].Concat(left ? Cross[7..] : Cross[..6].Reverse()).ToArray();
        var m = Machine(s.Logistics, road, processor ? ForestMachineKind.Harvester : ForestMachineKind.Forwarder);
        if (loaded) m.Cargo = m.Capacity;
        double SpeedAt(double position) {
            for (int i = 0; i < 2000 && m.PathPosition < position; i++) s.Logistics.Update(1d / 30);
            Assert.True(m.PathPosition >= position);
            return m.SteeringDriver.AppliedSpeed;
        }
        double straight = SpeedAt(6), entry = SpeedAt(9.5), apex = SpeedAt(10), exit = SpeedAt(13);
        double limit = loaded ? 3.8 : 5;
        Assert.True(entry <= limit && entry < straight && apex <= limit && exit > apex,
            $"straight {straight:F2}, entry {entry:F2}, apex {apex:F2}, exit {exit:F2} m/s");
    }

    [Fact]
    public void AMachineGoesRoundABrokenTruckAndATruckRoundAnIdleMachine()
    {
        var s = Build();
        var broken = Breakdown(s.Fleet, Road);
        var machine = Machine(s.Logistics, Road);
        double closest = 9;
        for (int i = 0; i < 1500 && !machine.Arrived; i++) {
            s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30);
            closest = Math.Min(closest, Gap(broken, machine));
        }
        Assert.True(machine.Arrived);
        Assert.InRange(closest * s.Logistics.TileMetres, 3.2, 4);

        s = Build();
        var idle = Machine(s.Logistics, Road[..8]);
        for (int i = 0; i < 1500 && !idle.Arrived; i++) s.Logistics.Update(4d / 30);
        Assert.InRange(Drive(s, s.Fleet.SpawnTransit(Road), idle) * s.Logistics.TileMetres, 3.2, 4);
    }

    [Fact]
    public void AMachineTurningOffTheRoadGoesRoundATruckStandingAtTheTurn()
    {
        var s = Build();
        var standing = s.Fleet.SpawnTransit(Road);
        for (int i = 0; i < 400 && standing.RoutePosition < 10.6; i++) s.Fleet.Update(1d / 30);
        standing.Broken = true;
        var machine = Machine(s.Logistics, Road[..11].Concat(Cross[7..16]).ToArray());
        double closest = 9;
        for (int i = 0; i < 1500 && !machine.Arrived; i++) {
            s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30);
            closest = Math.Min(closest, Gap(standing, machine));
        }
        Assert.True(machine.Arrived);
        Assert.True(closest * s.Logistics.TileMetres >= 3.15, $"closest {closest * s.Logistics.TileMetres:F2} m");
    }

    [Fact]
    public void ABetterRoadIsDrivenFaster()
    {
        double[] Ticks(Func<(ForestryLogistics, VehicleSystem, TerrainMap), Func<bool>> start) =>
            new[] { RoadPaving.Asphalt, RoadPaving.Macadam, RoadPaving.Dirt }.Select(paving => {
                var s = Build(paving);
                s.Fleet.RoadState = tile => (paving switch { RoadPaving.Asphalt => RoadSurface.Asphalt, RoadPaving.Macadam => RoadSurface.Gravel, _ => RoadSurface.Dirt }, 1);
                var arrived = start(s);
                int ticks = 0;
                for (; ticks < 3000 && !arrived(); ticks++) { s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30); }
                return (double)ticks;
            }).ToArray();
        var truck = Ticks(s => { var v = s.Item2.SpawnTransit(Road); return () => v.TransitArrived; });
        var machine = Ticks(s => { var m = Machine(s.Item1, Road); return () => m.Arrived; });
        Assert.True(truck[0] < truck[1] && truck[1] < truck[2] * .9 && truck[2] < 3000, string.Join(" ", truck));
        // The extraction (dirt) road is the forest machine's own ground: as quick to it as macadam, only asphalt is quicker.
        Assert.True(machine[0] < machine[1] && machine[1] == machine[2] && machine[2] < 3000, string.Join(" ", machine));
        Assert.True(Vehicle.Shake(RoadSurface.Asphalt, 0) < Vehicle.Shake(RoadSurface.Gravel, 0) &&
            Vehicle.Shake(RoadSurface.Gravel, 0) < Vehicle.Shake(RoadSurface.Gravel, .8f));
    }

    [Fact]
    public void TheDrawnTrailerFollowsTheRoadRoundABend()
    {
        var s = Build();
        foreach (var route in new[] { Road[..11].Concat(Cross[7..]).ToArray(), Road[..11].Concat(Cross[..6].Reverse()).ToArray() }) {
            var v = s.Fleet.SpawnTransit(route);
            double off = 0;
            var model = TruckGeometry.Standard;
            var boxes = new RigBox[5];
            for (int tick = 0; tick < 2400 && v.RoutePosition < 13; tick++) {
                v.Update(.1);
                if (v.RoutePosition < 8) continue;
                Assert.Equal(2, v.RoadBoxes(boxes));
                var axle = boxes[1].Centre + boxes[1].Forward *
                    ((model.TrailerAxle - (model.Trailer.Min.X + model.Trailer.Max.X) / 2) * model.RoadScale);
                double nearest = Enumerable.Range(0, 121).Min(i => (v.RoadRoute.Sample(7 + .05 * i).Xy - axle.Xy).Length);
                off = Math.Max(off, nearest + boxes[1].Half.Y);
            }
            Assert.True(v.RoutePosition >= 13, v.SteeringBlockedReason);
            Assert.InRange(off, .1, Terrain.CrownWidth(RoadPaving.Macadam) / 2);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedTurnKeepsTheTrailerBogieOnTheNarrowRoad(bool left)
    {
        var scene = Build(RoadPaving.Asphalt);
        scene.Map.BuildRoadTilePath(Cross[0], Cross[^1], RoadPaving.Dirt);
        var path = Road[7..11].Concat(left ? Cross[7..11] : Cross[2..6].Reverse()).ToArray();
        var v = scene.Fleet.SpawnTransit(path);
        var model = TruckGeometry.Standard;
        scene.Fleet.TruckModel = model;
        Span<RigBox> boxes = stackalloc RigBox[5];
        int samples = 0;
        for (int i = 0; i < 1200 && !v.TransitArrived; i++) {
            scene.Fleet.Update(1d / 30);
            if (v.RoutePosition is < 2.5 or > 4.7) continue;
            Assert.Equal(2, v.RoadBoxes(boxes));
            var axle = boxes[1].Centre + boxes[1].Forward *
                ((model.TrailerAxle - (model.Trailer.Min.X + model.Trailer.Max.X) / 2) * model.RoadScale);
            float offset = float.MaxValue;
            for (int j = 0; j <= 160; j++)
                offset = Math.Min(offset, (v.RoadRoute.Sample(1 + .025*j).Xy - axle.Xy).Length);
            Assert.InRange(offset + boxes[1].Half.Y, 0, Terrain.CrownWidth(RoadPaving.Dirt) / 2);
            samples++;
        }
        Assert.True(samples > 4 && v.TransitArrived);
    }
}
