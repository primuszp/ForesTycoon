using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public sealed class ComputerForesterTests
{
    private static SimulationWorld Career() =>
        WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes/palyafutas.project.json"), enableRendering: false);

    // It only gives orders, so whoever takes the estate over, from a save too, goes on where the last one stopped.
    [Trait("Category", "Slow")]
    [Fact]
    public void ItWorksTheEstateUpAndGoesOnAfterALoad()
    {
        using var world = Career();
        var forester = new ComputerForester(world);
        void Run(int steps, Func<bool> done) { for (int i = 0; i < steps && !done(); i++) { world.Update(1d / 30); forester.Update(); } }
        Run(40000, () => world.DeliveredTimber > 8);
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        forester = new(world);
        Run(60000, () => world.Logistics.Trucks.Exists(t => t.Kind == TruckKind.CraneRear));
        Assert.True(world.Opened(DevelopmentTree.CraneRear), $"{world.DeliveredTimber:0.0} m³, {world.Balance:0} eFt: {world.Logistics.Status}");
        Assert.Contains(world.Logistics.Trucks, t => t.Kind == TruckKind.CraneRear);
        Assert.True(world.Balance > 0, $"{world.Balance:0}");
    }

    [Fact]
    public void ItBuysWhatTheWorkWaitsFor()
    {
        using var world = Career();
        var forester = new ComputerForester(world);
        Assert.Null(forester.WantedMachine());
        var landing = Assert.Single(world.Logistics.Stacks);
        landing.Add(60, 60 * 80);
        Assert.Null(forester.WantedMachine());   // its truck stands free
        world.Logistics.Trucks[0].Phase = TruckPhase.Working;
        Assert.Equal(FleetVehicleType.OldTruck, forester.WantedMachine());
        world.Career.Open.Add(DevelopmentTree.CraneRear);
        Assert.Equal(FleetVehicleType.CraneRear, forester.WantedMachine());
        // A processor only together with a forwarder that clears its piles.
        landing.Take(60); world.Logistics.Trucks.Add(new FleetTruck { Id = 9, Kind = TruckKind.CraneRear, Home = world.Logistics.Depots[0] });
        world.Logistics.Machines[0].Source = landing;   // at work
        world.Career.Open.UnionWith([DevelopmentTree.Processor, DevelopmentTree.Forwarder]);
        Assert.Equal(FleetVehicleType.Skidder, forester.WantedMachine());
        world.Logistics.Machines.Clear();
        Assert.Equal(FleetVehicleType.Skidder, forester.WantedMachine());
    }
}
