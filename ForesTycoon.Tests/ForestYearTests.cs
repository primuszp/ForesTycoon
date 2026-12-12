namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public class ForestYearTests
{
    private static GameWorld Open() => WorldLoader.CreateStart(
        Path.Combine(AppContext.BaseDirectory, "Content/Scenes/erdoev.project.json"), enableRendering: false);

    internal static ForestYearSurvey Read(SimulationWorld world)
    {
        var result = new WorkResult<ForestYearSurvey>();
        SimulationWork.Complete(ForestYearSurvey.ReadWork(world, result));
        return result.Value;
    }

    [Fact]
    public void DiaryUsesProjectSeasonsAndRoadStateAndNeverIssuesWork()
    {
        using var world = Open();
        var original = world.Expenses;
        var spring = Read(world);
        Assert.True(spring.Fell.Open && spring.Plant.Open && !spring.Care.Open);
        Assert.Equal(5, spring.Care.NextMonth);
        Assert.Equal(ForestJob.Mark, spring.Next.Job);
        Assert.Equal(1, spring.Disconnected);
        Assert.Contains(spring.IsolatedTile, world.Logistics.Compartments[2].Tiles);
        Assert.Empty(world.Logistics.Sites);
        Assert.Equal(original, world.Expenses);
        var project = world.RuleProjectDocument;
        foreach (var graph in project.Behaviors.Graphs.Where(g => g.Hook is "forest.fellSeason" or "forest.careSeason")) {
            graph.Disabled = true;
            graph.DisabledValue = graph.Hook == "forest.careSeason" ? 1 : 0;
        }
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        var job = Read(world).Next;
        Assert.Equal(ForestJob.Plant, job.Job);
        world.QueueCompartmentOrder(job.Tile, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(ForestJob.Tend, Read(world).Next.Job);
        world.Map.SetRoadCondition(130, .01f);
        Assert.Equal(ForestJob.Repair, Read(world).Next.Job);
        world.Map.SetRoadCondition(130, 1);
        world.QueueCompartmentOrder(job.Tile, CompartmentWork.Tend);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.LastForestryArea.Applied);
        Assert.NotEqual(ForestJob.Tend, Read(world).Next.Job);
        Assert.True(world.Disasters.Ignite(136));
        var alarm = Read(world).Next;
        Assert.Equal(ForestJob.Dispatch, alarm.Job);
        Assert.Equal(FireTruckPhase.Parked, Assert.Single(world.Disasters.Trucks).Phase);
    }

    [Fact]
    public void NoPlantingSuggestionWhenTheProjectRejectsEverySpecies()
    {
        using var world = Open();
        var project = world.RuleProjectDocument;
        var rule = project.Behaviors.Graphs.Single(g => g.Hook == "forest.plantAllow");
        rule.Disabled = true;
        rule.DisabledValue = 0;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        var view = Read(world);
        Assert.NotEqual(ForestJob.Plant, view.Other?.Job);
    }

    [Fact]
    public void RestingSelectionDoesNotHideTheNextHarvestableParcel()
    {
        using var world = Open();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [163] = ForestSpecies.Oak }, preserveUnpainted: true);
        world.QueueCompartmentOrder(136, CompartmentWork.PlanContinuousCover, 25);
        world.ExecutePendingCommands();
        world.Logistics.LastSelection[1] = world.Forest.ForestYear;
        var next = Read(world).Next;
        Assert.Equal(ForestJob.Mark, next.Job);
        Assert.Equal(163, next.Tile);
    }

    [Fact]
    public void HaulUsesProcessorPathsEvenWhenForestryServiceRadiusDiffers()
    {
        using var world = Open();
        world.QueueCompartmentOrder(136, CompartmentWork.Harvest);
        world.ExecutePendingCommands();
        world.Map.RemoveSkidTrailPath(134, 135);
        var blocked = Read(world);
        Assert.DoesNotContain(new[] { blocked.Next.Job, blocked.Other?.Job }, j => j == ForestJob.Haul);
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [163] = ForestSpecies.Oak }, preserveUnpainted: true);
        world.QueueCompartmentOrder(163, CompartmentWork.Harvest);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.Logistics.Sites.Count);
        var ready = Read(world);
        Assert.Equal(new ForestTask(ForestJob.Haul, 163), ready.Next);
        world.Map.SetRoadCondition(130, .01f);
        Assert.Equal(new ForestTask(ForestJob.Haul, 163), Read(world).Other);
    }

    [Fact]
    public void OperationalYearOpensCareThenReturnsToFelling()
    {
        using var world = Open();
        world.QueueCompartmentOrder(163, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.LastForestryArea.Applied);
        void Until(int month)
        {
            for (int tick = 0; tick < 3600 && new ForestWorkCalendar(world.Forest.ForestYear).Month != month; tick++)
                world.Update(1d / 30);
            Assert.Equal(month, new ForestWorkCalendar(world.Forest.ForestYear).Month);
        }
        Until(5);
        var may = Read(world);
        Assert.True(may.Care.Open && !may.Fell.Open);
        Assert.Equal(12, may.Fell.NextMonth);
        Assert.Equal(ForestJob.Tend, may.Next.Job);
        world.QueueCompartmentOrder(163, CompartmentWork.Tend);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.LastForestryArea.Applied);
        Until(12);
        Assert.Equal(ForestJob.Mark, Read(world).Next.Job);
    }

    [Fact]
    public void ClosingSeasonDeliversPartialLoadAndReopeningResumesWork()
    {
        using var world = Open();
        var l = world.Logistics;
        var stack = l.StackAt(147);
        var mill = Assert.Single(l.Mills);
        var machine = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueCompartmentOrder(136, CompartmentWork.Harvest);
        world.QueueTimberHaul(new(1, stack.Id, mill.TileId, machine.Id, FleetVehicleType.Truck, l.Trucks.Single().Id));
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        for (int tick = 0; tick < 3600 && machine.Cargo == 0; tick++) world.Update(1d / 30);
        Assert.True(machine.Cargo > 0 && machine.Cargo < machine.Capacity);
        var project = world.RuleProjectDocument;
        var season = project.Behaviors.Graphs.Single(g => g.Hook == "forest.fellSeason");
        season.Disabled = true;
        season.DisabledValue = 0;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        int standing = site.Tiles.Sum(t => world.Forest.LivingTreesOn(t));
        Assert.True(standing > 0);
        for (int tick = 0; tick < 3600 && mill.Received == 0; tick++) world.Update(1d / 30);
        Assert.True(mill.Received > 0, $"{l.Status} {machine.State} {machine.Tile} cargo={machine.Cargo} feeding={l.BeingFed(stack)} stack={stack.Volume}, truck={l.Trucks[0].Phase} received={mill.Received} extracted={site.ExtractedVolume}");
        Assert.Equal(standing, site.Tiles.Sum(t => world.Forest.LivingTreesOn(t)));
        season.DisabledValue = 1;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        double delivered = site.ExtractedVolume;
        for (int tick = 0; tick < 3600 && site.ExtractedVolume == delivered; tick++) world.Update(1d / 30);
        Assert.True(site.ExtractedVolume > delivered, l.Status);
    }

    [Fact]
    public void ApprovedMarksReachTheMillAndTheClearedStandCanBeReplanted()
    {
        using var world = Open();
        var l = world.Logistics;
        var job = Read(world).Next;
        world.QueueCompartmentOrder(job.Tile, CompartmentWork.Harvest);
        world.ExecutePendingCommands();
        Assert.Equal(ForestJob.Haul, Read(world).Next.Job);
        var site = Assert.Single(l.Sites);
        var stack = l.StackAt(147);
        var mill = Assert.Single(l.Mills);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueTimberHaul(new(site.CompartmentNumber, stack.Id, mill.TileId, processor.Id, FleetVehicleType.Truck, l.Trucks.Single().Id));
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        bool inTransit = false;
        for (int tick = 0; tick < 18000; tick++) {
            world.Update(1d / 30);
            inTransit |= l.Trucks[0].Vehicle?.CargoAmount > 0;
            if (mill.Received > 0 && site.Tiles.All(t => l.DesignatedTimber(t) <= 0) && Read(world).Plant.Open) break;
        }
        Assert.True(inTransit && mill.Received > 0 && site.ExtractedVolume > 0, $"{l.Status} {processor.State} {processor.Tile} cargo={processor.Cargo} feeding={l.BeingFed(stack)} stack={stack.Volume}, truck={l.Trucks[0].Phase} received={mill.Received} extracted={site.ExtractedVolume}");
        Assert.True(mill.Received <= site.ExtractedVolume + .01);
        world.QueueCompartmentOrder(job.Tile, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.True(world.LastForestryArea.Applied > 0, l.Status);
    }
}
