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
        for (int i = 0; i < 500 && incoming.CargoAmount > 0; i++) fleet.Update(1d / 30);
        Assert.True(outbound.RoutePosition > 0);
        Assert.Equal(0, incoming.CargoAmount);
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
        for (int i = 0; i < 900 && b.CargoAmount == 0; i++) fleet.Update(1d / 30);
        Assert.True(a.RoutePosition >= .95 && b.CargoAmount > 0);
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
        Assert.True(closest > 4, $"Axle separation {closest} m");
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
            Assert.False(Math.Abs(a.RoutePosition - 6) < .85 && Math.Abs(b.RoutePosition - 6) < .85,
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
        Assert.InRange(closest, 6, 8);
    }

    [Fact]
    public void QueueAtBlockedExitLeavesCrossStreetOpenAndResumes()
    {
        var fleet = Fleet();
        var first = fleet.SpawnTransit(East);
        var next = fleet.SpawnTransit(East);
        for (int i = 0; i < 1200 && first.RoutePosition < 7; i++) {
            fleet.Update(1d / 30);
            if (next.RoutePosition > .01) Assert.True(first.RoutePosition - next.RoutePosition >= 1);
        }
        Assert.InRange(first.RoutePosition, 7, 7.1);
        first.Broken = true;
        var crossing = fleet.SpawnTransit(North);
        for (int i = 0; i < 1500 && !crossing.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(crossing.TransitArrived, $"Lead {first.RoutePosition}, queue {next.RoutePosition}, cross {crossing.RoutePosition}");
        Assert.InRange(next.RoutePosition, 4, 5.1);
        first.Broken = false;
        for (int i = 0; i < 1500 && !next.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(first.TransitArrived && next.TransitArrived);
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
        Assert.True(closest >= 6, $"Closest axle separation {closest} m");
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
            bool Inside(Vehicle truck) => Math.Abs(truck.RoutePosition - 6) < .8;
            Assert.False(trucks.Where((_, i) => i % 2 == 0).Any(Inside) && trucks.Where((_, i) => i % 2 == 1).Any(Inside));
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

    [Fact]
    public void TruckStopsBeforeLoweredBarrier()
    {
        var fleet = Fleet();
        int crossing = East[3];
        bool down = true;
        fleet.IsBarrierDown = t => down && t == crossing;
        var truck = fleet.SpawnTransit(East);
        fleet.TimeScale = 8;
        for (int i = 0; i < 300; i++) fleet.Update(1d / 30);
        Assert.Equal("Sorompó", truck.TrafficReason);
        Assert.Equal(0, truck.CurrentSpeed);
        Assert.InRange(truck.RoutePosition, 3 - VehicleSystem.StopLine - .3, 3 - VehicleSystem.StopLine + 1e-6);
        down = false;
        for (int i = 0; i < 900 && !truck.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(truck.TransitArrived);
    }

    [Fact]
    public void TruckInsideStopLineClearsCrossing()
    {
        var fleet = Fleet();
        int crossing = East[3];
        bool down = false;
        fleet.IsBarrierDown = t => down && t == crossing;
        var truck = fleet.SpawnTransit(East);
        fleet.TimeScale = 8;
        for (int i = 0; i < 900 && truck.RoutePosition <= 3 - VehicleSystem.StopLine + .05; i++) fleet.Update(1d / 30);
        down = true;
        for (int i = 0; i < 900 && !truck.TransitArrived; i++) fleet.Update(1d / 30);
        Assert.True(truck.TransitArrived);
    }
}
