using OpenTK.Windowing.GraphicsLibraryFramework;

namespace ForesTycoon.Tests;

public class WorldInteractionControllerTests
{
    [Fact]
    public void CompartmentToolSamplesOnlyDuringThePrimaryStroke()
    {
        var target = new RecordingWorld { HoveredTileId = 34 };
        var points = new List<(int Tile, bool First)>();
        var input = new WorldInteractionController(target) { CompartmentPoint = (tile, first) => points.Add((tile, first)) };
        input.SelectTool(TerrainEditTool.Compartment);
        input.UpdateGesture();
        input.BeginPrimaryGesture();
        target.HoveredTileId = 51;
        input.UpdateGesture();
        Assert.True(input.EndPrimaryGesture(false));
        target.HoveredTileId = 70;
        input.UpdateGesture();
        Assert.Equal(new[]{(34,true),(51,false)},points);
    }

    [Fact]
    public void CompartmentStrokeReleasesOverHudOnlyWhenItStartedOnTerrain()
    {
        var target = new RecordingWorld();
        int releases = 0;
        var controller = new WorldInteractionController(target) { CompartmentReleased = () => releases++ };
        controller.SelectTool(TerrainEditTool.Compartment);
        var input = new GameSceneInput(new(), (x,_) => target.HoveredTileId=x, (_,_)=>{}, ()=>{}, ()=>{}, (_,_,_)=>{});
        input.Down(controller, MouseButton.Left, 34, 0, 100, false);
        input.Move(controller, 35, 0, 100, false);
        input.Up(controller, MouseButton.Left, 36, 0, false, true);
        Assert.Equal(1,releases);
        Assert.Equal(35,target.HoveredTileId);
        input.Down(controller, MouseButton.Left, 90, 0, 100, true);
        input.Up(controller, MouseButton.Left, 92, 0, false, false);
        Assert.Equal(1,releases);
        input.Down(controller, MouseButton.Left, 70, 0, 100, false);
        input.Up(controller, MouseButton.Left, 72, 0, false, false);
        Assert.Equal(2,releases); Assert.Equal(72,target.HoveredTileId);
    }

    [Fact]
    public void HoveringAForestryToolOverACompartmentLightsTheWholeCompartmentOnce()
    {
        var target = new RecordingWorld { HoveredTileId = 5, Compartment = [34, 35, 51] };
        var input = new WorldInteractionController(target);
        input.SelectTool(TerrainEditTool.HarvestForest);
        target.Events.Clear();
        input.UpdateGesture();
        Assert.DoesNotContain(target.Events, e => e.StartsWith("forestry-preview"));
        target.HoveredTileId = 34; input.UpdateGesture();
        target.HoveredTileId = 35; input.UpdateGesture();
        Assert.Equal(new[] { "forestry-preview:34:34:True" }, target.Events.Where(e => e.StartsWith("forestry-preview")));
        target.HoveredTileId = 5; input.UpdateGesture();
        Assert.Equal("forestry-clear", target.Events[^1]);
    }

    [Fact]
    public void ThinningClickPreviewsTheParcelWhileDragStillIssuesAnAreaOrder()
    {
        var target = new RecordingWorld { HoveredTileId = 34 };
        var input = new WorldInteractionController(target) { PreviewThinning = (from,to,percent) => from==to && from==34 && percent==30 };
        input.SelectTool(TerrainEditTool.ThinForest);
        input.BeginPrimaryGesture();
        input.EndPrimaryGesture(false);
        Assert.DoesNotContain("thin:34:34:30",target.Events);
        input.BeginPrimaryGesture();
        target.HoveredTileId = 51;
        input.EndPrimaryGesture(false);
        Assert.Contains("thin:34:51:30",target.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PassingPlaceGestureUsesPreviewEndpointsForBuildingAndRemoval(bool remove)
    {
        var target = new RecordingWorld { HoveredTileId = 0 };
        var input = new WorldInteractionController(target) { RemovePassingPlace = remove };
        input.SelectTool(TerrainEditTool.PassingPlace);
        input.BeginPrimaryGesture();
        target.HoveredTileId = 6;
        input.UpdateGesture();
        Assert.True(input.EndPrimaryGesture(false));
        Assert.Contains($"passing-preview:0:6:{remove}", target.Events);
        Assert.Contains($"passing:0:6:{remove}", target.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MaintenanceGestureSelectsOrReleasesThePreviewedEndpoints(bool remove)
    {
        var target = new RecordingWorld { HoveredTileId = 18 };
        var input = new WorldInteractionController(target) { RemoveMaintenance = remove };
        input.SelectTool(TerrainEditTool.RoadMaintenance);
        input.BeginPrimaryGesture();
        target.HoveredTileId = 54;
        input.UpdateGesture();
        Assert.True(input.EndPrimaryGesture(false));
        Assert.Contains("managed-preview:18:54", target.Events);
        Assert.Contains($"manage:18:54:{!remove}", target.Events);
    }

    [Fact]
    public void ReleaseAfterMapReplacementCannotApplyThePreviousClick()
    {
        var target = new RecordingWorld { HoveredTileId = 10 };
        var interaction = new WorldInteractionController(target);
        interaction.SelectTool(TerrainEditTool.PlaceDepot);
        var input = new GameSceneInput(new(), (_, _) => { }, (_, _) => { }, () => { }, () => { }, (_, _, _) => { });
        input.Down(interaction, MouseButton.Left, 8, 9, 100, false);
        input.Reset(interaction);
        target.HoveredTileId = 32;
        input.Up(interaction, MouseButton.Left, 8, 9, false, false);
        Assert.DoesNotContain(target.Events, e => e.StartsWith("depot:"));
        input.Down(interaction, MouseButton.Left, 8, 9, 100, false);
        input.Up(interaction, MouseButton.Left, 8, 9, false, false);
        Assert.Contains("depot:32", target.Events);
    }

    [Fact]
    public void TerrainTool_QueuesValidatedBrushCommand()
    {
        RecordingWorld world = new RecordingWorld { SelectedNodeId = 42 };
        WorldInteractionController controller = new WorldInteractionController(world)
        {
            BrushSize = 3,
            BrushStrength = 2
        };
        controller.SelectTool(TerrainEditTool.Lower);

        bool consumed = controller.EndPrimaryGesture(hasHoveredNode: true);

        Assert.True(consumed);
        Assert.Equal("elevation:42:-1:2:2", world.Events[^1]);
    }

    [Fact]
    public void RoadGesture_PreviewsAndCommitsByStableTileIds()
    {
        RecordingWorld world = new RecordingWorld { HoveredTileId = 10 };
        WorldInteractionController controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.Road);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 15;

        controller.UpdateGesture();
        bool consumed = controller.EndPrimaryGesture(hasHoveredNode: false);

        Assert.True(consumed);
        // Cancelling a gesture clears both previews; only the road half is asserted here.
        Assert.Equal(new[] { "road:10:15:False" },
            world.Events.FindAll(e => e.StartsWith("road:")));
        Assert.Contains("preview:10:15:False", world.Events);
        Assert.False(controller.IsRoadDragging);
    }

    [Fact]
    public void RoadStrokesChainFromTheLastEndUntilEscapeOrAToolChange()
    {
        var world = new RecordingWorld { HoveredTileId = 10 };
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.Road);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 15;
        controller.UpdateGesture();
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.True(controller.IsChaining);
        Assert.Equal(15, controller.StrokeAnchor);

        // Before the next press the stroke already hangs from the last end.
        world.HoveredTileId = 45;
        controller.UpdateGesture();
        Assert.Equal("preview:15:45:False", world.Events[^1]);
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.Equal(new[] { "road:10:15:False", "road:15:45:False" }, world.Events.FindAll(e => e.StartsWith("road:")));
        Assert.Equal(45, controller.ChainTileId);

        Assert.True(controller.EndChain());
        Assert.False(controller.EndChain());
        world.HoveredTileId = 60;
        controller.BeginPrimaryGesture();
        Assert.Equal(60, controller.RoadDragStartTileId);
        controller.CancelGesture();

        // A single click starts nothing to chain from, and switching tools drops the chain.
        controller.ChainRoads = true;
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.False(controller.IsChaining);
        controller.BeginPrimaryGesture(); world.HoveredTileId = 62; controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.True(controller.IsChaining);
        controller.SelectTool(TerrainEditTool.RoadRemove);
        Assert.False(controller.IsChaining);
    }

    [Fact]
    public void RailStrokesChainFromTheLastEndLikeRoads()
    {
        var world = new RecordingWorld { HoveredTileId = 10 };
        var picks = new List<(int, int)>();
        var controller = new WorldInteractionController(world) { RailPicked = (a, b) => picks.Add((a, b)) };
        controller.SelectTool(TerrainEditTool.RailTrack);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 15;
        controller.UpdateGesture();
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.True(controller.IsChaining);
        Assert.Equal(15, controller.StrokeAnchor);

        world.HoveredTileId = 45;
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.Equal(new[] { (10, 15), (15, 45) }, picks);
        Assert.True(controller.EndChain());
    }

    [Fact]
    public void ChainingCanBeTurnedOff()
    {
        var world = new RecordingWorld { HoveredTileId = 10 };
        var controller = new WorldInteractionController(world) { ChainRoads = false };
        controller.SelectTool(TerrainEditTool.Road);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 15;
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.False(controller.IsChaining);
    }

    [Fact]
    public void FirstStepPicksTheBendAndTabFlipsIt()
    {
        var world = new RecordingWorld { HoveredTileId = 22 };
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.Road);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 23; // one step along v
        controller.UpdateGesture();
        Assert.Equal(RoadBend.VFirst, controller.Bend);
        world.HoveredTileId = 57; // the hand wanders; the first step still decides
        controller.UpdateGesture();
        Assert.Equal(RoadBend.VFirst, controller.Bend);
        Assert.Equal(RoadBend.VFirst, world.PreviewBend);

        Assert.True(controller.FlipBend());
        Assert.Equal(RoadBend.UFirst, controller.Bend);
        Assert.Equal(RoadBend.UFirst, world.PreviewBend);
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.Equal(RoadBend.UFirst, world.QueuedBend);

        // Back on the anchor the hand may choose again.
        world.HoveredTileId = 57;
        controller.UpdateGesture();
        Assert.Equal(RoadBend.Natural, controller.Bend);
        world.HoveredTileId = 67;
        controller.UpdateGesture();
        Assert.Equal(RoadBend.UFirst, controller.Bend);
        controller.CancelGesture();
        Assert.False(controller.FlipBend());
    }

    [Fact]
    public void TabTurnsADepotPlanUntilAnotherToolIsChosen()
    {
        var world = new RecordingWorld { HoveredTileId = 22 };
        var controller = new WorldInteractionController(world);
        Assert.False(controller.RotateBuilding());
        controller.SelectTool(TerrainEditTool.PlaceDepot);
        Assert.Equal(0, controller.Front);
        foreach (int front in new[] { 1, 2, 3, 4, 1, 2 }) {
            Assert.True(controller.RotateBuilding());
            Assert.Equal(front, controller.Front);
        }
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.Contains("depot:22:2", world.Events);
        controller.SelectTool(TerrainEditTool.PlaceParking);
        Assert.Equal(0, controller.Front);
        controller.SelectTool(TerrainEditTool.PlaceSawmill);
        Assert.True(controller.RotateBuilding());
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.Contains("plant:22:1", world.Events);
    }

    [Fact]
    public void RemovalConfirmsTheBendItPreviewed()
    {
        var world = new RecordingWorld { HoveredTileId = 22 };
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.RoadRemove);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 23;
        controller.UpdateGesture();
        world.HoveredTileId = 57;
        controller.EndPrimaryGesture(hasHoveredNode: false);
        Assert.False(controller.IsChaining);
        Assert.True(controller.ConfirmPending());
        Assert.Equal(RoadBend.VFirst, world.QueuedBend);
    }

    [Fact]
    public void ToolChange_CancelsActiveRoadGesture()
    {
        RecordingWorld world = new RecordingWorld { HoveredTileId = 7 };
        WorldInteractionController controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.RoadRemove);
        controller.BeginPrimaryGesture();

        controller.SelectTool(TerrainEditTool.Inspect);

        Assert.False(controller.IsRoadDragging);
        Assert.Contains("clear", world.Events);
    }

    [Theory]
    [InlineData((int)TerrainEditTool.PlantForest, "plant:23:Spruce")]
    [InlineData((int)TerrainEditTool.ThinForest, "thin:23:23:30")]
    [InlineData((int)TerrainEditTool.HarvestForest, "harvest:23")]
    public void ForestryTool_QueuesTileCommandOnClick(int toolValue, string expected)
    {
        RecordingWorld world = new RecordingWorld { HoveredTileId = 23 };
        WorldInteractionController controller = new WorldInteractionController(world)
        {
            PlantingSpecies = ForestSpecies.Spruce
        };
        controller.SelectTool((TerrainEditTool)toolValue);

        bool consumed = controller.EndPrimaryGesture(hasHoveredNode: false);

        Assert.True(consumed);
        if (controller.ActiveTool == TerrainEditTool.HarvestForest) {
            Assert.DoesNotContain(expected, world.Events);
            Assert.True(controller.ConfirmPending());
        }
        Assert.Contains(expected, world.Events);
    }

    [Fact]
    public void ForestryDrag_PreviewsTheParcelAndPlantsItAsOneAreaCommand()
    {
        RecordingWorld world = new RecordingWorld { HoveredTileId = 10 };
        WorldInteractionController controller = new WorldInteractionController(world)
        {
            PlantingSpecies = ForestSpecies.Beech
        };
        controller.SelectTool(TerrainEditTool.PlantForest);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 42;
        controller.UpdateGesture();

        bool consumed = controller.EndPrimaryGesture(hasHoveredNode: false);

        Assert.True(consumed);
        Assert.Contains("forestry-preview:10:42:False", world.Events);
        Assert.Contains("plant-area:10:42:Beech", world.Events);
        Assert.DoesNotContain(world.Events, e => e.StartsWith("plant:"));
        Assert.False(controller.IsForestryDragging);
    }

    [Fact]
    public void ForestryDrag_FallsBackToASingleTileWhenTheGestureNeverMoved()
    {
        RecordingWorld world = new RecordingWorld { HoveredTileId = 8 };
        WorldInteractionController controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.HarvestForest);
        controller.BeginPrimaryGesture();

        controller.EndPrimaryGesture(hasHoveredNode: false);

        Assert.DoesNotContain("harvest:8", world.Events);
        Assert.True(controller.ConfirmPending());
        Assert.Contains("harvest:8", world.Events);
        Assert.DoesNotContain(world.Events, e => e.StartsWith("harvest-area:"));
    }

    [Fact]
    public void RemovalWaitsAtTheActualReleasePoint()
    {
        var world = new RecordingWorld();
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.RoadRemove);
        var input = new GameSceneInput(new(), (x,_) => world.HoveredTileId=x, (_,_)=>{}, ()=>{}, ()=>{}, (_,_,_)=>{});
        input.Down(controller, MouseButton.Left, 10, 0, 100, false);
        input.Up(controller, MouseButton.Left, 42, 0, false, false);
        Assert.DoesNotContain(world.Events, e => e.StartsWith("road:"));
        Assert.Contains("preview:10:42:True", world.Events);
        world.HoveredTileId = 22;
        controller.UpdateGesture();
        Assert.True(controller.ConfirmPending());
        Assert.False(controller.ConfirmPending());
        Assert.Equal(["road:10:42:True"],world.Events.Where(e => e.StartsWith("road:")));
    }

    [Fact]
    public void StaleOrCancelledSelectionsNeverDispatch()
    {
        var world = new RecordingWorld { HoveredTileId = 12 };
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.RoadRemove);
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(false);
        world.NavigationVersion++;
        Assert.False(controller.ConfirmPending());
        controller.SelectTool(TerrainEditTool.HarvestForest);
        controller.EndPrimaryGesture(false);
        world.Compartment = [12,13];
        Assert.False(controller.ConfirmPending());
        controller.EndPrimaryGesture(false);
        controller.CancelGesture();
        Assert.False(controller.ConfirmPending());
        controller.EndPrimaryGesture(false);
        controller.SelectTool(TerrainEditTool.Inspect);
        Assert.False(controller.ConfirmPending());
        Assert.DoesNotContain(world.Events,e => e.StartsWith("harvest") || e.StartsWith("road:"));
    }

    [Fact]
    public void HarvestKeepsRectangleWhenCursorMovesAcrossAnotherParcel()
    {
        var world = new RecordingWorld { HoveredTileId = 12, Compartment = [12,13,14] };
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.HarvestForest);
        controller.BeginPrimaryGesture();
        world.HoveredTileId = 27;
        controller.EndPrimaryGesture(false);
        world.HoveredTileId = 13;
        controller.UpdateGesture();
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(false);
        Assert.Equal("forestry-preview:12:27:True",world.Events[^1]);
        Assert.True(controller.ConfirmPending());
        Assert.Equal(["harvest-area:12:27"],world.Events.Where(e => e.StartsWith("harvest")));
    }

    [Fact]
    public void AThinningPreviewOwnsHoverUntilItCloses()
    {
        var world = new RecordingWorld { HoveredTileId = 12 };
        bool editing = false;
        var controller = new WorldInteractionController(world) {
            EditingStems = () => editing,
            PreviewThinning = (_,_,_) => editing = true
        };
        controller.SelectTool(TerrainEditTool.ThinForest);
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(false);
        world.Events.Clear();
        world.Compartment = [34,35];
        world.HoveredTileId = 34;
        controller.UpdateGesture();
        Assert.Empty(world.Events);
        editing = false;
        controller.UpdateGesture();
        Assert.Contains("forestry-preview:34:34:True", world.Events);
    }

    [Fact]
    public void EmptyRoadStrokeDoesNotOfferConfirmation()
    {
        var world = new RecordingWorld { HoveredTileId = 12, RoadPreviewCount = 0 };
        var controller = new WorldInteractionController(world);
        controller.SelectTool(TerrainEditTool.RoadRemove);
        controller.BeginPrimaryGesture();
        controller.EndPrimaryGesture(false);
        Assert.Null(controller.Pending);
        Assert.False(controller.ConfirmPending());
        Assert.DoesNotContain(world.Events,e => e.StartsWith("road:"));
    }

    [Fact]
    public void TrackUsesTheRoadDragWhileStationUsesOneClick()
    {
        var world = new RecordingWorld();
        var picks = new List<(int,int)>();
        var controller = new WorldInteractionController(world) { RailPicked = (a,b) => picks.Add((a,b)) };
        var input = new GameSceneInput(new(), (x,_) => world.HoveredTileId=x, (_,_)=>{}, ()=>{}, ()=>{}, (_,_,_)=>{});
        controller.SelectTool(TerrainEditTool.RailTrack);
        input.Down(controller, MouseButton.Left, 10, 0, 100, false);
        input.Move(controller, 20, 0, 100, false);
        Assert.True(controller.IsRoadDragging);
        Assert.Empty(picks);
        input.Up(controller, MouseButton.Left, 42, 0, false, false);
        Assert.False(controller.IsRoadDragging);
        controller.SelectTool(TerrainEditTool.RailStation);
        input.Down(controller, MouseButton.Left, 10, 0, 100, false);
        input.Up(controller, MouseButton.Left, 10, 0, false, false);
        Assert.Equal(new[]{(10,42),(10,10)},picks);
        Assert.DoesNotContain(world.Events,e => e.StartsWith("road:") || e.StartsWith("preview:"));
    }

    private sealed class RecordingWorld : IWorldInteractionTarget
    {
        public int HoveredTileId { get; set; } = -1;
        public int RoadPreviewCount { get; set; } = 1;
        public ulong NavigationVersion { get; set; }
        public int SelectedNodeId { get; set; } = -1;
        public List<string> Events { get; } = new();

        public void QueueElevationEdit(int nodeId, int delta, int radius, int strength) =>
            Events.Add($"elevation:{nodeId}:{delta}:{radius}:{strength}");
        public void SetPassingPlacePreview(int start, int end, bool remove) => Events.Add($"passing-preview:{start}:{end}:{remove}");
        public void QueuePassingPlace(int start, int end, bool remove) => Events.Add($"passing:{start}:{end}:{remove}");
        public void SetMaintenancePreview(int start, int end) => Events.Add($"managed-preview:{start}:{end}");
        public void QueueRoadMaintenance(int start, int end, bool enabled) => Events.Add($"manage:{start}:{end}:{enabled}");
        public int NextFront(int tile, int side, int front) => front % 4 + 1;
        public int NextPlantFront(int tile, int side, int front) => front % 4 + 1;
        public void QueuePlaceIndustry(int tile, ForestIndustry kind, int front) => Events.Add($"plant:{tile}:{front}");
        public void QueuePlaceDepot(int tileId, int front) => Events.Add(front == 0 ? $"depot:{tileId}" : $"depot:{tileId}:{front}");
        public void QueuePlantForest(int tileId, ForestSpecies species) =>
            Events.Add($"plant:{tileId}:{species}");
        public void QueueHarvestForest(int tileId) => Events.Add($"harvest:{tileId}");
        // A ten-tile grid: tile = u * 10 + v.
        public RoadBend PreviewBend { get; private set; }
        public RoadBend QueuedBend { get; private set; }
        public void SetRoadPreview(int startTileId, int endTileId, bool remove, RoadBend bend, RoadPaving surface)
        {
            PreviewBend = bend;
            Events.Add($"preview:{startTileId}:{endTileId}:{remove}");
        }
        public void QueueRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, RoadBend bend)
        {
            QueuedBend = bend;
            Events.Add($"road:{startTileId}:{endTileId}:{remove}");
        }
        public RoadBend BendToward(int start, int next) =>
            next / 10 != start / 10 && next % 10 == start % 10 ? RoadBend.UFirst
            : next % 10 != start % 10 && next / 10 == start / 10 ? RoadBend.VFirst : RoadBend.Natural;
        public RoadBend ResolveBend(int start, int end, RoadBend bend) => bend != RoadBend.Natural ? bend
            : System.Math.Abs(end / 10 - start / 10) >= System.Math.Abs(end % 10 - start % 10) ? RoadBend.UFirst : RoadBend.VFirst;
        public void ClearRoadPreview() => Events.Add("clear");
        public void QueuePlantForestArea(int startTileId, int endTileId, ForestSpecies species) =>
            Events.Add($"plant-area:{startTileId}:{endTileId}:{species}");
        public void QueueThinForestArea(int start, int end, int percent) => Events.Add($"thin:{start}:{end}:{percent}");
        public void QueueHarvestForestArea(int startTileId, int endTileId) =>
            Events.Add($"harvest-area:{startTileId}:{endTileId}");
        public void SetForestryPreview(int startTileId, int endTileId, bool removal) =>
            Events.Add($"forestry-preview:{startTileId}:{endTileId}:{removal}");
        public void ClearForestryPreview() => Events.Add("forestry-clear");
        public int[] Compartment { get; set; } = [];
        public int[]? CompartmentTiles(int tile) => Compartment.Contains(tile) ? Compartment : null;
    }
}
