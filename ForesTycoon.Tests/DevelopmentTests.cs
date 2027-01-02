using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public sealed class DevelopmentTests
{
    // A flat, treeless estate with a road along column 2, a hall beside it and everything still closed.
    private static GameWorld Estate(double funds = 100000)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueRoadPath(At(4, 2), At(4, 28), false);
        world.QueuePlaceDepot(At(5, 4));
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Depots);
        world.StartCareer(funds);
        return world;
    }

    private static int At(int u, int v) => u * 32 + v;
    private static void Run(GameWorld world, Action queue) { queue(); world.ExecutePendingCommands(); }
    private static void Deliver(GameWorld world, double volume) => world.VehicleState.ReceiveAtMill((float)volume);
    private static void Open(GameWorld world, string id)
    {
        for (var node = DevelopmentTree.Find(id); node != null; node = DevelopmentTree.Find(node.Parent)) world.Career.Open.Add(node.Id);
    }

    [Fact]
    public void EveryElementFollowsOneListedBeforeIt()
    {
        var seen = new HashSet<string>();
        foreach (var node in DevelopmentTree.Nodes) {
            Assert.True(node.Parent == null || seen.Contains(node.Parent), node.Id);
            Assert.True(seen.Add(node.Id), node.Id);
            Assert.Equal(node.Parent == null, node.Deed == DevelopmentDeed.None && node.Fee == 0);
            Assert.True(node.Parent == null || node.Target > 0 && node.Fee > 0, node.Id);
        }
        foreach (var type in Enum.GetValues<FleetVehicleType>()) Assert.NotNull(DevelopmentTree.Find(DevelopmentTree.For(type)));
        foreach (var kind in Enum.GetValues<ForestIndustry>()) Assert.NotNull(DevelopmentTree.Find(DevelopmentTree.For(kind)));
        // One that opens a single vehicle or plant is found from either side.
        foreach (var node in DevelopmentTree.Nodes) {
            if (node.Vehicle is { } vehicle) Assert.Equal(node.Id, DevelopmentTree.For(vehicle));
            if (node.Plant is { } plant) Assert.Equal(node.Id, DevelopmentTree.For(plant));
        }
        Assert.Equal((DevelopmentTree.SecondDepot, DevelopmentTree.Railway), (DevelopmentTree.For(FleetVehicleType.FireTruck), DevelopmentTree.For(FleetVehicleType.Train)));
        Assert.Equal((DevelopmentTree.Power, DevelopmentTree.PaperChain, DevelopmentTree.Market), (DevelopmentTree.For(ForestIndustry.CoalMine), DevelopmentTree.For(ForestIndustry.PrintWorks), DevelopmentTree.For(ForestIndustry.EstateSawmill)));
        foreach (var paving in Enum.GetValues<RoadPaving>()) Assert.NotNull(DevelopmentTree.Find(DevelopmentTree.For(paving)));
    }

    [Fact]
    public void FreePlayLocksNothing()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        Assert.Null(world.Career);
        Assert.All(DevelopmentTree.Nodes, node => Assert.Null(world.Locked(node.Id)));
        Assert.Null(world.NextDevelopment());
    }

    [Fact]
    public void ACareerBeginsWithItsFundsAndTheFirstElementsOnly()
    {
        using var world = Estate(3000);
        Assert.Equal(3000 - world.Expenses, world.Balance, 6);
        Assert.All(DevelopmentTree.Nodes, node => Assert.Equal(node.Parent == null, world.Opened(node.Id)));
    }

    [Fact]
    public void TheFirstYearOpensWithTheStartingMoney()
    {
        using var world = Estate();
        double start = world.Balance;
        Run(world, () => world.QueueBulldoze(At(4, 28), At(4, 28), BulldozeFilter.All));
        Assert.True(world.Balance < start);
        using var file = new MemoryStream();
        world.Save(file); file.Position = 0;
        Assert.Equal(start, WorldSaveSerializer.Read(file).Checkpoint.EstateYear.OpeningBalance);
    }

    // A new first hall is free and brings the rules' fleet; the foreign mill is the only buyer until the estate has its own sawmill.
    [Fact]
    public void ACareerKeepsItsLastHallAndTheForeignMill()
    {
        using var world = Estate();
        var l = world.Logistics;
        Assert.True(l.PlaceMill(At(5, 12)), l.Status);
        foreach (int tile in new[] { l.Depots[0].TileId, l.Mills[0].TileId }) {
            Run(world, () => world.QueueBulldoze(tile, tile, BulldozeFilter.All));
            Assert.Contains("nem bonthatod le", l.Status);
        }
        Assert.Single(l.Depots); Assert.Single(l.Mills);
        Assert.True(l.PlaceDepot(At(5, 20)), l.Status);
        int first = l.Depots[0].TileId;
        Run(world, () => world.QueueBulldoze(first, first, BulldozeFilter.All));
        Assert.NotEqual(first, Assert.Single(l.Depots).TileId);
    }

    // What the estate once sold stays done when the plant that made it is gone.
    [Fact]
    public void ADemolishedPlantKeepsItsDeed()
    {
        using var world = Estate();
        var l = world.Logistics;
        var deed = DevelopmentTree.Find(DevelopmentTree.TimberYard);
        SimulationWork.Complete(l.PlaceMillWork(At(5, 12), new WorkResult<bool>(), ForestIndustry.Sawmill));
        Assert.True(Assert.Single(l.Mills).Kind == ForestIndustry.Sawmill, l.Status);
        l.Mills[0].Shipped = 16;
        Assert.Equal(16, world.DeedValue(deed));
        int tile = l.Mills[0].TileId;
        Run(world, () => world.QueueBulldoze(tile, tile, BulldozeFilter.All));
        Assert.Empty(l.Mills);
        Assert.Equal(16, world.DeedValue(deed));
        using var save = new MemoryStream(); world.Save(save); save.Position = 0;
        using var loaded = Estate(5); loaded.Load(save);
        Assert.Equal(16, loaded.DeedValue(deed));
    }

    [Fact]
    public void OpeningNeedsTheParentTheDeedAndTheFee()
    {
        using var world = Estate();
        var processor = DevelopmentTree.Find(DevelopmentTree.Processor);
        double start = world.Balance;
        Run(world, () => world.QueueOpenDevelopment(processor.Id));
        Assert.False(world.Opened(processor.Id));
        Deliver(world, processor.Target);
        // The forwarder has neither its parent nor its volume yet.
        Run(world, () => world.QueueOpenDevelopment(DevelopmentTree.Forwarder));
        Assert.Equal(start, world.Balance, 6);
        Assert.Equal(DevelopmentState.Ready, world.StateOf(processor));
        Run(world, () => { world.QueueOpenDevelopment(processor.Id); world.QueueOpenDevelopment(processor.Id); });
        Assert.True(world.Opened(processor.Id));
        Assert.Equal(start - processor.Fee, world.Balance, 6);   // asked for twice, paid once
    }

    [Fact]
    public void AnEstateAtItsCreditLimitOpensNothing()
    {
        using var world = Estate(0);
        world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = world.Expenses });
        Deliver(world, 1000);
        Run(world, () => world.QueueOpenDevelopment(DevelopmentTree.Processor));
        Assert.False(world.Opened(DevelopmentTree.Processor));
        Assert.Equal(Economy.NoFunds, world.Logistics.Status);
    }

    [Fact]
    public void ClosedElementsRefuseTheirOrdersAndChargeNothing()
    {
        using var world = Estate();
        int depot = world.Logistics.Depots[0].TileId;
        var orders = new (string Element, Action Order, Func<int> Built)[] {
            (DevelopmentTree.Processor, () => world.QueuePurchase(depot, FleetVehicleType.Processor), () => world.Logistics.Machines.Count),
            (DevelopmentTree.Yard, () => world.QueueRoadPath(At(4, 20), At(10, 20), false, RoadPaving.Macadam), () => world.RoadCount),
            (DevelopmentTree.Asphalt, () => world.QueueRoadPath(At(4, 24), At(10, 24), false, RoadPaving.Asphalt), () => world.RoadCount),
            (DevelopmentTree.SecondDepot, () => world.QueuePlaceDepot(At(5, 10)), () => world.Logistics.Depots.Count),
            (DevelopmentTree.Lodge, () => world.QueuePlaceForestryOffice(At(2, 10)), () => world.Logistics.Offices.Count),
            (DevelopmentTree.Game, () => world.QueueGameFixture(At(20, 20), GameFixture.DeerFeeder, 1), () => world.Logistics.GameFixtures.Count),
            (DevelopmentTree.Sawmill, () => world.QueuePlantInvestment(At(5, 15), ForestIndustry.Sawmill), () => world.Logistics.Mills.Count),
        };
        foreach (var (element, order, built) in orders) {
            int before = built(); double money = world.Balance;
            Run(world, order);
            Assert.True(before == built() && money == world.Balance, element);
            Assert.Equal(world.Locked(element), world.Logistics.Status);
            Open(world, element);
            if (element == DevelopmentTree.Processor && world.Logistics.FreeYard(world.Logistics.Depots[0]) == null) continue;
            Run(world, order);
            Assert.True(built() > before && world.Balance < money, element + ": " + world.Logistics.Status);
        }
    }

    [Fact]
    public void ACareerBuildsNoPlantForNothing()
    {
        using var world = Estate();
        foreach (var node in DevelopmentTree.Nodes) Open(world, node.Id);
        Run(world, () => world.QueuePlaceSawmill(At(5, 15)));
        Assert.Empty(world.Logistics.Mills);
    }

    [Fact]
    public void PlantedHectaresAddUp()
    {
        using var world = Estate();
        world.QueueTuning(new Dictionary<string, double> { ["SeasonalForestry"] = 0 });
        var lodge = DevelopmentTree.Find(DevelopmentTree.Lodge);
        int tiles = (int)Math.Ceiling(lodge.Target * 10000 / world.TileArea);
        for (int planted = 0; planted < tiles; planted++)
            Run(world, () => world.QueuePlantForest(At(10 + planted % 20, 2 + planted / 20), ForestSpecies.Oak));
        Assert.True(world.DeedValue(lodge) >= lodge.Target, $"{world.DeedValue(lodge)} ha, {world.Logistics.Status}");
        Assert.Equal(DevelopmentState.Ready, world.StateOf(lodge));
    }

    [Fact]
    public void ASaveKeepsTheCareerAndAnOlderOneIsFreePlay()
    {
        using var world = Estate(3000);
        Deliver(world, 100);
        Run(world, () => world.QueueOpenDevelopment(DevelopmentTree.Processor));
        double money = world.Balance;
        using var save = new MemoryStream(); world.Save(save); save.Position = 0;
        using var loaded = Estate(5);
        loaded.Load(save);
        Assert.True(loaded.Opened(DevelopmentTree.Processor));
        Assert.False(loaded.Opened(DevelopmentTree.Forwarder));
        Assert.Equal(money, loaded.Balance, 6);

        using var free = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4));
        using var plain = new MemoryStream(); free.Save(plain); plain.Position = 0;
        loaded.Load(plain);
        Assert.Null(loaded.Career);
    }

    [Fact]
    public void TheNextGoalIsTheNearestOneWithinReach()
    {
        using var world = Estate();
        Deliver(world, 19);
        Assert.Equal(DevelopmentTree.CraneRear, world.NextDevelopment().Id);
        Deliver(world, 7);   // the crane truck and the yard are ready now; the processor is next
        Assert.Equal(DevelopmentTree.Processor, world.NextDevelopment().Id);
    }
}
