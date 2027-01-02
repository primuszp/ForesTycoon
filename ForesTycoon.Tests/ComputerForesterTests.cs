using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public sealed class ComputerForesterTests
{
    private static SimulationWorld Career(string scene = "palyafutas") =>
        WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes", scene + ".project.json"), enableRendering: false);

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

    // In the game it thinks in slices between the frames' ticks; a save in the middle of a thought changes nothing of what follows.
    [Fact]
    public void TheRivalGoesOnTheSameWayAfterASave()
    {
        static string State(SimulationWorld world)
        {
            var l = world.Logistics;
            return string.Join('\n', l.Estates.Select(e => FormattableString.Invariant($"{e.Income:R} {e.Expenses:R} {e.Delivered:R}")).Concat(l.Machines.Select(m => FormattableString.Invariant($"{m.Id} {m.State} {m.Tile} {m.PathPosition:R} {m.Cargo:R}")))
                .Concat(l.Trucks.Select(t => FormattableString.Invariant($"{t.Id} {t.Phase} {t.Vehicle?.RoutePosition:R}"))).Concat(l.Sites.Select(s => $"{s.Estate} {s.Tiles[0]} {s.Tiles.Length}")));
        }
        using var world = Career("verseny");
        using var copy = Career("verseny");
        for (int i = 0; i < 330; i++) world.Update(1d / 30);
        Assert.Contains(world.Logistics.Sites, s => s.Estate == 1);
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; copy.Load(save);
        for (int i = 0; i < 1500; i++) {
            world.Update(1d / 30); copy.Update(1d / 30);
            if (i % 100 == 99) Assert.Equal(State(world), State(copy));
        }
    }

    // Every machine, truck and plant keeps to its own estate's fellings, landings and plants, and a load changes nothing of that.
    [Trait("Category", "Slow")]
    [Fact]
    public void TwoForestersWorkSideBySide()
    {
        using var world = Career("verseny");
        const int rival = 1;
        var forester = new ComputerForester(world);   // the rival's works by itself
        double Delivered(int estate) { world.Logistics.Act(estate); double wood = world.DeliveredTimber; world.Logistics.Act(0); return wood; }
        void Run(double wood)
        {
            for (int i = 0; i < 60000 && Math.Min(Delivered(0), Delivered(rival)) < wood; i++) {
                world.Update(1d / 30);
                forester.Update();
                if (i % 30 == 0) KeepApart(world.Logistics);
            }
            Assert.True(Delivered(0) >= wood && Delivered(rival) >= wood, $"{Delivered(0):0.0} and {Delivered(rival):0.0} m³: {world.Logistics.Status} | {world.Logistics.Estates[rival].Status}");
        }
        Run(6);
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        forester = new(world);
        Run(14);
        Assert.Contains(world.Logistics.Sites, s => s.Estate == rival);

        static void KeepApart(ForestryLogistics l)
        {
            Assert.Equal(0, l.Acting.Number);
            Assert.All(l.Machines, m => Assert.True((m.Site?.Estate ?? m.Estate) == m.Estate && (m.Source?.Estate ?? m.Estate) == m.Estate &&
                (m.Target?.Estate ?? m.Estate) == m.Estate && (l.StackAt(m.Destination)?.Estate ?? m.Estate) == m.Estate, $"{m.Name} {m.Id}"));
            Assert.All(l.Trucks, t => Assert.True((t.Source?.Estate ?? t.Estate) == t.Estate && (l.MillAt(t.Destination) is not { Works: not null } plant || plant.Estate == t.Estate), $"{t.Name} {t.Id}"));
        }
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
