using ForesTycoon.Editor;
using ForesTycoon.Rules;
using OpenTK.Mathematics;
namespace ForesTycoon.Tests;
public class ForwarderCraneTests
{
    [Fact]
    public void ClawsCloseOnTheDiameterBeforeLiftingAndReleaseAfterSetDown()
    {
        Vector3 start = new(-4.65f, 2.85f, .2f), end = new(-5.9f, 0, .2f);
        float Jaw(float phase, float diameter) {
            var point = ForwarderLoading.Target(start, end, phase, out float jaw, skidder: true, diameter: diameter);
            if (phase <= .32f) Assert.Equal(start, point);
            if (phase >= .71f) Assert.Equal(end, point);
            return jaw;
        }
        Assert.True(Jaw(.25f, .4f) > Jaw(.32f, .4f));
        Assert.True(Jaw(.32f, .2f) < Jaw(.32f, .6f));
        Assert.Equal(Jaw(.32f, .4f), Jaw(.71f, .4f));
        Assert.Equal(Jaw(.25f, .4f), Jaw(.77f, .4f));
        Assert.Equal(end.X + 2.5f, TimberHandlingPose.DragSeat(end, 1).X + .5f, 4);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void OriginalGrappleReachesTheTimberThroughoutTheTrial(bool skidder, bool loading)
    {
        var model = MachineModelFile.Load(skidder ? "skidder" : "forwarder", MachineModelBindingTests.Tractor);
        if (model == null) return;
        var rig = new ForwarderCraneRig(model);
        var pose = model.CreatePose();
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(skidder ? MotionTrial.Skidder : MotionTrial.Forwarder,
            loading ? TrialMotion.Loading : TrialMotion.Unloading, rules);
        var logistics = trial.World.Logistics;
        var machine = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder && m.Skidder == skidder);
        float worst = 0;
        string detail = "";
        int held = 0;
        bool grounded = false, lifted = false;
        while (trial.Time < trial.Duration) {
            trial.Advance(MotionTrial.Step);
            if (machine.LogCycleDuration <= 0) continue;
            var work = WorkAnimationSample.Capture(machine, logistics);
            if (work.CycleDuration <= 0) continue;
            var frames = TimberFrames.For(trial.World.Map, machine, work);
            var grip = TimberHandlingPose.Transfer(work, work.Time, frames.Front, frames.Trailer, frames.Pile);
            if (skidder) {
                if (work.Held) Assert.Equal(2.15f, grip.GripOffset, 3);
                grounded |= work.Cargo > 0 && work.DragLift == 0;
                lifted |= work.Cargo > 0 && work.DragLift > .8f;
                grip = grip.Gather(work, work.Time, frames.Trailer, machine.Pieces);
            }
            rig.Grip(pose, frames.Front, grip, default);
            if (work.Held) held++;
            if (rig.Error > worst) {
                worst = rig.Error;
                detail = $"missed {worst} at {trial.Time} phase {work.TransferPhase(work.Time)}, target {Vector3.TransformPosition(grip.Grasp,frames.Front.Inverted()) / TimberHandlingPose.Scale}";
            }
        }
        Assert.True(held > 0);
        if (skidder) Assert.True(grounded && lifted);
        Assert.True(worst < .025f, detail);
    }

    [Theory]
    [InlineData("skidder", "tractor")]
    [InlineData("forwarder", "forestry_vehicle")]
    public void DistantTargetKeepsTheOriginalBoomRigidAndTheClawsAttached(string kind, string family)
    {
        var bindings = new PresentationBindings();
        CheckArm(MachineModelFile.Load(kind, MachineModelBindingTests.Tractor));
        for (int i = 1; i <= 3; i++) {
            bindings.MachineModels[kind] = new() { File = $"Assets/Licensed/{family}_{i:000}.glb" };
            CheckArm(MachineModelFile.Load(kind, new PresentationProfile(bindings)));
        }
    }

    private static void CheckArm(AnimatedGlbModel model)
    {
        if (model == null) return;
        var rig = new ForwarderCraneRig(model);
        Assert.True(rig.Available);
        var pose = model.CreatePose();
        pose.Evaluate(null, 0);
        int Node(string name) => Array.FindIndex(model.Nodes, n => n.Name == name);
        int[] arm = new[] { "knee_1", "knee_2", "knee_3", "knee_4", "knee_5", "calw.L", "claw,R" }.Select(Node).ToArray();
        var rest = arm.Select(i => pose.World[i].Row3.Xyz).ToArray();
        rig.Solve(pose, new(-14, .2f, 4), .3f, .8f);
        Assert.True(rig.Error > 1);
        for (int i = 1; i < arm.Length; i++) {
            int parent = i == 6 ? 4 : i - 1;
            var a = pose.World[arm[i]];
            Assert.Equal(1, a.Row1.Xyz.Length, 4);
            Assert.Equal((rest[i] - rest[parent]).Length, (a.Row3.Xyz - pose.World[arm[parent]].Row3.Xyz).Length, 4);
        }
    }

    [Fact]
    public void RaisedGrappleKeepsTheElbowAboveTheBunkAfterALongReach()
    {
        string asset = ContentFiles.Find("Assets/Licensed/forwarder.glb");
        if (!File.Exists(asset)) return;
        var model = AnimatedGlbModel.Load(asset);
        var pose = model.CreatePose();
        int elbow = Array.FindIndex(model.Nodes, n => n.Name == "knee_3");
        var rig = new ForwarderCraneRig(model);
        foreach (float side in new[] { -1f, 1f }) {
            for (int frame = 0; frame <= 100; frame++) {
                var p = ForwarderLoading.Target(ForwarderLoading.Slot(12, true), new(1, side * 6, .2f), frame / 100f, out float jaw);
                rig.Solve(pose, new(p.X, p.Z, -p.Y), jaw);
                if (p.Z < 4.4f || rig.Error > .025f) continue;
                Assert.True(pose.World[elbow].Row3.Y > 3.5f, $"Low elbow at frame {frame}, target {p}, elbow {pose.World[elbow].Row3}");
            }
            Assert.InRange(rig.Error, 0, .01f);
        }
    }

    [Fact] public void IkFollowsBothRoadSidesAndExportReplaysTheSamePose()
    {
        string asset=ContentFiles.Find("Assets/Licensed/forwarder.glb");
        if(!File.Exists(asset))return;
        var model=AnimatedGlbModel.Load(asset);var rig=new ForwarderCraneRig(model);var pose=model.CreatePose();
        foreach(float side in new[]{-1f,1f})
            for(int frame=0;frame<=240;frame++) {
                var p=ForwarderLoading.Target(new Vector3(-4.8f,side*3.5f,.2f),ForwarderLoading.Slot(0,true),frame/240f,out float jaw);
                rig.Solve(pose,new Vector3(p.X,p.Z,-p.Y),jaw);
                Assert.InRange(rig.Error,0,.01f);
            }
        // A full 14 m³ load uses 23 slots, including the upper rows and both directions.
        for (int slot = 0; slot < 23; slot++)
            foreach (bool unloading in new[] { false, true })
                for (int frame = 0; frame <= 120; frame++)
                {
                    Vector3 ground = new(-4.8f, -3.5f, .2f), bunk = ForwarderLoading.Slot(slot, true);
                    var target = ForwarderLoading.Target(unloading ? bunk : ground, unloading ? ground : bunk, frame / 120f, out float jaw);
                    rig.Solve(pose, new Vector3(target.X, target.Z, -target.Y), jaw);
                    Assert.InRange(rig.Error, 0, .01f);
                }
        string output=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".glb");
        try {
            void Sample(AnimatedGlbModel.Pose p,float t) {
                var target=ForwarderLoading.Target(new Vector3(-4.8f,-3.5f,.2f),ForwarderLoading.Slot(0,true),t/8,out float jaw);
                rig.Solve(p,new Vector3(target.X,target.Z,-target.Y),jaw);
            }
            GlbAnimationWriter.Write(asset,output,"Roundtrip",model,8,30,Sample);
            var copy=AnimatedGlbModel.Load(output);var playback=copy.CreatePose();
            foreach(float time in new[]{0f,2.56f,4f,6.16f,7.5f}) {
                Sample(pose,time);playback.Evaluate("Roundtrip",time);
                int grip=Array.FindIndex(model.Nodes,n=>n.Name=="knee_5");
                float error=(pose.World[grip].Row3.Xyz-playback.World[grip].Row3.Xyz).Length;
                Assert.True(error<.005f,$"At {time}: {error}; live {pose.World[grip].Row3}, playback {playback.World[grip].Row3}");
            }
        } finally {File.Delete(output);}
    }
}
