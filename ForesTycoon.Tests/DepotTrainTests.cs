namespace ForesTycoon.Tests;

// Tiles are u * 16 + v. The road runs along v = 2, the depot covers (3..5, 3..5) and the plant (12..13, 3..4).
[SpeciesBook]
public sealed class DepotTrainTests
{
    private const int Depot = 51, Plant = 195, Landing = 99;
    private static readonly int[] Track = [100, 116, 132, 148, 164, 180];

    private static GameWorld Estate(ForestIndustry kind)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceDepot(Depot);
        world.QueuePlaceIndustry(Plant, kind);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Depots);
        Assert.Single(world.Logistics.Mills);
        return world;
    }

    private static void Build(GameWorld world, RailPlan plan)
    {
        Assert.Null(plan.Problem);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
    }

    private static (GameWorld World, RailLine Line, Sawmill Plant) WithLine(ForestIndustry kind)
    {
        var world = Estate(kind);
        var l = world.Logistics;
        Build(world, l.PlanTrack(100, 180));
        Build(world, l.PlanStation(180, Plant));
        Build(world, l.PlanStation(100, 84)); // any tile of the depot
        var line = Assert.Single(l.Railways);
        Assert.Equal((Depot, Plant), (line.From, line.To));
        Assert.Equal(Track, line.Tiles);
        line.Running = true;
        return (world, line, l.Mills[0]);
    }

    private static void Run(GameWorld world, Func<bool> until)
    {
        for (int i = 0; i < 30 * 120 && !until(); i++) world.Logistics.Update(1d / 30);
        Assert.True(until(), "the train did not get there");
    }

    private static void Fill(Sawmill plant, int units) => plant.Labour = plant.Kaolin = plant.Chemicals = plant.Coal = units;

    [Fact]
    public void AWoodStationAndAPlantThatTakesNoWoodAreNotPaired()
    {
        using var world = Estate(ForestIndustry.PowerPlant);
        var l = world.Logistics;
        Assert.True(l.PlaceStack(Landing), l.Status);
        Build(world, l.PlanTrack(100, 180));
        Build(world, l.PlanStation(180, Plant));
        Assert.NotNull(l.PlanStation(100, Landing).Problem);
        Assert.Null(l.PlanStation(100, Depot).Problem);
    }

    // Two separate tracks, each with one station, joined afterwards.
    [Fact]
    public void JoiningTracksOfAWoodStationAndACoalPlantIsRefused()
    {
        using var world = Estate(ForestIndustry.PowerPlant);
        var l = world.Logistics;
        Assert.True(l.PlaceStack(Landing), l.Status);
        Build(world, l.PlanTrack(100, 116));
        Build(world, l.PlanStation(100, Landing));
        Build(world, l.PlanTrack(180, 164));
        Build(world, l.PlanStation(180, Plant));
        Assert.NotNull(l.PlanTrack(116, 164).Problem);
        Assert.Empty(l.Railways);
    }

    // A landing's branch joins the depot's trunk: it becomes a line only when the plant at the end takes timber.
    [Theory]
    [InlineData(ForestIndustry.PaperMill, true)]
    [InlineData(ForestIndustry.PowerPlant, false)]
    public void ATimberBranchOnTheDepotTrunkIsLinkedOnlyToAPlantThatTakesWood(ForestIndustry kind, bool linked)
    {
        var (world, line, _) = WithLine(kind);
        using var __ = world;
        var l = world.Logistics;
        Build(world, l.PlanTrack(148, 152));
        Assert.True(l.PlaceStack(153, railAccess: true), l.Status);
        Build(world, l.PlanStation(152, 153));
        Assert.Equal(linked ? 2 : 1, l.Railways.Count);
        Assert.Equal(linked ? 0 : 1, l.UnfinishedTracks.Count);
        Assert.Contains(line, l.Railways);
    }

    [Fact]
    public void TheTrainBringsTheScarcestSupplyAndPaysForItOnce()
    {
        var (world, line, plant) = WithLine(ForestIndustry.PaperMill);
        using var _ = world;
        (plant.Labour, plant.Kaolin, plant.Chemicals) = (50, 5, 40);
        float timber = world.Logistics.Remaining;
        Run(world, () => line.Cargo > 0);
        Assert.Equal((IndustrySupply.Kaolin, 12f), (line.Supply!.Value, line.Cargo));
        Assert.Equal(12 * 60, plant.Accounts.Purchases);
        Assert.Equal(timber, world.Logistics.Remaining);
        Assert.Equal(12, world.Logistics.InTransit(Plant, IndustrySupply.Kaolin));
        Run(world, () => line.Returning);
        Assert.Equal((50, 17, 40), (plant.Labour, plant.Kaolin, plant.Chemicals));
        Assert.Equal((0f, null), (line.Cargo, line.Supply));
        Assert.Equal(12 * 60, plant.Accounts.Purchases);
        Assert.Equal(0, world.Logistics.InTransit(Plant, IndustrySupply.Kaolin));
    }

    [Fact]
    public void TrainsAndTrucksTogetherNeverOverfillTheStore()
    {
        var (world, line, plant) = WithLine(ForestIndustry.PaperMill);
        using var _ = world;
        int limit = (int)world.Logistics.Gameplay.Evaluate("industry.storageLimit");
        Fill(plant, limit);
        for (int i = 0; i < 300; i++) world.Logistics.Update(1d / 30);
        Assert.Equal((0f, 0d), (line.Cargo, line.Position)); // nothing to bring, nothing to take
        plant.Kaolin = limit - 9;
        Run(world, () => line.Cargo > 0);
        Assert.Equal(9, line.Cargo);
        world.QueueIndustrySupply(Plant, IndustrySupply.Kaolin);
        world.ExecutePendingCommands();
        Assert.Empty(world.VehicleState.Vehicles);
        // Filled up some other way meanwhile: only what fits is unloaded, the rest goes back and is lost.
        plant.Kaolin = limit - 4;
        Run(world, () => line.Returning);
        Assert.Equal((limit, 5f), (plant.Kaolin, line.Cargo));
        Run(world, () => !line.Returning);
        Assert.Equal((0f, null, 0d), (line.Cargo, line.Supply, world.Logistics.Income));
    }

    [Fact]
    public void TheProductComesBackAndIsSoldAtTheDepot()
    {
        var (world, line, plant) = WithLine(ForestIndustry.PaperMill);
        using var _ = world;
        // The stores are full: the train runs empty to fetch the product.
        Fill(plant, (int)world.Logistics.Gameplay.Evaluate("industry.storageLimit"));
        plant.Output = 19.5;
        Run(world, () => line.Returning);
        Assert.Equal((IndustrySupply.Export, 12f, 0L), (line.Supply!.Value, line.Cargo, plant.Shipped));
        // The seven units left are fewer than a truck's order; the train's twelve must not be sold twice.
        world.QueueIndustrySupply(Plant, IndustrySupply.Export);
        world.ExecutePendingCommands();
        Assert.Empty(world.VehicleState.Vehicles);
        Assert.Equal(0, world.Logistics.Income);
        double price = world.Logistics.Gameplay.Evaluate("industry.payout", 12, 1, 0);
        Run(world, () => !line.Returning);
        Assert.Equal((12L, price, price), (plant.Shipped, world.Logistics.Income, plant.Accounts.Sales));
        Assert.Equal((0f, 0d), (line.Cargo, line.Value));
    }

    [Fact]
    public void APlantUnderConstructionGetsItsMaterialsFirst()
    {
        var (world, line, plant) = WithLine(ForestIndustry.PaperMill);
        using var _ = world;
        plant.Works = new IndustrialWorks { MaterialNeeded = 7, WorkRemaining = 1000 };
        Run(world, () => line.Cargo > 0);
        Assert.Equal((IndustrySupply.ConstructionMaterials, 7f), (line.Supply!.Value, line.Cargo));
        Run(world, () => line.Returning);
        Assert.Equal(0, plant.Works.MaterialNeeded);
        Run(world, () => !line.Returning);
        for (int i = 0; i < 300; i++) world.Logistics.Update(1d / 30);
        Assert.Equal((0f, 0d), (line.Cargo, line.Position));
    }

    [Fact]
    public void WithoutFundsNothingIsBought()
    {
        var (world, line, plant) = WithLine(ForestIndustry.PaperMill);
        using var _ = world;
        world.Logistics.CanAfford = _ => false;
        for (int i = 0; i < 300; i++) world.Logistics.Update(1d / 30);
        Assert.Equal((0f, 0d, 0d), (line.Cargo, line.Position, plant.Accounts.Purchases));
    }

    [Fact]
    public void ALoadedDepotTrainSurvivesReloadBothWays()
    {
        var (world, line, plant) = WithLine(ForestIndustry.PaperMill);
        using var _ = world;
        plant.Output = 30;
        plant.Kaolin = plant.Chemicals = 5;
        Reload(() => line.Cargo > 0 && line.Position > 1);
        Reload(() => line.Returning && line.Position < 3);
        Run(world, () => !line.Returning);
        Assert.Equal(12, plant.Shipped);

        void Reload(Func<bool> when)
        {
            Run(world, when);
            var before = (line.Position, line.Cargo, line.Supply, line.Value, line.Returning);
            using var save = new MemoryStream();
            world.Save(save);
            save.Position = 0;
            world.Load(save);
            line = Assert.Single(world.Logistics.Railways);
            plant = world.Logistics.Mills[0];
            Assert.Equal(before, (line.Position, line.Cargo, line.Supply, line.Value, line.Returning));
        }
    }

    [Fact]
    public void AForgedCargoIsRejected()
    {
        var (world, line, _) = WithLine(ForestIndustry.PaperMill);
        using var __ = world;
        Run(world, () => line.Position > 1);
        var good = world.Logistics.Capture();
        var rail = good.Railways[0];
        world.Logistics.Restore(good);
        foreach (var bad in new[] {
            rail with { Supply = IndustrySupply.Food },
            rail with { Supply = IndustrySupply.Export },   // the product only travels back
            rail with { Supply = null },                    // a depot has no timber to send
            rail with { Cargo = 0 },
            rail with { Cargo = 2.5f } })
            Assert.ThrowsAny<Exception>(() => world.Logistics.Restore(good with { Railways = [bad] }));
    }

    [Fact]
    public void ASceneCanStartWithADepotLine()
    {
        using var world = Estate(ForestIndustry.PowerPlant);
        var plan = world.Logistics.PlanRailway(Depot, Plant);
        Assert.Null(plan.Problem);
        var project = world.RuleProjectDocument;
        project.World = WorldLoader.CaptureScenario(world);
        project.World.Railways.Add(new RailwayConnection { From = Depot, To = Plant });
        world.StartScenario(project.World, project);
        Assert.Empty(world.SceneProblems);
        var line = Assert.Single(world.Logistics.Railways);
        Assert.Equal((Depot, Plant), (line.From, line.To));
        Assert.Empty(world.Logistics.Stacks);
        world.Logistics.Restore(world.Logistics.Capture());
    }
}
