namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class CompartmentAndFreightTests
{
    [Fact]
    public void ClickingStartClosesAnEditableBoundaryWithoutSaving()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var selection = new CompartmentSelection();
        selection.Select(world,-1);
        selection.BeginBoundary();
        foreach (int pt in new[]{34,98,102,38,34}) {
            selection.TracePoint(world,pt,true);
            selection.ReleaseStroke(world);
        }
        Assert.True(selection.BoundaryClosed);
        Assert.Equal(4,selection.Corners.Count);
        selection.TracePoint(world,34,true);
        selection.TracePoint(world,35,false);
        selection.ReleaseStroke(world);
        Assert.Equal(35,selection.Corners[0]);
        selection.UndoPoint(world);
        Assert.Equal(34,selection.Corners[0]);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Compartments);
    }

    [Fact]
    public void CompartmentBesideAStationEndNeedsNoRoad()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Logistics.Tracks.Add(new RailLine { From = 0, To = -1, Tiles = [33, 49] });   // a station end at 33
        world.QueueCompartment([34, 66, 68, 36]);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Compartments);
    }

    [Fact]
    public void CompartmentIsDrawnOnlyBesideARoad()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.QueueCompartment([34, 66, 68, 36]);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Compartments);
        Assert.Contains("út vagy vasútállomás", world.Logistics.Status);
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartment([34, 66, 68, 36]);
        world.QueueCompartmentOrder(34, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Compartments);
        Assert.True(world.Forest.TryGetPlantation(51, out _));
    }

    [Fact]
    public void SplitGivesTwoConvexHalvesAndMergeBringsThemBack()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        int rows = world.Map.Settings.TileRows, columns = world.Map.Settings.TileColumns;
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.Map.BuildRoadTilePath(184, 186, RoadPaving.Dirt);
        world.Map.BuildRoadTilePath(146, 150, RoadPaving.Dirt);   // both halves keep a road beside them
        world.QueueCompartment([34, 130, 134, 38]); world.ExecutePendingCommands();   // 7×5 block
        world.QueueCompartment([200, 202, 234]); world.ExecutePendingCommands();      // a third, unrelated one
        var parcel = world.Logistics.Compartments[0];
        var halves = CompartmentSelection.Halves(parcel, columns, rows);
        Assert.NotNull(halves);
        world.QueueSplit(parcel, halves[0].Corners, halves[1].Corners); world.ExecutePendingCommands();
        var l = world.Logistics;
        Assert.Equal(3, l.Compartments.Count);
        Assert.Equal(parcel.Tiles.Length, l.Compartments[0].Tiles.Length + l.Compartments[2].Tiles.Length);
        Assert.All(l.Compartments, p => Assert.True(CompartmentSelection.Convex(p.Corners, rows)));

        l.CompartmentNames[3] = "Fele";
        world.QueueMerge(l.Compartments[2], l.Compartments[1]);   // not touching: refused
        world.ExecutePendingCommands();
        Assert.Equal(3, l.Compartments.Count);
        // Merge #1 with #3 (the split half): #3 goes away, numbers stay 1..N.
        world.QueueMerge(l.Compartments[0], l.Compartments[2]); world.ExecutePendingCommands();
        Assert.Equal(2, l.Compartments.Count);
        Assert.Equal(parcel.Tiles.Order(), l.Compartments[0].Tiles.Order());
        Assert.Equal([1, 2], l.Compartments.Select(p => p.Number));
        Assert.All(parcel.Tiles, t => Assert.Same(l.Compartments[0], l.CompartmentAt(t)));
        Assert.False(l.CompartmentNames.ContainsKey(3));

        using var stream = new MemoryStream(); world.Save(stream); stream.Position = 0;
        using var restored = FoundationPersistenceTests.FlatWorld(); restored.Load(stream);
        Assert.Equal(l.Compartments.Select(p => p.Tiles.Order().ToArray()), restored.Logistics.Compartments.Select(p => p.Tiles.Order().ToArray()));
    }

    [Fact]
    public void GhostRoadToACompartmentIsTheRoadThatGetsBuilt()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(160, 163, RoadPaving.Dirt);
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartment([34, 66, 68, 36]); world.ExecutePendingCommands();
        world.Map.RemoveRoadTilePath(17, 19);   // the compartment loses the road it was drawn beside
        var parcel = world.Logistics.Compartments.Single();
        Assert.True(world.Logistics.AccessOf(parcel).Entrance < 0);
        var plan = RoadNetworkPlan.ToCompartment(world, parcel, RoadPaving.Dirt);
        Assert.NotNull(plan);
        var ghost = Enumerable.Range(0, plan.Overlay.Length).Where(i => plan.Overlay[i] != 0).ToArray();
        world.QueueRoadPath(plan.Roads[0].Start, plan.Roads[0].End, false, plan.Paving);
        world.ExecutePendingCommands();
        Assert.All(ghost, t => Assert.True(world.IsRoadTile(t)));
        Assert.True(world.Logistics.AccessOf(parcel).Entrance >= 0);
    }

    [Fact]
    public void CompartmentStateGoesFromNoRoadToSurveyToDueWork()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartment([34, 66, 68, 36]); world.ExecutePendingCommands();
        world.Map.RemoveRoadTilePath(17, 19);   // the compartment loses the road it was drawn beside
        var parcel = world.Logistics.Compartments.Single();
        Assert.Equal(CompartmentState.NoRoad, world.StateOf(parcel, world.DueWork(parcel)));
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.Logistics.Surveys.Remove(parcel.Number);   // defining measures the stand; without that data it asks for a survey
        Assert.Equal(CompartmentState.NeedsSurvey, world.StateOf(parcel, world.DueWork(parcel)));
        world.RecordStandSurvey(parcel);
        var due = world.DueWork(parcel);
        Assert.Equal(CompartmentWork.Plant, due.Work);
        Assert.Equal(CompartmentState.Due, world.StateOf(parcel, due));
    }

    [Fact]
    public void FreehandSelectionClosesTheConcaveOutlineAndRejectsCrossingsAndOverlap()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        var selection = new CompartmentSelection();
        selection.Select(world,-1); selection.BeginBoundary();
        foreach (int pt in new[]{34,50,66,82,98,99,100,84,68,69,70,54,38})
            selection.AddPoint(world,pt);
        // The wobbly L stroke becomes its convex hull.
        Assert.Equal(new[]{34,98,100,70,38},selection.Corners);
        Assert.Null(selection.Error);
        selection.BeginBoundary();
        foreach (int pt in new[]{34,98,100,36}) selection.AddPoint(world,pt);
        Assert.Null(selection.Error);
        Assert.DoesNotContain(85,selection.DraftTiles);
        var edges = selection.DraftOutline;
        // Every segment joins another in grid space.
        (int,int) Point(int tile,float u,float v) => ((int)Math.Round((tile/16+u)*1000),(int)Math.Round((tile%16+v)*1000));
        Assert.Equal(edges.Select(s=>Point(s.Tile,s.U0,s.V0)).Order(),edges.Select(s=>Point(s.Tile,s.U1,s.V1)).Order());
        int anchor=selection.FinishBoundary(world,world.QueueCompartment);
        world.ExecutePendingCommands(); selection.Select(world,anchor);
        Assert.Equal(edges,selection.Outline);
        selection.BeginBoundary();
        foreach(int pt in new[]{34,51,50}) selection.AddPoint(world,pt);
        Assert.Contains("átfed",selection.Error);
        Assert.Equal(-1,selection.FinishBoundary(world,world.QueueCompartment));
        selection.BeginBoundary();
        foreach(int pt in new[]{136,170,138,168}) selection.AddPoint(world,pt);
        Assert.Null(selection.Error); // the crossing order is untangled by the hull
        Assert.Equal(4,selection.Corners.Count);
        selection.UndoPoint(world);
        Assert.NotEmpty(selection.DraftOutline);
        selection.EndBoundary();
        Assert.Single(world.Logistics.Compartments);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData((int)CompartmentWork.PlanRotation)]
    [InlineData((int)CompartmentWork.PlanConversion)]
    [InlineData((int)CompartmentWork.PlanContinuousCover)]
    public void FullParcelPreviewUsesTheSameStemsAcrossTilesAndAfterQueuedSave(int mode)
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        int[] corners = [34,98,100,68,70,38];
        world.QueueCompartment(corners);
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartmentOrder(34, (CompartmentWork)mode, 40);
        world.ExecutePendingCommands();
        foreach (int tile in new[] {34, 51, 70, 85})
            world.Forest.IndividualTrees.Create(tile, new ForestStand(ForestSpecies.Oak,75,.7f,1),
                world.Forest.ForestYear,42,authoredCount:24);
        var selection = new CompartmentSelection();
        selection.RequestPreview(world, 51, 40);
        while (selection.Advance(world, 70)) { }
        var preview = Assert.IsType<CompartmentThinningPreview>(selection.Preview);
        Assert.Equal(21, preview.Parcel.Tiles.Length);
        Assert.Equal(72, preview.Stems.Count);
        Assert.Equal(new[]{34,51,70}, preview.MarkedStems.Select(s=>s.Tile).Distinct().Order().ToArray());
        Assert.True(preview.Marks.SetEquals(preview.MarkedStems.Select(s=>s.Id)));
        Assert.True(preview.Marks.SetEquals(preview.Stems.Where(s=>preview.Marks.Contains(s.Id)).Select(s=>s.Id)));
        Assert.DoesNotContain(preview.Stems,s=>s.Tile==85);
        Assert.Empty(world.Logistics.Sites);
        Assert.Empty(world.Logistics.LastSelection);
        world.QueuePreviewedThinning(preview);
        using var stream = new MemoryStream(); world.Save(stream); stream.Position=0;
        using var restored = FoundationPersistenceTests.FlatWorld(); restored.Load(stream); restored.ExecutePendingCommands();
        Assert.True(preview.Marks.SetEquals(Assert.Single(restored.Logistics.Sites).MarkedTrees));
        selection.Select(world,85);
        Assert.Null(selection.Preview);
    }

    [Fact]
    public void CompartmentNamesAreTrimmedResetAndSurviveSave()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartment([34,98,100,68,70,38]); world.ExecutePendingCommands();
        var parcel = Assert.Single(world.Logistics.Compartments);
        Assert.Equal("1. részlet", world.Logistics.CompartmentName(1));
        world.QueueCompartmentRename(parcel, "  Tölgyes-dűlő a patak mentén, a régi vadászház alatt  "); world.ExecutePendingCommands();
        Assert.Equal(ForestryLogistics.NameLength, world.Logistics.CompartmentName(1).Length);
        world.QueueCompartmentRename(parcel, "Tölgyes-dűlő"); world.ExecutePendingCommands();
        using var stream = new MemoryStream(); world.Save(stream); stream.Position = 0;
        using var restored = FoundationPersistenceTests.FlatWorld(); restored.Load(stream); restored.ExecutePendingCommands();
        Assert.Equal("Tölgyes-dűlő", restored.Logistics.CompartmentName(1));
        restored.QueueCompartmentRename(restored.Logistics.Compartments[0], " "); restored.ExecutePendingCommands();
        Assert.Equal("1. részlet", restored.Logistics.CompartmentName(1));
    }

    [Fact]
    public void PreviewSkipsOccupiedTilesAndRejectsChangedMarksWithoutPartialWork()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        foreach (int tile in new[]{34,51,70})
            world.Forest.IndividualTrees.Create(tile,new ForestStand(ForestSpecies.Oak,75,.7f,1),world.Forest.ForestYear,42,authoredCount:24);
        world.QueueHarvestForest(34);
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartment([34,98,100,68,70,38]); world.ExecutePendingCommands();
        var selection = new CompartmentSelection(); selection.RequestPreview(world,51,40);
        while (selection.Advance(world,51)) { }
        var preview = selection.Preview;
        Assert.Equal(1,preview.OccupiedTiles);
        Assert.DoesNotContain(preview.MarkedStems,s=>s.Tile==34);
        Assert.Contains(preview.MarkedStems,s=>s.Tile==70);
        world.QueueHarvestForest(70); world.QueuePreviewedThinning(preview); world.ExecutePendingCommands();
        Assert.Contains("megváltozott",world.Logistics.Status);
        Assert.Equal(ForestryActionResult.PreviewChanged,world.LastForestryAction);
        Assert.Null(world.Logistics.SiteAt(51));
        Assert.Equal(2,world.Logistics.Sites.Count);
    }

    [Fact]
    public void EditableSelectionPlanSurvivesSceneAndSaveAndProtectsTheStand()
    {
        using var seed = FoundationPersistenceTests.FlatWorld();
        var project = seed.RuleProjectDocument;
        project.World = SimulationLoader.CaptureScenario(seed);
        project.World.Compartments.Add([34, 66, 68, 36]);
        project.World.StandTreatments = new() { [34] = new(true, 40) };
        var limit = project.Behaviors.Graphs.Single(g => g.Hook == "forest.selectionLimit");
        limit.Nodes.Single().Value = 15;
        project = RuleProject.FromJson(project.ToJson());
        using var world = SimulationLoader.CreateProject(project);
        Assert.Equal(new StandTreatment(true, 40), world.Logistics.TreatmentAt(51));
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.Forest.Clear();
        world.Forest.IndividualTrees.Create(51, new ForestStand(ForestSpecies.Oak, 75, .7f, 1), world.Forest.ForestYear, 42, authoredCount: 24);
        var preview = world.Logistics.PreviewThinning(51, 40);
        Assert.NotEmpty(preview.Marks);
        Assert.InRange(preview.Survey.MarkedPercent, .001, 15);
        world.QueueCompartmentOrder(51, CompartmentWork.Harvest);
        world.QueueCompartmentOrder(51, CompartmentWork.ApplyTreatment);
        using var stream = new MemoryStream();
        world.Save(stream);
        stream.Position = 0;
        using var loaded = FoundationPersistenceTests.FlatWorld();
        loaded.Load(stream);
        loaded.ExecutePendingCommands();
        Assert.Equal(new StandTreatment(true, 40), loaded.Logistics.TreatmentAt(51));
        Assert.True(preview.Marks.SetEquals(Assert.Single(loaded.Logistics.Sites).MarkedTrees));
    }

    [Fact]
    public void ConcaveBoundaryOwnsOnlyItsTilesAcrossPlantingCareAndEditorCapture()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        int[] corners = [34, 98, 100, 68, 70, 38];
        var document = new EditorDocument();
        var authored = world.RuleProjectDocument;
        authored.World = SimulationLoader.CaptureScenario(world);
        document.Load(EditorProjectLoader.Prepare(authored));
        document.Scene.EditWorld(scene => scene.Compartments.Add(corners));
        var project = document.Capture();
        Assert.Equal(corners, RuleProject.FromJson(project.ToJson()).World.Compartments.Single());
        using var sandbox = SimulationLoader.CreateProject(project);
        Assert.Equal(corners, Assert.Single(sandbox.Logistics.Compartments).Corners);
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt);
        world.QueueCompartment(corners);
        world.QueueCompartment([51, 85, 53, 83]); // self-intersection
        world.QueueCompartment([34, 50, 51]); // overlap
        world.QueueCompartmentOrder(51, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        var parcel = Assert.Single(world.Logistics.Compartments);
        Assert.Equal(21, parcel.Tiles.Length);
        Assert.Null(world.Logistics.CompartmentAt(85));
        Assert.False(world.Forest.TryGetPlantation(85, out _));
        Assert.True(world.LastForestryArea.Applied > 0);
        double plantedCost = world.LastForestryArea.Applied * world.TileArea / 10000 * world.Tuning[Tune.PlantingCostPerHa];
        Assert.Equal(plantedCost, world.Expenses, 7);
        var rules = world.RuleProjectDocument;
        rules.Tuning["TendingCostPerHa"] = 275;
        var season = rules.Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason");
        season.Disabled = true; season.DisabledValue = 1;
        world.QueueRuleProject(rules);
        world.QueueCompartmentOrder(34, CompartmentWork.Tend);
        world.ExecutePendingCommands();
        Assert.True(world.LastForestryArea.Applied > 0);
        double paid = plantedCost + world.LastForestryArea.Applied * world.TileArea / 10000 * 275;
        Assert.Equal(paid, world.Expenses, 7);
        world.QueueCompartmentOrder(34, CompartmentWork.Tend);
        world.ExecutePendingCommands();
        Assert.Equal(0, world.LastForestryArea.Applied);
        Assert.Equal(paid, world.Expenses, 7);
        var captured = SimulationLoader.CaptureScenario(world);
        Assert.Empty(captured.Compartments);
        rules.World = captured;
        using var restored = SimulationLoader.CreateProject(rules);
        Assert.Equal(parcel.Tiles, Assert.Single(restored.Logistics.Compartments).Tiles);
        Assert.True(restored.Forest.TryGetPlantation(51, out var planting));
        Assert.True(planting.LastCareYear > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleTrailEntranceServesTreesAcrossAnUnroadedCompartment(bool thinning)
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [138] = ForestSpecies.Oak, [139] = ForestSpecies.Oak });
        world.QueueRoadPath(34, 210, false);
        world.QueuePlaceDepot(67);
        world.QueueSkidTrailPath(130, 135, false);
        world.QueueStackSite(151, false);
        world.Map.BuildRoadTilePath(183, 184, RoadPaving.Dirt);
        world.QueueCompartment([135, 167, 170, 138]);
        world.ExecutePendingCommands();
        world.Map.RemoveRoadTilePath(183, 184);   // drawn beside a road that is gone: the trail is the only way in
        world.QueueCompartmentOrder(137, thinning ? CompartmentWork.Thin : CompartmentWork.Harvest, thinning ? 30 : 0);
        world.ExecutePendingCommands();
        var site = Assert.Single(world.Logistics.Sites);
        Assert.Equal(1, site.CompartmentNumber);
        Assert.Equal(new[] { 138 }, site.Tiles);
        Assert.NotEmpty(site.MarkedTrees);
        Assert.True(world.Forest.IndividualTrees.TryGet(138, out var patch));
        Assert.True(world.Forest.IndividualTrees.TryGet(139, out var outside));
        var untouched = outside.Trees.Take(outside.Count).Select(t => t.Id).ToArray();
        world.Forest.IndividualTrees.RecruitIntoGap(patch, 138, ForestSpecies.Oak, .2f, .2f, 1, world.Forest.ForestYear, 1, 42, world.Forest.ResponseRules);
        ulong recruit = patch.Trees[patch.Count - 1].Id;
        var processor = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueSendVehicle(processor.Id, 151, -1, false);
        world.ExecutePendingCommands();
        Assert.True(processor.Working, world.Logistics.Status);
        var stack = world.Logistics.StackAt(151);
        for (int i = 0; i < 30000 && stack.Volume < site.InitialVolume - .001; i++) world.Logistics.Update(1d / 30);
        Assert.Equal(site.InitialVolume, stack.Volume, 3);
        Assert.Equal(site.MarkedTrees.Order(), patch.Stumps.Select(s => s.Felled.Id).Order());
        Assert.Contains(patch.Trees.Take(patch.Count), tree => tree.Id == recruit);
        Assert.Equal(untouched, outside.Trees.Take(outside.Count).Select(t => t.Id));
        Assert.False(world.Map.IsNetworkTile(137));
    }

    [Fact]
    public void LargeEarthworksAndRoadBypassPreserveTheMovingLoad()
    {
        const int size = 64;
        static int Tile(int x, int y) => x * size + y;
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(size + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueTuning(new Dictionary<string, double>(ClassicPace.Overrides) { ["CreditLimit"] = Economy.UnlimitedCredit }); // earthworks, not money or pace
        int start = Tile(3, 6), end = Tile(55, 6), mill = Tile(53, 7);
        world.QueueRoadPath(start, end, false);
        world.QueuePlaceDepot(Tile(5, 7));
        world.QueuePlaceIndustry(mill, ForestIndustry.PaperMill);
        world.QueueIndustrySupply(mill, IndustrySupply.Kaolin);
        world.ExecutePendingCommands();
        var truck = Assert.Single(world.VehicleState.Vehicles);
        for (int i = 0; i < 150; i++) world.VehicleState.Update(1d / 30);
        Assert.True(truck.RoutePosition > 0);
        world.QueueRoadPath(Tile(28, 6), Tile(28, 6), true);
        world.QueueElevationEdit(world.Map.GetNode(33, 36).Id, 1, 15, 2);
        world.ExecutePendingCommands();
        world.Logistics.Update(.1);
        Assert.True(world.Map.Nodes.Count(n => n.W != 4) > 300);
        Assert.True(truck.RouteBlocked);
        double stopped = truck.RoutePosition;
        world.VehicleState.Update(2);
        Assert.Equal(stopped, truck.RoutePosition);
        Assert.Equal(8, truck.CargoAmount);
        Assert.Equal(0, world.Logistics.Mills[0].Kaolin);
        int a = Tile(23, 6), b = Tile(23, 10), c = Tile(33, 10), d = Tile(33, 6);
        world.QueueRoadPath(a, b, false);
        world.QueueRoadPath(b, c, false);
        world.QueueRoadPath(c, d, false);
        world.ExecutePendingCommands();
        world.Logistics.Update(.1);
        Assert.False(truck.RouteBlocked);
        Assert.Contains(b, truck.Route);
        Assert.DoesNotContain(Tile(28, 6), truck.Route);
        for (int i = 0; i < 30000 && world.VehicleState.Count > 0; i++) {
            world.VehicleState.Update(1d / 30);
            world.Logistics.Update(1d / 30);
        }
        Assert.Empty(world.VehicleState.Vehicles);
        Assert.Equal(8, world.Logistics.Mills[0].Kaolin);
    }
}
