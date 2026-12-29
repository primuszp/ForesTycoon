namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class OakHaulScenarioTests
{
    [Trait("Category", "Slow")]
    [Fact]
    public void AYieldDuringFellingKeepsThePreviousTreeAndCargoUntilCommit()
    {
        string path = Path.Combine(AppContext.BaseDirectory, OakHaulScenario.ScenePath);
        using var world = WorldLoader.CreateStart(path, enableRendering: false);
        var site = Assert.Single(world.Logistics.Sites);
        var processor = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forest = world.Forest;
        int? cutTile = null;
        for (int tick = 0; tick < 600 && cutTile == null; tick++) {
            var inventory = world.Logistics.Inventory;
            var previousWork = processor.WorkPresentation.Current;
            while (!world.ContinueUpdate(1d / 30, 8)) {
                foreach (int tile in site.Tiles) {
                    if (!forest.IndividualTrees.TryGet(tile, out var live) || live.Stumps?.Count is not > 0) continue;
                    var felled = live.Stumps[0].Felled.Id;
                    Assert.Contains(felled, site.MarkedTrees);
                    Assert.True(forest.TryGetPresentedPatch(tile, out var presented));
                    Assert.Contains(presented.Trees.Take(presented.Count), tree => tree.Id == felled);
                    Assert.Empty(presented.Stumps ?? []);
                    Assert.Equal(0, presented.Depot);
                    Assert.Same(inventory, world.Logistics.Inventory);
                    Assert.Equal(previousWork, processor.WorkPresentation.Current);
                    cutTile = tile;
                }
            }
        }
        Assert.True(cutTile.HasValue);
        Assert.True(forest.TryGetPresentedPatch(cutTile.Value, out var committed));
        var stump = Assert.Single(committed.Stumps);
        Assert.DoesNotContain(committed.Trees.Take(committed.Count), tree => tree.Id == stump.Felled.Id);
        double volume = ForestTree.Volume(stump.Felled.Dimensions);
        Assert.InRange(Math.Abs(volume - committed.Depot - Assert.IsType<WorkAnimationSample>(processor.WorkPresentation.Current).Cargo), 0, .0001);
    }

    [Fact]
    public void ReloadWithALogInTheGrappleRestoresVisibleStockBeforeAnotherTick()
    {
        string path = Path.Combine(AppContext.BaseDirectory, OakHaulScenario.ScenePath);
        using var world = WorldLoader.CreateStart(path, enableRendering: false);
        ForestMachine Forwarder() => world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var machine = Forwarder();
        for (int i = 0; i < 4000 && machine.LogTransferVolume == 0; i++) world.Update(1d / 30);
        var before = Assert.IsType<WorkAnimationSample>(machine.WorkPresentation.Current);
        Assert.True(before.HeldVolume > 0);
        var inventory = world.Logistics.Inventory;
        var stacks = inventory.Stacks.ToDictionary();
        var trucks = inventory.Trucks.ToDictionary();
        var mills = inventory.Mills.ToDictionary();
        ulong tick = world.SimulationTick;
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        Assert.Equal(tick, world.SimulationTick);
        var restored = Assert.IsType<WorkAnimationSample>(Forwarder().WorkPresentation.Current);
        Assert.Equal(before.HeldVolume, restored.HeldVolume);
        Assert.Equal(before.Cargo, restored.Cargo);
        Assert.Equal(stacks, world.Logistics.Inventory.Stacks);
        Assert.Equal(trucks, world.Logistics.Inventory.Trucks);
        Assert.Equal(mills, world.Logistics.Inventory.Mills);
    }

    [Fact]
    public void WoodCutBeforeTheSeasonClosesReachesTheMillAndTheCarriersKeepTheirOrder()
    {
        string path = Path.Combine(AppContext.BaseDirectory, OakHaulScenario.ScenePath);
        using var world = WorldLoader.CreateStart(path, enableRendering: false);
        var l = world.Logistics;
        var forwarder = l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        for (int tick = 0; tick < 6000 && forwarder.Source.Volume == 0; tick++) world.Update(1d / 30);
        Assert.True(forwarder.Source.Volume > 0, l.Status);
        var project = world.RuleProjectDocument;
        foreach (var season in project.Behaviors.Graphs.Where(g => g.Hook is "forest.careSeason" or "forest.fellSeason")) { season.Disabled = true; season.DisabledValue = 0; }
        world.QueueRuleProject(project); world.ExecutePendingCommands();
        var mill = Assert.Single(l.Mills);
        for (int tick = 0; tick < 9000 && mill.Received == 0; tick++) world.Update(1d / 30);
        Assert.True(mill.Received > 0, $"{l.Status} forwarder={forwarder.State} cargo={forwarder.Cargo} stacks={string.Join(", ", l.Stacks.Select(stack => stack.Volume))} truck={l.Trucks[0].Phase}");
        for (int tick = 0; tick < 600; tick++) world.Update(1d / 30);
        Assert.True(forwarder.Working && forwarder.Source != null); // Work goes on when the season reopens.
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void ShippedOakThinningMovesRealTimberViaBothLandingsAndPaysAtTheMill()
    {
        string path = Path.Combine(AppContext.BaseDirectory, OakHaulScenario.ScenePath);
        using var world = WorldLoader.CreateStart(path, enableRendering: false);
        var logistics = world.Logistics;
        var site = Assert.Single(logistics.Sites);
        var marks = site.MarkedTrees.ToHashSet();
        Assert.NotEmpty(marks);
        Assert.All(site.Tiles, tile => { Assert.True(world.TryGetForestStand(tile, out var stand)); Assert.Equal(ForestSpecies.Oak, stand.Species); });
        Assert.Equal(2, logistics.Stacks.Count);
        var mill = Assert.Single(logistics.Mills);
        double firstVolume = site.InitialVolume;
        Assert.True(firstVolume >= 1);
        var forwarder = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        long contacts = 0;
        var probe = new OakHaulCycleProbe(null);
        var frame = new WorldPresentationFrame();
        var view = new IsometricCamera().CreateViewMatrix();
        frame.Capture(world, default, view, false);
        Assert.False(probe.Check(world, frame, 0, 0));
        bool delivered = false;
        bool forestPickup = false, landed = false;
        for (int i = 0; i < 30 * 600 && !delivered; i++)
        {
            var held = forwarder.LogTransferVolume;
            world.Update(1d / 30);
            frame.Capture(world, default, view, false);
            delivered = probe.Check(world, frame, 0, 0);
            if (forwarder.LogContacts != contacts) {
                Assert.True(held > 0, $"tick {i} phase {forwarder.WorkTime}/{forwarder.LogCycleDuration} contacts {contacts} -> {forwarder.LogContacts} held {held}->{forwarder.LogTransferVolume} cargo {forwarder.Cargo}");
                Assert.Equal(0, forwarder.LogTransferVolume);
                Assert.Equal(contacts + 1, forwarder.LogContacts);
                Assert.Contains(world.MachineSoundSnapshot, s => s.Id == forwarder.Id && s.Contacts == forwarder.LogContacts);
                var work = Assert.IsType<WorkAnimationSample>(forwarder.WorkPresentation.Current);
                Assert.Equal(forwarder.State, work.State);
                Assert.Equal(forwarder.Cargo, work.Cargo);
                Assert.False(work.Held);
                contacts = forwarder.LogContacts;
            }
            forestPickup |= logistics.Stacks[0].Volume > 0;
            landed |= logistics.Stacks[1].Volume > 0;
        }
        Assert.True(delivered, $"Mill received {mill.Received:R} m³, left {logistics.Remaining:R} m³; site={logistics.Volume(site):R}, stacks={string.Join(",", logistics.Stacks.Select(s => s.Volume))}, machines={string.Join(",", logistics.Machines.Select(m => m.Cargo))}, trucks={string.Join(",", logistics.Trucks.Select(t => t.Vehicle?.CargoAmount))}.");
        Assert.True(forestPickup && landed, "Timber must pass both physical landings.");
        Assert.InRange(mill.Received, 1, firstVolume + .01);
        Assert.True(logistics.Income > 0);
        Assert.True(contacts >= 2);
        Assert.All(world.MissionStatus(), mission => Assert.Equal(MissionState.Reached, mission.State));
    }
}
