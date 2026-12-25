using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class MachineContactTests
{
    static GameWorld Open() => ClassicPace.Apply(WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), enableRendering: false));
    static ForestMachine Processor(GameWorld w) => w.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);

    static void Reload(GameWorld w)
    {
        using var buffer = new MemoryStream();
        w.Save(buffer);
        buffer.Position = 0;
        w.Load(buffer);
    }

    [Fact]
    public void ProcessorClosesOnTheLivingStemBeforeCuttingAndLetsItFallBeforeFeeding()
    {
        using var w = Open();
        var m = Processor(w);
        for (int i = 0; i < 600 && m.ProcessorStem == null; i++) w.Update(1d / 30);
        var stem = Assert.IsType<ProcessorStem>(m.ProcessorStem);
        Assert.True(stem.Standing);
        Assert.True(w.Forest.TryGetPresentedPatch(m.Tile, out var patch));
        var tree = Assert.Single(patch.Trees.Take(patch.Count), t => t.Id == stem.Id);
        TerrainMap.SurfacePoint(w.Map.Tiles[m.Tile], tree.U, tree.V, out float x, out float y, out float z);
        Assert.Equal(x, stem.X, 5);
        Assert.Equal(y, stem.Y, 5);
        Assert.True(stem.Z > z);
        Assert.Equal(0, m.Cargo);
        w.Update(1d / 30);
        Assert.Equal(0, m.Cargo);
        Reload(w);
        m = Processor(w);
        for (int i = 0; i < 100 && m.ProcessorStem?.Standing == true; i++) w.Update(1d / 30);
        Assert.True(w.Forest.TryGetPresentedPatch(m.Tile, out patch));
        var log = Assert.Single(patch.Logs);
        Assert.Equal(stem.Id, log.Tree.Id);
        var (butt, tip, radius) = w.Map.GroundLogPlacement(w.Map.Tiles[m.Tile], log);
        var axle = m.Kinematics.Units[0].Axle;
        var away = new Vector2(x, y) - new Vector2((float)axle.X, (float)axle.Y) * WorldScale.MetresToWorld;
        Assert.True(Vector2.Dot(away, (tip - butt).Xy) > 0, "Falling timber crossed the machine.");
        var down = Assert.IsType<ProcessorStem>(m.ProcessorStem);
        var initial = TimberHandlingPose.Falling(down with { FallRemaining = ProcessorStem.FallSeconds }, butt, tip, radius);
        Assert.Equal(initial.Butt.Xy, initial.Tip.Xy);
        // Cut, the stem is carried upright to the working place nearer the machine, and tips over only there.
        float fromStump = (butt.Xy - new Vector2(x, y)).Length, working = (butt.Xy - new Vector2((float)axle.X, (float)axle.Y) * WorldScale.MetresToWorld).Length;
        Assert.True(working <= (ForestryLogistics.ProcessorWorkPlace + .5) * WorldScale.MetresToWorld, $"the stem lies {working / WorldScale.MetresToWorld:F1} m from the machine");
        var carried = TimberHandlingPose.Falling(down with { FallRemaining = ProcessorStem.FallSeconds * .5 }, butt, tip, radius);
        Assert.InRange((carried.Tip.Xy - carried.Butt.Xy).Length, 0, .001f);
        Assert.True((carried.Butt.Xy - new Vector2(x, y)).Length > fromStump * .5f, "the stem was not carried while upright");
        var final = TimberHandlingPose.Falling(down with { FallRemaining = 0 }, butt, tip, radius);
        Assert.InRange((tip - final.Tip).Length, 0, .001f);
        Assert.Equal(0, m.Cargo);
        Assert.Equal(stem.Id, m.ProcessorStem?.Id);
        Reload(w);
        m = Processor(w);
        Assert.True(w.Forest.TryGetPresentedPatch(m.Tile, out patch));
        Assert.Equal((butt, tip, radius), w.Map.GroundLogPlacement(w.Map.Tiles[m.Tile], Assert.Single(patch.Logs)));
        for (int i = 0; i < 100 && m.Cargo == 0; i++) w.Update(1d / 30);
        Assert.True(m.Cargo > 0);
        Assert.True(w.Forest.TryGetPresentedPatch(m.Tile, out patch));
        Assert.Equal(log.Volume, m.Cargo + patch.Depot, 4);
    }

    [Fact]
    public void ASecondProcessorCannotGrabAnotherMachinesFallingStem()
    {
        using var w = Open();
        var first = Processor(w);
        for (int i = 0; i < 600 && first.ProcessorStem is not { FallRemaining: > 0 }; i++) w.Update(1d / 30);
        var falling = Assert.IsType<ProcessorStem>(first.ProcessorStem);
        Assert.True(falling.FallRemaining > 0);
        var second = new ForestMachine {
            Id = 100, Kind = ForestMachineKind.Harvester, TuningSource = w.Logistics, Home = first.Home,
            Target = first.Target, HasWork = true, Path = [first.Tile], State = ForestMachineState.Felling,
            Goal = ForestMachineState.Felling, Behaviors = first.Behaviors
        };
        w.Logistics.Machines.Add(second);
        w.Update(1d / 30);
        Assert.NotEqual(falling.Id, second.ProcessorStem?.Id);
        Assert.Equal(0, second.Cargo);
        Assert.True(first.ProcessorStem?.FallRemaining > 0);
    }

    [Fact]
    public void ProcessorKeepsTheTopLogUntilItReachesTheLanding()
    {
        using var w = Open();
        var m = Processor(w);
        for (int i = 0; i < 1000 && m.State != ForestMachineState.Unloading; i++) w.Update(1d / 30);
        Assert.Equal(ForestMachineState.Unloading, m.State);
        Assert.Equal(0, m.Target.Volume);
        float volume = m.Cargo;
        double value = m.CargoValue;
        float last = volume - (ForwarderLoading.Count(volume) - 1) * ForwarderLoading.LogVolume;
        // It first drives round to stand beside the landing; then the head takes the top log.
        for (int i = 0; i < 300 && m.WorkPresentation.Current is not { Held: true }; i++) w.Update(1d / 30);
        Assert.Equal(0, m.Target.Volume);
        var grasp = Assert.IsType<WorkAnimationSample>(m.WorkPresentation.Current);
        Assert.Equal(last, grasp.HeldVolume, 4);
        Reload(w);
        m = Processor(w);
        Assert.Equal(grasp, m.WorkPresentation.Current);
        for (int i = 0; i < 100 && m.Target.Volume == 0; i++) w.Update(1d / 30);
        Assert.Equal(last, m.Target.Volume, 4);
        Assert.Equal(volume, m.Target.Volume + m.Cargo, 4);
        Assert.Equal(value, m.Target.Value + m.CargoValue, 4);
    }

    [Fact]
    public void ABlockedGrappleWaitsWithItsLoadAndResumesWithoutLosingWood()
    {
        using var w = Open();
        var carrier = w.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        for (int i = 0; i < 3000 && carrier.LogTransferVolume == 0; i++) w.Update(1d / 30);
        Assert.True(carrier.LogTransferVolume > 0);
        var work = WorkAnimationSample.Capture(carrier, w.Logistics);
        var frames = TimberFrames.For(w.Map, carrier, work);
        var grip = TimberHandlingPose.Transfer(work, work.Time, frames.Front, frames.Trailer, frames.Pile);
        var obstacle = Processor(w);
        var original = obstacle.Kinematics.Units[0];
        obstacle.State = ForestMachineState.Parked;
        var at = new PlanPoint(grip.Contact.X / WorldScale.MetresToWorld, grip.Contact.Y / WorldScale.MetresToWorld);
        obstacle.Kinematics.MoveOnTrack(at - PlanPoint.Forward(0) * 2, 0);
        var before = (carrier.WorkTime, carrier.LogTransferVolume, carrier.Cargo, carrier.Source.Volume, carrier.LogContacts);
        w.Update(1d / 30);
        Assert.Equal(before, (carrier.WorkTime, carrier.LogTransferVolume, carrier.Cargo, carrier.Source.Volume, carrier.LogContacts));
        obstacle.Kinematics.MoveOnTrack(original.Axle, original.Yaw);
        for (int i = 0; i < 100 && carrier.LogContacts == before.LogContacts; i++) w.Update(1d / 30);
        Assert.Equal(before.LogContacts + 1, carrier.LogContacts);
        Assert.Equal(before.Cargo + before.LogTransferVolume, carrier.Cargo, 5);
    }

    [Fact]
    public void TheLiftedPieceFollowsTheJawThenLinesUpWithTheTurnedTrailer()
    {
        var m = new ForestMachine { Kind = ForestMachineKind.Forwarder, State = ForestMachineState.Loading,
            Source = new TimberStack { Volume = 2 * ForwarderLoading.LogVolume, Value = 200 }, Tuning = ClassicPace.Tuning };
        var trailer = Matrix4.CreateRotationZ(.75f) * Matrix4.CreateTranslation(1, .6f, .1f);
        var pile = Matrix4.CreateRotationZ(-.5f) * Matrix4.CreateTranslation(-1, -2, 0);
        ForwarderLoading.Step(m, 2.57, (_, _) => throw new Exception());
        var held = WorkAnimationSample.Capture(m, null);
        var start = TimberHandlingPose.Transfer(held, 0, Matrix4.Identity, trailer, pile);
        var end = TimberHandlingPose.Transfer(held, 5.7, Matrix4.Identity, trailer, pile);
        const float s = ForestMachineRenderer.MetreScale;
        var pickup = Vector3.TransformPosition(ForwarderLoading.Slot(1, false) * s, pile);
        var drop = Vector3.TransformPosition(ForwarderLoading.Slot(0, true) * s, trailer);
        Assert.InRange((start.Contact - pickup).Length, 0, .001f);
        Assert.InRange((end.Contact - drop).Length, 0, .001f);
        Assert.InRange(Math.Abs(Vector3.Dot(end.Axis, trailer.Row0.Xyz)), .999f, 1.001f);
        var high = TimberHandlingPose.Transfer(held, 4, Matrix4.Identity, trailer, pile);
        Assert.True(high.Contact.Z > Math.Max(start.Contact.Z, end.Contact.Z));
        ForwarderLoading.Step(m, 3.6, (_, _) => throw new Exception());
        var released = WorkAnimationSample.Capture(m, null);
        Assert.False(released.Held);
        Assert.InRange((TimberHandlingPose.Transfer(released, 5.8, Matrix4.Identity, trailer, pile).Contact - drop).Length, 0, .001f);
    }

    [Fact]
    public void DirectMillDeliveryAimsAtTheExistingYardPile()
    {
        using var w = Open();
        var mill = Assert.Single(w.Logistics.Mills);
        mill.Stock = 2 * ForwarderLoading.LogVolume;
        var m = new ForestMachine {
            Kind = ForestMachineKind.Forwarder, State = ForestMachineState.Unloading, Destination = mill.TileId,
            Cargo = ForwarderLoading.LogVolume, Tuning = ClassicPace.Tuning
        };
        var work = WorkAnimationSample.Capture(m, w.Logistics);
        Assert.Equal(2, TimberHandlingPose.StackIndex(work));
        Assert.Equal(mill.Position, work.MillPosition);
    }

    [Fact]
    public void ForwarderTakesTheShortTopPieceItActuallyGrips()
    {
        var m = new ForestMachine { Kind = ForestMachineKind.Forwarder, State = ForestMachineState.Loading,
            Source = new TimberStack { Volume = 2.25f * ForwarderLoading.LogVolume, Value = 225 }, Tuning = ClassicPace.Tuning };
        ForwarderLoading.Step(m, 2.57, (_, _) => throw new Exception());
        Assert.Equal(.25f * ForwarderLoading.LogVolume, m.LogTransferVolume, 5);
        Assert.Equal(25, m.LogTransferValue, 4);
        Assert.Equal(2 * ForwarderLoading.LogVolume, m.Source.Volume, 5);
        ForwarderLoading.Step(m, 3.6, (_, _) => throw new Exception());
        Assert.Equal(.25f * ForwarderLoading.LogVolume, m.Cargo, 5);
        Assert.Equal(25, m.CargoValue, 4);
    }
}
