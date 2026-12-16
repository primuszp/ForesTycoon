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

    private static void UntilMonth(GameWorld world, int month)
    {
        world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
        world.ExecutePendingCommands();
        for (int tick = 0; tick < 3600 && new ForestWorkCalendar(world.Forest.ForestYear).Month != month; tick++)
            world.Update(1d / 30);
        Assert.Equal(month, new ForestWorkCalendar(world.Forest.ForestYear).Month);
        world.QueueCalendarSpeed(1);
        world.ExecutePendingCommands();
    }

    [Fact]
    public void EstateCalendarSplitsGrowingAndFellingMonths()
    {
        using var world = Open();
        for (int month = 1; month <= 12; month++) {
            bool growing = month is >= 3 and <= 8;
            var rules = world.Forest.Gameplay;
            Assert.Equal(growing, rules.Evaluate("forest.plantSeason", month) >= .5);
            Assert.Equal(growing, rules.Evaluate("forest.careSeason", month) >= .5);
            Assert.Equal(!growing, rules.Evaluate("forest.fellSeason", month) >= .5);
        }
    }

    [Fact]
    public void DiaryUsesProjectSeasonsAndRoadStateAndNeverIssuesWork()
    {
        using var world = Open();
        var original = world.Expenses;
        var spring = Read(world);
        Assert.True(!spring.Fell.Open && spring.Plant.Open && spring.Care.Open);
        Assert.Equal(9, spring.Fell.NextMonth);
        Assert.True(spring.Thin.Open);
        Assert.Equal(ForestJob.Thin, spring.Next.Job);
        Assert.Equal(1, spring.Disconnected);
        Assert.Contains(spring.IsolatedTile, world.Logistics.Compartments[2].Tiles);
        Assert.Empty(world.Logistics.Sites);
        Assert.Equal(original, world.Expenses);
        var project = world.RuleProjectDocument;
        var care = project.Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason");
        care.Disabled = true;
        care.DisabledValue = 0;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        var job = Read(world).Next;
        Assert.Equal(ForestJob.Plant, job.Job);
        world.QueueCompartmentOrder(job.Tile, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        care.DisabledValue = 1;
        world.QueueRuleProject(project);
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
        Assert.Equal(ForestJob.Thin, next.Job);
        Assert.Equal(163, next.Tile);
    }

    [Fact]
    public void HaulUsesProcessorPathsEvenWhenForestryServiceRadiusDiffers()
    {
        using var world = Open();
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        world.Map.RemoveSkidTrailPath(134, 135);
        var blocked = Read(world);
        Assert.DoesNotContain(new[] { blocked.Next.Job, blocked.Other?.Job }, j => j == ForestJob.Haul);
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [163] = ForestSpecies.Oak }, preserveUnpainted: true);
        world.QueueCompartmentOrder(163, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.Logistics.Sites.Count);
        var ready = Read(world);
        Assert.Equal(new ForestTask(ForestJob.Haul, 163), ready.Next);
        world.Map.SetRoadCondition(130, .01f);
        var broken = Read(world);
        Assert.Equal(ForestJob.Repair, broken.Next.Job);
        Assert.NotEqual(ForestJob.Haul, broken.Other?.Job);
    }

    [Fact]
    public void OperationalYearOpensCareThenReturnsToFelling()
    {
        using var world = Open();
        world.QueueCompartmentOrder(163, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.LastForestryArea.Applied);
        UntilMonth(world, 8);
        var summer = Read(world);
        Assert.True(summer.Plant.Open && summer.Care.Open && !summer.Fell.Open);
        Assert.Equal(9, summer.Fell.NextMonth);
        Assert.Equal(ForestJob.Tend, summer.Next.Job);
        world.QueueCompartmentOrder(163, CompartmentWork.Tend);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.LastForestryArea.Applied);
        UntilMonth(world, 9);
        var autumn = Read(world);
        Assert.True(autumn.Fell.Open && !autumn.Care.Open && !autumn.Plant.Open);
        Assert.Equal(new WorkSeason(false, 3), autumn.Thin);
        Assert.Equal(ForestJob.Mark, autumn.Next.Job);
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.OutOfSeason, world.LastForestryAction);
        Assert.Empty(world.Logistics.Sites);
        world.QueueCompartmentOrder(136, CompartmentWork.Harvest);
        world.ExecutePendingCommands();
        Assert.Equal(ForestryActionResult.Designated, world.LastForestryAction);
    }

    [Fact]
    public void ReloadedThinningUsesTheCareCalendarEvenWhenFinalHarvestIsClosed()
    {
        using var world = Open();
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        var l = world.Logistics;
        var site = Assert.Single(l.Sites);
        var project = world.RuleProjectDocument;
        var fell = project.Behaviors.Graphs.Single(g => g.Hook == "forest.fellSeason");
        var care = project.Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason");
        fell.Disabled = care.Disabled = true;
        fell.DisabledValue = 0;
        care.DisabledValue = 1;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        Assert.True(l.CampOpen(site));
        care.DisabledValue = 0;
        fell.DisabledValue = 1;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        Assert.False(l.CampOpen(site));
    }

    [Fact]
    public void ProcessorWaitsWhenTheRoadIsDamagedAfterMarking()
    {
        using var world = Open();
        var l = world.Logistics;
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        Assert.True(l.AssignProcessor(processor, l.StackAt(147)), l.Status);
        var site = Assert.Single(l.Sites);
        Assert.True(world.Forest.TryGetStand(136, out var before));
        world.Map.SetRoadCondition(130, .01f);
        for (int tick = 0; tick < 900; tick++) world.Update(1d / 30);
        Assert.Equal(0, site.ExtractedVolume);
        Assert.True(world.Forest.TryGetStand(136, out var after));
        Assert.True(after.AgeYears > before.AgeYears);
        world.Map.SetRoadCondition(130, 1);
        for (int tick = 0; tick < 900 && site.ExtractedVolume == 0; tick++) world.Update(1d / 30);
        Assert.True(site.ExtractedVolume > 0, l.Status);
    }

    [Fact]
    public void ClosingSeasonDeliversPartialLoadAndReopeningResumesWork()
    {
        using var world = Open();
        var l = world.Logistics;
        var stack = l.StackAt(147);
        var mill = Assert.Single(l.Mills);
        var machine = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.QueueTimberHaul(new(1, stack.Id, mill.TileId, machine.Id, FleetVehicleType.Truck, l.Trucks.Single().Id));
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        for (int tick = 0; tick < 3600 && machine.Cargo == 0; tick++) world.Update(1d / 30);
        Assert.True(machine.Cargo > 0 && machine.Cargo < machine.Capacity);
        var project = world.RuleProjectDocument;
        var season = project.Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason");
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

    [Trait("Category", "Slow")]
    [Fact]
    public void ApprovedMarksReachTheMillAndTheClearedStandCanBeReplanted()
    {
        using var world = Open();
        UntilMonth(world, 9);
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
            if (mill.Received > 0 && site.Tiles.All(t => l.DesignatedTimber(t) <= 0)) break;
        }
        Assert.True(inTransit && mill.Received > 0 && site.ExtractedVolume > 0, $"{l.Status} {processor.State} {processor.Tile} cargo={processor.Cargo} feeding={l.BeingFed(stack)} stack={stack.Volume}, truck={l.Trucks[0].Phase} received={mill.Received} extracted={site.ExtractedVolume}");
        Assert.True(mill.Received <= site.ExtractedVolume + .01);
        UntilMonth(world, 3);
        world.QueueCompartmentOrder(job.Tile, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.True(world.LastForestryArea.Applied > 0, l.Status);
    }
}
