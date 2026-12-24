namespace ForesTycoon.Tests;

[SpeciesBook]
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

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(1, 2)]
    public void ThePanelRefusesPlantingExactlyWhenTheOrderWould(int seasonal, int reach)
    {
        foreach (bool open in new[] { false, true }) {
            using var world = Estate();
            var project = world.RuleProjectDocument;
            project.Tuning["SeasonalForestry"] = seasonal;
            project.Tuning["ForestWorkReach"] = reach;
            var plant = project.Behaviors.Graphs.Single(g => g.Hook == "forest.plantSeason");
            plant.Disabled = true; plant.DisabledValue = open ? 1 : 0;
            world.QueueRuleProject(project);
            world.ExecutePendingCommands();
            world.Map.MarkSkidTrailPath(162, 164);
            Assert.True(world.Logistics.DefineCompartment([164, 180, 181, 165]));
            string blocked = CompartmentPanel.Blocked(world, world.Logistics.CompartmentAt(164), CompartmentWork.Plant);
            world.QueueCompartmentOrder(164, CompartmentWork.Plant, (int)ForestSpecies.Oak);
            world.ExecutePendingCommands();
            Assert.Equal(seasonal > 0 && !open, blocked != null);
            Assert.Equal(blocked == null ? ForestryActionResult.Planted : ForestryActionResult.OutOfSeason, world.LastForestryAction);
        }
    }

    [Fact]
    public void AParcelWithoutAnyRoadSaysSo()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        Assert.True(world.Logistics.DefineCompartment([164, 180, 181, 165]));
        Assert.Contains("Nincs út", CompartmentPanel.Blocked(world, world.Logistics.CompartmentAt(164), CompartmentWork.Tend));
    }

    [Fact]
    public void AnOldProjectWithAnAlgorithmBundleStillOpens()
    {
        string json = RuleProject.CreateDefault().ToJson();
        string old = json.Insert(json.IndexOf('{') + 1, "\"algorithms\": { \"file\": \"old.json\" },");
        Assert.Equal(json, RuleProject.FromProjectJson(old).ToJson());
    }

    [Fact]
    public void IsolatedForestCannotBeMarkedForThinningOrFinalHarvest()
    {
        using var world = Estate();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [164] = ForestSpecies.Oak, [165] = ForestSpecies.Oak });
        world.QueueThinForestArea(165, 165, 30);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.NoAccess, world.LastForestryAction);
        Assert.Empty(world.Logistics.Sites);
        world.QueueHarvestForestArea(164, 165);
        world.ExecutePendingCommands();
        Assert.Equal(new[] { 164 }, Assert.Single(world.Logistics.Sites).Tiles);
        Assert.Equal(2, world.LastForestryArea.TileCount);
        Assert.Equal(1, world.LastForestryArea.Applied);
    }

    [Fact]
    public void GuidedHarvestRectangleDoesNotAuthorizeFellingTheNextPlantation()
    {
        using var world = Estate();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [164] = ForestSpecies.Oak });
        world.QueueHarvestForestArea(163, 164);
        world.ExecutePendingCommands();
        Assert.True(world.Logistics.DesignatedTimber(164) > 0);
        Assert.True(world.Forest.ExtractTimber(164, float.MaxValue) > 0);
        world.QueuePlantForest(164, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.Planted, world.LastForestryAction);
        Assert.True(world.Forest.AvailableTimber(164) > 0);
        Assert.Equal(0, world.Logistics.DesignatedTimber(164));
    }

    [Fact]
    public void ReviewedThinningNeverMarksTreesBeyondRoadReach()
    {
        using var world = Estate();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [164] = ForestSpecies.Oak, [165] = ForestSpecies.Oak });
        var l = world.Logistics;
        Assert.True(l.DefineCompartment([164, 180, 181, 165]));
        var preview = new WorkResult<CompartmentThinningPreview>();
        SimulationWork.Complete(l.PreviewCompartmentThinningWork(l.Compartments[0], 30, preview));
        Assert.Equal(164, Assert.Single(preview.Value.CutTiles));
        world.QueuePreviewedThinning(preview.Value);
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        Assert.Equal(164, Assert.Single(site.Tiles));
        Assert.True(preview.Value.Marks.SetEquals(site.MarkedTrees));
        Assert.Empty(l.PreviewThinning(165, 30).Marks);
    }

    [Fact]
    public void ScheduledHarvestRequiresAccessToTheWholeParcelBeforeAdvancing()
    {
        using var world = Estate();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [164] = ForestSpecies.Oak, [165] = ForestSpecies.Oak });
        Assert.True(world.Logistics.DefineCompartment([164, 180, 181, 165]));
        world.QueueTreatmentPlan(164, 0, [new(CompartmentWork.Harvest, 0)]);
        world.QueueTreatmentStep(164, 1);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.NoAccess, world.LastForestryAction);
        Assert.Empty(world.Logistics.Sites);
        Assert.Equal(0, world.Logistics.Plans[1].Issued);
        world.Map.MarkSkidTrailPath(162, 164);
        world.QueueTreatmentStep(164, 1);
        world.ExecutePendingCommands();
        Assert.Equal(1, world.Logistics.Plans[1].Issued);
        Assert.Equal(2, Assert.Single(world.Logistics.Sites).Tiles.Length);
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
        world.QueueThinForestArea(164, 164, 30);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.ThinningDesignated, world.LastForestryAction);
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [180] = ForestSpecies.Oak }, preserveUnpainted: true);
        fell.DisabledValue = 1;
        world.QueueRuleProject(project);
        world.QueueHarvestForest(180);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.Designated, world.LastForestryAction);
        Assert.Equal(2, world.Logistics.Sites.Count);
    }
}
