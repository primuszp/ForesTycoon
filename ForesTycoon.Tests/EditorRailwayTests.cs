using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class EditorRailwayTests
{
    private static GameWorld Estate()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(world.Logistics.PlaceMill(195), world.Logistics.Status);
        return world;
    }

    private static (EditorDocument Document, MapEditorView Map) Open(GameWorld world)
    {
        var project = world.RuleProjectDocument;
        project.World = WorldLoader.CaptureScenario(world);
        var document = new EditorDocument();
        document.Load(project);
        var ui = new EditorUiState();
        ui.Map.StructureTool = StructureTool.Railway;
        var map = new MapEditorView(new(document.Scene, ui,
            (preview, _) => preview.StartScenario(document.World!, document.Capture()),
            (_, _) => throw new InvalidOperationException(), action => { action(); return true; },
            _ => { }, _ => { }, () => true, document.Capture, document.Revision));
        return (document, map);
    }

    [Fact]
    public void ALineCanStartAtAnyTileOfADepot()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceDepot(67);
        world.QueuePlaceIndustry(195, ForestIndustry.PowerPlant); // takes coal, no timber
        world.ExecutePendingCommands();
        var (document, map) = Open(world);
        map.RailwayClick(world, 84);
        var preview = map.PreviewRailway(world, 196);
        Assert.NotNull(preview);
        Assert.Null(preview.Problem);
        map.RailwayClick(world, 196);
        Assert.Empty(world.SceneProblems);
        var line = Assert.Single(world.Logistics.Railways);
        Assert.Equal((67, 195), (line.From, line.To));
        Assert.Empty(world.Logistics.Stacks);
        var saved = Assert.Single(document.Capture().World.Railways);
        Assert.Equal((67, 195), (saved.From, saved.To));
        map.RailwayClick(world, 68); // one line per depot
        Assert.True(document.Capture().World.Railways.Count == 1);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void ClickingAnyMillTileBuildsThePreviewedTrackAndRemovalSurvivesReopening()
    {
        using var world = Estate();
        var (document, map) = Open(world);
        string before = document.PreviewMapKey();
        map.RailwayClick(world, 34); // On the road itself.
        map.RailwayClick(world, 83); // New landing next to the road.
        map.RailwayClick(world, 34); // Invalid destination keeps the landing.
        var preview = map.PreviewRailway(world, 196);
        Assert.NotNull(preview);
        Assert.Null(preview.Problem);
        Assert.Empty(world.Logistics.Stacks);
        Assert.Empty(world.Logistics.Railways);
        Assert.Equal(before, document.PreviewMapKey());
        Assert.False(document.History.CanUndo);

        map.RailwayClick(world, 196);
        Assert.NotEqual(before, document.PreviewMapKey());
        Assert.Empty(world.SceneProblems);
        var line = Assert.Single(world.Logistics.Railways);
        Assert.False(line.Running);
        Assert.Equal(preview.Tiles, line.Tiles);
        Assert.Equal(83, Assert.Single(world.Logistics.Stacks).Tile);
        document.Load(RuleProject.FromJson(document.Capture().ToJson()));
        var scene = document.Scene;
        { var rail = Assert.Single(scene.World.Railways); Assert.Equal((83, 195), (rail.From, rail.To)); }
        map.RemoveRailway(world, 0);
        Assert.Empty(world.Logistics.Railways);
        Assert.Empty(scene.World.Railways);
        Assert.True(document.History.Undo()!.RebuildWorld);
        { var rail = Assert.Single(scene.World.Railways); Assert.Equal((83, 195), (rail.From, rail.To)); }
        Assert.True(document.History.Redo()!.RebuildWorld);
        Assert.Empty(scene.World.Railways);
    }

    [Fact]
    public void ALineInTheCapturedEstateCannotStealTheNextLandingSelection()
    {
        using var world = Estate();
        Assert.True(world.Logistics.PlaceStack(83));
        var existing = world.Logistics.PlanRailway(83, 195);
        Assert.Null(existing.Problem);
        world.Logistics.AddRailway(existing);
        var (document, map) = Open(world);

        map.RailwayClick(world, 83);
        map.RailwayClick(world, 51);
        var plan = map.PreviewRailway(world, 195);
        Assert.Equal(51, plan.From);
        Assert.Empty(document.World!.Railways);
        Assert.False(document.History.CanUndo);
    }

    [Fact]
    public void AnUnreachableMillDoesNotCreateALandingOrAnUndoStep()
    {
        using var world = Estate();
        world.Map.BuildRoadTilePath(128, 143, RoadPaving.Asphalt);
        var (document, map) = Open(world);
        map.RailwayClick(world, 83);
        var plan = map.PreviewRailway(world, 195);
        Assert.NotNull(plan);
        Assert.NotNull(plan.Problem);
        map.RailwayClick(world, 195);
        Assert.Empty(document.World!.Railways);
        Assert.Empty(world.Logistics.Stacks);
        Assert.False(document.History.CanUndo);
    }

    [Fact]
    public void MovingALineReservesOneUndoStepAndCancellingLeavesTheOldLineInPlace()
    {
        using var world = Estate();
        Assert.True(world.Logistics.PlaceStack(83));
        var (document, map) = Open(world);
        map.RailwayClick(world, 83);
        map.RailwayClick(world, 195);
        int created = document.History.Count;
        map.RailwayClick(world, 83); // Already served.
        map.RailwayClick(world, 195);
        map.BeginRailwayEdit(0);
        map.RailwayClick(world, 51);
        map.CancelMapGesture();
        map.RailwayClick(world, 195);
        Assert.Equal(created, document.History.Count);
        Assert.Equal(83, Assert.Single(world.Logistics.Railways).From);
        map.BeginRailwayEdit(0);
        map.RailwayClick(world, 51);
        map.RailwayClick(world, 195);
        Assert.Equal(created + 1, document.History.Count);
        Assert.Equal(51, Assert.Single(world.Logistics.Railways).From);
        Assert.True(document.History.Undo()!.RebuildWorld);
        Assert.Equal(83, Assert.Single(document.World!.Railways).From);
        Assert.True(document.History.Redo()!.RebuildWorld);
        Assert.Equal(51, Assert.Single(document.World.Railways).From);
    }

    [Fact]
    public void OpeningAndResizingASceneKeepsRailwayEndpointsOnlyOnTheOriginalGrid()
    {
        var source = new RuleProject { World = SimulationWorld.DefaultScenario(42, 16) };
        source.World.Railways.Add(new() { From = 147, To = 195 });
        var document = new EditorDocument();
        document.Load(RuleProject.FromJson(source.ToJson()));
        var scene = document.Scene;

        { var rail = Assert.Single(scene.World.Railways); Assert.Equal((147, 195), (rail.From, rail.To)); }
        scene.Resize(32);
        Assert.Empty(scene.World.Railways);
        Assert.True(document.History.Undo()!.RebuildWorld);
        { var rail = Assert.Single(scene.World.Railways); Assert.Equal((147, 195), (rail.From, rail.To)); }
    }
}
