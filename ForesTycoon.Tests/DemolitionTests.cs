using System.Text.Json;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class DemolitionTests
{
    /// <summary>What the world saves can be loaded, and it is the same world.</summary>
    internal static void AssertSaves(SimulationWorld world)
    {
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 42), enableRendering: false);
        restored.Load(save);
        Assert.Equal(JsonSerializer.Serialize(world.CaptureCheckpoint()), JsonSerializer.Serialize(restored.CaptureCheckpoint()));
    }

    private static void Bulldoze(SimulationWorld world, int from, int to, BulldozeFilter filter = BulldozeFilter.All)
    {
        world.QueueBulldoze(from, to, filter);
        world.ExecutePendingCommands();
    }

    private static void Run(SimulationWorld world, double seconds)
    {
        for (int i = 0; i < seconds * 30; i++) world.Update(1d / 30);
    }

    // The estate is at work: loaded trucks, a processor with a stem, wood in the stacks. It goes piece by piece.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 25)]
    [InlineData(3, 60)]
    [InlineData(4, 110)]
    [InlineData(5, 170)]
    public void AWorkingEstateIsTakenDownPieceByPiece(int seed, int seconds)
    {
        using var world = RoadTrafficTrack.Create();
        world.QueuePurchase(world.Logistics.Depots[0].TileId, FleetVehicleType.FireTruck);
        world.QueuePlaceForestryOffice(1 * 16 + 3);
        Run(world, seconds);
        var random = new Random(seed);
        for (int cut = 0; cut < 14; cut++) {
            int u = random.Next(14), v = random.Next(14);
            Bulldoze(world, u * 16 + v, (u + random.Next(1, 3)) * 16 + v + random.Next(1, 3));
            AssertWhole(world);
            Run(world, 2);
            AssertWhole(world);
            if (cut % 5 == 0) AssertSaves(world);
        }
        for (int row = 0; row < 16; row += 4) Bulldoze(world, row * 16, (row + 3) * 16 + 15);
        // The landing of the wood is made beside each piece, so the last stacks may stand on cleared ground.
        AssertWhole(world);
        var l = world.Logistics;
        Assert.Empty(l.Mills); Assert.Empty(l.Depots); Assert.Empty(l.Trucks); Assert.Empty(l.Machines); Assert.Empty(l.Offices);
        Assert.Empty(world.Disasters.Trucks);
        Assert.Empty(world.Vehicles);
        Assert.All(world.Map.Tiles, t => Assert.False(world.Map.IsNetworkTile(t.Id) || world.Map.IsBuildingTile(t.Id)));
        AssertSaves(world);
        Run(world, 1);
    }

    private static void AssertWhole(SimulationWorld world)
    {
        var l = world.Logistics;
        foreach (var truck in l.Trucks) {
            Assert.Contains(truck.Home, l.Depots);
            if (truck.Source != null) Assert.Contains(truck.Source, l.Stacks);
            if (truck.Destination >= 0) Assert.Contains(l.Mills, m => m.TileId == truck.Destination);
            if (truck.Vehicle != null) Assert.Contains(truck.Vehicle, world.Vehicles);
        }
        foreach (var machine in l.Machines) {
            Assert.Contains(machine.Home, l.Depots);
            if (machine.Target != null) Assert.Contains(machine.Target, l.Stacks);
            if (machine.Source != null) Assert.Contains(machine.Source, l.Stacks);
        }
        foreach (var engine in world.Disasters.Trucks) Assert.Contains(l.Depots, d => d.TileId == engine.Home);
        foreach (var tile in world.Map.Tiles)
            Assert.Equal(l.MillAt(tile.Id) != null || l.DepotAt(tile.Id) != null || l.OfficeAt(tile.Id) != null, world.Map.IsBuildingTile(tile.Id));
    }

    [Fact]
    public void AFullStackMovesOutOfTheWayWithoutLosingWood()
    {
        using var world = RoadTrafficTrack.Create();
        var l = world.Logistics;
        int north = 3 * 16 + 1;
        float before = l.Stacks.Sum(s => s.Volume);
        Bulldoze(world, north, north, BulldozeFilter.Stacks);
        Assert.Null(l.StackAt(north));
        Assert.Equal(before, l.Stacks.Sum(s => s.Volume), 2);
        Assert.Equal(TruckPhase.Parked, l.Trucks[2].Phase);
        AssertSaves(world);
    }

    // Tiles are u * 16 + v: a depot and a paper mill beside the road, joined by a railway of six tiles.
    [Theory]
    [InlineData(132, 0, 2)] // the middle of the track
    [InlineData(67, 0, 1)]  // the depot
    [InlineData(195, 0, 1)] // the plant
    [InlineData(100, 0, 1)] // the station end
    public void ARunningTrainStopsWhereItsLineIsCut(int cut, int lines, int pieces)
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceDepot(67);
        world.QueuePlaceIndustry(195, ForestIndustry.PaperMill);
        world.ExecutePendingCommands();
        var l = world.Logistics;
        foreach (var plan in new Func<RailPlan>[] { () => l.PlanTrack(100, 180), () => l.PlanStation(180, 195), () => l.PlanStation(100, 67) }) {
            world.QueueRailBuild(plan()); world.ExecutePendingCommands();
        }
        Assert.Single(l.Railways).Running = true;
        Run(world, 10);
        Bulldoze(world, cut, cut);
        Assert.Equal(lines, l.Railways.Count);
        Assert.Equal(pieces, l.UnfinishedTracks.Count);
        Run(world, 5);
        AssertSaves(world);
        // The bed of the removed tiles is ordinary ground again; what is left can be taken away too.
        Bulldoze(world, 0, 255, BulldozeFilter.Rails);
        Assert.Empty(l.UnfinishedTracks);
        Assert.All(world.Map.Tiles, t => Assert.False(world.Map.IsRail(t.Id)));
        AssertSaves(world);
    }
}
