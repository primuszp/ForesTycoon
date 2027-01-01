using OpenTK.Mathematics;
namespace ForesTycoon.Tests;
public class ForwarderLoadingTests
{
    // Rounding once made a log half a micrometre too long, and the saved game refused to load.
    [Fact]
    public void NoCrosscutIsLongerThanALogAndOlderSavesLoadAllTheSame()
    {
        for (int i = 0; i < 4000; i++) {
            var tree = new ForestTree(7, 42, ForestSpecies.Oak, .3f, .4f, 1337, 0, 80, new(.12f + i % 37 * .011f, 9 + i * .0053f, 3.8f), default, 1);
            var stem = new GroundTimber(tree, ForestTree.Volume(tree.Dimensions));
            var pieces = Array.Empty<CutLog>();
            CutLog.Feed(ref pieces, stem, new(new(stem.Volume, stem.Volume * 40, stem.Volume * tree.Dimensions.Diameter), default, default));
            Assert.All(pieces, p => Assert.True(p.Length <= CutLog.Metres, $"{p.Length:R} m"));
        }
        CutLog[] saved = [new(7, 0, MathF.BitIncrement(CutLog.Metres), new(new(.5, 20, .15), default, default))];
        Assert.Equal(CutLog.Metres, CutLog.Restore(saved, .5, 20)[0].Length);
    }

    [Fact]
    public void TakingTheLastCutLogLeavesASaveableEmptyStack()
    {
        var stack = new TimberStack();
        foreach (double volume in new[] { .1, .4 }) {
            var log = new CutLog(34, 0, 5, new(new(volume, 100 * volume), default, default));
            stack.Add(log.Volume, log.Grades.Total.Value, log.Grades, log);
        }
        stack.Take(.4f);
        stack.Take(.1f);
        Assert.Empty(stack.Pieces);
        Assert.Equal(0, stack.StoredVolume);
        Assert.Equal(0, stack.Value);
        Assert.Equal(default, stack.Grades);
        stack.Grades.Validate(stack.Volume, stack.Value);
    }

    [Fact]
    public void TheSameShortLogMovesFromTheStackThroughTheGrappleToTheDeckAndBack()
    {
        var carrier = Machine(0);
        var landing = new TimberStack();
        var bottom = new CutLog(34, 0, 5, new(new(.72, 36, .34), default, default));
        var top = new CutLog(34, 5, 1.7f, new(new(.24, 12, .11), default, default));
        foreach (var piece in new[] { bottom, top })
            carrier.Source.Add(piece.Volume, piece.Grades.Total.Value, piece.Grades, piece);
        var before = WorkAnimationSample.Capture(carrier, null);
        Assert.Equal(top, before.Piece);
        Assert.Equal(carrier.Source.Seat(top, 1).Slot, before.StackSeat);
        ForwarderLoading.Step(carrier, 2.57, (_, _) => throw new Exception());
        Assert.Equal(top, carrier.GrapplePiece);
        Assert.Equal(bottom, Assert.Single(carrier.Source.Pieces));
        var grip = WorkAnimationSample.Capture(carrier, null);
        Assert.Equal(before.StackSeat, grip.StackSeat);
        ForwarderLoading.Step(carrier, 3.6, (_, _) => throw new Exception());
        Assert.Equal(top, Assert.Single(carrier.Pieces));
        Assert.Equal(grip.BunkSeat, WorkAnimationSample.Capture(carrier, null).BunkSeat);
        ForwarderLoading.Step(carrier, 2, (_, _) => throw new Exception());
        carrier.State = ForestMachineState.Unloading;
        Assert.True(ForwarderLoading.Step(carrier, 8, (amount, value) =>
            landing.Add(amount, value, carrier.GrappleGrades, carrier.GrapplePiece)));
        Assert.Equal(top, Assert.Single(landing.Pieces));
        Assert.Empty(carrier.Pieces);
        Assert.Equal(12, landing.Value);
        Assert.Equal(36, carrier.Source.Value);
        var withdrawal = landing.Take(.06f);
        Assert.Equal(3, withdrawal.Value, 5);
        var rest = Assert.Single(landing.Pieces);
        Assert.Equal(top.TreeId, rest.TreeId);
        Assert.Equal(top.Start + top.Length, rest.Start + rest.Length, 5);
        Assert.Equal(.18f, rest.Volume, 5);
    }

    [Fact]
    public void MixedSaveFinishesTheNamedLoadBeforePickingBulkWoodFromUnderIt()
    {
        var carrier = Machine(2);
        var piece = new CutLog(34, 5, 1.7f, new(new(.24, 12, .11), default, default));
        carrier.Source.Add(piece.Volume, 12, piece.Grades, piece);
        ForwarderLoading.Step(carrier, 8, (_, _) => throw new Exception());
        Assert.True(ForwarderLoading.Step(carrier, .1, (_, _) => throw new Exception()));
        Assert.Equal(piece, Assert.Single(carrier.Pieces));
        Assert.Equal(2 * ForwarderLoading.LogVolume, carrier.Source.Volume, 5);
        Assert.Equal(0, carrier.LogCycleDuration);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void CapacityReductionDuringCraneCyclePreservesEveryLog(double beforeReduction)
    {
        var m = Machine(20); m.Cargo = 3; m.CargoValue = 300;
        float initial = m.Cargo + m.Source.Volume; double value = m.CargoValue + m.Source.Value;
        ForwarderLoading.Step(m, beforeReduction, (_, _) => throw new Exception());
        m.Tuning = GameTuning.FromOverrides(new Dictionary<string, double> { ["ForwarderCapacity"] = 1 });
        bool done = false;
        for (int i = 0; i < 300 && !done; i++) done = ForwarderLoading.Step(m, 1d / 30, (_, _) => throw new Exception());
        Assert.True(done); Assert.Equal(0, m.LogTransferVolume);
        Assert.Equal(initial, m.Cargo + m.Source.Volume, 4);
        Assert.Equal(value, m.CargoValue + m.Source.Value, 4);
        Assert.Equal(1, m.CargoFill);
        m.State = ForestMachineState.Unloading;
        float received = 0; double receivedValue = 0; done = false;
        for (int i = 0; i < 3000 && !done; i++) done = ForwarderLoading.Step(m, 1d / 30, (amount, price) => { received += amount; receivedValue += price; });
        Assert.True(done); Assert.Equal(initial, received + m.Source.Volume, 4);
        Assert.Equal(value, receivedValue + m.Source.Value, 4);
    }
    private static ForestMachine Machine(float logs) => new() {Kind=ForestMachineKind.Forwarder,State=ForestMachineState.Loading,
        Source=new TimberStack{Volume=logs*ForwarderLoading.LogVolume,Value=logs*100},Tuning=ClassicPace.Tuning};
    [Theory] [InlineData(2)] [InlineData(3)] [InlineData(10)]
    public void DurationCountsLogsAndConservesVolumeAndValue(int logs)
    {
        var m=Machine(logs);double seconds=0;bool done=false;
        while(!done && seconds<100){done=ForwarderLoading.Step(m,1.0/30,(_,_)=>throw new Exception());seconds+=1.0/30;}
        Assert.True(done);Assert.InRange(seconds,logs*8-.001,logs*8+.1);
        Assert.InRange(Math.Abs(m.Cargo-logs*ForwarderLoading.LogVolume),0,.0001f);
        Assert.InRange(Math.Abs(m.CargoValue-logs*100),0,.001);Assert.Equal(0,m.LogTransferVolume);
        m.State=ForestMachineState.Unloading;float received=0;double value=0;done=false;
        for(int i=0;i<logs*250&&!done;i++)done=ForwarderLoading.Step(m,1.0/30,(a,v)=>{received+=a;value+=v;});
        Assert.True(done);Assert.InRange(Math.Abs(received-logs*ForwarderLoading.LogVolume),0,.0001f);
        Assert.InRange(Math.Abs(value-logs*100),0,.001);Assert.InRange(m.Cargo,0,.0001f);
    }
    [Fact] public void GraspReservesAndReleaseDeliversOneLog()
    {
        var m=Machine(3);ForwarderLoading.Step(m,2.57,(_,_)=>{});
        Assert.Equal(2,ForwarderLoading.Count(m.Source.Volume));Assert.Equal(0,m.Cargo);
        Assert.Equal(ForwarderLoading.LogVolume,m.LogTransferVolume);
        ForwarderLoading.Step(m,3.6,(_,_)=>{});
        Assert.Equal(1,ForwarderLoading.Count(m.Cargo));Assert.Equal(0,m.LogTransferVolume);
    }
    [Fact] public void BunkBuildsBottomUpAndHighestSlotIsRemovedFirst()
    {
        float previous=0;
        for(int i=0;i<23;i++){Vector3 slot=ForwarderLoading.Slot(i,true);Assert.True(slot.Z>=previous);previous=slot.Z;}
        var m=Machine(0);m.State=ForestMachineState.Unloading;m.Cargo=2.5f*ForwarderLoading.LogVolume;m.CargoValue=250;
        ForwarderLoading.Step(m,2.57,(_,_)=>{});
        Assert.InRange(m.LogTransferVolume,.49f*ForwarderLoading.LogVolume,.51f*ForwarderLoading.LogVolume);
        Assert.Equal(2,ForwarderLoading.Count(m.Cargo));
    }
    [Fact] public void PartialCapacityDoesNotLoseTimber()
    {
        var m=Machine(2);m.Cargo=m.Capacity-.1f;float before=m.Cargo+m.Source.Volume;
        bool done=false;for(int i=0;i<250&&!done;i++)done=ForwarderLoading.Step(m,1.0/30,(_,_)=>{});
        Assert.True(done);Assert.Equal(m.Capacity,m.Cargo,4);Assert.Equal(before,m.Cargo+m.Source.Volume,4);
    }
}
