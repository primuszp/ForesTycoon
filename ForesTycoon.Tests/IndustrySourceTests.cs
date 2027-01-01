namespace ForesTycoon.Tests;

// Tiles are u * 16 + v. The road runs along v = 2; the depot covers (4..6, 3..5), the source (8..9, 3..4) and the plant (12..13, 3..4).
[SpeciesBook]
public sealed class IndustrySourceTests
{
    private const int Depot = 67, Source = 131, Plant = 195;

    private static GameWorld Estate(ForestIndustry plant, ForestIndustry? source)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceDepot(Depot);
        world.QueuePlaceIndustry(Plant, plant);
        if (source is { } kind) world.QueuePlaceIndustry(Source, kind);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Depots);
        Assert.Equal(source == null ? 1 : 2, world.Logistics.Mills.Count);
        return world;
    }

    [Fact]
    public void ASourceFillsUpToTheStorageLimitAndTakesNoWood()
    {
        using var world = Estate(ForestIndustry.PowerPlant, ForestIndustry.CoalMine);
        var l = world.Logistics;
        var mine = l.SourceAt(Source + 1);
        Assert.Equal(IndustrySupply.Coal, mine.Product);
        Assert.Null(l.SourceAt(Plant));
        Assert.False(mine.TakesWood);
        Assert.DoesNotContain(Enum.GetValues<IndustrySupply>(), mine.Accepts);
        Assert.Null(l.YearlyDemand(mine));
        Assert.Equal(0, mine.SourceStock);
        l.Update(120);
        Assert.Equal(3, mine.SourceStock);
        int limit = (int)l.Gameplay.Evaluate("industry.storageLimit");
        mine.Output = limit - 1;
        l.Update(60);
        Assert.Equal(limit, mine.SourceStock);
    }

    /// <summary>What an order costs by the time it has arrived.</summary>
    private static double Delivered(GameWorld world, IndustrySupply cargo)
    {
        double carried = world.Logistics.RunningCosts, bought = Order(world, cargo);
        ContractLorryTests.Arrive(world);
        return bought + world.Logistics.RunningCosts - carried;
    }

    private static double Order(GameWorld world, IndustrySupply cargo)
    {
        double before = world.Expenses;
        world.QueueIndustrySupply(Plant, cargo);
        world.ExecutePendingCommands();
        return world.Expenses - before;
    }

    [Fact]
    public void AContractComesFromAStockedSourceWithoutAPurchaseAndFromTheDepotOtherwise()
    {
        using var bare = Estate(ForestIndustry.PowerPlant, null);
        double fromDepot = Delivered(bare, IndustrySupply.Coal);
        using var world = Estate(ForestIndustry.PowerPlant, ForestIndustry.CoalMine);
        var l = world.Logistics;
        var (mine, plant) = (l.SourceAt(Source), l.MillAt(Plant));
        int load = l.ContractSize;
        double purchase = l.Gameplay.Evaluate("industry.purchaseCost", load, (int)IndustrySupply.Coal);
        Assert.True(purchase > 0);

        mine.Output = load - 1; // not a whole load yet: the depot still supplies
        Assert.Equal(fromDepot, Delivered(world, IndustrySupply.Coal), 6);
        Assert.Equal((load, load - 1), (plant.Coal, mine.SourceStock));

        mine.Output = load;
        Assert.True(Delivered(world, IndustrySupply.Coal) <= fromDepot - purchase + 1e-6);
        Assert.Equal((2 * load, 0), (plant.Coal, mine.SourceStock));
    }

    [Fact]
    public void PaperFreightLeavesFromTheSourceAndASaveAndTheSourcesDemolitionHoldNoSurprise()
    {
        using var world = Estate(ForestIndustry.PaperMill, ForestIndustry.KaolinPit);
        var l = world.Logistics;
        var mine = l.SourceAt(Source);
        mine.Output = l.ContractSize;
        Order(world, IndustrySupply.Kaolin);
        var carrier = Assert.Single(world.VehicleState.Vehicles);
        Assert.Equal((mine.TileId, 0), (carrier.Freight.Depot, mine.SourceStock));
        Assert.Contains(carrier.Route[0], world.Map.FindNetworkDocks(mine.Footprint));
        Assert.Equal(0, l.MillAt(Plant).Accounts.Purchases);

        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(save);
        Assert.Equal(mine.TileId, Assert.Single(restored.VehicleState.Vehicles).Freight.Depot);

        world.QueueBulldoze(Source, Source, BulldozeFilter.All);
        world.ExecutePendingCommands();
        Assert.Null(l.SourceAt(Source));
        Assert.Empty(world.VehicleState.Vehicles);
        save.SetLength(0);
        world.Save(save); save.Position = 0;
        restored.Load(save);
    }

    private static RailLine Line(GameWorld world, int from)
    {
        var l = world.Logistics;
        var plan = l.PlanRailway(from, Plant);
        Assert.Null(plan.Problem);
        SimulationWork.Complete(l.AddRailwayWork(plan));
        var line = Assert.Single(l.Railways);
        line.Running = true;
        return line;
    }

    private static void Run(GameWorld world, Func<bool> until)
    {
        for (int i = 0; i < 30 * 120 && !until(); i++) world.Logistics.Update(1d / 30);
        Assert.True(until(), "the train did not get there");
    }

    [Fact]
    public void ATrainCarriesTheSourcesCargoToThePlantForFree()
    {
        using var world = Estate(ForestIndustry.PowerPlant, ForestIndustry.CoalMine);
        var l = world.Logistics;
        var (mine, plant) = (l.SourceAt(Source), l.MillAt(Plant));
        mine.Output = 30;
        var line = Line(world, Source + 1);
        Assert.Equal((mine.TileId, Plant), (line.From, line.To));
        Assert.Empty(l.TimberLines);
        Run(world, () => line.Cargo > 0);
        Assert.Equal(IndustrySupply.Coal, line.Supply);
        Assert.Equal(30, mine.SourceStock + (int)line.Cargo);
        Run(world, () => plant.Coal > 0);
        Run(world, () => line.Returning);
        Assert.Equal((null, 0f), (line.Supply, line.Cargo));
        Assert.Equal(0, plant.Accounts.Purchases);
    }

    [Fact]
    public void OnlyAPlantThatUsesItsCargoPairsWithASource()
    {
        using var world = Estate(ForestIndustry.PowerPlant, ForestIndustry.CoalMine);
        var l = world.Logistics;
        Assert.NotNull(l.PlanRailway(Depot, Source).Problem);
        Assert.True(l.PlaceStack(51), l.Status);
        Assert.NotNull(l.PlanRailway(51, Source).Problem);
        Assert.Null(l.PlanRailway(Source, Plant).Problem);
        using var sawing = Estate(ForestIndustry.Sawmill, ForestIndustry.CoalMine);
        Assert.NotNull(sawing.Logistics.PlanRailway(Source, Plant).Problem);
    }

    [Fact]
    public void ALoadedSourceLineSurvivesASave()
    {
        using var world = Estate(ForestIndustry.PowerPlant, ForestIndustry.CoalMine);
        var mine = world.Logistics.SourceAt(Source);
        mine.Output = 30;
        var line = Line(world, Source);
        Run(world, () => line.Cargo > 0 && line.Position > 0);
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(save);
        var loaded = Assert.Single(restored.Logistics.Railways);
        Assert.Equal((mine.TileId, IndustrySupply.Coal, line.Cargo), (loaded.From, loaded.Supply, loaded.Cargo));
        Assert.Equal(mine.SourceStock, restored.Logistics.SourceAt(Source).SourceStock);
    }
}
