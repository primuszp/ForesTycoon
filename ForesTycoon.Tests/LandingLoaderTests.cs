using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class LandingLoaderTests
{
    private static SimulationWorld Reload(SimulationWorld world)
    {
        using var saved = new MemoryStream();
        world.Save(saved);
        saved.Position = 0;
        var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(saved);
        return restored;
    }

    [Fact]
    public void ATruckWithoutACraneNeedsALoaderAtTheLanding()
    {
        using var world = RoadTrafficTrack.Create();
        var l = world.Logistics;
        var landing = l.Stacks[0];
        int mill = l.Mills[0].TileId;
        var type = FleetVehicleType.Semi;
        Assert.True(l.PurchasePrice(type) < l.PurchasePrice(FleetVehicleType.Truck));
        l.AddFleetVehicle(l.Depots[0], type);
        var semi = l.Trucks[^1];
        Assert.False(l.AssignTruck(semi, landing, mill));
        Assert.Equal(ForestryLogistics.NeedsLoader, l.Status);
        Assert.Equal(ForestryLogistics.NeedsLoader, l.CheckSource(landing.Tile, true, semi.Home.TileId, unit: semi));

        double before = world.Expenses, price = l.LoaderPrice;
        world.QueueLandingLoader(landing.Tile); world.QueueLandingLoader(landing.Tile);
        world.ExecutePendingCommands();
        Assert.True(landing.Loader, l.Status);
        Assert.Equal(before + price, world.Expenses, 6); // The second order finds one already there.
        Assert.True(l.AssignTruck(semi, landing, mill), l.Status);
        // A landing it would have to unload at needs one as well.
        l.AddFleetVehicle(l.Depots[0], type);
        Assert.False(l.AssignTruck(l.Trucks[^1], landing, l.Stacks[1].Tile));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void OneLoaderServesOneTruckAtATimeAndIsSaved()
    {
        using var world = RoadTrafficTrack.Create();
        var l = world.Logistics;
        foreach (var stack in l.Stacks) { stack.Loader = true; stack.Add(500, 50000); }
        RoadTrafficTrack.AddTraffic(world, 6);
        foreach (var t in l.Trucks) t.Craneless = true;
        double first = l.Mills.Sum(m => m.Received);
        bool waited = false;
        for (int tick = 0; tick < 12000; tick++) {
            world.Update(1d / 30);
            foreach (var bay in l.Trucks.Where(t => t.Vehicle?.TransportState == VehicleTransportState.Loading && t.Phase == TruckPhase.Working).GroupBy(t => t.Source)) {
                Assert.InRange(bay.Count(t => !l.AwaitsLoader(t)), 1, 1);
                waited |= bay.Count() > 1;
            }
        }
        Assert.True(waited);
        Assert.True(l.Mills.Sum(m => m.Received) > first + 100);
        using var restored = Reload(world);
        Assert.All(restored.Logistics.Stacks.Where(s => l.StackAt(s.Tile).Loader), s => Assert.True(s.Loader));
        Assert.All(restored.Logistics.Trucks, t => Assert.True(t.Craneless));
    }

    [Theory]
    [InlineData(ForestIndustry.Sawmill, 2)] [InlineData(ForestIndustry.PaperMill, 3)] [InlineData(ForestIndustry.PowerPlant, 4)]
    public void BigPlantsTakeBigPlotsAndOldSmallOnesStillLoad(ForestIndustry kind, int side)
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        var l = world.Logistics;
        var placed = new WorkResult<bool>();
        SimulationWork.Complete(l.PlaceMillWork(34, placed, kind)); Assert.True(placed.Value, l.Status);
        SimulationWork.Complete(l.PlaceMillWork(138, placed, kind, side: 2)); Assert.True(placed.Value, l.Status);
        Assert.Equal(side * side, l.Mills[0].Footprint.Length);
        Assert.NotNull(l.MillProblem(34 + side - 1, kind));
        using var restored = Reload(world);
        Assert.Equal([side * side, 4], restored.Logistics.Mills.Select(m => m.Footprint.Length));
    }
}
