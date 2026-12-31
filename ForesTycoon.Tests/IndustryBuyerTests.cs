namespace ForesTycoon.Tests;

// Tiles are u * 16 + v. The road runs along v = 2; the depot covers (4..5, 3..4), the buyer (8..9, 3..4) and the plant (12..13, 3..4).
[SpeciesBook]
public sealed class IndustryBuyerTests
{
    private const int Depot = 67, Buyer = 131, Plant = 195;

    private static GameWorld Estate(ForestIndustry plant, ForestIndustry? buyer)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceDepot(Depot);
        world.QueuePlaceIndustry(Plant, plant);
        if (buyer is { } kind) world.QueuePlaceIndustry(Buyer, kind);
        world.ExecutePendingCommands();
        Assert.Equal(buyer == null ? 1 : 2, world.Logistics.Mills.Count);
        return world;
    }

    private static void Sell(GameWorld world)
    {
        world.QueueIndustrySupply(Plant, IndustrySupply.Export);
        world.ExecutePendingCommands();
    }

    [Fact]
    public void ABuyerOpensDemandAndTakesNothingElse()
    {
        using var world = Estate(ForestIndustry.Sawmill, ForestIndustry.TimberMerchant);
        var l = world.Logistics;
        var merchant = l.MillAt(Buyer);
        Assert.Equal((ForestIndustry.Sawmill, null, true), (merchant.Buys, merchant.Product, merchant.Trades));
        Assert.True(merchant.Running); // Its crane works although it makes nothing.
        Assert.Null(l.SourceAt(Buyer));
        Assert.False(merchant.TakesWood);
        Assert.DoesNotContain(Enum.GetValues<IndustrySupply>(), merchant.Accepts);
        Assert.Null(l.YearlyDemand(merchant));
        Assert.NotNull(l.PlanRailway(Depot, Buyer).Problem);
        l.Update(60);
        Assert.Equal(3, merchant.SourceStock);
    }

    [Fact]
    public void ASaleGoesToABuyerWithDemandAtAPremiumAndToTheDepotOtherwise()
    {
        using var bare = Estate(ForestIndustry.Sawmill, null);
        int load = bare.Logistics.ContractSize;
        bare.Logistics.Mills[0].Output = load;
        Sell(bare);
        Assert.Equal(0, bare.Logistics.Income); // paid when the lorry is there
        ContractLorryTests.Arrive(bare);
        double atDepot = bare.Logistics.Income;
        Assert.True(atDepot > 0);

        using var world = Estate(ForestIndustry.Sawmill, ForestIndustry.TimberMerchant);
        var l = world.Logistics;
        var (plant, merchant) = (l.MillAt(Plant), l.MillAt(Buyer));
        plant.Output = 2 * load;
        merchant.Output = load - 1; // not enough demand for a whole load: the depot buys
        Sell(world); ContractLorryTests.Arrive(world);
        Assert.Equal(atDepot, l.Income, 6);
        Assert.Equal(load - 1, merchant.SourceStock);

        merchant.Output = load;
        Sell(world); ContractLorryTests.Arrive(world);
        Assert.Equal(atDepot * (1 + ForestryLogistics.BuyerPremium), l.Income, 6);
        Assert.Equal((2L * load, 0), (plant.Shipped, merchant.SourceStock));
    }

    [Fact]
    public void PaperFreightDrivesToTheBuyerAndSurvivesASaveACutRoadAndTheBuyersDemolition()
    {
        using var bare = Estate(ForestIndustry.PaperMill, null);
        int load = bare.Logistics.ContractSize;
        bare.Logistics.Mills[0].Output = load;
        Sell(bare);
        double atDepot = Assert.Single(bare.VehicleState.Vehicles).Freight.Sale;

        using var world = Estate(ForestIndustry.PaperMill, ForestIndustry.PrintWorks);
        var l = world.Logistics;
        var (plant, printer) = (l.MillAt(Plant), l.MillAt(Buyer));
        plant.Output = 2 * load;
        printer.Output = load;
        Sell(world);
        var carrier = Assert.Single(world.VehicleState.Vehicles);
        Assert.Equal((printer.TileId, 0), (carrier.Freight.Depot, printer.SourceStock));
        Assert.Equal(atDepot * ForestryLogistics.BuyerPremium, carrier.Freight.Sale, 9);
        Assert.Contains(carrier.Route[^1], world.Map.FindNetworkDocks(printer.Footprint));
        // The buyer's demand is spoken for: the next load goes to the depot.
        Sell(world);
        Assert.Equal(Depot, world.VehicleState.Vehicles[1].Freight.Depot);

        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(save);
        Assert.Equal(printer.TileId, restored.VehicleState.Vehicles[0].Freight.Depot);

        world.QueueRoadPath(162, 162, true); // the road between the plant and the buyer
        world.ExecutePendingCommands();
        l.Update(.1);
        Assert.True(carrier.RouteBlocked);

        world.QueueBulldoze(Buyer, Buyer, BulldozeFilter.All);
        world.ExecutePendingCommands();
        Assert.Null(l.MillAt(Buyer));
        Assert.DoesNotContain(carrier, world.VehicleState.Vehicles);
        save.SetLength(0);
        world.Save(save); save.Position = 0;
        restored.Load(save);
    }

    private static void Run(GameWorld world, Func<bool> until)
    {
        for (int i = 0; i < 30 * 120 && !until(); i++) world.Logistics.Update(1d / 30);
        Assert.True(until(), "the train did not get there");
    }

    private static (GameWorld World, RailLine Line, Sawmill Plant, Sawmill Printer) PaperLine()
    {
        var world = Estate(ForestIndustry.PaperMill, ForestIndustry.PrintWorks);
        var l = world.Logistics;
        var plan = l.PlanRailway(Plant, Buyer);
        Assert.Null(plan.Problem);
        SimulationWork.Complete(l.AddRailwayWork(plan));
        var line = Assert.Single(l.Railways);
        Assert.Equal((Plant, Buyer), (line.From, line.To));
        line.Running = true;
        l.MillAt(Plant).Output = l.MillAt(Buyer).Output = 30;
        return (world, line, l.MillAt(Plant), l.MillAt(Buyer));
    }

    [Fact]
    public void ATrainSellsThePlantsProductAtTheBuyerForThePremium()
    {
        var (world, line, plant, printer) = PaperLine();
        using var _ = world;
        var l = world.Logistics;
        Assert.Empty(l.TimberLines);
        Run(world, () => line.Cargo > 0);
        int load = (int)line.Cargo;
        Assert.Equal((IndustrySupply.Export, 30 - load, 30 - load), (line.Supply, printer.SourceStock, (int)(plant.Output - plant.Shipped)));
        // The product on the train is no longer the plant's to sell by road.
        Assert.Equal(0, l.InTransit(Plant, IndustrySupply.Export));
        double due = line.Value, before = l.Income;
        Assert.True(due > 0);
        Run(world, () => line.Returning);
        Assert.Equal(due, l.Income - before, 9);
        Assert.Equal(due, plant.Accounts.Sales, 9);
        Assert.Equal((null, 0f, 0d), (line.Supply, line.Cargo, line.Value));
    }

    [Fact]
    public void OnlyThePlantABuyerBuysFromPairsWithIt()
    {
        using var world = Estate(ForestIndustry.PaperMill, ForestIndustry.PrintWorks);
        var l = world.Logistics;
        Assert.Null(l.PlanRailway(Plant, Buyer).Problem);
        Assert.NotNull(l.PlanRailway(Buyer, Plant).Problem);
        Assert.NotNull(l.PlanRailway(Depot, Buyer).Problem);
        Assert.True(l.PlaceStack(115), l.Status);
        Assert.NotNull(l.PlanRailway(115, Buyer).Problem);
        Assert.Null(l.PlanRailway(115, Plant).Problem);
        using var sawing = Estate(ForestIndustry.Sawmill, ForestIndustry.PrintWorks);
        Assert.NotNull(sawing.Logistics.PlanRailway(Plant, Buyer).Problem);
    }

    // Track along v = 4 between the two buildings: (10,4) beside the buyer, (11,4) beside the plant.
    [Fact]
    public void TheBuyersStationIsPickedFirstAndAPlantAloneStaysAReceivingStation()
    {
        using var world = Estate(ForestIndustry.PaperMill, ForestIndustry.PrintWorks);
        var l = world.Logistics;
        void Build(RailPlan plan) { Assert.Null(plan.Problem); world.QueueRailBuild(plan); world.ExecutePendingCommands(); }
        Build(l.PlanTrack(164, 180));
        var first = l.PlanStation(180, 196);
        Assert.Equal((-1, Plant), (first.From, first.To));
        Build(l.PlanStation(164, 148));
        Assert.Equal((-1, Buyer), (l.UnfinishedTracks[0].From, l.UnfinishedTracks[0].To));
        Build(l.PlanStation(180, 196));
        var line = Assert.Single(l.Railways);
        Assert.Equal((Plant, Buyer), (line.From, line.To));
        Assert.Equal(new[] { 180, 164 }, line.Tiles);
    }

    [Fact]
    public void ALoadedProductLineSurvivesASaveAndTheBuyersDemolition()
    {
        var (world, line, plant, _) = PaperLine();
        using var __ = world;
        Run(world, () => line.Cargo > 0 && line.Position > 0);
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(save);
        var loaded = Assert.Single(restored.Logistics.Railways);
        Assert.Equal((Plant, Buyer, IndustrySupply.Export, line.Cargo, line.Value), (loaded.From, loaded.To, loaded.Supply, loaded.Cargo, loaded.Value));

        world.QueueBulldoze(Buyer, Buyer, BulldozeFilter.Mills);
        world.ExecutePendingCommands();
        Assert.Null(world.Logistics.MillAt(Buyer));
        Assert.Empty(world.Logistics.Railways);
        save.SetLength(0);
        world.Save(save); save.Position = 0;
        restored.Load(save);
        Assert.Equal(Plant, Assert.Single(restored.Logistics.UnfinishedTracks).From);
    }
}
