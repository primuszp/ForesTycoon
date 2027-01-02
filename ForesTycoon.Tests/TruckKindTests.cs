namespace ForesTycoon.Tests;

/// <summary>The trucks without a trailer: their load, what they need at a landing, and a whole round on the career's estate.</summary>
public sealed class TruckKindTests
{
    private static SimulationWorld Career() => WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes/palyafutas.project.json"), enableRendering: false);

    private static SimulationWorld Reload(SimulationWorld world)
    {
        using var saved = new MemoryStream();
        world.Save(saved);
        saved.Position = 0;
        var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(saved);
        return restored;
    }

    [Theory]
    [InlineData("OldTruck", "Old", 6, true, 1500)]
    [InlineData("CraneRear", "CraneRear", 12, false, 2800)]
    [InlineData("Semi", "Semi", 25, true, 3000)]
    [InlineData("Truck", "Crane", 25, false, 4000)]
    public void EachKindHasItsLoadItsCraneAndItsPrice(string vehicle, string kind, float load, bool craneless, double price)
    {
        using var world = Career();
        var l = world.Logistics;
        var type = Enum.Parse<FleetVehicleType>(vehicle);
        l.AddFleetVehicle(l.Depots[0], type);
        var truck = l.Trucks[^1];
        Assert.Equal(kind, truck.Kind.ToString());
        Assert.Equal(load, truck.Capacity);
        Assert.Equal(craneless, truck.Craneless);
        Assert.Equal(price, l.PurchasePrice(type), 3);
        var landing = l.Stacks[0];
        landing.Loader = false;
        Assert.Equal(craneless, l.CheckSource(landing.Tile, true, -1, unit: truck) != null);
    }

    [Theory]
    [InlineData("OldTruck", 6)]
    [InlineData("CraneRear", 12)]
    public void ARigidTruckHaulsARoundAndParksAgainAcrossASave(string vehicle, float load)
    {
        using var world = Career();
        var l = world.Logistics;
        var type = Enum.Parse<FleetVehicleType>(vehicle);
        l.Trucks.Clear();
        l.AddFleetVehicle(l.Depots[0], type);
        var landing = l.Stacks[0];
        Assert.Equal(12, landing.StoredVolume);   // what waits there on the first day
        Assert.True(l.AssignTruck(l.Trucks[0], landing, l.Mills[0].TileId), l.Status);
        float most = 0; SimulationWorld? copy = null;
        for (int i = 0; i < 9000 && l.Trucks[0].Phase != TruckPhase.Parked; i++) {
            world.Update(1d / 30);
            most = Math.Max(most, l.Trucks[0].Vehicle?.CargoAmount ?? 0);
            if (copy == null && most > 1) copy = Reload(world);
        }
        Assert.Equal(load, most, 2);
        Assert.Equal(12, world.DeliveredTimber, 2);
        Assert.Equal(TruckPhase.Parked, l.Trucks[0].Phase);
        using (copy) {
            var truck = copy!.Logistics.Trucks[0];
            Assert.Equal(RigidTruck.Of(truck.Kind), truck.Vehicle.Rigid);
            Assert.Equal(load, truck.Vehicle.CargoCapacity);
            for (int i = 0; i < 9000 && truck.Phase != TruckPhase.Parked; i++) copy.Update(1d / 30);
            Assert.Equal(12, copy.DeliveredTimber, 2);
        }
    }
}
