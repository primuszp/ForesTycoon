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
    public void TheTrafficabilityLinkNamesARealHook() =>
        Assert.Contains(ForesTycoon.WorldBehaviorPolicy.Hooks, hook => hook.Id == "trail.trafficability");
}
