using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class EditorMapPageTests
{
    [Fact]
    public void EditableLayersAreSoilReliefZonesWaterForestAndTracks()
    {
        var editable = Enum.GetValues<MapLayer>().Where(MapEditorView.Editable).ToArray();
        Assert.Equal(new[] { MapLayer.Soil, MapLayer.Elevation, MapLayer.Zones, MapLayer.Water, MapLayer.Forest, MapLayer.Tracks }, editable);
    }

    [Fact]
    public void ARadiusZeroBrushPaintsOneTile() =>
        Assert.Equal(new[] { 3 * 10 + 4 }, MapEditorView.BrushTiles(3, 4, 0, 10, 10));

    [Fact]
    public void ABrushAtTheEdgeStaysOnTheMap()
    {
        var tiles = MapEditorView.BrushTiles(0, 0, 2, 10, 10).ToArray();
        Assert.All(tiles, tile => Assert.True(tile / 10 <= 2 && tile % 10 <= 2));
        Assert.Contains(0, tiles);
        Assert.Equal(8, tiles.Length);   // the quarter of the 21-tile disc that is on the map
    }

    [Fact]
    public void ARadiusTwoBrushIsADiscNotASquare()
    {
        var tiles = MapEditorView.BrushTiles(5, 5, 2, 10, 10).ToHashSet();
        Assert.Equal(21, tiles.Count);
        Assert.DoesNotContain(3 * 10 + 3, tiles);
        Assert.Contains(3 * 10 + 5, tiles);
    }

    private static (EditorUiState Ui, MapEditorView Map) Page()
    {
        var ui = new EditorUiState();
        return (ui, new MapEditorView(new(null, ui, (_, _) => { }, (_, _) => { }, action => { action(); return true; },
            _ => { }, _ => { }, () => true, () => null, () => "")));
    }

    [Fact]
    public void SwitchingTheForestModeCancelsAHalfDrawnStroke()
    {
        var (ui, map) = Page();
        Assert.Equal(ForestMode.Paint, ui.Map.ForestMode);
        ui.Map.Stroke.Add(5);
        map.SetForestMode(ForestMode.Parcels);
        Assert.Equal(ForestMode.Parcels, ui.Map.ForestMode);
        Assert.Empty(ui.Map.Stroke);
    }

    [Fact]
    public void LeavingTheParcelModeDropsAHalfDrawnBoundary()
    {
        var (_, map) = Page();
        map.SetForestMode(ForestMode.Parcels);
        map.ParcelSelection.BeginBoundary();
        map.SetForestMode(ForestMode.Paint);
        Assert.False(map.ParcelSelection.Drawing);
    }

    [Fact]
    public void TheMapOpensWithTheSelectTool() => Assert.Equal(StructureTool.Select, new EditorUiState().Map.StructureTool);

    [Fact]
    public void ClickingWithTheSelectToolSelectsATileAndBuildsNothing()
    {
        var (ui, map) = Page();   // no scene: any build would throw
        map.StructureClick(null, 7, blocked: -1, fits: true);
        Assert.Equal(7, ui.Map.SelectedTile);
        Assert.Equal(-1, ui.Map.RoadStart);
    }

    [Fact]
    public void TheTrafficabilityLinkNamesARealHook() =>
        Assert.Contains(ForesTycoon.WorldBehaviorPolicy.Hooks, hook => hook.Id == "trail.trafficability");
}
