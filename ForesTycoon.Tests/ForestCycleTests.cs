namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public class ForestCycleTests
{
    internal static GameWorld Estate(bool connected = true)
    {
        var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        if (connected) Assert.True(world.Logistics.PlaceDepot(67));
        var project = world.RuleProjectDocument;
        project.Tuning["SeasonalForestry"] = 1;
        project.Tuning["ForestWorkReach"] = 2;
        project.Tuning["MinimumServiceCondition"] = .3;
        var care = project.Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason");
        care.Disabled = true;
        care.DisabledValue = 1;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        return world;
    }

    [Fact]
    public void StrictServiceRoadCanBeRepairedEvenWithLightWear()
    {
        using var world = Estate();
        var project = world.RuleProjectDocument;
        project.Tuning["MinimumServiceCondition"] = 1;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        world.Map.SetRoadCondition(130, .999f);
        Assert.True(world.RoadRepairCost(114, 146) > 0);
        world.QueueRoadRepair(114, 146);
        world.QueuePlantForest(164, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(1, world.Map.GetRoadCondition(130));
        Assert.Equal(ForestryActionResult.Planted, world.LastForestryAction);
    }

    [Fact]
    public void IsolatedRoadDoesNotUnlockWorkAndMixedAreaChargesOnlyServedTiles()
    {
        using var world = Estate(false);
        var before = world.Expenses;
        world.QueuePlantForest(164, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.False(world.Forest.TryGetPlantation(164, out _));
        Assert.Equal(before, world.Expenses);
        Assert.True(world.Logistics.PlaceDepot(67));
        world.QueuePlantForestArea(163, 165, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.LastForestryArea.Applied);
        Assert.False(world.Forest.TryGetPlantation(165, out _));
        Assert.Equal(2 * world.TileArea / 10000 * world.Tuning[Tune.PlantingCostPerHa], world.Expenses - before, 4);
    }

    [Fact]
    public void BrokenRoadPreventsCareUntilRepairAndConnectedTrailExtendsReach()
    {
        using var world = Estate();
        world.Map.MarkSkidTrailPath(162, 166);
        world.QueuePlantForest(168, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.Planted, world.LastForestryAction);
        world.Map.SetRoadCondition(130, .1f);
        world.QueueTendPlantation(168, 168);
        world.ExecutePendingCommands();
        Assert.True(world.Forest.TryGetPlantation(168, out var plot));
        Assert.Equal(0, plot.LastCareYear);
        world.QueueRoadRepair(114, 146);
        world.QueueTendPlantation(168, 168);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.Tended, world.LastForestryAction);
    }

    [Fact]
    public void ScheduledPlantingWaitsForTheWholeParcelEvenAcrossReload()
    {
        using var world = Estate();
        Assert.True(world.Logistics.DefineCompartment([164, 180, 181, 165]));
        world.QueueTreatmentPlan(164, 0, [new(CompartmentWork.Plant, 0, (int)ForestSpecies.Oak)]);
        world.QueueTreatmentStep(164, 1);
        world.ExecutePendingCommands();
        Assert.Equal(0, world.Logistics.Plans[1].Issued);
        Assert.Equal(0, world.Forest.PlantationTileCount);
        using var data = new MemoryStream();
        world.Save(data);
        data.Position = 0;
        world.Load(data);
        world.Map.MarkSkidTrailPath(162, 164);
        world.QueueTreatmentStep(164, 1);
        world.ExecutePendingCommands();
        Assert.Equal(1, world.Logistics.Plans[1].Issued);
        Assert.True(world.Forest.PlantationTileCount > 0);
    }

    [Fact]
    public void ClosedFellingSeasonRefusesNewMarksAndReopensFromTheEditorGraph()
    {
        using var world = Estate();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [164] = ForestSpecies.Oak });
        var project = world.RuleProjectDocument;
        var fell = project.Behaviors.Graphs.Single(g => g.Hook == "forest.fellSeason");
        fell.Disabled = true;
        fell.DisabledValue = 0;
        world.QueueRuleProject(project);
        world.QueueHarvestForest(164);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Sites);
        Assert.Equal(ForestryActionResult.OutOfSeason, world.LastForestryAction);
        fell.DisabledValue = 1;
        world.QueueRuleProject(project);
        world.QueueHarvestForest(164);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Sites);
    }
}
