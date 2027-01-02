namespace ForesTycoon.Tests;

public sealed class ContestTests
{
    private static SimulationWorld Contest() =>
        WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes/verseny.project.json"), enableRendering: false);

    private static SimulationWorld Reload(SimulationWorld world)
    {
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        return world;
    }

    [Fact]
    public void BothEstatesDrawOnTheOneBuyersYearlyDemand()
    {
        using var world = Contest();
        var mill = Assert.Single(world.Logistics.Mills);
        Assert.Equal(30, world.Logistics.YearlyDemand(mill));
        var player = new ComputerForester(world);
        for (int i = 0; i < 40000 && (world.DeliveredTimber == 0 || world.Logistics.Estates[1].Delivered == 0); i++) { world.Update(1d / 30); player.Update(); }
        Assert.True(world.DeliveredTimber > 0 && world.Logistics.Estates[1].Delivered > 0);
        Assert.Equal(world.DeliveredTimber + world.Logistics.Estates[1].Delivered, mill.YearReceived, 3);
    }

    [Fact]
    public void ARivalThatStandsAtTheCreditLineTwiceLeavesTheMap()
    {
        using var world = Contest();
        var l = world.Logistics;
        for (int i = 0; i < 900; i++) world.Update(1d / 30);   // its machines are out on the road
        Assert.Contains(l.Machines, m => m.Estate == 1 && !m.AtHome);
        var rival = l.Estates[1];
        world.CloseContestYear(1);
        Assert.False(rival.Warned);
        rival.RunningCosts += 20000;
        world.CloseContestYear(2); world.ExecutePendingCommands();
        Assert.True(rival.Warned && !rival.Dissolved);
        Reload(world); l = world.Logistics;
        Assert.True(l.Estates[1].Warned);
        int players = l.Machines.Count(m => m.Estate == 0) + l.Trucks.Count(t => t.Estate == 0) + l.Stacks.Count(s => s.Estate == 0);
        world.CloseContestYear(3); world.ExecutePendingCommands();
        for (int pass = 0; pass < 2; pass++) {
            Assert.True(l.Estates[1].Dissolved);
            Assert.DoesNotContain(l.Machines, m => m.Estate == 1); Assert.DoesNotContain(l.Trucks, t => t.Estate == 1);
            Assert.DoesNotContain(l.Depots, d => d.Estate == 1); Assert.DoesNotContain(l.Stacks, s => s.Estate == 1); Assert.DoesNotContain(l.Sites, s => s.Estate == 1);
            Assert.DoesNotContain(1, l.Land.Owners);
            Assert.Equal(players, l.Machines.Count + l.Trucks.Count + l.Stacks.Count);
            Reload(world); l = world.Logistics;
            for (int i = 0; i < 300; i++) world.Update(1d / 30);
        }
        world.CloseContestYear(4);
        Assert.Equal(0, l.Estates[1].Worth[^1]);
    }

    [Fact]
    public void TheWorthiestEstateWinsWhenTheLastYearCloses()
    {
        using var world = Contest();
        var (player, rival) = (world.Logistics.Estates[0], world.Logistics.Estates[1]);
        // The same start: the money and half the machines are equal, the wood nearly.
        Assert.InRange(world.WorthOf(player).Worth / world.WorthOf(rival).Worth, .9, 1.1);
        double before = world.WorthOf(rival).Worth;
        rival.Income += 50000;
        Assert.Equal(before + 50000, world.WorthOf(rival).Worth, 3);
        world.CloseContestYear(SimulationWorld.ContestYears - 1);
        Assert.Null(world.ContestWinner);
        world.CloseContestYear(SimulationWorld.ContestYears);
        Assert.Same(rival, world.ContestWinner);
        player.Income += 90000;   // what comes after no longer counts
        world.CloseContestYear(SimulationWorld.ContestYears + 1);
        Reload(world);
        Assert.Equal(1, world.ContestWinner?.Number);
        Assert.Equal(SimulationWorld.ContestYears + 1, world.Logistics.Estates[0].Worth.Count);
    }

    [Fact]
    public void ASaveKeepsHowTheRivalPlays()
    {
        using var world = Contest();
        Assert.Equal(RivalLevel.Skilled, world.Logistics.Estates[1].Forester.Level);
        world.Logistics.Estates[1].Forester.Level = RivalLevel.Beginner;
        Assert.Equal(RivalLevel.Beginner, Reload(world).Logistics.Estates[1].Forester.Level);
    }
}
