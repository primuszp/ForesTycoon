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
