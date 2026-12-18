namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class TreatmentPlannerTests
{
    private static GameWorld ForestParcel()
    {
        var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(17, 19, RoadPaving.Dirt); // the machines' way in, beside corner 34
        world.QueueCompartment([34,98,100,68,70,38]);
        world.ExecutePendingCommands();
        foreach (int tile in new[] {34,51,70,85})
            world.Forest.IndividualTrees.Create(tile,new ForestStand(ForestSpecies.Oak,75,.7f,1),world.Forest.ForestYear,42,authoredCount:24);
        return world;
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IndividualChoicesAndPlanProgressSurviveQueuedAndCompletedCheckpoints(bool automatic)
    {
        using var world = ForestParcel();
        var selection = new CompartmentSelection();
        var marking = new StemMarking(automatic, [], []);
        selection.RequestPreview(world, 51, 40, marking, edited => marking = edited);
        while (selection.Advance(world, 34)) { }
        var preview = selection.Preview;
        var stem = preview.Stems.First(t => t.Tile == 70 && preview.Eligible.Contains(t.Id));
        if (automatic) stem = preview.MarkedStems.First(t => t.Tile == 70);
        selection.ToggleStem(stem.Id);
        Assert.Equal(!automatic, preview.Marks.Contains(stem.Id));
        selection.UndoStem();
        Assert.Equal(automatic, preview.Marks.Contains(stem.Id));
        selection.ToggleStem(stem.Id);
        Assert.Contains(stem.Id, automatic ? marking.Keep : marking.Cut);
        Assert.True(preview.CanIssue);
        Assert.DoesNotContain(preview.Stems, t => t.Tile == 85);
        TreatmentStep[] steps = [new(CompartmentWork.Thin,0,40,marking), new(CompartmentWork.Tend,5)];
        world.QueueTreatmentPlan(34,0,steps);
        world.QueueTreatmentTemplate(34,"Tölgyes",steps);
        world.QueueTreatmentStep(51,1,preview);
        world.QueueTreatmentStep(51,1,preview);
        using var stream = new MemoryStream();
        world.Save(stream); stream.Position = 0;
        using var restored = FoundationPersistenceTests.FlatWorld();
        restored.Load(stream); restored.ExecutePendingCommands();
        var plan = restored.Logistics.Plans[1];
        Assert.Equal((2,1), (plan.Revision, plan.Issued));
        Assert.True(marking.Matches(plan.Steps[0].Marking));
        Assert.True(preview.Marks.SetEquals(Assert.Single(restored.Logistics.Sites).MarkedTrees));
        var template = restored.Logistics.PlanTemplates["Tölgyes"];
        Assert.True(new StemMarking(automatic,[],[]).Matches(template[0].Marking ?? StemMarking.Suggested));
        restored.QueueTreatmentStep(34,2); restored.ExecutePendingCommands();
        Assert.Equal(1, restored.Logistics.Plans[1].Issued);
        Assert.Contains("esedékes", restored.Logistics.Status);
        using var after = new MemoryStream();
        restored.Save(after); after.Position = 0;
        using var final = FoundationPersistenceTests.FlatWorld();
        final.Load(after);
        Assert.True(marking.Matches(final.Logistics.Plans[1].Steps[0].Marking));
        Assert.Equal(1,final.Logistics.Plans[1].Issued);
        Assert.True(final.Logistics.PlanTemplates.ContainsKey("Tölgyes"));
        // Editing the remaining sequence preserves the step already issued.
        final.QueueTreatmentPlan(34,2,[new(CompartmentWork.Tend,0)]);
        final.QueueTreatmentStep(34,3);
        final.ExecutePendingCommands();
        Assert.Equal(1,final.Logistics.Plans[1].Issued);
        Assert.Equal(CompartmentWork.Thin,final.Logistics.Plans[1].Steps[0].Work);
    }

    [Fact]
    public void RetainedAndUnavailableStemsAndTileLimitsAreEnforcedAtDispatch()
    {
        using var world = ForestParcel();
        var selection = new CompartmentSelection();
        selection.RequestPreview(world,34,10,new(false, [], []));
        while (selection.Advance(world,34)) { }
        var p = selection.Preview;
        foreach (var t in p.Stems.Where(t => t.Tile == 70 && p.Eligible.Contains(t.Id))) selection.ToggleStem(t.Id);
        Assert.NotEmpty(p.Marks); Assert.False(p.CanIssue);
        world.QueuePreviewedThinning(p); world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Sites);
        Assert.Equal(ForestryActionResult.PreviewChanged,world.LastForestryAction);
        selection.RequestPreview(world,34,40,new(true,[ulong.MaxValue],[]));
        while (selection.Advance(world,34)) { }
        Assert.False(selection.Preview.CanIssue);
        selection.DropUnavailableCuts();
        Assert.True(selection.Preview.CanIssue);
        var old = selection.Preview;
        var candidate = old.MarkedStems[0];
        selection.ToggleStem(candidate.Id); selection.ToggleStem(candidate.Id,true);
        Assert.Equal(StemChoice.Automatic, old.Choice(candidate.Id));
        Assert.Contains(candidate.Id, old.Marks);
    }

    [Fact]
    public void ClosedAreaRequiresOnePerimeterAfterTileRasterization()
    {
        Assert.False(ForestBoundary.HasSinglePerimeter([17,34],16));
        Assert.False(ForestBoundary.HasSinglePerimeter([17,18,19,33,35,49,50,51],16));
        Assert.True(ForestBoundary.HasSinglePerimeter([17,18,19,33,49,50,51],16));
    }

    [Fact]
    public void ReshapingByBrushKeepsTheTreatmentPlanThroughAQueuedSave()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var s = new CompartmentSelection();
        s.Select(world, -1); s.BeginBoundary();
        CompartmentAndFreightTests.Stroke(s, world, 34, 98, 100, 68, 70, 38, 34);
        int anchor = -1;
        CompartmentPanel.ConfirmBoundary(world, s, id => anchor = id); world.ExecutePendingCommands();
        world.QueueTreatmentPlan(anchor, 0, [new(CompartmentWork.Thin, 0, 30)]); world.ExecutePendingCommands();
        s.Select(world, anchor); s.EditBoundary(world);
        CompartmentAndFreightTests.Stroke(s, world, 18);
        CompartmentPanel.ConfirmBoundary(world, s, id => anchor = id);
        using var stream = new MemoryStream(); world.Save(stream); stream.Position = 0;
        using var loaded = FoundationPersistenceTests.FlatWorld(); loaded.Load(stream);
        foreach (var w in new[] { world, loaded }) {
            w.ExecutePendingCommands();
            Assert.Equal(22, Assert.Single(w.Logistics.Compartments).Tiles.Length);
            Assert.Equal(1, w.Logistics.CompartmentAt(18).Number);
            Assert.Equal(1, w.Logistics.Plans[1].Revision);
        }
        s.Select(world, -1); s.BeginBoundary();
        CompartmentAndFreightTests.Stroke(s, world, 200, 201);
        CompartmentPanel.ConfirmBoundary(world, s, _ => throw new Exception("Two tiles are too few"));
        Assert.True(s.Drawing);
    }
}
