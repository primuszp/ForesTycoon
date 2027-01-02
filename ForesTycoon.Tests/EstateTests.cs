using System.Text;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public sealed class EstateTests
{
    private const int Rows = 32;
    private static int At(int u, int v) => u * Rows + v;

    /// <summary>One road with a mill that buys (number 0) at its end, a depot of each estate beside it, each with a landing opposite; the player's is number 0.</summary>
    private static GameWorld TwoEstates(out ForestryLogistics l)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Rows + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueRoadPath(At(4, 2), At(4, 28), false);
        world.QueuePlaceDepot(At(5, 4));
        world.QueueStackSite(At(3, 10), false);
        world.QueuePlaceSawmill(At(6, 26));
        world.ExecutePendingCommands();
        world.StartCareer(40000);
        Assert.Equal(1, world.FoundEstate("Hegyaljai Erdészet", 3000));
        As(world, 1, () => { world.QueuePlaceDepot(At(5, 22)); world.QueueStackSite(At(3, 12), false); });
        l = world.Logistics;
        Assert.Equal([0, 1], l.Depots.Select(d => d.Estate));
        Assert.Equal([0, 1], l.Stacks.Select(s => s.Estate));
        foreach (var depot in l.Depots)
            if (!l.Trucks.Exists(t => t.Home == depot)) l.AddFleetVehicle(depot, FleetVehicleType.Truck);
        return world;
    }

    private static void As(GameWorld world, int estate, Action orders)
    {
        world.Logistics.Act(estate);
        orders(); world.ExecutePendingCommands();
        world.Logistics.Act(0);
    }

    private static (double Balance, double Delivered, string Status) Books(GameWorld world, int estate)
    {
        world.Logistics.Act(estate);
        var books = (world.Balance, world.DeliveredTimber, world.Logistics.Status);
        world.Logistics.Act(0);
        return books;
    }

    [Fact]
    public void EachEstateHasItsOwnMoneyAndMessages()
    {
        using var world = TwoEstates(out var l);
        var (mine, theirs) = (Books(world, 0), Books(world, 1));
        Assert.NotEqual(mine.Balance, theirs.Balance);
        Assert.Equal(3000, theirs.Balance);
        As(world, 1, () => world.QueuePurchase(At(5, 22), FleetVehicleType.Skidder));
        Assert.Equal(mine, Books(world, 0));
        Assert.Equal(theirs.Balance - l.PurchasePrice(FleetVehicleType.Skidder), Books(world, 1).Balance);
        Assert.NotEqual(mine.Status, Books(world, 1).Status);
        Assert.Equal(1, l.Machines[^1].Estate);
        As(world, 1, () => world.QueueOpenDevelopment(DevelopmentTree.Yard));
        Assert.Equal(0, l.Acting.Number);
    }

    [Fact]
    public void WoodIsPaidToTheEstateWhoseTruckBringsIt()
    {
        using var world = TwoEstates(out var l);
        var theirs = l.Stacks[1];
        theirs.Add(20, 2000, new(new(20, 2000), default, default));
        var mine = Books(world, 0);
        l.Act(1); Assert.True(l.AssignTruck(l.Trucks.Find(t => t.Estate == 1), theirs, l.Mills[0].TileId), l.Status); l.Act(0);
        for (int i = 0; i < 30 * 600 && l.Mills[0].Received < 19.9; i++) { world.Update(1d / 30); Assert.Equal(0, l.Acting.Number); }
        Assert.InRange(l.Mills[0].Received, 19.9, 20.1);
        Assert.Equal((mine.Balance, 0d), (Books(world, 0).Balance, world.DeliveredTimber));
        Assert.True(Books(world, 1).Balance > 3000);
        Assert.Equal(20, Books(world, 1).Delivered, .1);
    }

    [Fact]
    public void OwnersSurviveASaveAndOneEstateLeavesNoTrace()
    {
        using var world = TwoEstates(out var l);
        As(world, 1, () => world.QueuePurchase(At(5, 22), FleetVehicleType.Skidder));
        As(world, 1, () => { l.Acting.Career.Open.Add(DevelopmentTree.Sawmill); l.Income += 40000; world.QueuePlantInvestment(At(6, 15), ForestIndustry.Sawmill); });
        Assert.Equal(1, l.Mills[1].Estate);
        var books = (Books(world, 0), Books(world, 1));
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        l = world.Logistics;
        Assert.Equal(books, (Books(world, 0), Books(world, 1)));
        Assert.Equal([0, 1], l.Depots.Select(d => d.Estate));
        Assert.Equal([0, 1], l.Stacks.Select(s => s.Estate));
        Assert.Equal((1, 1), (l.Mills[1].Estate, l.Machines[^1].Estate));
        Assert.Contains(DevelopmentTree.Sawmill, l.Estates[1].Career.Open);
        Assert.DoesNotContain(DevelopmentTree.Sawmill, l.Estates[0].Career.Open);

        using var alone = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Rows + 1, 42), (_, _) => 4));
        alone.QueueRoadPath(At(4, 2), At(4, 28), false); alone.QueuePlaceDepot(At(5, 4)); alone.ExecutePendingCommands();
        using var plain = new MemoryStream();
        alone.Save(plain);
        Assert.DoesNotContain("\"Estate\"", Encoding.UTF8.GetString(plain.ToArray()));
        Assert.DoesNotContain("\"Estates\"", Encoding.UTF8.GetString(plain.ToArray()));
    }

    [Fact]
    public void AnOrderSurvivesTheLogWithItsEstate()
    {
        var record = new EstateOrder(new SendHomeCommand(3, true), 1).ToRecord(7);
        record = System.Text.Json.JsonSerializer.Deserialize<WorldCommandRecord>(System.Text.Json.JsonSerializer.Serialize(record));
        var order = Assert.IsType<EstateOrder>(WorldCommandFactory.Create(record));
        Assert.Equal((1, record), (order.Estate, order.ToRecord(7)));
        Assert.IsType<SendHomeCommand>(WorldCommandFactory.Create(record with { Estate = 0 }));
    }

    [Fact]
    public void NobodyOrdersAnothersThings()
    {
        using var world = TwoEstates(out var l);
        As(world, 1, () => { l.Acting.Career.Open.UnionWith([DevelopmentTree.Sawmill, DevelopmentTree.Yard]); l.Income += 40000; world.QueuePlantInvestment(At(6, 15), ForestIndustry.Sawmill); });
        int truck = l.Trucks.First(t => t.Estate == 1).Id, own = l.Trucks.First(t => t.Estate == 0).Id, plant = l.Mills[1].TileId;
        l.Mills[1].Works = new() { Condition = .5 };
        l.Stacks[0].Add(10, 1000); l.Stacks[1].Add(10, 1000);
        world.Career.Open.UnionWith(DevelopmentTree.Nodes.Select(n => n.Id));
        var before = (Books(world, 0).Balance, Books(world, 1).Balance, l.Machines.Count, l.Trucks.Count, l.Depots.Count, l.Mills.Count, l.Stacks.Count);
        foreach (Action order in new Action[] {
            () => world.QueuePurchase(At(5, 22), FleetVehicleType.OldTruck),
            () => world.QueueSendVehicle(truck, At(3, 12), plant, true),
            () => world.QueueSendVehicle(own, At(3, 12), plant, true),
            () => world.QueueSendVehicle(own, At(3, 10), plant, true),
            () => world.QueueRepeatHaul(truck, true),
            () => world.QueueFleetService(truck, true),
            () => world.QueueIndustrySupply(plant, IndustrySupply.Labour),
            () => world.QueuePlantRenovation(plant),
            () => world.QueueLandingLoader(At(3, 12)),
            () => world.QueueLandingCapacity(At(3, 12), 40),
            () => world.QueueStackSite(At(3, 12), true),
            () => world.QueueBulldoze(At(5, 22), At(5, 22), BulldozeFilter.All) }) {
            l.Status = "";
            order(); world.ExecutePendingCommands();
            Assert.Contains("másik erdészeté", l.Status);
        }
        world.QueuePlaceParking(At(5, 20)); world.ExecutePendingCommands();   // beside the other's hall
        Assert.Equal(before, (Books(world, 0).Balance, Books(world, 1).Balance, l.Machines.Count, l.Trucks.Count, l.Depots.Count, l.Mills.Count, l.Stacks.Count));
        Assert.All(l.Trucks, t => Assert.True(t.Phase == TruckPhase.Parked && !t.RepeatHaul && !t.Upkeep.ServiceBooked));
        Assert.Equal((0, false), (l.Stacks[1].Capacity, l.Stacks[1].Loader));
    }

    [Fact]
    public void ACrewUsesItsOwnEstatesThingsOnly()
    {
        using var world = TwoEstates(out var l);
        As(world, 1, () => { l.Acting.Career.Open.Add(DevelopmentTree.Sawmill); l.Income += 40000; world.QueuePlantInvestment(At(6, 15), ForestIndustry.Sawmill); });
        l.Mills[1].Works = new(); l.Mills[1].Labour = 99;   // nearer, at work, and not the player's
        l.Stacks[0].Add(10, 1000, new(new(10, 1000), default, default));
        l.Stacks[1].Add(30, 3000, new(new(30, 3000), default, default));   // fuller, and not the player's
        world.QueueDispatchCrew(-1); world.ExecutePendingCommands();
        var (mine, theirs) = (l.Trucks.First(t => t.Estate == 0), l.Trucks.First(t => t.Estate == 1));
        Assert.True(mine.OnHaul, l.Status);
        Assert.Equal((l.Stacks[0], l.Mills[0].TileId), (mine.Source, mine.Destination));
        Assert.False(theirs.OnHaul);

        As(world, 1, () => world.QueueDispatchCrew(-1));
        Assert.True(theirs.OnHaul);
        Assert.Equal((l.Stacks[1], l.Mills[1].TileId), (theirs.Source, theirs.Destination));
    }

    [Fact]
    public void AnEstateCountsItsOwnDepotsAndDeeds()
    {
        using var world = TwoEstates(out var l);
        Assert.Equal(2, world.FoundEstate("Harmadik", 9000));
        Assert.Equal(world.Tuning[Tune.DepotPrice], world.DepotPrice);
        l.Act(2);
        Assert.Equal(0, world.DepotPrice);
        l.Act(1);
        Assert.Equal(world.Tuning[Tune.DepotPrice], world.DepotPrice);
        l.Acting.Career.Open.Add(DevelopmentTree.Sawmill); l.Income += 40000;
        world.QueuePlantInvestment(At(6, 15), ForestIndustry.Sawmill); world.ExecutePendingCommands();
        l.Mills[1].Output = l.Mills[1].Shipped = 50;
        var timberYard = DevelopmentTree.Find(DevelopmentTree.TimberYard);
        Assert.Equal(50, world.DeedValue(timberYard));
        l.Act(0);
        Assert.Equal(0, world.DeedValue(timberYard));
    }
}
