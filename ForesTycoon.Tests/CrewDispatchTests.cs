namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class CrewDispatchTests
{
    private static GameWorld Mountain() => WorldLoader.CreateStart(
        Path.Combine(AppContext.BaseDirectory, "Content/Scenes", "kettos-gerinc.project.json"), enableRendering: false);

    // A felling marked beside the estate's road, where a truck can reach a landing.
    private static int MarkFelling(GameWorld world)
    {
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        int centre = Enumerable.Range(16 * rows, 13 * rows).Where(l.CanPlaceStack)
            .First(tile => l.PreviewTruckRoute(tile, l.Mills[0].TileId, l.Trucks[0]) is { Length: >= 8 });
        world.QueueHarvestForestArea(centre - 2 * rows - 2, centre + 2 * rows + 2);
        world.ExecutePendingCommands();
        return Assert.Single(l.Sites).Tiles[0];
    }

    [Fact]
    public void OneOrderSendsTheCrewAndTheFirstLoadReachesTheMill()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        Assert.Empty(l.Stacks);

        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();

        var landing = Assert.Single(l.Stacks);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var truck = l.Trucks.Single();
        Assert.True(processor.Working && processor.Target == landing, l.Status);
        Assert.True(truck.OnHaul && truck.Source == landing, l.Status);
        Assert.Contains("Brigád", l.Status);

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int step = 0; step < month && world.DeliveredTimber == 0; step++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber > 0, l.Status);
        Assert.True(world.Income > 0);
    }

    // A young stand holds stems too thin to fell: they are not part of the job, so the job can end.
    [Fact]
    public void TheJobEndsWhenTheFellableTreesAreGoneAndTheCrewGoesHome()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        var marks = l.Sites[0].MarkedTrees;
        Assert.NotNull(marks);
        Assert.Equal(l.Sites[0].InitialVolume, l.Volume(l.Sites[0]), 3);
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        bool Done() => l.Sites.Sum(l.Volume) < .001f && !l.Trucks[0].OnHaul && !l.Machines.Exists(m => m.Working);
        for (int step = 0; step < 4 * month && !Done(); step++) world.Update(1d / 30);

        Assert.True(Done(), $"sites {l.Sites.Count}, left {l.Sites.Sum(l.Volume):F1} m³, truck {l.Trucks[0].Phase}, {l.Status}");
        Assert.Equal(0, l.Stacks.Sum(s => s.Volume), 1);
        Assert.True(world.DeliveredTimber > 5);
        Assert.DoesNotContain(l.Sites, l.AwaitsCrew);
    }

    // A 50 cm oak in a closed stand has no direction free of standing crowns: the processor must still fell it.
    [Fact]
    public void ACrewWorksThroughAClosedMatureStand()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        world.QueueHarvestForestArea(35 * rows + 42, 41 * rows + 48);
        world.ExecutePendingCommands();
        world.QueueDispatchCrew(Assert.Single(l.Sites).Tiles[0]);
        world.ExecutePendingCommands();
        Assert.Contains("Brigád kiküldve", l.Status);

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int step = 0; step < 14 * month && world.DeliveredTimber < 60; step++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber >= 60, $"delivered {world.DeliveredTimber:F1} m³, {l.Status}");
    }

    [Fact]
    public void AFellingCutOffFromTheRoadAsksForASkidTrailAndLeavesNoLanding()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        // The richest block of the map lies deep in the forest, away from the estate road.
        var blocks = from u in Enumerable.Range(0, 9) from v in Enumerable.Range(0, 9) select (U: 3 + 7 * u, V: 3 + 7 * v);
        var (cu, cv) = blocks.MaxBy(b => Enumerable.Range(-3, 7).Sum(du => Enumerable.Range(-3, 7).Sum(dv => (double)world.Forest.AvailableTimber((b.U + du) * rows + b.V + dv))));
        world.QueueHarvestForestArea((cu - 3) * rows + cv - 3, (cu + 3) * rows + cv + 3);
        world.ExecutePendingCommands();
        world.QueueDispatchCrew(Assert.Single(l.Sites).Tiles[0]);
        world.ExecutePendingCommands();

        Assert.DoesNotContain(l.Machines, m => m.Working);
        Assert.Contains("közelítőnyom", l.Status);
        Assert.Empty(l.Stacks);
    }

    [Fact]
    public void ATruckThatComesFreeLaterIsSentAfterTheCrewByTheSameOrder()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        var truck = l.Trucks.Single();
        l.Trucks.Clear();   // every truck is out on another job
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();
        Assert.Contains("nincs szabad teherautó", l.Status);
        Assert.False(l.LandingAwaitsTruck);

        l.Trucks.Add(truck);
        Assert.True(l.LandingAwaitsTruck);
        world.QueueDispatchCrew(-1);
        world.ExecutePendingCommands();

        Assert.True(truck.OnHaul && truck.Source == l.Stacks.Single(), l.Status);
        Assert.False(l.LandingAwaitsTruck);
    }

    [Fact]
    public void ACrewOrderSurvivesTheCommandLogAndSaysWhatIsMissing()
    {
        using var world = Mountain();
        var l = world.Logistics;
        world.QueueDispatchCrew(l.Mills[0].TileId);
        world.ExecutePendingCommands();
        Assert.Equal("Itt nincs kijelölt kitermelés.", l.Status);

        int site = MarkFelling(world);
        l.Machines.RemoveAll(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();
        Assert.Contains("Nincs szabad processzor", l.Status);
        Assert.Empty(l.Stacks);

        var record = new DispatchCrewCommand(site).ToRecord(7);
        Assert.Equal(site, Assert.IsType<DispatchCrewCommand>(WorldCommandFactory.Create(record)).Tile);
    }
}
