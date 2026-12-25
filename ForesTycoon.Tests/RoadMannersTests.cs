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
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) { Spec = GameTuning.Default.Truck, TimeScale = 4,
            IsJunction = tile => map.GetNetworkNeighbours(tile, stackalloc int[4]) > 2 };
        return (new ForestryLogistics(map, new ForestSystem(map)) { Vehicles = fleet }, fleet, map);
    }

    private static ForestMachine Machine(ForestryLogistics l, int[] path, ForestMachineKind kind = ForestMachineKind.Forwarder)
    {
        var m = new ForestMachine { Id = l.Machines.Count + 1, Kind = kind, Path = path, State = ForestMachineState.Driving, Goal = ForestMachineState.Parked, TuningSource = l };
        l.Machines.Add(m);
        return m;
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
        Assert.InRange(Drive(s, s.Fleet.SpawnTransit(Road), machine), .4, 1);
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

    [Fact]
    public void AMachineGoesRoundABrokenTruckAndATruckRoundAnIdleMachine()
    {
        var s = Build();
        var broken = s.Fleet.SpawnTransit(Road);
        for (int i = 0; i < 200 && broken.RoutePosition < 8; i++) s.Fleet.Update(1d / 30);
        broken.Broken = true;
        var machine = Machine(s.Logistics, Road);
        double closest = 9;
        for (int i = 0; i < 1500 && !machine.Arrived; i++) {
            s.Logistics.Update(4d / 30); s.Fleet.Update(1d / 30);
            closest = Math.Min(closest, Gap(broken, machine));
        }
        Assert.True(machine.Arrived);
        Assert.InRange(closest, .3, 1);

        s = Build();
        var idle = Machine(s.Logistics, Road[..8]);
        for (int i = 0; i < 1500 && !idle.Arrived; i++) s.Logistics.Update(4d / 30);
        Assert.InRange(Drive(s, s.Fleet.SpawnTransit(Road), idle), .3, 1);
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
        Assert.True(closest >= .3, $"closest {closest:F2}");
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
            double tile = v.RoadRoute.TileLength, length = 1.5 * tile, off = 0;
            for (double at = 5; at < route.Length - 2; at += .1) {
                var h = v.RoadRoute.LaneBehind(at, 0); var hitch = new PlanPoint(h.X, h.Y);
                var axle = hitch - PlanPoint.Forward(v.TrailerYaw(at, hitch, length, 0)) * length;
                double nearest = Enumerable.Range(0, 60).Min(i => { var p = v.RoadRoute.LaneBehind(at, i * .05); return (new PlanPoint(p.X, p.Y) - axle).Length; });
                off = Math.Max(off, nearest / tile);
            }
            Assert.True(off < .06, $"trailer axle {off:F2} tiles off the lane");
        }
    }
}
