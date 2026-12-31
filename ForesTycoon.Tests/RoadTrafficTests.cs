namespace ForesTycoon.Tests;

public sealed class RoadTrafficTests
{
    private static int[] East => Enumerable.Range(1, 13).Select(x => x * 16 + 7).ToArray();
    private static int[] North => Enumerable.Range(1, 13).Select(y => 7 * 16 + y).ToArray();
    private static VehicleSystem Fleet()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        map.BuildRoadTilePath(East[0], East[^1]);
        map.BuildRoadTilePath(North[0], North[^1]);
        return new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) { Spec = GameTuning.Default.Truck,
            IsJunction = tile => map.GetNetworkNeighbours(tile, stackalloc int[4]) > 2 };
    }

    [Fact]
    public void BodiesOnDifferentLevelsOnlyCollideWithinTheirHeight()
    {
        static RigBox[] Bodies(float height)
        {
            var fleet = new VehicleSystem(null, _ => new VehicleRoadRoute(
                [new(0, 0, height), new(5, 0, height)], [default, default])) { Spec = GameTuning.Default.Truck };
            var truck = fleet.SpawnTransit([1, 2]);
            fleet.Update(1d / 30);
            var boxes = new RigBox[5];
            return boxes[..truck.RoadBoxes(boxes)];
        }
        var ground = Bodies(0);
        Assert.True(RigBox.Touch(ground, Bodies(.5f)));
        Assert.False(RigBox.Touch(ground, Bodies(8)));
    }

    [Theory]
    [InlineData(.34f, true)]
    [InlineData(1f, false)]
    public void OnlyAProtrudingTrailerBlocksTheCrossStreet(float distance, bool blocks)
    {
        var fleet = Fleet();
        fleet.TimeScale = 16;
        var stopped = fleet.SpawnTransit(North[7..]);
        // Place the road origin either 5.3 m or a full 15.625 m beyond the junction.
        var route = stopped.RoadRoute;
        var centres = Enumerable.Range(0, route.Last + 1).Select(i => route.Sample(i - 1 + distance)).ToArray();
        stopped.ReplaceRoute(stopped.Route, new VehicleRoadRoute(centres, new OpenTK.Mathematics.Vector2[centres.Length]), 0);
        fleet.Update(1d / 30);
        stopped.Broken = true;
        var crossing = fleet.SpawnTransit(East);
        Assert.Empty(stopped.Route.Intersect(crossing.Route));
        for (int tick = 0; tick < 100; tick++) {
            fleet.Update(1d / 30);
            Assert.False(DrawnRig.Touch(crossing, stopped), $"hit trailer at {crossing.RoutePosition}");
        }
        if (!blocks) {
            Assert.True(crossing.TransitArrived);
            return;
        }
        Assert.Equal(stopped.Id, crossing.BlockingVehicle);
        stopped.Broken = false;
        for (int tick = 0; tick < 150 && !crossing.TransitArrived; tick++) {
            fleet.Update(1d / 30);
            Assert.False(DrawnRig.Touch(crossing, stopped));
        }
        Assert.True(crossing.TransitArrived);
    }

    [Fact]
    public void AReturningTruckInsideTheLastJunctionCannotTakeOverAnActiveLoadingBay()
    {
        var fleet = Fleet();
        int[] path = East[3..];
        var loading = fleet.SpawnLogistics(path, [77], path[^1]);
        loading.BeginLoading(12);
        var incoming = fleet.SpawnLogistics(path, [77], path[^1]);
        incoming.TransportState = VehicleTransportState.Returning;
        // The last junction is three tiles from the bay. A change of approach can
        // put the returning truck past the stop line without freeing the bay.
        incoming.ReplaceRoute(path, incoming.RoadRoute, 2 * (path.Length - 1) - 3.5);
        fleet.Update(1d / 30);
        Assert.False(loading.DockQueued);
        Assert.True(incoming.TrafficLimit <= 2 * (path.Length - 1) - VehicleSystem.BayLine);
    }

    [Theory]
    [InlineData(true, 4, 4.26)]
    [InlineData(false, 4.8, 5)]
    public void ATurningTruckWaitsForItsExitBeforeItsCabSwingsOutWhenACarIsComing(bool car, double from, double to)
    {
        var fleet = Fleet();
        int[] path = [.. North[..7], .. East[7..]];
        var visitor = new Forester { Id = 1, Tile = East[0] };
        visitor.Follow(East);
        if (car) fleet.CarsOnRoad = () => [(visitor, 1)];
        var queue = fleet.SpawnTransit(path);
        queue.ReplaceRoute(path, queue.RoadRoute, 7.5);
        queue.RouteBlocked = true;
        var truck = fleet.SpawnTransit(path);
        for (int i = 0; i < 900; i++) { fleet.PrepareSharedRoad(); fleet.Update(1d / 30); }
        // The corner is the seventh tile; cars turning into this road need the room up to 1.75 tiles.
        Assert.InRange(truck.RoutePosition, from, to);
    }

    [Fact]
    public void AReturningTruckCannotTakeTheBayFromTheOneStillPullingOut()
    {
        var fleet = Fleet();
        int[] path = [.. East[6..9].Reverse(), .. North[..6].Reverse()];
        var returning = fleet.SpawnLogistics(path, [120], path[^1]);
        returning.TransportState = VehicleTransportState.Returning;
        returning.ReplaceRoute(path, returning.RoadRoute, 2 * (path.Length - 1) - 3.2);
        var leaving = fleet.SpawnLogistics(path, [120], path[^1]);
        leaving.Load(10);
        leaving.TransportState = VehicleTransportState.Hauling;
        leaving.ReplaceRoute(path, leaving.RoadRoute, 1.4);
        fleet.Update(1d / 30);
        Assert.False(leaving.DockQueued, leaving.TrafficReason);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(7.5, false)]
    public void TheBayStaysClosedOnlyUntilTheLastTruckHasPassedTheBendBehindIt(double position, bool closed)
    {
        var fleet = Fleet();
        // The bend is four tiles from the bay and five from the mill.
        int[] path = [.. North[2..7], .. East[7..12]];
        var ahead = fleet.SpawnLogistics(path, [88], path[^1]);
        ahead.Load(10);
        ahead.TransportState = VehicleTransportState.Hauling;
        ahead.ReplaceRoute(path, ahead.RoadRoute, position);
        var next = fleet.SpawnLogistics(path, [88], path[^1]);
        fleet.Update(1d / 30);
        Assert.Equal(closed, next.DockQueued);
    }

    [Theory]
    [InlineData(true, 4.05)]
    [InlineData(false, 4.05)]
    [InlineData(true, .275)]
    [InlineData(false, .275)]
    public void TwoReturningTrucksInsideTheSameApproachUseTheBayInRoadOrder(bool rearCreatedFirst, double distanceToBay)
    {
        var fleet = Fleet();
        int[] path = East[3..];
        var first = fleet.SpawnLogistics(path, [77], path[^1]);
        var second = fleet.SpawnLogistics(path, [77], path[^1]);
        var (lead, rear) = rearCreatedFirst ? (second, first) : (first, second);
        // A newly planned turn extends the protected approach around both rigs.
        int[] turn = [.. North[..7], .. East[7..]];
        fleet.SpawnLogistics(turn, [88], turn[^1]);
        lead.TransportState = rear.TransportState = VehicleTransportState.Returning;
        double end = 2 * (path.Length - 1);
        rear.ReplaceRoute(path, rear.RoadRoute, end - 5.4);
        lead.ReplaceRoute(path, lead.RoadRoute, end - distanceToBay);
        fleet.Update(1d / 30);
        Assert.True(lead.TrafficLimit >= end, lead.TrafficReason);
        Assert.True(rear.TrafficLimit <= end - VehicleSystem.BayLine);
    }

    [Fact]
    public void ATruckHeldInItsBayStaysInViewUntilAnotherOneTakesItsPlace()
    {
        var fleet = Fleet();
        var held = fleet.SpawnLogistics(East, [120], East[^1]);
        held.Load(10); held.TransportState = VehicleTransportState.Hauling;
        (held.DockQueued, held.TrafficReason) = (true, "Szabad útra vár"); held.PublishTraffic();
        Assert.False(fleet.Hidden(held));
        var loading = fleet.SpawnLogistics(East, [120], East[^1]);
        Assert.True(fleet.Hidden(held));
        Assert.False(fleet.Hidden(loading));
        fleet.Remove(loading);
        Assert.False(fleet.Hidden(held));
    }

    [Fact]
    public void DeparturesSharingAGateWaitInTheYardUntilTheFirstTrailerClears()
    {
        var fleet = Fleet();
        var home = new Depot();
        var a = new FleetTruck { Id = 1, Home = home, Phase = TruckPhase.ToWork, Vehicle = fleet.SpawnTransit(East) };
        var b = new FleetTruck { Id = 2, Home = home, Phase = TruckPhase.ToWork, Vehicle = fleet.SpawnTransit(East[..4]) };
        fleet.TimeScale = 8;
        fleet.Update(1d / 30);
        Assert.True(a.Vehicle.RoutePosition > 0);
        Assert.True(b.Vehicle.DockQueued);
        Assert.Equal(0, b.Vehicle.RoutePosition);
        for (int i = 0; i < 900 && !b.Vehicle.TransitArrived; i++) {
            if (a.Vehicle.RoutePosition < VehicleSystem.BayLine) Assert.Equal(0, b.Vehicle.RoutePosition);
            fleet.Update(1d / 30);
        }
        Assert.True(b.Vehicle.TransitArrived);
    }

    [Fact]
    public void ShortApproachStaysFreeUntilTheLoadedTruckHasPassedTheNearBay()
    {
        var fleet = Fleet();
        var home = new Depot();
        int[] exit = East[3..7].Reverse().ToArray();
        var a = new FleetTruck { Home = home, Phase = TruckPhase.ToWork, Vehicle = fleet.SpawnTransit(exit) };
        var b = new FleetTruck { Home = home, Phase = TruckPhase.ToWork, Vehicle = fleet.SpawnTransit(exit[..2]) };
        fleet.TimeScale = 8;
        for (int i = 0; i < 300 && !a.Vehicle.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(a.Vehicle.TransitArrived);
        Assert.Equal(0, b.Vehicle.RoutePosition);

        fleet.Remove(a.Vehicle);
        a.Phase = TruckPhase.Working;
        a.Vehicle = fleet.SpawnLogistics(East[3..], [77], East[^1]);
        a.Vehicle.Load(4);
        a.Vehicle.TransportState = VehicleTransportState.Hauling;
        for (int i = 0; i < 300 && !b.Vehicle.TransitArrived; i++) {
            if (a.Vehicle.RoutePosition < 3 + VehicleSystem.BayLine) Assert.Equal(0, b.Vehicle.RoutePosition);
            fleet.Update(1d / 30);
        }
        Assert.True(b.Vehicle.TransitArrived);
    }

    [Fact]
    public void LoadingTrailerOverhangingAnAdjacentCrossingKeepsTheTrainOut()
    {
        var fleet = Fleet();
        var truck = fleet.SpawnLogistics(East[7..], [77], East[^1]);
        truck.Load(4);
        truck.TransportState = VehicleTransportState.Loading;
        Assert.True(fleet.Occupies(East[6]));
        truck.TransportState = VehicleTransportState.Hauling;
        truck.ReplaceRoute(truck.Route, truck.RoadRoute, 1.1);
        Assert.False(fleet.Occupies(East[6]));
    }

    [Fact]
    public void ATrainWaitsForTheTrailerEvenWhenTheReferenceAxleIsOneTilePast()
    {
        var fleet = Fleet();
        var truck = fleet.SpawnTransit(East);
        truck.ReplaceRoute(East, truck.RoadRoute, 7.25);
        Assert.True(fleet.Occupies(East[6]));
        truck.ReplaceRoute(East, truck.RoadRoute, 8.1);
        Assert.False(fleet.Occupies(East[6]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NarrowRoadProtectsTheEntireRigAndClearsBothDirections(bool shortGap)
    {
        var fleet = Fleet();
        int[] path = East;
        fleet.RoadState = tile => (Array.IndexOf(path, tile) is >= 3 and <= 9 && (!shortGap || tile != path[6])
            ? RoadSurface.Dirt : RoadSurface.Gravel, 1);
        var a = fleet.SpawnTransit(path);
        var b = fleet.SpawnTransit(path.Reverse().ToArray());
        bool yielded = false;
        fleet.TimeScale = 8;
        for (int i = 0; i < 900 && !(a.TransitArrived && b.TransitArrived); i++) {
            fleet.Update(1d / 30);
            Assert.False(a.RoutePosition is >= 3 and < 10 && b.RoutePosition is >= 3 and < 10);
            if (a.RoutePosition is >= 3 and < 9 && b.RoutePosition < 3 && b.CurrentSpeed == 0) yielded = true;
        }
        Assert.True(yielded && a.TransitArrived && b.TransitArrived);
    }

    [Fact]
    public void ATruckStopsBeforeAClosedLevelCrossingAndGoesOnOnceItOpens()
    {
        var fleet = Fleet();
        bool closed = true;
        fleet.CrossingClosed = tile => closed && tile == East[6];
        var a = fleet.SpawnTransit(East);
        fleet.TimeScale = 8;
        for (int i = 0; i < 300; i++) fleet.Update(1d / 30);
        Assert.Equal(0, a.CurrentSpeed);
        Assert.InRange(a.RoutePosition, 6 - VehicleSystem.StopLine - .1, 6 - VehicleSystem.StopLine + .01);
        Assert.Equal("Zárt sorompó", a.TrafficReason);
        Assert.False(fleet.Occupies(East[6]));
        closed = false;
        bool on = false;
        for (int i = 0; i < 600 && !a.TransitArrived; i++) { fleet.Update(1d / 30); on |= fleet.Occupies(East[6]); }
        Assert.True(on && a.TransitArrived);
    }

    [Fact]
    public void NarrowSectionOneTileFromSpawnHasOnlyOneOwner()
    {
        var fleet = Fleet();
        var path = East[..5];
        fleet.IsNarrow = tile => Array.IndexOf(path, tile) is >= 1 and <= 3;
        var a = fleet.SpawnTransit(path);
        var b = fleet.SpawnTransit(path.Reverse().ToArray());
        fleet.TimeScale = 8;
        for (int i = 0; i < 600 && !(a.TransitArrived && b.TransitArrived); i++) {
            fleet.Update(1d / 30);
            Assert.False(a.RoutePosition is >= 1 and < 4 && b.RoutePosition is >= 1 and < 4);
        }
        Assert.True(a.TransitArrived && b.TransitArrived);
    }

    [Fact]
    public void FullLandingKeepsTheBayFreeForOutgoingWood()
    {
        var fleet = Fleet();
        var path = East[..6];
        var stack = new TimberStack { Tile = path[^1], Capacity = 2 };
        var incoming = fleet.SpawnLogistics(path, [1], stack.Tile);
        _ = new FleetTruck { Target = stack, Vehicle = incoming };
        incoming.Load(2);
        incoming.TransportState = VehicleTransportState.Hauling;
        fleet.DestinationReceiver = (v, amount) => {
            if (v != incoming) return;
            float accepted = Math.Min(amount, stack.FreeSpace);
            stack.Add(accepted, 0);
            v.Load(amount - accepted);
        };
        fleet.TimeScale = 4;
        fleet.Update(.1);
        stack.Add(2, 100);
        for (int i = 0; i < 200; i++) fleet.Update(1d / 30);
        Assert.True(incoming.RoutePosition <= path.Length - 2);
        Assert.True(incoming.TrafficWait >= 5);
        Assert.False(incoming.RoadDelay);
        Assert.Equal(2, incoming.CargoAmount);
        var outbound = fleet.SpawnLogistics(East[5..], [stack.Tile], 2);
        _ = new FleetTruck { Source = stack, Vehicle = outbound };
        fleet.SourceLoader = (v, amount) => v == outbound ? stack.Take(amount).Volume : 0;
        for (int i = 0; i < 500 && incoming.CargoAmount > .0001f; i++) fleet.Update(1d / 30);
        Assert.True(outbound.RoutePosition > 0);
        Assert.Equal(0, incoming.CargoAmount, 3); Assert.Equal(VehicleTransportState.Returning, incoming.TransportState);
        Assert.Equal(2, stack.Volume, 3);
    }

    [Fact]
    public void LargeStackRetainsTheBalanceOfSmallWithdrawals()
    {
        var stack = new TimberStack { Volume = 2052, Value = 205200 };
        double taken = 0;
        for (int i = 0; i < 3000; i++) taken += stack.Take(.2f).Volume;
        Assert.InRange(Math.Abs(2052 - stack.Volume - taken), 0, .01);
    }

    [Fact]
    public void StraightJunctionReleasesShortApproachAfterClearance()
    {
        var fleet = Fleet();
        fleet.SourceLoader = (_, request) => request;
        var path = East[4..12];
        var first = fleet.SpawnLogistics(path, [1], 2);
        var second = fleet.SpawnLogistics(path, [1], 2);
        fleet.TimeScale = 4;
        for (int i = 0; i < 900 && first.RoutePosition < 6; i++) fleet.Update(1d / 30);
        Assert.True(first.RoutePosition >= 6);
        Assert.True(second.CargoAmount > 0);
    }

    [Fact]
    public void OneDockCannotServeTwoTrucksAtOnce()
    {
        var fleet = Fleet();
        fleet.SourceLoader = (_, request) => request;
        var a = fleet.SpawnLogistics(East, [1], 2);
        var b = fleet.SpawnLogistics(East, [3], 4);
        fleet.Update(.2);
        Assert.True(a.CargoAmount > 0);
        Assert.Equal(0, b.CargoAmount);
        for (int i = 0; i < 1800 && b.CargoAmount == 0; i++) fleet.Update(1d / 30);
        Assert.True(a.RoutePosition >= .95 && b.CargoAmount > 0, $"First {a.RoutePosition} {a.TrafficReason}, second {b.CargoAmount} {b.TrafficReason}");
    }

    [Theory]
    [InlineData(7)]
    [InlineData(11)]
    public void NoPassingAtALoadingBayOrItsEntrance(int dock)
    {
        var fleet = Fleet();
        fleet.IsJunction = _ => false;
        var obstacle = fleet.SpawnTransit(East);
        obstacle.ReplaceRoute(obstacle.Route, obstacle.RoadRoute, 6);
        obstacle.Broken = true;
        var loading = fleet.SpawnLogistics(East[dock..], [1], 2);
        var driver = fleet.SpawnTransit(East);
        for (int i = 0; i < 600; i++) {
            fleet.Update(1d / 30);
            Assert.Null(driver.Passing);
        }
        Assert.True(driver.RoutePosition < 5);
        fleet.Remove(loading);
        for (int i = 0; i < 1500 && !driver.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(driver.TransitArrived);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PassingABreakdownRequiresClearStraightAndSafeReentry(bool oncoming)
    {
        var fleet = Fleet();
        fleet.IsJunction = _ => false;
        var stalled = fleet.SpawnTransit(East);
        for (int i = 0; i < 900 && stalled.RoutePosition < 6; i++) fleet.Update(1d / 30);
        stalled.Broken = true;
        var driver = fleet.SpawnTransit(East);
        if (oncoming) {
            var other = fleet.SpawnTransit(East.Reverse().ToArray());
            for (int i = 0; i < 900 && other.RoutePosition < 3; i++) fleet.Update(1d / 30);
            other.Broken = true;
            for (int i = 0; i < 450; i++) fleet.Update(1d / 30);
            Assert.True(driver.RoutePosition < stalled.RoutePosition - 1);
            fleet.Remove(other);
        }
        double closest = double.PositiveInfinity;
        for (int i = 0; i < 2400 && !driver.TransitArrived; i++) {
            fleet.Update(1d / 30);
            Assert.Null(driver.SteeringBlockedReason);
            closest = Math.Min(closest, (driver.Kinematics.Units[0].Axle - stalled.Kinematics.Units[0].Axle).Length);
        }
        Assert.True(driver.TransitArrived, $"{driver.RoutePosition} {driver.TrafficReason}");
        Assert.True(closest > 3.4, $"Axle separation {closest} m");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinishReentryBeforeTheJunctionQueue(bool reverse)
    {
        var fleet = Fleet();
        var route = reverse ? East.Reverse().ToArray() : East;
        fleet.IsJunction = tile => tile == route[11];
        var stalled = fleet.SpawnTransit(route);
        for (int i = 0; i < 900 && stalled.RoutePosition < 6; i++) fleet.Update(1d / 30);
        stalled.Broken = true;
        var driver = fleet.SpawnTransit(route);
        for (int i = 0; i < 1500; i++) {
            fleet.Update(1d / 30);
            Assert.Null(driver.Passing);
        }
        stalled.Broken = false;
        for (int i = 0; i < 1800 && !driver.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(driver.TransitArrived);
    }

    [Fact]
    public void WaitingAndMidPassSnapshotsResumeTheSameManoeuvre()
    {
        var fleet = Fleet();
        fleet.IsJunction = _ => false;
        var stalled = fleet.SpawnTransit(East);
        for (int i = 0; i < 900 && stalled.RoutePosition < 6; i++) fleet.Update(1d / 30);
        stalled.Broken = true;
        var truck = fleet.SpawnTransit(East);
        for (int i = 0; i < 900 && truck.TrafficWait < 2; i++) fleet.Update(1d / 30);
        Assert.True(truck.TrafficWait >= 2);
        var copy = Fleet();
        copy.IsJunction = _ => false;
        copy.Restore(fleet.Capture(), 256);
        Assert.Equal(truck.TrafficWait, copy.Find(truck.Id).TrafficWait);
        bool restored = false;
        for (int i = 0; i < 1500 && !truck.TransitArrived; i++) {
            if (!restored && truck.Passing != null && truck.RoutePosition > 5) {
                copy.Restore(fleet.Capture(), 256);
                restored = true;
            }
            fleet.Update(1d / 30);
            copy.Update(1d / 30);
            var other = copy.Find(truck.Id);
            Assert.Equal(truck.Passing, other.Passing);
            Assert.Equal(truck.RoutePosition, other.RoutePosition, 8);
            Assert.Equal(truck.TrafficWait, other.TrafficWait);
        }
        Assert.True(restored && truck.TransitArrived);
    }

    // From the cab reaching the near edge to the end of the trailer clearing the far edge.
    private static bool InJunction(Vehicle truck) => truck.RoutePosition - 6 is > -1 and < 1.94;

    [Fact]
    public void CrossingTrafficClearsTheJunctionBeforeTheOtherTruckEnters()
    {
        var fleet = Fleet();
        var a = fleet.SpawnTransit(East);
        var b = fleet.SpawnTransit(North);
        bool simultaneous = false;
        for (int i = 0; i < 1800 && !b.TransitArrived; i++) {
            fleet.Update(1d / 30);
            simultaneous |= a.CurrentSpeed > 0 && b.CurrentSpeed > 0;
            Assert.False(InJunction(a) && InJunction(b),
                $"Crossing occupied twice at {a.RoutePosition:F2} and {b.RoutePosition:F2}");
        }
        Assert.True(simultaneous && a.TransitArrived && b.TransitArrived);
    }

    [Fact]
    public void OpposingTrucksUseSeparateWheelPaths()
    {
        var fleet = Fleet();
        var a = fleet.SpawnTransit(East);
        var b = fleet.SpawnTransit(East.Reverse().ToArray());
        double closest = double.PositiveInfinity;
        for (int i = 0; i < 1500 && !a.TransitArrived; i++) {
            fleet.Update(1d / 30);
            closest = Math.Min(closest, (a.Kinematics.Units[0].Axle - b.Kinematics.Units[0].Axle).Length);
        }
        Assert.True(a.TransitArrived && b.TransitArrived);
        Assert.InRange(closest, 3.5, 3.8);
    }

    [Theory]
    [InlineData(7, false)] // The broken truck's trailer is still across the junction.
    [InlineData(8, true)]  // The trailer has cleared it, but there is no space to queue behind it.
    public void QueueAtBlockedExitLeavesCrossStreetOpenAndResumes(int stop, bool clear)
    {
        var fleet = Fleet();
        var first = fleet.SpawnTransit(East);
        var next = fleet.SpawnTransit(East);
        for (int i = 0; i < 1200 && first.RoutePosition < stop; i++) {
            fleet.Update(1d / 30);
            if (next.RoutePosition > .01) Assert.True(first.RoutePosition - next.RoutePosition >= 1);
        }
        Assert.InRange(first.RoutePosition, stop, stop + .1);
        first.Broken = true;
        var crossing = fleet.SpawnTransit(North);
        for (int i = 0; i < 1500 && !crossing.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.Equal(clear, crossing.TransitArrived);
        if (!clear) Assert.InRange(crossing.RoutePosition, 4, 5);
        Assert.InRange(next.RoutePosition, 4, 5.1);
        first.Broken = false;
        for (int i = 0; i < 1500 && !(next.TransitArrived && crossing.TransitArrived); i++) fleet.Update(1d / 30);
        Assert.True(first.TransitArrived && next.TransitArrived && crossing.TransitArrived);
    }

    [Fact]
    public void TrucksStartingOneTileBeforeTheJunctionStillYield()
    {
        var fleet = Fleet();
        var a = fleet.SpawnTransit(East[5..]);
        var b = fleet.SpawnTransit(North[5..]);
        for (int i = 0; i < 1500 && !(a.TransitArrived && b.TransitArrived); i++) {
            fleet.Update(1d / 30);
            Assert.False(Math.Abs(a.RoutePosition - 1) < .8 && Math.Abs(b.RoutePosition - 1) < .8);
        }
        Assert.True(a.TransitArrived && b.TransitArrived);
    }

    [Fact]
    public void TwoSimultaneousLoadsCannotBothDepartInOneAcceleratedTick()
    {
        var fleet = Fleet();
        fleet.TimeScale = 20;
        fleet.BehaviorDepart = _ => true;
        var a = fleet.SpawnLogistics(East, [1], 2);
        var b = fleet.SpawnLogistics(East, [1], 2);
        a.Load(10);
        b.Load(10);
        for (int i = 0; i < 100 && b.RoutePosition < .1; i++) {
            fleet.Update(1d / 30);
            if (b.RoutePosition > 0) Assert.True(a.RoutePosition - b.RoutePosition >= 1);
        }
        Assert.True(b.RoutePosition >= .1);
    }

    [Theory]
    [InlineData(6, 0, 75)]
    [InlineData(6, 0, 45)]
    [InlineData(7.7, 0, 50)]
    [InlineData(7.7, 2, 60)]
    [InlineData(9, 2, 50)]
    [InlineData(7.7, 1, 50)]
    [InlineData(9, 1, 50)]
    public void OncomingTrailersClearTheTurnWithRoomAtBothHitches(double length, int offset, double angle)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        int[] route = East.Take(7).Concat(North.Skip(7).Take(offset > 0 ? offset : 6))
            .Concat(offset > 0 ? East.Skip(7).Select(id => id + offset) : []).ToArray();
        map.BuildRoadTilePath(route[0], route[6], RoadPaving.Asphalt);
        map.BuildRoadTilePath(route[6], route[offset > 0 ? 6 + offset : route.Length - 1], RoadPaving.Dirt);
        if (offset > 0) map.BuildRoadTilePath(route[6 + offset], route[^1], RoadPaving.Asphalt);
        var spec = GameTuning.FromOverrides(new Dictionary<string, double> { ["TruckTrailerLength"] = length, ["TruckTrailerMaxAngle"] = angle }).Truck;
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) { Terrain = map, Spec = spec };
        var a = fleet.SpawnTransit(route);
        var b = fleet.SpawnTransit(route.Reverse().ToArray());
        a.Load(20);
        Span<RigBox> left = stackalloc RigBox[5], right = stackalloc RigBox[5];
        double steer = 0, hitch = 0;
        for (int i = 0; i < 3000 && !(a.TransitArrived && b.TransitArrived); i++) {
            fleet.Update(1d / 30);
            foreach (var v in fleet.Vehicles) {
                Assert.Null(v.SteeringBlockedReason);
                if (v.Kinematics is not { } rig) continue;
                steer = Math.Max(steer, Math.Abs(rig.Steer) / rig.Profile.EquivalentSteerLimit);
                hitch = Math.Max(hitch, Math.Abs(VehicleKinematics.Wrap(rig.Units[0].Yaw - rig.Units[1].Yaw)) / rig.Profile.Trailers[0].MaxAngle);
            }
            if (a.Kinematics == null || b.Kinematics == null || a.TransitArrived || b.TransitArrived) continue;
            Assert.False(RigBox.Touch(left[..a.RoadBoxes(left)], right[..b.RoadBoxes(right)]), $"Contact at {a.RoutePosition:F2} / {b.RoutePosition:F2}");
        }
        Assert.True(a.TransitArrived && b.TransitArrived, $"Stopped at {a.RoutePosition:F2} and {b.RoutePosition:F2}");
        Assert.True(steer < .95 && hitch < .9, $"peak steer {steer:P2}, hitch {hitch:P2}");
    }

    [Fact]
    public void OpposingTrucksClearTheSameBendWithoutTouching()
    {
        var fleet = Fleet();
        int[] route = East.Take(7).Concat(North.Skip(7)).ToArray();
        var a = fleet.SpawnTransit(route);
        var b = fleet.SpawnTransit(route.Reverse().ToArray());
        double closest = double.PositiveInfinity;
        for (int i = 0; i < 2400 && !(a.TransitArrived && b.TransitArrived); i++) {
            fleet.Update(1d / 30);
            closest = Math.Min(closest, (a.Kinematics.Units[0].Axle - b.Kinematics.Units[0].Axle).Length);
        }
        Assert.True(a.TransitArrived && b.TransitArrived);
        Assert.True(closest >= 3.4, $"Closest axle separation {closest} m");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OpposingTrucksCanClearAnOffsetPairOfBends(int offset)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        int[] route = East.Take(7).Concat(North.Skip(7).Take(offset)).Concat(East.Skip(7).Select(id => id + offset)).ToArray();
        map.BuildRoadTilePath(route[0], route[6]);
        map.BuildRoadTilePath(route[6], route[6 + offset]);
        map.BuildRoadTilePath(route[6 + offset], route[^1]);
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) { Spec = GameTuning.Default.Truck };
        var a = fleet.SpawnTransit(route);
        var b = fleet.SpawnTransit(route.Reverse().ToArray());
        for (int i = 0; i < 3000 && !(a.TransitArrived && b.TransitArrived); i++) {
            fleet.Update(1d / 30);
            Assert.Null(a.SteeringBlockedReason);
            Assert.Null(b.SteeringBlockedReason);
        }
        Assert.True(a.TransitArrived && b.TransitArrived, $"Stopped at {a.RoutePosition:F2} and {b.RoutePosition:F2}");
    }

    [Fact]
    public void TwoConvoysPerAxisClearTheJunctionAtMaximumClockSpeed()
    {
        var fleet = Fleet();
        fleet.TimeScale = 20;
        var trucks = new List<Vehicle>();
        for (int i = 0; i < 3; i++)
            foreach (int[] lane in new[] { East, North, East.Reverse().ToArray(), North.Reverse().ToArray() })
                trucks.Add(fleet.SpawnTransit(lane));
        for (int tick = 0; tick < 800 && trucks.Any(t => !t.TransitArrived); tick++) {
            fleet.Update(1d / 30);
            Assert.False(trucks.Where((_, i) => i % 2 == 0).Any(InJunction) && trucks.Where((_, i) => i % 2 == 1).Any(InJunction));
        }
        Assert.All(trucks, t => Assert.True(t.TransitArrived, $"Truck {t.Id} at {t.RoutePosition:F2}"));
    }

    [Fact]
    public void LoadedTurnAndReturnStayWithinPhysicalSteeringLimits()
    {
        var fleet = Fleet();
        int[] route = East.Take(7).Concat(North.Skip(7)).ToArray();
        var truck = fleet.SpawnLogistics(route, [1], 2);
        truck.Load(20);
        truck.TransportState = VehicleTransportState.Hauling;
        bool turned = false;
        for (int i = 0; i < 4500 && truck.RoutePosition < 24; i++) {
            fleet.Update(1d / 30);
            Assert.Null(truck.SteeringBlockedReason);
            if (truck.Kinematics == null) continue;
            var rig = truck.Kinematics;
            Assert.InRange(Math.Abs(rig.Steer), 0, rig.Profile.EquivalentSteerLimit + 1e-6);
            turned |= Math.Abs(rig.Steer) > .1;
        }
        Assert.True(turned);
        Assert.Equal(24, truck.RoutePosition);
        Assert.Equal(0, truck.CargoAmount);
    }
}
