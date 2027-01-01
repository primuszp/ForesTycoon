namespace ForesTycoon.Tests;

public sealed class EconomyFeedbackTests
{
    private static GameWorld Create()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        return world;
    }

    [Fact]
    public void DefaultCreditLetsTheEstateStartOnALoan()
    {
        using var world = Create();
        world.QueueRoadPath(34, 50, false);
        world.QueueRoadPath(50, 66, false);
        world.ExecutePendingCommands();
        Assert.Equal(3, world.RoadCount);
        Assert.True(world.Balance < 0);
        Assert.Equal(Economy.StartingCredit, world.Tuning[Tune.CreditLimit]);
    }

    [Fact]
    public void CreditMustCoverTheWholeStrokeIncludingANewJunctionArm()
    {
        using var world = Create();
        double price = world.Tuning[Tune.AsphaltBuild];
        world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = 3 * price });
        world.QueueRoadPath(34, 50, false);
        world.ExecutePendingCommands();
        Assert.Equal(-2 * price, world.Balance);
        var junction = RoadNetworkPlan.Inspect(world, 50, 51, RoadPaving.Asphalt);
        Assert.Equal(2 * price, junction.Cost);
        Assert.Equal(1, junction.NewTiles);
        Assert.Equal(1, junction.RebuiltTiles);
        world.QueueRoadPath(50, 51, false);
        world.ExecutePendingCommands();
        Assert.Equal(Economy.NoFunds, world.Logistics.Status);
        Assert.Equal(2, world.RoadCount);
        Assert.Equal(RoadEdge.NW, world.Map.GetNetworkEdges(50));
        Assert.Equal(2 * price, world.Expenses);

        world.QueueRoadPath(66, 66, false);
        world.ExecutePendingCommands();
        Assert.Equal(3 * price, world.Expenses);
        world.QueueRoadPath(82, 82, false);
        world.ExecutePendingCommands();
        Assert.Equal(3, world.RoadCount);
        Assert.Equal(3 * price, world.Expenses);
        Assert.Equal(Economy.NoFunds, world.Logistics.Status);
    }

    [Fact]
    public void ALoadedEstateChecksItsOwnBalanceForTrainPurchases()
    {
        using var world = Create();
        double price = world.Tuning[Tune.AsphaltBuild];
        world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = 3 * price });
        world.ExecutePendingCommands();
        using var save = new MemoryStream(); world.Save(save); save.Position = 0; world.Load(save);
        Assert.True(world.Logistics.CanAfford(2 * price));
        world.QueueRoadPath(34, 50, false);
        world.ExecutePendingCommands();
        Assert.Equal(-2 * price, world.Balance);
        Assert.False(world.Logistics.CanAfford(2 * price));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void CreditLineCanBeAFormulaOfTheBalance()
    {
        // A credit line that shrinks as debt grows: a balancing loop authored in the editor, executed by the game.
        const double limit = 3 * RoadCosts.AsphaltBuild;
        var project = GameWorld.DefaultRuleProject();
        var graph = project.Behaviors.Graphs.Single(g => g.Hook == "tuning.CreditLimit");
        graph.Nodes.Add(new BehaviorNode { Id = "balance", Name = "Egyenleg", Operation = BehaviorOperation.NamedValue, Key = "world.balance" });
        graph.Nodes.Add(new BehaviorNode { Id = "limit", Name = "Keret", Operation = BehaviorOperation.Constant, Value = limit });
        graph.Nodes.Add(new BehaviorNode { Id = "credit", Name = "Hitelkeret", Operation = BehaviorOperation.Add, A = "balance", B = "limit" });
        graph.Output = "credit";
        using var world = Create();
        world.QueueRuleProject(project); world.ExecutePendingCommands();
        Assert.Equal(limit, world.Tuning[Tune.CreditLimit], 6);
        world.QueueRoadPath(34, 50, false);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.RoadCount);
        Assert.True(world.Balance < 0);
        // Spending lowered the balance, and with it the credit line evaluated from the same formula.
        Assert.Equal(Math.Max(0, world.Balance + limit), world.Tuning[Tune.CreditLimit], 6);
    }

    [Theory]
    [InlineData("erdoev")]
    [InlineData("kettos-gerinc")]
    [InlineData("palyafutas")]
    [InlineData("opening")]
    [InlineData("tolgyes-fuvar")]
    [InlineData("tolgyes-telepites")]
    public void AShippedSceneChargesForEveryInvestment(string scene)
    {
        // A finite credit line means nothing where an office, planting or a switch is free.
        using var world = WorldLoader.CreateStart(
            Path.Combine(AppContext.BaseDirectory, "Content/Scenes", scene + ".project.json"), enableRendering: false);
        Assert.All(new[] { Tune.ForestryOfficePrice, Tune.ForesterHirePrice, Tune.ForesterWagePerHour, Tune.PlantingCostPerHa, Tune.TendingCostPerHa,
            Tune.BulldozeCostPerTile, Tune.RailFoundationCost, Tune.RailSwitchCost, Tune.FireTruckPrice },
            key => Assert.True(world.Tuning[key] > 0, key.ToString()));
    }
}
