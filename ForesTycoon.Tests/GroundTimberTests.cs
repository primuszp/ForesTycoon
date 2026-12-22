namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class GroundTimberTests
{
    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void PickupAtEitherStemDebitsOnlyThatSourceAndResumesAfterLoad(int index)
    {
        using var world = ClassicPace.Apply(WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), enableRendering: false));
        ProcessorPickupProbe.Prepare(world);
        ForestMachine Machine() => world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        int tile = Machine().Tile;
        Dictionary<ulong, float> Stock() {
            Assert.True(world.Forest.TryGetPresentedPatch(tile, out var patch));
            return patch.Logs.ToDictionary(l => l.Tree.Id, l => l.Volume);
        }
        Assert.True(world.Forest.IndividualTrees.TryGet(tile, out var initial));
        var log = initial.Logs[index];
        var butt = world.Map.GroundLogPlacement(world.Map.Tiles[tile], log).Butt;
        var m = Machine();
        m.SteeringDriver = new(new VehicleKinematics(VehicleGeometryProfiles.Machine(m.Tuning, m.Kind),
            new(butt.X / WorldScale.MetresToWorld, butt.Y / WorldScale.MetresToWorld), 0));
        var before = Stock();
        world.Update(1d / 30);
        // The axle starts on the butt. Back away before closing the grapple.
        Assert.Equal(0, Machine().Cargo);
        for (int i = 0; i < 120 && Machine().Cargo == 0; i++) world.Update(1d / 30);
        Assert.True((Machine().ProcessorStem?.Metres - Machine().Kinematics.Units[0].Axle)?.Length >= ForestryLogistics.ProcessorStandOff - .0001);
        float cargo = Machine().Cargo;
        Assert.True(cargo > 0 && cargo < before[log.Tree.Id]);
        Assert.Equal(log.Tree.Id, Machine().WorkPresentation.Current.GetValueOrDefault().ProcessorStem?.Id);
        var partial = Stock();
        using var save = new MemoryStream();
        world.Save(save);
        world.Update(1d / 30);
        var next = Stock();
        float nextCargo = Machine().Cargo;
        save.Position = 0;
        world.Load(save);
        Assert.Equal(partial, Stock());
        Assert.Equal(cargo, Machine().WorkPresentation.Current.GetValueOrDefault().Cargo);
        Assert.Equal(log.Tree.Id, Machine().ProcessorStem?.Id);
        world.Update(1d / 30);
        Assert.Equal(next, Stock());
        Assert.Equal(nextCargo, Machine().Cargo);
        foreach (var (id, volume) in before) {
            if (id == log.Tree.Id) Assert.Equal(volume - next[id], nextCargo, 5);
            else Assert.Equal(volume, next[id]);
        }
    }

    [Fact]
    public void DepartureFromAnOffCentreStemResumesOnTheSamePhysicalPath()
    {
        using var world = ClassicPace.Apply(WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), enableRendering: false));
        ProcessorPickupProbe.Prepare(world);
        ForestMachine Machine() => world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        for (int i = 0; i < 1800 && !(Machine().State == ForestMachineState.Driving && Machine().PathPosition > .05); i++)
            world.Update(1d / 30);
        var departure = Assert.IsType<PlanPoint>(Machine().WorkDeparture);
        world.Map.TryGetTileCenter(Machine().Path[0], out var first);
        Assert.True((departure - new PlanPoint(first.X / WorldScale.MetresToWorld, first.Y / WorldScale.MetresToWorld)).Length > .2);
        using var save = new MemoryStream();
        world.Save(save);
        for (int i = 0; i < 5; i++) world.Update(1d / 30);
        var expected = Machine().Kinematics.Units[0];
        double position = Machine().PathPosition;
        save.Position = 0;
        world.Load(save);
        Assert.Equal(departure, Machine().WorkDeparture);
        for (int i = 0; i < 5; i++) world.Update(1d / 30);
        Assert.Equal(expected, Machine().Kinematics.Units[0]);
        Assert.Equal(position, Machine().PathPosition);
    }

    [Fact]
    public void LegacyCellBalanceMigratesOnceAndTimberOutlivesItsStump()
    {
        using var world = ClassicPace.Apply(WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), enableRendering: false));
        ProcessorPickupProbe.Prepare(world);
        int tile = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).Tile;
        var store = world.Forest.IndividualTrees;
        var state = store.Capture();
        var cell = state.Patches.Single(p => p.TileId == tile);
        var last = cell.Stumps[^1].Felled;
        float remaining = ForestTree.Volume(last.Dimensions) * .6f;
        var legacy = cell with { Logs = null, Depot = remaining };
        void Restore(TreePatchCheckpoint changed) => store.Restore(state with {
            Patches = state.Patches.Select(p => p.TileId == tile ? changed : p).ToArray()
        }, world.Map.Tiles.Count, world.Forest.ForestYear);
        Restore(legacy);
        Assert.True(store.TryGet(tile, out var restored));
        var log = Assert.Single(restored.Logs);
        Assert.Equal(last, log.Tree);
        Assert.Equal(remaining, log.Volume);
        var captured = store.Capture().Patches.Single(p => p.TileId == tile);
        Restore(captured with { Stumps = [] });
        Assert.True(store.TryGet(tile, out restored));
        Assert.Equal(log, Assert.Single(restored.Logs));
        var extracted = new WorkResult<float>();
        SimulationWork.Complete(world.Forest.ExtractTimberWork(tile, remaining, extracted, target: last.Id));
        Assert.Equal(remaining, extracted.Value);
        Assert.Equal(0, restored.Depot);
    }
}
