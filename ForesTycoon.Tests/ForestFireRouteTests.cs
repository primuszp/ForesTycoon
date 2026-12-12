namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public class ForestFireRouteTests
{
    private static GameWorld FireEstate(params int[] fires)
    {
        var world = ForestCycleTests.Estate();
        world.Forest.PaintInitialForest(fires.ToDictionary(id => id, _ => ForestSpecies.Pine));
        var project = world.RuleProjectDocument;
        project.Tuning["FireTruckReach"] = 1;
        project.Tuning["VehicleTimeScale"] = 1;
        foreach (var graph in project.Behaviors.Graphs.Where(g => g.Hook is "fire.burnRate" or "fire.spreadRate" or "fire.intensityChange")) {
            graph.Disabled = true;
            graph.DisabledValue = 0;
        }
        world.QueueRuleProject(project);
        world.QueuePurchase(67, FleetVehicleType.FireTruck);
        world.ExecutePendingCommands();
        foreach (int tile in fires) Assert.True(world.Disasters.Ignite(tile));
        return world;
    }

    [Fact]
    public void ClosestUnreachableFireDoesNotHideTheReachableOne()
    {
        using var world = FireEstate(71, 195);
        var truck = Assert.Single(world.Disasters.Trucks);
        world.QueueDispatchFireTruck(truck.Id);
        world.ExecutePendingCommands();
        Assert.Equal(195, truck.Target);
        Assert.Equal(FireTruckPhase.Driving, truck.Phase);
    }

    [Fact]
    public void BuyingAnotherEngineWhileSurveyingAnUnreachableFireIsSafe()
    {
        using var world = FireEstate(71);
        var view = new WorkResult<ForestYearSurvey>();
        int i = 0;
        foreach (int unit in ForestYearSurvey.ReadWork(world, view)) {
            if (++i % 5 == 0 && i < 50) world.Disasters.AddTruck(world.Logistics.Depots[0]);
        }
        Assert.Equal(ForestJob.Connect, view.Value.Next.Job);
    }

    [Fact]
    public void ABlockedTruckDoesNotHideASecondDispatch()
    {
        using var world = FireEstate(195, 99);
        var first = Assert.Single(world.Disasters.Trucks);
        var spare = world.Disasters.AddTruck(world.Logistics.Depots[0]);
        world.QueueDispatchFireTruck(first.Id, 195);
        world.ExecutePendingCommands();
        world.Map.SetRoadCondition(130, .01f);
        NaturalDisasterTests.Run(world, 5);
        Assert.Empty(first.Path);
        Assert.Equal(new ForestTask(ForestJob.Dispatch, 99, spare.Id), ForestYearTests.Read(world).Next);
        world.QueueDispatchFireTruck(spare.Id, 99);
        world.ExecutePendingCommands();
        world.Disasters.AddTruck(world.Logistics.Depots[0]);
        Assert.NotEqual(ForestJob.Dispatch, ForestYearTests.Read(world).Next.Job);
    }

    [Fact]
    public void LegacyReturnShortcutCannotJumpAcrossAMissingLink()
    {
        using var world = FireEstate();
        var truck = Assert.Single(world.Disasters.Trucks);
        truck.Tile = 194;
        truck.Phase = FireTruckPhase.Returning;
        truck.Path = [truck.Tile, truck.Home];
        world.Map.RemoveRoadTilePath(114, 146);
        using var data = new MemoryStream();
        world.Save(data);
        data.Position = 0;
        world.Load(data);
        NaturalDisasterTests.Run(world, 3);
        truck = Assert.Single(world.Disasters.Trucks);
        Assert.Equal(FireTruckPhase.Returning, truck.Phase);
        Assert.Equal(194, truck.Tile);
        Assert.Equal(ForestJob.Connect, ForestYearTests.Read(world).Next.Job);
    }

    [Fact]
    public void BreakInTheRoadStopsBothLegsAndRepairResumesAfterReload()
    {
        using var world = FireEstate(195);
        var truck = Assert.Single(world.Disasters.Trucks);
        world.QueueDispatchFireTruck(truck.Id);
        world.ExecutePendingCommands();
        Assert.Equal(FireTruckPhase.Driving, truck.Phase);
        world.Map.SetRoadCondition(130, .05f);
        NaturalDisasterTests.Run(world, 10);
        Assert.True(truck.Tile < 130);
        Assert.Equal(FireTruckPhase.Driving, truck.Phase);
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        truck = Assert.Single(world.Disasters.Trucks);
        world.Map.SetRoadCondition(130, 1);
        for (int i = 0; i < 360 && truck.Phase != FireTruckPhase.Fighting; i++) world.Update(1d / 30);
        Assert.Equal(FireTruckPhase.Fighting, truck.Phase);
        world.Disasters.ClearEffects();
        world.Map.RemoveRoadTilePath(114, 146);
        NaturalDisasterTests.Run(world, 9);
        Assert.Equal(FireTruckPhase.Returning, truck.Phase);
        Assert.True(truck.Tile > 130);
        world.Map.BuildRoadTilePath(98, 162, RoadPaving.Macadam);
        NaturalDisasterTests.Run(world, 12);
        Assert.Equal(FireTruckPhase.Parked, truck.Phase);
        Assert.Equal(world.Tuning[Tune.FireTruckWater], truck.Water);
    }
}
