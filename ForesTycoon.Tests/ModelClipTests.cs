using OpenTK.Mathematics;
using ForesTycoon.Models;

namespace ForesTycoon.Tests;

/// <summary>The clips tools/cad/animate_models.py writes into the machines of the content library.</summary>
public sealed class ModelClipTests
{
    private const double Cycle = 8, Release = .77 * Cycle;

    // The library is not in the repository; without it there is nothing to check.
    private static AnimatedGlbModel? Load(string name)
    {
        string? path = ContentFiles.Root == null ? null : Path.Combine(ContentFiles.Root, "own", "models", name + ".glb");
        return File.Exists(path) ? AnimatedGlbModel.Load(path) : null;
    }

    // Place of a node in the scene, metres: X forward, Y left, Z up of the machine turned by turn and set at (x, y).
    private static Vector3 At(AnimatedGlbModel model, string clip, double time, string node, float x, float y, float turn)
    {
        var pose = model.CreatePose(); pose.Evaluate(clip, time);
        return (pose.World[Array.FindIndex(model.Nodes, n => n.Name == node)] * Matrix4.CreateRotationX(MathF.PI / 2)
            * Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(turn)) * Matrix4.CreateTranslation(x, y, 0)).Row3.Xyz;
    }

    [Theory]
    [InlineData("loader-landing", "drive,steer,deploy,stow,load,unload,load_bundle,unload_bundle,feed,grip")]
    [InlineData("loader-pedestal", "unload,grip")]
    [InlineData("loader-log", "drive,drive_empty,steer,pick,place")]
    [InlineData("forklift", "drive,drive_empty,steer,pick,place")]
    [InlineData("truck-crane-rear", "drive,steer,deploy,stow,load,unload,load_bundle,unload_bundle,grip")]
    [InlineData("log-deck", "work,work_saw")]
    [InlineData("debarker", "work")]
    [InlineData("chipper-station", "work")]
    [InlineData("saw-line", "work")]
    [InlineData("semi-tipper", "drive,tip")]
    public void MachinesHaveTheirClipsAndEveryMomentCanBeDrawn(string name, string clips)
    {
        if (Load(name) is not { } model) return;
        Assert.Equal(clips.Split(',').Order(), model.Clips.Keys.Order());
        var pose = model.CreatePose();
        foreach (var clip in model.Clips.Values)
            for (int i = 0; i < 200; i++)
            {
                pose.Evaluate(clip.Name, clip.Duration * i / 200);
                Assert.All(pose.World, m => Assert.True(float.IsFinite(m.Row3.X + m.Row3.Y + m.Row3.Z + m.Row0.LengthSquared)));
            }
    }

    [Fact]
    public void TheYardCraneLetsGoOfTheLogWhereTheDeckShowsIt()
    {
        if (Load("loader-pedestal") is not { } crane || Load("log-deck") is not { } deck) return;
        var held = At(crane, "unload", Release - .01, "log", -5.2f, -5.5f, 0);
        var lying = At(deck, "work", Release + .01, "cargo_0", 3.35f, -5.5f, 0); // the log that has just rolled off comes back as the new one
        Assert.InRange((held - lying).Length, 0, .3f);
    }

    [Theory]
    [InlineData("loader-landing", 3)]
    [InlineData("truck-crane", 2)]
    [InlineData("truck-crane-rear", 2)]
    public void TheClawsCloseTighterOnOneLogThanOnABundle(string name, int bundle)
    {
        if (Load(name) is not { } crane) return;
        var pose = crane.CreatePose();
        int Node(string node) => Array.FindIndex(crane.Nodes, n => n.Name == node);
        // How far the left claw has turned in from its drawn place, degrees, half way to the lorry; and the logs in the grapple.
        (float Turn, int Logs) Held(string clip)
        {
            pose.Evaluate(clip, .55 * Cycle);
            Quaternion claw = pose.World[Node("claw_l")].ExtractRotation(), grapple = pose.World[Node("grapple")].ExtractRotation();
            var turn = Quaternion.Normalize(grapple.Inverted() * claw);
            return (-2 * MathHelper.RadiansToDegrees(MathF.Atan2(turn.X, turn.W)), new[] { "log", "log_2", "log_3" }.Count(log => Node(log) is var n and >= 0 && pose.World[n].Row0.Length > .5f));
        }
        foreach (string way in new[] { "load", "unload" })
        {
            var one = Held(way); var several = Held(way + "_bundle");
            Assert.Equal((1, bundle), (one.Logs, several.Logs));
            Assert.InRange(one.Turn - several.Turn, 20, 60);
        }
    }

    [Fact]
    public void ALogKeepsItsPlaceFromDeckToDebarkerToChipper()
    {
        if (Load("log-deck") is not { } deck || Load("debarker") is not { } drum || Load("chipper-station") is not { } chipper) return;
        var rolled = At(deck, "work", .70 * Cycle, "cargo_0", 3.35f, -5.5f, 0);
        var taken = At(drum, "work", .70 * Cycle + .01, "cargo_2", 8.4f, 2.4f, 0);
        Assert.InRange((rolled - taken).Length, 0, .15f);
        var bare = At(drum, "work", .95 * Cycle - .01, "bare", 8.4f, 2.4f, 0);
        var drawn = At(chipper, "work", .95 * Cycle + .01, "cargo_0", 8.4f, 15.2f, 90);
        Assert.InRange((bare - drawn).Length, 0, .15f);
    }

    [Fact]
    public void TheDeckRollsTheLogOntoTheSawCarriage()
    {
        if (Load("log-deck") is not { } deck || Load("saw-line") is not { } saw) return;
        double landing = 3 * Cycle + .70 * Cycle;
        var rolled = At(deck, "work_saw", landing, "cargo_0", -.4f, 11.1f, -90);
        var lying = At(saw, "work", landing + .01, "cargo_0", 4, 5.5f, 0);
        Assert.InRange((rolled - lying).Length, 0, .2f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryCutOfTheBandSawRunsInsideTheWood(int cut)
    {
        if (Load("saw-line") is not { } saw) return;
        double time = cut == 0 ? 3.6 : cut * Cycle + 2.4; // half way through the pass
        var pose = saw.CreatePose(); pose.Evaluate("work", time);
        float Size(string node) => pose.World[Array.FindIndex(saw.Nodes, n => n.Name == node)].Row0.Length;
        float blade = At(saw, "work", time, "kerf", 0, 0, 0).Y;
        // The board being cut lies against the blade on one side, what stays on the carriage on the other; the open cut is behind the blade.
        Assert.InRange(At(saw, "work", time, $"board_{cut}", 0, 0, 0).Y - blade, .05f, .09f);
        Assert.InRange(blade - At(saw, "work", time, $"cant_{cut}", 0, 0, 0).Y, -.18f, .26f);
        Assert.True(Size($"board_{cut}") > .5f && Size($"cant_{cut}") > .5f && Size("cargo_0") < .01f);
        Assert.InRange(Size("kerf"), .5f, 4.9f);
    }

    [Fact]
    public void TheTipperLeavesItsLoadInThePileBehindIt()
    {
        if (Load("semi-tipper") is not { } tipper) return;
        var pose = tipper.CreatePose();
        float Size(string node) => pose.World[Array.FindIndex(tipper.Nodes, n => n.Name == node)].Row0.Length;
        double end = tipper.Clips["tip"].Duration - .001; float pile = 0;
        for (double t = 0; t < end; t += .25)
        {
            pose.Evaluate("tip", t);
            Assert.True(Size("heap") >= pile - .001f); pile = Size("heap");
            if (Size("pour") > .5f) Assert.True(Size("bulk") > 0, $"coal falls out of an empty tub at {t} s");
        }
        pose.Evaluate("tip", end);
        Assert.Equal(1, Size("heap"), 2);
        foreach (string gone in new[] { "cargo_0", "cargo_1", "cargo_2", "bulk", "slope", "pour", "spray" }) Assert.Equal(0, Size(gone), 3);
    }

    [Fact]
    public void WheelsRollAsFastAsEachOther()
    {
        foreach (string name in new[] { "truck-tractor", "semi-log", "truck-old", "loader-landing", "loader-log", "forklift", "timberjack" })
        {
            if (Load(name) is not { } model) continue;
            var pose = model.CreatePose(); pose.Evaluate(null, 0);
            int wheel = Array.FindIndex(model.Nodes, n => n.Name.StartsWith("wheel", StringComparison.Ordinal) || n.Name.StartsWith("trailer_wheel", StringComparison.Ordinal));
            float radius = pose.World[wheel].Row3.Y;
            Assert.InRange(2 * MathF.PI * radius / model.Clips["drive"].Duration, 3.95f, 4.05f);
        }
    }
}
