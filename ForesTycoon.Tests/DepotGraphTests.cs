using System.Text.Json;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public partial class FleetTests
{
    [Fact]
    public void DepotDenialDoesNotMutateAndObjectGraphControlsActualStartingFleet()
    {
        var scene = Build();
        int remote = Enumerable.Range(0, scene.Map.Tiles.Count).First(t => scene.Map.TryGetBuildingFootprint(t, 3, out var area, out _) && scene.Map.FindRoadDocks(area).Count == 0
            && !area.Any(scene.Forest.HasPhysicalObjects));
        Assert.False(scene.Logistics.PlaceDepot(remote));
        Assert.Equal("A telephelynek közvetlenül út mellé kell kerülnie.", scene.Logistics.Status);
        var allow = TransportConstant("depot.allow", "depot", 0);
        SetTransportModel(scene, new() { Graphs = new() { allow } });
        string before = JsonSerializer.Serialize(scene.Logistics.Capture() with { Status = "" });
        Assert.False(scene.Logistics.PlaceDepot(19));
        Assert.Equal("A telephely építését a pálya szabálya nem engedélyezi.", scene.Logistics.Status);
        Assert.Equal(before, JsonSerializer.Serialize(scene.Logistics.Capture() with { Status = "" }));
        allow.Nodes[0].Value = 1;
        SetTransportModel(scene, new() { Graphs = new() { allow,
            TransportConstant("depot.processors", "depot", 2.9, 19),
            TransportConstant("depot.forwarders", "depot", 0, 19),
            TransportConstant("depot.trucks", "depot", 3, 19) } });
        Assert.True(scene.Logistics.PlaceDepot(19), scene.Logistics.Status);
        Assert.Equal(2, scene.Logistics.Machines.Count(m => m.Home.TileId == 19));
        Assert.All(scene.Logistics.Machines.Where(m => m.Home.TileId == 19), m => Assert.Equal(ForestMachineKind.Harvester, m.Kind));
        Assert.Equal(3, scene.Logistics.Trucks.Count(t => t.Home.TileId == 19));
        Assert.False(scene.Logistics.PlaceDepot(19)); // Even an allow graph cannot overlap a building.
    }

    [Fact]
    public void LargeDepotCreatesEachActorInSeparateGuardedUnitWithStableIdsAndSeeds()
    {
        var whole = Build(); var sliced = Build();
        foreach (var scene in new[] { whole, sliced }) SetTransportModel(scene, new() { Graphs = new() {
            TransportConstant("depot.processors", "depot", 1024),
            TransportConstant("depot.forwarders", "depot", 1024),
            TransportConstant("depot.trucks", "depot", 1024) } });
        Assert.True(whole.Logistics.PlaceDepot(19));
        var result = new WorkResult<bool>(); int units = 0;
        using (var work = sliced.Logistics.PlaceDepotWork(19, result).GetEnumerator())
            while (SimulationWork.MoveNext(work)) units++;
        Assert.True(result.Value); Assert.True(units >= 3072);
        Assert.Equal(JsonSerializer.Serialize(whole.Logistics.Capture()), JsonSerializer.Serialize(sliced.Logistics.Capture()));
    }
}
