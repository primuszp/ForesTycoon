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
    public void ProcessorWorkingSectorExcludesTreesBesideTheCabOrBehindIt()
    {
        Assert.True(ForestryLogistics.WithinBoomReach(new(7, 2), 0));
        Assert.False(ForestryLogistics.WithinBoomReach(new(2, 0), 0));
        Assert.False(ForestryLogistics.WithinBoomReach(new(10, 0), 0));
        Assert.False(ForestryLogistics.WithinBoomReach(new(-7, 0), 0));
        Assert.True(ForestryLogistics.WithinBoomReach(new(-7, 0), Math.PI));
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
        float length = (tip - butt).Xy.Length / WorldScale.MetresToWorld;
        Assert.InRange(length, log.Tree.Dimensions.Height - .36f, log.Tree.Dimensions.Height);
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
        Assert.InRange((tip + Vector3.UnitZ * TimberHandlingPose.FeedLift(radius) - final.Tip).Length, 0, .001f);
        Assert.Equal(1.05f, (final.Butt.Z - butt.Z + radius) / WorldScale.MetresToWorld, .001f);
        Assert.Equal(0, m.Cargo);
        Assert.Equal(stem.Id, m.ProcessorStem?.Id);
        Reload(w);
        m = Processor(w);
        Assert.True(w.Forest.TryGetPresentedPatch(m.Tile, out patch));
        Assert.Equal((butt, tip, radius), w.Map.GroundLogPlacement(w.Map.Tiles[m.Tile], Assert.Single(patch.Logs)));
        for (int i = 0; i < 100 && m.Cargo == 0; i++) w.Update(1d / 30);
        Assert.True(m.Cargo > 0);
        Assert.Equal(axle, m.Kinematics.Units[0].Axle);
        Assert.Equal(stem.Id, m.WorkPresentation.Current?.ProcessorStem?.Id);
        Assert.True(w.Forest.TryGetPresentedPatch(m.Tile, out patch));
        Assert.Equal(log.Volume, m.Cargo + patch.Depot, 4);
        Assert.InRange((log.Volume - patch.Depot) / log.VolumePerMetre, 0,
            ForestryLogistics.ProcessorFeedSpeed * 4 / 30 + .001f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStemNeverPassesThroughAnotherMachineEvenAfterAProlongedStop(bool beforeCut)
    {
        using var w = Open();
        var m = Processor(w);
        for (int i = 0; i < 600 && m.ProcessorStem?.Standing != beforeCut; i++) w.Update(1d / 30);
        var stem = Assert.IsType<ProcessorStem>(m.ProcessorStem);
        var blocker = new ForestMachine {
            Id = 100, Kind = ForestMachineKind.Harvester, TuningSource = w.Logistics,
            Path = [m.Tile], State = ForestMachineState.Parked,
            SteeringDriver = new(new VehicleKinematics(m.Kinematics.Profile, stem.Metres, 0))
        };
        w.Logistics.Machines.Add(blocker);
        for (int i = 0; i < 400; i++) w.Update(1d / 30);
        Assert.True(m.StemWait >= 300);
        Assert.Equal(stem.Id, m.ProcessorStem?.Id);
        Assert.Equal(beforeCut, m.ProcessorStem?.Standing);
        Assert.Equal(stem.FallRemaining, m.ProcessorStem?.FallRemaining);
        Assert.Equal(0, m.Cargo);
        w.Logistics.Machines.Remove(blocker);
        for (int i = 0; i < 200 && m.Cargo == 0; i++) w.Update(1d / 30);
        Assert.True(m.Cargo > 0);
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
    public void GroundPiecesStayOnTheTerrainThroughSteeringAndReload()
    {
        using var w = Open();
        var m = Processor(w);
        for (int i = 0; i < 900 && m.Pieces.Length < 2; i++) w.Update(1d / 30);
        Assert.True(m.Pieces.Length >= 2);
        Matrix4 Load()
        {
            var work = WorkAnimationSample.Capture(m, w.Logistics);
            var frames = TimberFrames.For(w.Map, m, work);
            return TimberHandlingPose.ProcessorLoadFrame(frames.Front, work);
        }
        var rest = Load();
        var piece = m.Pieces[0];
        Reload(w);
        m = Processor(w);
        Assert.Equal(rest, Load());
        m.Kinematics.MoveOnTrack(m.Kinematics.Units[0].Axle + new PlanPoint(3, -2), 1.2);
        Assert.Equal(piece, m.Pieces[0]);
        Assert.Equal(rest, Load());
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
        var piece = m.Pieces[^1];
        Assert.NotEqual(0UL, piece.TreeId);
        Assert.InRange(piece.Length, .001f, 5f);
        float last = piece.Volume;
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
        Assert.Equal(piece, Assert.Single(m.Target.Pieces));
        Assert.DoesNotContain(piece, m.Pieces);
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
        var picked = Assert.IsType<CutLog>(carrier.GrapplePiece);
        Assert.DoesNotContain(picked, carrier.Source.Pieces);
        Assert.DoesNotContain(picked, carrier.Pieces);
        Reload(w);
        carrier = w.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        Assert.Equal(picked, carrier.GrapplePiece);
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
        Assert.Null(carrier.GrapplePiece);
        Assert.Equal(picked, carrier.Pieces[^1]);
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
