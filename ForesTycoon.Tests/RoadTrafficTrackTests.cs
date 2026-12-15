namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public sealed class RoadTrafficTrackTests
{
    [Fact]
    public void ExpandedLandingDeliversAnExtraLoadWithTwelveTrucks()
    {
        static double Run(int count, bool upgrade)
        {
            using var world = RoadTrafficTrack.Create();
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

    [Theory]
    [InlineData("forestycoon-simulation/2026-12-03.1")]
    [InlineData("forestycoon-simulation/2026-12-12.4")]
    public void EarlierTrafficRulesCanImportSnapshotsButCannotReplayFutureTicks(string version)
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        using var save = new MemoryStream();
        world.Save(save);
        var json = System.Text.Json.Nodes.JsonNode.Parse(save.ToArray())!;
        json["runtimeRulesVersion"] = version;
        using var snapshot = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        world.Load(snapshot);
        json["tick"] = world.SimulationTick + 1;
        using var tail = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        Assert.Throws<NotSupportedException>(() => world.Load(tail));
    }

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
