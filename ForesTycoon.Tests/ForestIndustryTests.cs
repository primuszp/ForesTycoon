using ForesTycoon.Editor;
using ForesTycoon.Editor.Core;

namespace ForesTycoon.Tests;

[SpeciesBook]
public class ForestIndustryTests
{
    private static SimulationWorld FlatEstate() =>
        new(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));

    [Theory]
    [InlineData(0, 0, 2)]
    [InlineData(4, 0, 4)]
    [InlineData(0, 4, 4)]
    [InlineData(4, 4, 8)]
    public void PaperRecipesConserveInputsAcrossSplitSteps(int kaolin, int chemicals, int expected)
    {
        var mill = new Sawmill { Kind = ForestIndustry.PaperMill, Stock = 16, Received = 16, Kaolin = kaolin, Chemicals = chemicals };
        mill.Recipe = IndustryRecipe.Read(GameplayProgram.Default, mill.Kind);
        mill.Process(100);
        Assert.Equal(0, mill.Progress);
        Assert.False(mill.Running); // No workers: its chimney does not smoke.
        mill.Labour = 4;
        Assert.True(mill.Running);
        mill.Process(7.75);
        Assert.Equal(0, mill.Output);
        mill.Process(.25);
        Assert.Equal(expected, mill.Output);
        Assert.Equal(8, mill.Processed);
        Assert.Equal(8, mill.Stock);
        Assert.Equal(0, mill.Labour + mill.Chemicals + mill.Kaolin);
        Assert.False(mill.Running);
        mill.Process(100);
        Assert.Equal(expected, mill.Output);
    }

    [Fact]
    public void LiveEditorRecipeDrivesRoadContractsProductionAndReload()
    {
        using var world = FlatEstate();
        world.Forest.Clear();
        world.QueueRoadPath(34, 210, false);
        world.QueuePlaceDepot(67);
        world.QueuePlaceIndustry(195, ForestIndustry.PaperMill);
        world.ExecutePendingCommands();
        var plant = Assert.Single(world.Logistics.Mills);
        Assert.Single(world.Logistics.Depots);
        var document = new EditorDocument();
        document.Load(EditorProjectLoader.Prepare(world.RuleProjectDocument));
        var yieldGraph = document.Behaviors.Draft.Graphs.Single(g => g.Hook == "industry.yield");
        var editor = document.Behaviors.Graphs;
        var node = editor.AddNode(yieldGraph, BehaviorOperation.Constant, "Próba-adag");
        editor.EditNode(yieldGraph, node, n => n.Value = 12);
        editor.SetOutput(yieldGraph, node.Id);
        world.QueueRuleProject(document.Capture());
        world.QueueIndustrySupply(195, IndustrySupply.Labour);
        world.ExecutePendingCommands();
        Assert.Equal(0, plant.Labour);
        var carrier = Assert.Single(world.VehicleState.Vehicles);
        Assert.Equal(8, carrier.CargoAmount);
        Assert.Equal(IndustrySupply.Labour, carrier.Freight.Cargo);
        Drive(world);
        Assert.Equal(8, plant.Labour);

        double spent = world.Expenses;
        world.QueueRoadPath(114, 114, true);
        world.QueueIndustrySupply(195, IndustrySupply.Kaolin);
        world.ExecutePendingCommands();
        Assert.Equal(spent, world.Expenses);
        Assert.Equal(0, plant.Kaolin);

        // Put the test cargo through the same receiver as a road vehicle at its delivery endpoint.
        var vehicle = new Vehicle(55, new[] { 34, 50 }, 1) { SawmillTileId = 195 };
        world.Logistics.Deliver(vehicle, 8);
        world.Logistics.Update(128);
        Assert.Equal(12, plant.Output);
        Assert.Equal(4, plant.Labour);
        world.QueueIndustrySupply(195, IndustrySupply.Export);
        world.ExecutePendingCommands();
        Assert.Equal(0, plant.Shipped);
        world.QueueRoadPath(98, 130, false);
        world.QueueIndustrySupply(195, IndustrySupply.Export);
        world.ExecutePendingCommands();
        Assert.Equal(0, plant.Shipped);
        var shipment = Assert.Single(world.VehicleState.Vehicles);
        double invoice = shipment.Freight.Sale, fee = shipment.Freight.Fee;
        world.QueueIndustrySupply(195, IndustrySupply.Export);
        world.ExecutePendingCommands();
        Assert.Single(world.VehicleState.Vehicles);
        using var inFlight = new MemoryStream();
        world.Save(inFlight);
        using var resumed = FlatEstate();
        inFlight.Position = 0;
        resumed.Load(inFlight);
        double costs = resumed.Logistics.RunningCosts;
        Drive(resumed);
        Assert.Equal(8, resumed.Logistics.Mills[0].Shipped);
        Assert.Equal(invoice, resumed.Logistics.Income);
        Assert.Equal(costs + fee, resumed.Logistics.RunningCosts);
        Drive(world);
        Assert.True(plant.Shipped == 8, world.Logistics.Status);
        Assert.True(world.Logistics.Income > 0);
        using var save = new MemoryStream();
        world.Save(save);
        using var restored = FlatEstate();
        save.Position = 0;
        restored.Load(save);
        var actual = Assert.Single(restored.Logistics.Mills);
        Assert.Equal((plant.Kind, plant.Stock, plant.Labour, plant.Shipped, plant.Output),
            (actual.Kind, actual.Stock, actual.Labour, actual.Shipped, actual.Output));
        Assert.Equal(12, restored.Forest.Gameplay.Evaluate("industry.yield", 1, 0, 0, 0));
    }

    private static void Drive(SimulationWorld world)
    {
        for (int i = 0; i < 20000 && world.VehicleState.Count > 0; i++) {
            world.VehicleState.Update(1d / 30);
            world.Logistics.Update(1d / 30);
        }
        Assert.Empty(world.VehicleState.Vehicles);
        world.Update(1d / 30);
    }

    [Fact]
    public void PowerStationRejectsTimberAndOnlyConsumesCoal()
    {
        using var world = FlatEstate(); world.Forest.Clear();
        world.QueueRoadPath(34, 210, false); world.QueuePlaceDepot(67);
        world.QueuePlaceIndustry(195, ForestIndustry.PowerPlant);
        world.QueueIndustrySupply(195, IndustrySupply.Labour);
        world.QueueIndustrySupply(195, IndustrySupply.Coal);
        world.ExecutePendingCommands();
        var plant = Assert.Single(world.Logistics.Mills);
        Assert.Equal(0, plant.Coal); // on the road
        ContractLorryTests.Arrive(world);
        Assert.Equal(8, plant.Coal);
        Assert.Equal(ForestryLogistics.WoodRejected, world.Logistics.CheckDestination(66, 195, true));
        world.Logistics.Update(128);
        Assert.Equal(0, plant.Coal);
        Assert.Equal(8, plant.Output);
        Assert.Equal(0, plant.Labour + plant.Received + plant.Processed + world.DeliveredTimber);
    }

    [Fact]
    public void SeasonalCalendarAndRepeatedCareRespectTheEditorGraphs()
    {
        var rules = GameplayProgram.Default;
        for (int offset = 0; offset < 12; offset++) {
            var calendar = new ForestWorkCalendar(offset / 12.0);
            int m = calendar.Month;
            Assert.Equal(m is 3 or 4 or 5 or 9 or 10 or 11, calendar.Allows(rules, "forest.plantSeason"));
            Assert.Equal(m is 12 or 1 or 2 or 3, calendar.Allows(rules, "forest.fellSeason"));
            Assert.Equal(m is >= 5 and <= 8, calendar.Allows(rules, "forest.careSeason"));
        }
        using var world = FoundationPersistenceTests.FlatWorld(); world.Forest.Clear();
        world.QueueTuning(new Dictionary<string, double> { ["SeasonalForestry"] = 1 });
        world.QueuePlantForest(34, ForestSpecies.Oak);
        world.QueueTendPlantation(34, 34);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.OutOfSeason, world.LastForestryAction);
        var project = world.RuleProjectDocument;
        foreach (var (hook, value) in new[] { ("forest.plantSeason", 0), ("forest.careSeason", 1) }) {
            var graph = project.Behaviors.Graphs.Single(g => g.Hook == hook);
            graph.Disabled = true; graph.DisabledValue = value;
        }
        world.QueueRuleProject(project);
        world.QueuePlantForestArea(50, 66, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.OutOfSeason, world.LastForestryAction);
        Assert.False(world.Forest.TryGetPlantation(50, out _));
        Assert.True(world.Forest.IndividualTrees.TryGet(34, out var patch));
        float health = patch.Trees[0].Health;
        world.QueueTendPlantation(34, 34); world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.Tended, world.LastForestryAction);
        Assert.Equal(Math.Min(1, health + .08f), patch.Trees[0].Health, 5);
        using var save = new MemoryStream(); world.Save(save); save.Position = 0;
        world.Load(save); world.QueueTendPlantation(34, 34); world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.NoEligiblePlantation, world.LastForestryAction);
    }
}

public partial class FleetTests
{
    [Fact]
    public void WorkingProcessorObservesRationsAndKeepsCollectingGroundLogsOutsideTheSeason()
    {
        var s = Build();
        s.Logistics.Tuning = GameTuning.FromOverrides(new Dictionary<string, double> { ["SeasonalForestry"] = 1 });
        s.Forest.Update(ForestSystem.DefaultSecondsPerYear / 360 * 1.5);
        Assert.False(new ForestWorkCalendar(s.Forest.ForestYear).EvenShift);
        var site = Assert.Single(s.Logistics.Sites);
        var stack = s.Logistics.StackAt(ForestStack);
        Assert.True(s.Logistics.AssignProcessor(Processor(s), stack));
        int trees = s.Forest.IndividualTreeCount;
        Run(s, 60);
        Assert.Equal(trees, s.Forest.IndividualTreeCount);
        var expense = new WorkResult<double>();
        SimulationWork.Complete(s.Logistics.SupplyIndustryWork(site.Tiles[0], IndustrySupply.Food, expense));
        Assert.Equal(8, site.Food);
        Run(s, 60);
        Assert.True(s.Forest.IndividualTreeCount < trees);
        Assert.Equal(5, site.Food);
        Assert.Equal(new ForestWorkCalendar(s.Forest.ForestYear).Day, site.LastFedDay);

        var closed = Build();
        closed.Logistics.Tuning = s.Logistics.Tuning;
        closed.Forest.Update(ForestSystem.DefaultSecondsPerYear / 4); // June
        SimulationWork.Complete(closed.Forest.FellForEditorWork(new[] { Stand[0] }));
        int retained = closed.Forest.IndividualTreeCount;
        Assert.True(closed.Logistics.AssignProcessor(Processor(closed), closed.Logistics.StackAt(ForestStack)));
        // Allow for the grapple to lift and set down each batch between sites.
        for (int tick = 0; tick < 600 * 30; tick++) {
            Run(closed, 1d / 30);
            if (Processor(closed).State == ForestMachineState.Parked &&
                closed.Logistics.StackAt(ForestStack).Volume > 0 && Processor(closed).Cargo == 0) break;
        }
        Assert.Equal(retained, closed.Forest.IndividualTreeCount);
        Assert.True(closed.Logistics.StackAt(ForestStack).Volume > 0);
        Assert.Equal(ForestMachineState.Parked, Processor(closed).State);
        Assert.True(Processor(closed).HasWork);
        // Waiting for the season must not search the whole map in every step.
        Assert.InRange(closed.Logistics.UpdateWork(1.0 / 30).Count(), 1, 60);
    }

    [Fact]
    public void ACutOutlastingTheShiftIsFinishedInsteadOfRestartedEveryOtherDay()
    {
        var s = Build();
        s.Logistics.Tuning = GameTuning.FromOverrides(new Dictionary<string, double> { ["SeasonalForestry"] = 1 });
        double day = ForestSystem.DefaultSecondsPerYear / 360;
        s.Forest.Update(day * 270.5); // December 1, an even shift
        var site = Assert.Single(s.Logistics.Sites);
        Assert.True(s.Logistics.CampOpen(site));
        Assert.True(s.Logistics.AssignProcessor(Processor(s), s.Logistics.StackAt(ForestStack)));
        for (int i = 0; i < 100; i++) { Run(s, 1); s.Forest.Update(day); }
        Assert.True(site.ExtractedVolume > 0);
    }
}
