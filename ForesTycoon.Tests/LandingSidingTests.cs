using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class LandingSidingTests
{
    private const int Side = 24;
    private static int At(int u, int v) => u * Side + v;

    /// <summary>A level estate with one road from edge to edge along the first axis, or along the second.</summary>
    private static SimulationWorld Estate(bool turned = false, RoadPaving paving = RoadPaving.Macadam)
    {
        var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(turned ? At(11, 0) : At(0, 11), turned ? At(11, Side - 1) : At(Side - 1, 11), paving);
        return world;
    }

    [Theory]
    [InlineData(false, 1)] [InlineData(false, -1)] [InlineData(true, 1)] [InlineData(true, -1)]
    public void ALandingByTheRoadGetsAOneWaySidingAndKeepsItsWood(bool turned, int away)
    {
        using var world = Estate(turned, RoadPaving.Asphalt);
        var (map, l) = (world.Map, world.Logistics);
        int step = turned ? away * Side : away, along = turned ? 1 : Side, tile = (turned ? At(11, 9) : At(9, 11)) + step;
        Assert.True(l.PlaceStack(tile), l.Status);
        var stack = l.StackAt(tile);
        stack.Add(120, 12000); stack.Loader = true;
        double price = world.SidingPrice(tile)!.Value, before = world.Expenses;
        Assert.True(price > 0);
        world.QueueLandingSiding(tile); world.ExecutePendingCommands();

        Assert.Same(stack, Assert.Single(l.Stacks));
        Assert.Equal(tile + step, stack.Tile); Assert.Equal(120, stack.Volume); Assert.True(stack.Loader);
        Assert.Equal(before + price, world.Expenses, 6);
        Assert.Equal(4, stack.Siding.Length); Assert.Equal(tile, stack.Siding[2]);
        Assert.All(stack.Siding, t => Assert.Equal(RoadPaving.Macadam, map.GetRoadPaving(t)));
        Assert.Equal([tile], l.DestinationDocks(stack.Tile));
        Assert.True(l.IsRoadLanding(stack.Tile));
        map.TryGetTileCenter(tile, out var bay); map.TryGetTileCenter(stack.Tile, out var pile);
        Assert.True(OpenTK.Mathematics.Vector2.Dot(map.LaneHeading(tile).PerpendicularRight, (pile - bay).Xy) > 0);
        int first = turned ? At(11, 0) : At(0, 11), last = turned ? At(11, Side - 1) : At(Side - 1, 11);
        foreach (int end in new[] { first, last }) {
            int[] there = map.FindNetworkPath(end, tile), back = map.FindNetworkPath(tile, end);
            Assert.Contains(stack.Siding[0], there); Assert.DoesNotContain(stack.Siding[^1], there);
            Assert.Contains(stack.Siding[^1], back); Assert.DoesNotContain(stack.Siding[0], back);
        }
        Assert.DoesNotContain(map.FindNetworkPath(first, last), map.IsLaneTile);
        Assert.Null(world.SidingPrice(stack.Tile));
        DemolitionTests.AssertSaves(world);

        // It goes with its landing, by the tool and by the bulldozer.
        var siding = stack.Siding;
        Assert.False(l.RemoveStack(stack.Tile));
        if (away > 0) { stack.Take(1000); Assert.True(l.RemoveStack(stack.Tile), l.Status); }
        else { world.QueueBulldoze(stack.Tile, stack.Tile, BulldozeFilter.All); world.ExecutePendingCommands(); }
        Assert.All(siding, t => Assert.False(map.IsRoadTile(t) || map.IsLaneTile(t)));
        Assert.Equal(2, map.FindNetworkPath(first + along, first + 2 * along).Length);
    }

    [Fact]
    public void ANewLandingInTheWoodIsBuiltWithItsSidingAndKeepsTheFelledTrees()
    {
        using var world = Estate();
        var stand = Enumerable.Range(5, 8).SelectMany(u => new[] { At(u, 12), At(u, 13) }).ToDictionary(t => t, _ => ForestSpecies.Spruce);
        world.Forest.PaintInitialForest(stand);
        double felled = new[] { At(8, 12), At(9, 12), At(10, 12), At(11, 12), At(9, 13) }.Sum(t => world.Forest.AvailableTimber(t));
        world.QueueLandingSiding(At(9, 12)); world.ExecutePendingCommands();
        var stack = Assert.Single(world.Logistics.Stacks);
        Assert.Equal(At(9, 13), stack.Tile);
        Assert.True(stack.Volume > 1, $"{stack.Volume} of {felled} m³");
        Assert.All(stack.Siding.Append(stack.Tile), t => Assert.False(world.Forest.HasPhysicalObjects(t)));
        DemolitionTests.AssertSaves(world);
    }

    [Fact]
    public void ASidingNeedsRoomAndAnIdleLanding()
    {
        using var world = Estate();
        var l = world.Logistics;
        Assert.Null(world.SidingPrice(At(9, 13)));  // not by the road
        Assert.Null(world.SidingPrice(At(22, 12))); // no room for the bend at the edge
        world.QueueLandingSiding(At(22, 12)); world.ExecutePendingCommands();
        Assert.Empty(l.Stacks); Assert.Equal(SimulationWorld.NoSiding, l.Status);
        world.Map.MarkSkidTrailPath(At(9, 11), At(9, 16));
        Assert.Null(world.SidingPrice(At(8, 12))); // a trail comes out where the lane would run
        Assert.NotNull(world.SidingPrice(At(14, 12)));

        Assert.True(l.PlaceDepot(At(1, 8)) && l.PlaceMill(At(18, 9)) && l.PlaceStack(At(14, 12)), l.Status);
        l.StackAt(At(14, 12)).Add(100, 10000);
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
        Assert.True(l.AssignTruck(l.Trucks[^1], l.StackAt(At(14, 12)), l.Mills[0].TileId), l.Status);
        world.QueueLandingSiding(At(14, 12)); world.ExecutePendingCommands();
        Assert.Null(l.StackAt(At(14, 12)).Siding);
        Assert.Contains("dolgozik", l.Status);
    }

    [Fact]
    public void ASaveLoadedIntoARunningGameLeavesNoOldLaneBehind()
    {
        using var world = Estate();
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        world.QueueLandingSiding(At(9, 12)); world.ExecutePendingCommands();
        // The macadam road is wide enough to meet a lorry from one end of the siding to the other, and there only.
        void Widened(bool siding) => Assert.All(Enumerable.Range(0, Side), u => Assert.Equal(siding && u is >= 8 and <= 11, world.Map.HasPassingWidth(At(u, 11))));
        Assert.True(world.Map.IsLaneTile(At(9, 12))); Widened(true);
        using var built = new MemoryStream();
        world.Save(built); built.Position = 0;
        world.Load(save);
        Assert.False(world.Map.IsLaneTile(At(9, 12))); Widened(false);
        world.Load(built); Widened(true);
        Assert.True(world.Logistics.RemoveStack(At(9, 13)), world.Logistics.Status); Widened(false);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void LorriesLoadOnTheSidingWhileForwardersComeFromTheWood(bool asphalt)
    {
        using var world = Estate(paving: asphalt ? RoadPaving.Asphalt : RoadPaving.Macadam);
        var (map, l) = (world.Map, world.Logistics);
        Assert.True(l.PlaceDepot(At(1, 8)), l.Status);
        Assert.True(l.PlaceMill(At(19, 13)), l.Status);
        world.QueueLandingSiding(At(9, 12)); world.ExecutePendingCommands();
        var landing = l.StackAt(At(9, 13));
        landing.Add(300, 30000); landing.Loader = true;
        // A forest pile on a trail that reaches the landing from behind.
        map.MarkSkidTrailPath(At(4, 11), At(4, 14)); map.MarkSkidTrailPath(At(4, 14), At(9, 14)); map.MarkSkidTrailPath(At(9, 14), At(9, 20));
        Assert.True(l.PlaceStack(At(10, 19)), l.Status);
        l.StackAt(At(10, 19)).Add(60, 6000);
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Forwarder);
        Assert.True(l.AssignForwarder(l.Machines[^1], l.StackAt(At(10, 19)), landing.Tile), l.Status);
        foreach (var type in new[] { FleetVehicleType.Semi, FleetVehicleType.Truck, FleetVehicleType.Semi }) {
            l.AddFleetVehicle(l.Depots[0], type);
            Assert.True(l.AssignTruck(l.Trucks[^1], landing, l.Mills[0].TileId), l.Status);
            l.Trucks[^1].RepeatHaul = true;
        }
        var seen = new Dictionary<int, int>(); var loops = new Dictionary<int, int>();
        double carried = 0;
        for (int tick = 0; tick < 18000; tick++) {
            world.Update(1d / 30);
            carried = Math.Max(carried, 60 - l.StackAt(At(10, 19))?.Volume ?? 60);
            foreach (var v in l.Trucks.Select(t => t.Vehicle).Where(v => v?.Kinematics != null)) {
                Assert.True(v.SteeringBlockedReason == null, v.SteeringBlockedReason);
                v.GetSegment(v.RoutePosition, out int a, out int b, out float f);
                int at = Array.IndexOf(landing.Siding, f < .5f ? a : b);
                if (v.TransportState == VehicleTransportState.Loading) Assert.Equal(2, at);
                if (at < 0) { if (seen.Remove(v.FleetOwner.Id, out int last) && last == 3) loops[v.FleetOwner.Id] = loops.GetValueOrDefault(v.FleetOwner.Id) + 1; continue; }
                Assert.False(v.Kinematics.Turning, $"#{v.Id} turns round on the siding at tick {tick}");
                Assert.True(at >= seen.GetValueOrDefault(v.FleetOwner.Id), "against the lane");
                seen[v.FleetOwner.Id] = at;
            }
            if (tick % 6000 == 3000) DemolitionTests.AssertSaves(world);
        }
        Assert.Equal(3, loops.Count);
        Assert.All(loops.Values, n => Assert.True(n >= 2, $"{n} loops"));
        Assert.True(l.Mills[0].Received >= 150, $"{l.Mills[0].Received} m³");
        Assert.True(carried > 10, $"{carried} m³ came from the wood");
    }

    // The crowded track, on lanes: no rig may bar the way of another for good, and none may overlap on the road.
    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(4, 6, false)] [InlineData(4, 8, false)] [InlineData(4, 8, true)] [InlineData(4, 12, true)]
    public void CrowdedLanesKeepServingEveryMill(int pace, int count, bool asphalt)
    {
        using var world = Estate(paving: asphalt ? RoadPaving.Asphalt : RoadPaving.Macadam);
        var l = world.Logistics;
        world.QueueTuning(new Dictionary<string, double> { ["VehicleTimeScale"] = pace });
        world.QueuePlaceIndustry(At(13, 13), ForestIndustry.Sawmill); world.QueuePlaceIndustry(At(10, 8), ForestIndustry.EstateSawmill, 4);
        world.QueueLandingSiding(At(6, 12)); world.QueueLandingSiding(At(19, 10));
        world.ExecutePendingCommands();
        Assert.Equal(2, l.Mills.Count(m => m.Lane != null)); Assert.Equal(2, l.Stacks.Count(s => s.Siding != null));
        Assert.All(l.Mills.Select(m => m.Lane[0]).Concat(l.Stacks.Select(s => s.Siding[0])), id => Assert.Contains(Enumerable.Range(0, 4).Select(i => id + new[] { 1, -1, Side, -Side }[i]), world.Map.HasPassingWidth));
        foreach (var stack in l.Stacks) { stack.Add(6000, 600000); stack.Loader = true; }
        foreach (int depot in new[] { At(1, 8), At(20, 12), At(1, 12), At(21, 8) }) Assert.True(l.PlaceDepot(depot), l.Status);
        for (int i = 0; i < count; i++) {
            l.AddFleetVehicle(l.Depots[i / 4], i % 3 == 0 ? FleetVehicleType.Truck : FleetVehicleType.Semi);
            Assert.True(l.AssignTruck(l.Trucks[^1], l.Stacks[i % 2], l.Mills[i / 2 % 2].TileId), l.Status);
            l.Trucks[^1].RepeatHaul = true;
        }
        int ticks = 43200 / pace, part = ticks / 3;
        var received = l.Mills.Select(m => m.Received).ToArray();
        for (int tick = 1; tick <= ticks; tick++) {
            world.Update(1d / 30);
            var road = l.Trucks.Select(t => t.Vehicle).Where(RoadTrafficTrackTests.OnTheRoad).ToArray();
            for (int i = 0; i < road.Length; i++) for (int j = 0; j < i; j++)
                Assert.False(RoadTrafficTrackTests.Touch(road[i], road[j]), $"Trucks {road[i].Id} and {road[j].Id} overlap in tick {tick}");
            if (tick % part != 0) continue;
            Assert.All(l.Mills, (m, i) => Assert.True(m.Received > received[i], $"Mill {i} stalled at {m.Received} before tick {tick}: " +
                string.Join(" | ", l.Trucks.Select(t => $"#{t.Id} {t.Phase} {t.Vehicle?.TransportState} {t.Vehicle?.Traffic.Reason}"))));
            received = l.Mills.Select(m => m.Received).ToArray();
        }
    }
}
