using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class ReceivingLaneTests
{
    private const int Side = 24;
    private static int At(int u, int v) => u * Side + v;

    /// <summary>A level estate with one road from edge to edge; the plant is one row away from it, on either side.</summary>
    private static SimulationWorld Estate(ForestIndustry kind, bool above = true, RoadPaving paving = RoadPaving.Asphalt, int front = 0)
    {
        var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(At(0, 11), At(Side - 1, 11), paving);
        var placed = new WorkResult<bool>();
        SimulationWork.Complete(world.Logistics.PlaceMillWork(At(9, above ? 13 : 10 - kind.PlotSide()), placed, kind, front: front));
        Assert.True(placed.Value, world.Logistics.Status);
        return world;
    }

    public static TheoryData<ForestIndustry, bool> Plants()
    {
        var data = new TheoryData<ForestIndustry, bool>();
        foreach (var kind in Enum.GetValues<ForestIndustry>()) foreach (bool above in new[] { true, false }) data.Add(kind, above);
        return data;
    }

    /// <summary>Trucks that go to and fro between a landing and the plant.</summary>
    private static (SimulationWorld World, Func<int, float, FleetTruck> Haul) Hauling()
    {
        var world = Estate(ForestIndustry.EstateSawmill);
        var l = world.Logistics;
        Assert.True(l.PlaceDepot(At(1, 8)), l.Status);
        l.Trucks.Clear();
        return (world, (landing, volume) => {
            Assert.True(l.PlaceStack(landing), l.Status);
            l.StackAt(landing).Add(volume, volume * 100);
            l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
            Assert.True(l.AssignTruck(l.Trucks[^1], l.StackAt(landing), l.Mills[0].TileId), l.Status);
            l.Trucks[^1].RepeatHaul = true;
            return l.Trucks[^1];
        });
    }

    // The fullest pile lay beside a road the depot has no way to: the order tried the forwarder for it every time, and the landings filled up.
    [Fact]
    public void APileThatNoForwarderReachesDoesNotKeepTheTrucksAtHome()
    {
        using var world = Estate(ForestIndustry.EstateSawmill);
        var l = world.Logistics;
        Assert.True(l.PlaceDepot(At(1, 8)), l.Status);
        world.Map.BuildRoadTilePath(At(2, 19), At(12, 19), RoadPaving.Macadam);
        world.Map.MarkSkidTrailPath(At(7, 19), At(7, 23));
        Assert.True(l.PlaceStack(At(8, 23)) && l.PlaceStack(At(16, 12)), l.Status);
        l.StackAt(At(8, 23)).Add(30, 3000);
        l.StackAt(At(16, 12)).Add(10, 1000);
        Assert.True(l.WoodLeftBehind && l.Machines.Exists(m => m.Kind == ForestMachineKind.Forwarder && m.AtHome));
        world.QueueDispatchCrew(-1); world.ExecutePendingCommands();
        Assert.True(l.Trucks.Exists(t => t.Source == l.StackAt(At(16, 12))), l.Status);
    }

    // Once it stood across the road for good: a new way to the mill arrived while it turned round.
    [Fact]
    public void ANewRouteDoesNotBreakOffATurn()
    {
        var (world, haul) = Hauling();
        using var _ = world;
        var truck = haul(At(17, 12), 200);
        for (int i = 0; i < 9000 && truck.Vehicle?.Kinematics?.Turning != true; i++) world.Update(1d / 30);
        var v = truck.Vehicle!;
        Assert.True(v.Kinematics?.Turning == true, $"{truck.Phase} {v.TransportState} {v.RoutePosition:F2}");
        v.ReplaceRoute([.. v.Route], v.RoadRoute, v.RoutePosition);
        Assert.True(v.Kinematics.Turning);
        world.Update(1d / 30);
        Assert.True(v.Kinematics.Turning);
    }

    // The next landing's bay can only be reached across the place where the first truck waits for wood that nobody brings.
    [Fact]
    public void AnEmptyTruckDoesNotKeepAnotherFromTheNextLanding()
    {
        var (world, haul) = Hauling();
        using var _ = world;
        var waits = haul(At(16, 12), 20);
        var mill = world.Logistics.Mills[0];
        for (int i = 0; i < 18000 && !(mill.Received > 19 && waits.Vehicle?.TransportState == VehicleTransportState.Waiting); i++) world.Update(1d / 30);
        Assert.Equal(VehicleTransportState.Waiting, waits.Vehicle?.TransportState);
        var second = haul(At(17, 12), 60);
        for (int i = 0; i < 27000 && mill.Received < 79; i++) world.Update(1d / 30);
        Assert.True(mill.Received >= 79, $"{mill.Received:F1} m3, first {waits.Phase} {waits.Vehicle?.RoutePosition:F2}, second {second.Phase} {second.Vehicle?.RoutePosition:F2} {second.Vehicle?.TrafficReason} {second.Vehicle?.TrafficWait:F0}");
    }

    [Theory]
    [MemberData(nameof(Plants))]
    public void EveryPlantGetsAOneWayLaneAlongItsRoad(ForestIndustry kind, bool above)
    {
        using var world = Estate(kind, above);
        var (map, mill) = (world.Map, world.Logistics.Mills[0]);
        int n = kind.PlotSide();
        Assert.Equal(n + 2, mill.Lane.Length);
        Assert.All(mill.Lane, t => Assert.True(map.IsRoadTile(t)));
        // Traffic keeps right with the plant on the right hand: it drives towards smaller u above the road, the other way below it.
        Assert.Equal(above ? -Side : Side, mill.Lane[1] - mill.Lane[0]);
        var docks = map.FindNetworkDocks(mill.Footprint);
        Assert.Equal([mill.Lane[kind.Stands()[^1].Tile]], docks);
        Assert.Equal([mill.Lane[kind.Stands()[0].Tile]], world.Logistics.DestinationDocks(mill.TileId));
        foreach (var stand in kind.Stands()) {
            // From both ends of the road in at the entrance, and out at the exit.
            foreach (int end in new[] { At(0, 11), At(Side - 1, 11) }) {
                int[] there = map.FindNetworkPath(end, mill.Lane[stand.Tile]), back = map.FindNetworkPath(mill.Lane[stand.Tile], end);
                Assert.Contains(mill.Lane[0], there); Assert.DoesNotContain(mill.Lane[^1], there);
                Assert.Contains(mill.Lane[^1], back); Assert.DoesNotContain(mill.Lane[0], back);
            }
        }
        // Through traffic stays on the road, and the road tool leaves the lane alone.
        Assert.DoesNotContain(map.FindNetworkPath(At(0, 11), At(Side - 1, 11)), map.IsLaneTile);
        Assert.Empty(map.RemoveRoadTilePath(mill.Lane[0], mill.Lane[^1]));
        DemolitionTests.AssertSaves(world);

        world.QueueBulldoze(mill.TileId, mill.TileId, BulldozeFilter.All); world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Mills);
        Assert.All(mill.Lane, t => Assert.False(map.IsRoadTile(t) || map.IsLaneTile(t)));
        Assert.Equal(2, map.FindNetworkPath(At(8, 11), At(9, 11)).Length);
    }

    public static TheoryData<ForestIndustry, int> Turned()
    {
        var data = new TheoryData<ForestIndustry, int>();
        foreach (var kind in Enum.GetValues<ForestIndustry>()) for (int front = 1; front < 5; front++) data.Add(kind, front);
        return data;
    }

    [Theory]
    [MemberData(nameof(Turned))]
    public void APlantTurnedAwayFromItsRoadHasTheLaneRoundIt(ForestIndustry kind, int front)
    {
        // The road runs along side 1; from there Tab goes through all four sides.
        using var world = Estate(kind, front: front);
        var (map, mill) = (world.Map, world.Logistics.Mills[0]);
        int n = kind.PlotSide(), start = map.LaneStart(mill.Footprint, mill.Lane, front - 1);
        Assert.Equal(front, mill.Front);
        Assert.Equal(front == 1 ? n + 2 : 3 * n + 4, mill.Lane.Length);
        Assert.All(mill.Lane, t => Assert.True(map.IsRoadTile(t)));
        Assert.Equal((n, (front - 1) * MathF.PI / 2), map.PlotAt(mill.Position.X, mill.Position.Y));
        foreach (var stand in kind.Stands()) {
            int tile = mill.Lane[start + stand.Tile];
            // The stand lies along the front, and the plant is on the lorry's right.
            map.TryGetTileCenter(tile, out var at);
            var right = map.LaneHeading(tile).PerpendicularRight;
            Assert.True(OpenTK.Mathematics.Vector2.Dot(right, (mill.Position - at).Xy) > 0);
            float angle = (front - 2) * MathF.PI / 2;
            Assert.True((right + new OpenTK.Mathematics.Vector2(MathF.Cos(angle), MathF.Sin(angle))).Length < .01f);
            foreach (int end in new[] { At(0, 11), At(Side - 1, 11) }) {
                int[] there = map.FindNetworkPath(end, tile), back = map.FindNetworkPath(tile, end);
                Assert.Contains(mill.Lane[0], there); Assert.DoesNotContain(mill.Lane[^1], there);
                Assert.Contains(mill.Lane[^1], back); Assert.DoesNotContain(mill.Lane[0], back);
            }
        }
        Assert.Equal([mill.Lane[start + kind.Stands()[^1].Tile]], map.FindNetworkDocks(mill.Footprint));
        Assert.DoesNotContain(map.FindNetworkPath(At(0, 11), At(Side - 1, 11)), map.IsLaneTile);
        DemolitionTests.AssertSaves(world);
        world.QueueBulldoze(mill.TileId, mill.TileId, BulldozeFilter.All); world.ExecutePendingCommands();
        Assert.All(mill.Lane, t => Assert.False(map.IsRoadTile(t) || map.IsLaneTile(t)));
    }

    [Fact]
    public void TabTurnsAPlantWhereItsLaneFits()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(At(0, 11), At(Side - 1, 11), RoadPaving.Asphalt);
        int next = 0;
        foreach (int side in new[] { 2, 3, 4, 1 }) Assert.Equal(side, next = world.NextPlantFront(At(9, 12), 3, next));
        // A landing beside the plot leaves room for the straight lane only.
        world.Logistics.Stacks.Add(new TimberStack { Id = 1, Tile = At(8, 14) });
        Assert.Equal(1, world.NextPlantFront(At(9, 12), 3, 0));
        Assert.Equal(1, world.PlantLane(At(9, 12), 3, 3));
        // Far from any road nothing holds it.
        Assert.Equal(3, world.NextPlantFront(At(17, 18), 2, 2));
        world.Logistics.Stacks.Clear();
        world.QueuePlaceIndustry(At(17, 18), ForestIndustry.Sawmill, 3); world.ExecutePendingCommands();
        var mill = world.Logistics.Mills[0];
        Assert.Null(mill.Lane);
        Assert.Equal((2, MathF.PI), world.Map.PlotAt(mill.Position.X, mill.Position.Y));
        DemolitionTests.AssertSaves(world);
    }

    [Fact]
    public void APlantPutDownBesideTheRoadMovesBackForItsLane()
    {
        using var world = Estate(ForestIndustry.Sawmill);
        var l = world.Logistics;
        Assert.Equal(At(17, 13), l.PlantSite(At(17, 12), 3));
        Assert.Equal(At(17, 13), l.PlantSite(At(17, 13), 3));
        Assert.Equal(At(17, 7), l.PlantSite(At(17, 8), 3));
        // Far from any road it stays where it was put.
        Assert.Equal(At(17, 18), l.PlantSite(At(17, 18), 3));
        // No room at the end of the road: it is built as before, with its docks on the road.
        Assert.Null(l.FindLane([At(22, 13), At(22, 14), At(23, 13), At(23, 14)]));
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(ForestIndustry.Sawmill, true, false)] [InlineData(ForestIndustry.Sawmill, false, false)]
    [InlineData(ForestIndustry.EstateSawmill, true, false)] [InlineData(ForestIndustry.EstateSawmill, true, true)]
    [InlineData(ForestIndustry.PaperMill, true, true)] [InlineData(ForestIndustry.PowerPlant, false, false)]
    [InlineData(ForestIndustry.Sawmill, true, false, 2)] [InlineData(ForestIndustry.EstateSawmill, true, true, 3)]
    [InlineData(ForestIndustry.PaperMill, true, false, 4)] [InlineData(ForestIndustry.PowerPlant, true, false, 3)]
    public void LorriesFromBothSidesUnloadOnTheLaneAndNeverTurnRoundThere(ForestIndustry kind, bool above, bool macadam, int front = 0)
    {
        using var world = Estate(kind, above, macadam ? RoadPaving.Macadam : RoadPaving.Asphalt, front);
        var l = world.Logistics; var mill = l.Mills[0];
        mill.Recipe = mill.Recipe with { Wood = Math.Max(1, mill.Recipe.Wood) };
        var stand = TimberFrames.Stand(world.Map, mill).Inverted();
        Assert.True(l.PlaceDepot(At(1, 8)), l.Status);
        foreach (int landing in new[] { At(1, 12), At(21, 12), At(22, 10) }) {
            Assert.True(l.PlaceStack(landing), l.Status);
            var stack = l.StackAt(landing);
            stack.Add(400, 40000); stack.Loader = true;
            l.AddFleetVehicle(l.Depots[0], landing == At(22, 10) ? FleetVehicleType.Semi : FleetVehicleType.Truck);
            Assert.True(l.AssignTruck(l.Trucks[^1], stack, mill.TileId), l.Status);
            l.Trucks[^1].RepeatHaul = true;
        }
        var seen = new Dictionary<int, int>(); var loops = new Dictionary<int, int>();
        for (int tick = 0; tick < 18000; tick++) {
            world.Update(1d / 30);
            foreach (var v in l.Trucks.Select(t => t.Vehicle).Where(v => v?.Kinematics != null)) {
                Assert.True(v.SteeringBlockedReason == null, v.SteeringBlockedReason);
                v.GetSegment(v.RoutePosition, out int a, out int b, out float f);
                int at = Array.IndexOf(mill.Lane, f < .5f ? a : b);
                if (v.TransportState == VehicleTransportState.Unloading) Assert.Equal(world.Map.LaneStart(mill.Footprint, mill.Lane, mill.Front - 1) + kind.Stands()[0].Tile, at);
                if (at < 0) { if (seen.Remove(v.FleetOwner.Id, out int last) && last == mill.Lane.Length - 1) loops[v.FleetOwner.Id] = loops.GetValueOrDefault(v.FleetOwner.Id) + 1; continue; }
                foreach (var unit in v.Kinematics.Units) {
                    var place = OpenTK.Mathematics.Vector3.TransformPosition(new((float)unit.Axle.X * WorldScale.MetresToWorld, (float)unit.Axle.Y * WorldScale.MetresToWorld, 0), stand);
                    // On the scale it stands in line, and swinging in from the bend it stays between the posts of the gantry, 3.9 m from the middle.
                    if (v.TransportState == VehicleTransportState.Unloading) Assert.True(Math.Abs(place.Y) < .4f, $"{place.Y:0.00} m beside the scale");
                    else if (Math.Abs(place.X + 7.3f) < .6f && Math.Abs(place.Y) < 7) Assert.True(Math.Abs(place.Y) < 2.5f, $"{place.Y:0.00} m at the gantry");
                }
                Assert.False(v.Kinematics.Turning, $"#{v.Id} turns round on the lane at tick {tick}");
                Assert.True(at >= seen.GetValueOrDefault(v.FleetOwner.Id), "against the lane");
                seen[v.FleetOwner.Id] = at;
            }
            if (tick % 6000 == 3000) DemolitionTests.AssertSaves(world);
        }
        Assert.Equal(3, loops.Count);
        Assert.All(loops.Values, n => Assert.True(n >= 2, $"{n} loops"));
        Assert.True(mill.Received >= 150, $"{mill.Received} m³");
    }
}
