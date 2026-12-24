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
        double atDepot = bare.Logistics.Income;
        Assert.True(atDepot > 0);

        using var world = Estate(ForestIndustry.Sawmill, ForestIndustry.TimberMerchant);
        var l = world.Logistics;
        var (plant, merchant) = (l.MillAt(Plant), l.MillAt(Buyer));
        plant.Output = 2 * load;
        merchant.Output = load - 1; // not enough demand for a whole load: the depot buys
        Sell(world);
        Assert.Equal(atDepot, l.Income, 9);
        Assert.Equal(load - 1, merchant.SourceStock);

        merchant.Output = load;
        Sell(world);
        Assert.Equal(atDepot * (1 + ForestryLogistics.BuyerPremium), l.Income, 9);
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
}
