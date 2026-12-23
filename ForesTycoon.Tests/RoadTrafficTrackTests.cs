namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class RoadTrafficTrackTests
{
    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(3)]
    [InlineData(12)]
    public void ShortParallelLinkKeepsBothJunctionsMoving(int count)
    {
        using var world = ClassicPace.Apply(RoadTrafficTrack.Create());
        foreach (var stack in world.Logistics.Stacks) stack.Add(1000, 100000);
        foreach (var (a,b) in new[] { (5,7), (7,199) }) {
            world.QueueRoadPath(a, b, false, RoadPaving.Macadam);
            world.ExecutePendingCommands();
        }
        RoadTrafficTrack.AddTraffic(world, count);
        double[] halfway = [];
        for (int tick = 0; tick < 3600; tick++) {
            if (tick == 1800) halfway = world.Logistics.Mills.Select(m => m.Received).ToArray();
            world.Update(1d / 30);
        }
        Assert.All(world.Logistics.Mills, (m, i) => Assert.True(m.Received > halfway[i], $"Mill {i} stalled at {m.Received}"));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void ExpandedLandingDeliversAnExtraLoadWithTwelveTrucks()
    {
        static double Run(int count, bool upgrade)
        {
            using var world = ClassicPace.Apply(RoadTrafficTrack.Create());
            foreach (var stack in world.Logistics.Stacks) stack.Add(1000, 100000);
            if (upgrade) RoadTrafficTrack.Expand(world);
            RoadTrafficTrack.AddTraffic(world, count);
            bool parallel = false;
            double[] first = [];
            for (int i = 0; i < 1800; i++) {
                if (i == 900) first = world.Logistics.Mills.Select(m => m.Received).ToArray();
                world.Update(1d / 30);
                parallel |= world.Logistics.Trucks.Where(t => t.Source == world.Logistics.Stacks[0] &&
                    t.Vehicle is { TransportState: VehicleTransportState.Loading, CargoAmount: > 0, Transit: false })
                    .Select(t => t.Vehicle.Route[0]).Distinct().Count() >= 2;
            }
            Assert.All(world.Logistics.Mills, (m, i) => Assert.True(m.Received > first[i], $"Mill {i} stalled at {m.Received}"));
            if (upgrade && count == 12) Assert.True(parallel, $"No simultaneous loading at {world.DeliveredTimber}");
            return world.DeliveredTimber;
        }

        double original = Run(12, false), three = Run(3, true), twelve = Run(12, true);
        Assert.True(twelve >= Math.Max(original, three) + Vehicle.StandardCapacity,
            $"Single access {original}, expanded with 3 trucks {three}, with 12 trucks {twelve}");
    }

    // The same distance at both paces: long enough for every truck to meet every other one on the way.
    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(4, false, 12)]
    [InlineData(16, false, 12)]
    [InlineData(4, true, 12)]
    [InlineData(16, true, 12)]
    [InlineData(16, false, 20)] // Detours planned in a bay have to turn the rig as well.
    public void CrowdedTrackKeepsServingBothMillsThroughALongRun(int pace, bool expanded, int count)
    {
        using var world = RoadTrafficTrack.Create();
        world.QueueTuning(new Dictionary<string, double> { ["VehicleTimeScale"] = pace });
        world.ExecutePendingCommands();
        var logistics = world.Logistics;
        foreach (var stack in logistics.Stacks) stack.Add(1000, 100000);
        if (expanded) RoadTrafficTrack.Expand(world);
        else
            foreach (var (a, b) in new[] { (5, 7), (7, 199) }) {
                world.QueueRoadPath(a, b, false, RoadPaving.Macadam);
                world.ExecutePendingCommands();
            }
        RoadTrafficTrack.AddTraffic(world, count);
        double Timber() => logistics.Stacks.Sum(s => (double)s.Volume) + world.DeliveredTimber +
            logistics.Trucks.Sum(t => (double)(t.Vehicle?.CargoAmount ?? 0)) + logistics.Machines.Sum(m => (double)m.Cargo) -
            logistics.Sites.Sum(s => (double)s.ExtractedVolume);
        double timber = Timber();
        int ticks = 28800 / pace, part = ticks / 6;
        var received = logistics.Mills.Select(m => m.Received).ToArray();
        for (int tick = 1; tick <= ticks; tick++) {
            world.Update(1d / 30);
            var road = logistics.Trucks.Select(t => t.Vehicle).Where(OnTheRoad).ToArray();
            for (int i = 0; i < road.Length; i++)
                for (int j = 0; j < i; j++)
                    Assert.False(Touch(road[i], road[j]), $"Trucks {road[i].Id} and {road[j].Id} overlap in tick {tick}");
            if (tick % part != 0) continue;
            Assert.All(logistics.Mills, (m, i) => Assert.True(m.Received > received[i], $"Mill {i} stalled at {m.Received} before tick {tick}"));
            received = logistics.Mills.Select(m => m.Received).ToArray();
        }
        Assert.Equal(timber, Timber(), 1);
    }

    // A truck is drawn two tiles long: the next one waits behind its trailer, at the bays as well.
    [Theory]
    [InlineData(1000)]
    [InlineData(0)] // the landings run empty and rigs stand there waiting for wood
    public void DrawnTrucksDoNotOverlapWhileTheyQueueForTheBays(int stock)
    {
        using var world = RoadTrafficTrack.Create();
        world.QueueTuning(new Dictionary<string, double> { ["VehicleTimeScale"] = 4 });
        world.ExecutePendingCommands();
        if (stock > 0) foreach (var stack in world.Logistics.Stacks) stack.Add(stock, 100000);
        RoadTrafficTrack.AddTraffic(world, 6);
        for (int tick = 1; tick <= 3600; tick++) {
            world.Update(1d / 30);
            var drawn = world.Vehicles.Where(v => v.Kinematics != null && !v.TransitArrived && !(v.DockQueued && v.TrafficReason != null)).ToArray();
            for (int i = 0; i < drawn.Length; i++)
                for (int j = 0; j < i; j++)
                    Assert.False(DrawnRig.Touch(drawn[i], drawn[j]), $"Trucks {drawn[i].Id} and {drawn[j].Id} overlap in tick {tick}");
        }
        Assert.True(world.DeliveredTimber >= (stock > 0 ? 250 : 75), $"only {world.DeliveredTimber} m³ delivered");
    }

    // Rigs in or just leaving a bay stand beside the road.
    private static bool OnTheRoad(Vehicle v)
    {
        if (v?.Kinematics == null || v.TransitArrived || v.DockQueued) return false;
        double leg = v.RoutePosition % (v.Route.Length - 1);
        return leg >= 1 && leg <= v.Route.Length - 2;
    }

    private static bool Touch(Vehicle a, Vehicle b)
    {
        foreach (var one in Boxes(a))
            foreach (var other in Boxes(b))
                if (!Apart(one, other) && !Apart(other, one)) return true;
        return false;
        static IEnumerable<(PlanPoint Centre, double Yaw, double Length, double Width)> Boxes(Vehicle v)
        {
            var profile = v.Kinematics.Profile;
            for (int unit = 0; unit < v.Kinematics.Units.Count; unit++) {
                var axles = profile.Axles.Where(x => x.Unit == unit).ToArray();
                double rear = axles.Min(x => x.X - x.Radius), front = axles.Max(x => x.X + x.Radius);
                var (axle, yaw) = v.Kinematics.Units[unit];
                if (unit > 0) front = profile.Trailers[unit - 1].Length;
                yield return (axle + PlanPoint.Forward(yaw) * ((rear + front) / 2), yaw, front - rear, axles[0].Track);
            }
        }
        static bool Apart((PlanPoint Centre, double Yaw, double Length, double Width) a, (PlanPoint Centre, double Yaw, double Length, double Width) b)
        {
            PlanPoint f = PlanPoint.Forward(a.Yaw), l = PlanPoint.Left(a.Yaw), d = b.Centre - a.Centre;
            double c = Math.Abs(Math.Cos(a.Yaw - b.Yaw)), s = Math.Abs(Math.Sin(a.Yaw - b.Yaw));
            return Math.Abs(d.Dot(f)) >= (a.Length + b.Length * c + b.Width * s) / 2 ||
                Math.Abs(d.Dot(l)) >= (a.Width + b.Length * s + b.Width * c) / 2;
        }
    }

    [Fact]
    public void YieldingTruckKeepsItsOrderAfterReload()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.Map.MarkSkidTrailPath(130, 135);
        var l = world.Logistics;
        Assert.True(l.PlaceMill(195) && l.PlaceDepot(67) && l.PlaceStack(163) && l.PlaceStack(151), l.Status);
        var t = l.Trucks.Single();
        Assert.True(l.AssignTruck(t, l.StackAt(163), 195));
        t.RepeatHaul = true;
        for (int i = 0; i < 1200; i++) world.Update(1d / 30);
        l.StackAt(151).Add(4, 400);
        Assert.True(l.AssignForwarder(l.Machines.First(m => m.Kind == ForestMachineKind.Forwarder), l.StackAt(151), 163));
        for (int i = 0; i < 3000 && !t.YieldingBay; i++) world.Update(1d / 30);
        Assert.True(t.YieldingBay);
        using var data = new MemoryStream();
        world.Save(data);
        using var copy = FoundationPersistenceTests.FlatWorld();
        data.Position = 0;
        copy.Load(data);
        Assert.True(copy.Logistics.Trucks.Single().YieldingBay);
        for (int i = 0; i < 4000 && copy.DeliveredTimber < 3.99; i++) copy.Update(1d / 30);
        Assert.Equal(4, copy.DeliveredTimber, 2);
    }

    // Only the current runtime loads: older traffic rules are refused even as a plain snapshot.
    [Theory]
    [InlineData("forestycoon-simulation/2026-12-15.2")]
    [InlineData("forestycoon-simulation/2026-12-03.1")]
    public void EarlierTrafficRulesAreRefused(string version)
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        using var save = new MemoryStream();
        world.Save(save);
        var json = System.Text.Json.Nodes.JsonNode.Parse(save.ToArray())!;
        json["runtimeRulesVersion"] = version;
        using var snapshot = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        Assert.Throws<NotSupportedException>(() => world.Load(snapshot));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void LoadedAndReturningConvoysKeepServingBothMillsAtAdjacentJunctions()
    {
        using var world = RoadTrafficTrack.Create();
        foreach (var stack in world.Logistics.Stacks) stack.Add(1000, 100000);
        RoadTrafficTrack.AddTraffic(world, 12);
        for (int i = 0; i < 900; i++) world.Update(1d / 30);
        var first = world.Logistics.Mills.Select(m => m.Received).ToArray();
        for (int i = 0; i < 900; i++) world.Update(1d / 30);
        for (int i = 0; i < first.Length; i++)
            Assert.True(world.Logistics.Mills[i].Received > first[i], $"Mill {i} stalled at {first[i]}");
    }

    [Fact]
    public void SharedLandingAndCrossingLoadsReachBothIndustriesAfterReload()
    {
        using var world = RoadTrafficTrack.Create();
        var logistics = world.Logistics;
        Assert.Equal(3, logistics.Trucks.Count);
        Assert.Equal(2, logistics.Mills.Count);
        Assert.Contains(logistics.Mills, mill => mill.Kind == ForestIndustry.PaperMill);
        Assert.Contains(logistics.Stacks, stack => logistics.Trucks.Count(t => t.Source == stack) >= 2);
        double initial = logistics.Stacks.Sum(s => s.Volume);
        bool simultaneous = false;
        int tick = 0;
        for (; tick < 3000 && !simultaneous; tick++) {
            world.Update(1d / 30);
            simultaneous = logistics.Trucks.Count(t => t.Vehicle is { CurrentSpeed: > 0, CargoAmount: > 0 }) >= 2;
        }
        Assert.True(simultaneous);
        using var data = new MemoryStream();
        world.Save(data);
        using var copy = FoundationPersistenceTests.FlatWorld();
        data.Position = 0;
        copy.Load(data);
        for (; tick < 6000; tick++) {
            copy.Update(1d / 30);
            world.Update(1d / 30);
            foreach (var t in world.Logistics.Trucks) Assert.Null(t.Vehicle?.SteeringBlockedReason);
            if (world.Logistics.Mills.All(m => m.Received > 0) && world.DeliveredTimber > initial + .01) break;
        }
        string status = string.Join(", ", logistics.Trucks.Select(t => $"{t.Id} {t.Phase} {t.Vehicle?.TrafficReason} at {t.Vehicle?.TrafficTile} by {t.Vehicle?.BlockingVehicle} path {string.Join("/",t.Vehicle?.Route ?? [])} {t.Vehicle?.TransportState} {t.Vehicle?.RoutePosition:F2} {t.Vehicle?.CargoAmount:F1}"));
        Assert.True(logistics.Sites.Any(site => site.ExtractedVolume > 0), status);
        Assert.All(logistics.Mills, m => Assert.True(m.Received > 0, status));
        Assert.True(world.DeliveredTimber > initial, $"Delivered {world.DeliveredTimber} of {initial} plus harvest, {status}");
        Assert.True(world.DeliveredTimber <= initial + logistics.Sites.Sum(site => site.ExtractedVolume) + .01);
        Assert.Equal(world.DeliveredTimber, copy.DeliveredTimber);
        Assert.Equal(logistics.Trucks.Select(t => t.Vehicle?.RoutePosition), copy.Logistics.Trucks.Select(t => t.Vehicle?.RoutePosition));
    }
}
