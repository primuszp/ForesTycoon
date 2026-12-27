using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public sealed class TimberCollisionTests
{
    [Fact]
    public void RepeatedSweepsMatchFullObstacleChecksAcrossTheYard()
    {
        var space = new TimberObstacles();
        var random = new Random(531);
        float Offset() => random.NextSingle() * 6 - 3;
        Vector3 Point() => new(Offset(), Offset(), Offset() + 1);
        for (int i = 0; i < 80; i++)
            space.Add(TimberBody.Piece(Point(), Vector3.UnitX, random.NextSingle()));
        space.Machine(ForestMachineKind.Forwarder, Matrix4.CreateRotationZ(.5f), Matrix4.Identity);

        bool Original(TimberBody from, TimberBody to)
        {
            float travel = Math.Max((from.A - to.A).Length, (from.B - to.B).Length) * .5f;
            var mid = new TimberBody((from.A + to.A) * .5f, (from.B + to.B) * .5f, Math.Max(from.Radius, to.Radius));
            if (!space.Blocks(mid with { Radius = mid.Radius + travel })) return false;
            return travel <= .00035f * .5f || space.Blocks(mid) || Original(from, mid) || Original(mid, to);
        }

        for (int i = 0; i < 400; i++) {
            var a = Point();
            var from = TimberBody.Piece(a, Vector3.UnitX, i % 2, .3f);
            var to = TimberBody.Piece(a + Point() * .25f, Vector3.UnitY, 1);
            Assert.Equal(Original(from, to), space.BlocksSweep(from, to));
        }
    }

    [Fact]
    public void NativeProcessorMovesTheJawsAroundTheStemWithoutChangingTheBody()
    {
        string file = ContentFiles.Find("Assets/Licensed/harvester.glb");
        if (!File.Exists(file)) return;
        var model = AnimatedGlbModel.Load(file);
        var pose = model.CreatePose();
        pose.Evaluate(null, 0);
        int Node(string name) => Array.FindIndex(model.Nodes, n => n.Name == name);
        var body = pose.World[Node("body")];
        string[] chain = ["knee_1", "knee_2", "knee_3", "knee_4"];
        var joints = chain.Select(name => pose.World[Node(name)].Row3.Xyz).ToArray();
        void CheckLinkage()
        {
            // The wrist rotates the head independently below the three parallel boom pins.
            var pin = pose.World[Node("knee_1")].Row2.Xyz.Normalized();
            for (int i = 0; i < chain.Length - 1; i++) {
                var joint = pose.World[Node(chain[i])];
                var next = pose.World[Node(chain[i + 1])].Row3.Xyz;
                Assert.InRange(Math.Abs(Vector3.Dot(pin, joint.Row2.Xyz.Normalized())), .9999f, 1.0001f);
                Assert.True(Math.Abs((next - joint.Row3.Xyz).Length - (joints[i + 1] - joints[i]).Length) < .001f, $"link {i} {joint.Row3.Xyz} to {next}");
            }
        }
        var rig = new ProcessorHeadRig(model);
        Assert.True(rig.Available);
        Vector3 target = new(4.1f, 0, .61f);
        var grip = new TimberHandlingPose(target * TimberHandlingPose.Scale, Vector3.UnitZ, .65f);
        rig.Grip(pose, Matrix4.Identity, grip, .2f, 0);
        var open = pose.World[Node("claw.L")];
        rig.Grip(pose, Matrix4.Identity, grip with { Jaw = 0 }, .2f, 1);
        Assert.NotEqual(open, pose.World[Node("claw.L")]);
        Assert.Equal(body, pose.World[Node("body")]);
        var tilted = grip with { Axis = new Vector3(.7f, .4f, .6f).Normalized(), Jaw = 0 };
        rig.Grip(pose, Matrix4.Identity, tilted, .2f, 0);
        CheckLinkage();
        var hubs = pose.World[Node("disk.R")].Row3.Xyz - pose.World[Node("disk.L")].Row3.Xyz;
        Assert.InRange(Math.Abs(Vector3.Dot(hubs.Normalized(), new Vector3(tilted.Axis.X, tilted.Axis.Z, -tilted.Axis.Y))), 0, .001f);
        Assert.InRange((rig.Centre(pose) - new Vector3(target.X, target.Z, 0)).Length, 0, .001f);
        var machine = new ForestMachine { Kind = ForestMachineKind.Harvester, State = ForestMachineState.Unloading,
            Target = new TimberStack(), Cargo = 3, WorkTime = 1.2 };
        var work = WorkAnimationSample.Capture(machine, null);
        const float k = TimberHandlingPose.Scale;
        var pile = Matrix4.CreateRotationZ(-MathF.PI / 2) *
            Matrix4.CreateTranslation((TimberHandlingPose.Shoulder + 1.06f) * k, -TimberHandlingPose.SwingRadius * k, 0);
        for (int i = 0; i <= 100; i++) {
            var swing = TimberHandlingPose.Transfer(work, 0, Matrix4.Identity, Matrix4.Identity, pile, i * .01f);
            rig.Grip(pose, Matrix4.Identity, swing, .2f, 0);
            CheckLinkage();
        }
    }

    [Fact]
    public void ProcessorClearsTheStumpBeforeTippingAndStaysLowDuringTransfer()
    {
        var stem = new ProcessorStem(1, 0, 0, ProcessorStem.GripHeight, ForestSpecies.Oak,
            FallRemaining: ProcessorStem.FallSeconds * .84);
        var (butt, tip) = TimberHandlingPose.Falling(stem, new(.3f, 0, .1f), new(3, 0, .1f), .1f);
        Assert.InRange(butt.Z - WorldScale.SawHeight, .27f * WorldScale.MetresToWorld, .29f * WorldScale.MetresToWorld);
        Assert.InRange((tip - butt).Xy.Length, 0, .0001f);
        var machine = new ForestMachine { Kind = ForestMachineKind.Harvester, State = ForestMachineState.Unloading,
            Target = new TimberStack(), Cargo = 3, WorkTime = 1.2 };
        var work = WorkAnimationSample.Capture(machine, null);
        var pile = Matrix4.CreateTranslation(0, -2, 0);
        for (int i = 0; i <= 100; i++) {
            var pose = TimberHandlingPose.Transfer(work, 0, Matrix4.Identity, Matrix4.Identity, pile, i * .01f);
            Assert.InRange(pose.Contact.Z / TimberHandlingPose.Scale, .19f, 1.1f);
        }
    }

    [Fact]
    public void CrossingLogsCannotTunnelBetweenTicksButTangentLogsMayRest()
    {
        var space = new TimberObstacles();
        space.Add(new(-Vector3.UnitX, Vector3.UnitX, .1f));
        var crossing = new TimberBody(-Vector3.UnitY, Vector3.UnitY, .1f);
        Assert.True(space.Blocks(crossing));
        Assert.False(space.Blocks(crossing.Shift(Vector3.UnitZ * .2f)));
        Assert.True(space.BlocksSweep(crossing.Shift(Vector3.UnitZ), crossing.Shift(-Vector3.UnitZ)));
        Assert.False(space.BlocksSweep(crossing.Shift(Vector3.UnitZ), crossing.Shift(Vector3.UnitZ * .2f)));
        Assert.False(space.Blocks(crossing.Shift(Vector3.UnitX * 1.3f)));
    }

    [Fact]
    public void SweptLogChecksTheRotatedCabAndTheTrailerStakes()
    {
        var space = new TimberObstacles();
        var front = Matrix4.CreateRotationZ(.85f) * Matrix4.CreateTranslation(12, -9, 2);
        var rear = Matrix4.CreateRotationZ(.34f) * front;
        space.Machine(ForestMachineKind.Forwarder, front, rear);
        TimberBody At(Matrix4 frame, float x, float y, float z) =>
            TimberBody.Piece(Vector3.TransformPosition(new Vector3(x, y, z) * TimberHandlingPose.Scale, frame), frame.Row0.Xyz, 1);
        Assert.True(space.Blocks(At(front, 0, 0, 2)));
        Assert.False(space.Blocks(At(rear, -5.9f, 0, 2.2f)));
        Assert.True(space.BlocksSweep(At(rear, -5.9f, 3, 3), At(rear, -5.9f, 0, 3)));
        Assert.False(space.BlocksSweep(At(rear, -5.9f, 3, 5), At(rear, -5.9f, 0, 5)));
    }
}
