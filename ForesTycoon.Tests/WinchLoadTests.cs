using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public class WinchLoadTests
{
    private const float High = 2.1f;
    private static readonly List<WinchLoad.Lying> NoPile = null!;

    private static List<WinchLoad.Piece> Bundle(int count, float rope, float x = -5) => Enumerable.Range(0, count)
        .Select(i => new WinchLoad.Piece(1, i, .4f, new(x + 2.5f, (i - 1) * .42f, .2f), new(x - 2.5f, (i - 1) * .42f, .2f), rope)).ToList();

    private static void Run(WinchLoad load, ref double time, double seconds, Func<double, (Vector3 At, Vector3 Ahead)> machine, List<WinchLoad.Piece> pieces,
        Func<float, float, float>? ground = null, Action? each = null)
    {
        for (double end = time + seconds; time < end; time += 1d / 15) {
            var (at, ahead) = machine(time);
            load.Advance(time, at + Vector3.UnitZ * High, at - ahead * .4f, ahead, pieces, null, 0, ground ?? ((_, _) => 0), NoPile, Matrix4.Identity);
            each?.Invoke();
        }
    }

    [Fact]
    public void ReeledInStemsHangByTheirButtsAndDragTheirTailsThroughABend()
    {
        var load = new WinchLoad(); double time = 0;
        // 6 m straight ahead at 3 m/s, then a quarter turn of 6 m radius and straight on.
        (Vector3, Vector3) Machine(double t) {
            float s = (float)Math.Max(0, t - 1) * 3, bend = Math.Clamp((s - 6) / 6, 0, MathF.PI / 2), rest = Math.Max(0, s - 6 - 3 * MathF.PI);
            var ahead = new Vector3(MathF.Cos(bend), MathF.Sin(bend), 0);
            return (new Vector3(Math.Min(s, 6) + 6 * MathF.Sin(bend), 6 * (1 - MathF.Cos(bend)) + rest, 0), ahead);
        }
        var pieces = Bundle(4, WinchLoad.Carry);
        Run(load, ref time, 1, Machine, pieces); // lifted off the ground
        Run(load, ref time, 11, Machine, pieces, each: () => {
            foreach (var s in load.Stems) {
                Assert.InRange((s.A - s.B).Length, 4.9f, 5.1f);
                Assert.True((s.At(s.Tied) - s.Line.At[0]).Length < s.Rope + .1f, "A rope is as long as it is.");
            }
        });
        var (_, ahead) = Machine(time);
        foreach (var s in load.Stems) {
            Assert.InRange(s.B.Z, .15f, .45f);
            Assert.True(s.A.Z > .7f, $"butt at {s.A.Z}");
            Assert.True(Vector3.Dot((s.A - s.B).Normalized(), ahead) > .9f, "The stems follow the machine out of the bend.");
        }
        for (int i = 0; i < 4; i++) for (int j = i + 1; j < 4; j++) Assert.True((load.Stems[i].B - load.Stems[j].B).Length > .3f, "Stems lie beside or on each other.");
    }

    [Fact]
    public void AQuickTurnOnTheSpotKeepsTheStemsBehindTheMachineAndDown()
    {
        var load = new WinchLoad(); double time = 0;
        (Vector3, Vector3) Machine(double t) { float a = Math.Clamp((float)t - 1, 0, 1.5f) * MathF.PI / 1.5f; return (default, new(MathF.Cos(a), MathF.Sin(a), 0)); }
        var pieces = Bundle(4, WinchLoad.Carry);
        Run(load, ref time, 1, Machine, pieces);
        Run(load, ref time, 3, Machine, pieces, each: () => Assert.All(load.Stems, s => Assert.True(Math.Max(s.A.Z, s.B.Z) < High + .4f, $"thrown up to {s.A.Z} {s.B.Z}")));
        Assert.All(load.Stems, s => Assert.True(s.B.X > s.A.X && s.A.X > .2f, $"{s.A} {s.B}")); // half a turn: behind is now +X
    }

    [Fact]
    public void ASlackRopeLiesOnTheGroundAndATautOneIsStraight()
    {
        var load = new WinchLoad(); double time = 0;
        List<WinchLoad.Piece> At(float rope) => [new(1, 0, .4f, new(-9, 0, .2f), new(-14, 0, .2f), rope)];
        Run(load, ref time, 4, _ => (default, Vector3.UnitX), At(12));
        var line = load.Stems[0].Line;
        Assert.Equal(-9, load.Stems[0].A.X, 1); // nothing pulled it
        Assert.All(line.At, p => Assert.True(p.Z > 0));
        Assert.True(line.At.Count(p => p.Z < .06f) >= 4, "Twelve metres of rope over nine lie on the ground.");
        Assert.InRange(Enumerable.Range(1, line.At.Length - 1).Sum(i => (line.At[i] - line.At[i - 1]).Length), 9, 12.3f);
        for (float reel = 0; reel < .6f; reel += .02f) // still pulling
            Run(load, ref time, .06, _ => (default, Vector3.UnitX), [At(6)[0] with { Reel = reel }]);
        Assert.InRange(load.Stems[0].A.X, -7.2f, -6.5f);
        var a = line.At[0]; var b = line.At[^1];
        Assert.All(line.At, p => Assert.True(Vector3.Cross(p - a, (b - a).Normalized()).Length < .35f, "A rope under load is all but straight."));
    }

    [Fact]
    public void AWinchedStemClimbsOverThePileAndStaysBehindThePlate()
    {
        var load = new WinchLoad();
        var pile = Enumerable.Range(0, 5).Select(i => new WinchLoad.Lying(new(-5, 2.6f + i * .4f, .6f), 2.5f, .6f)).ToList();
        float highest = 0;
        for (double t = 0; t < 5; t += 1d / 15) {
            var piece = new WinchLoad.Piece(1, 0, .4f, new(-2.5f, 6, .2f), new(-7.5f, 6, .2f), WinchLoad.Drawn, (float)Math.Clamp(t / 2, 0, 1));
            load.Advance(t, new(0, 0, High), new(-.4f, 0, 0), Vector3.UnitX, [piece], null, 0, (_, _) => 0, pile, Matrix4.Identity);
            highest = Math.Max(highest, load.Stems[0].A.Z);
        }
        var s = load.Stems[0];
        Assert.True(highest > 1.2f, $"It went through the pile at {highest} m.");
        Assert.True((s.At(s.Tied) - new Vector3(0, 0, High)).Length < WinchLoad.Drawn + .05f);
        Assert.True(s.A.X < -.2f && s.B.X < s.A.X, $"{s.A} {s.B}");
    }

    [Fact]
    public void UnevenFramesNeitherShakeNorKinkTheRope()
    {
        // The hand of a walking man, then standing still; frames as a real machine delivers them: hitches and nearly empty ones.
        double[] frames = [.067, .067, .083, .002, .0004, .13, .025]; var draw = new Random(3);
        Vector3 Hand(double t) => new(-.9f - .76f * (float)Math.Min(t, 8), .2f, 1.15f + (t < 8 ? .05f * MathF.Sin(10 * (float)t) : 0));
        var load = new WinchLoad(); var anchor = new Vector3(0, 0, High); var before = Array.Empty<Vector3>();
        float shake = 0, kink = 0; double last = 0;
        for (double t = 0; t < 12; t += frames[draw.Next(frames.Length)]) {
            load.Advance(t, anchor, anchor, Vector3.UnitX, [], Hand(t), (Hand(t) - anchor).Length * 1.03f + .12f, (_, _) => 0, NoPile, Matrix4.Identity);
            var line = load.Free.At;
            for (int i = 1; i < line.Length - 1 && t > 1; i++) kink = Math.Max(kink, MathHelper.RadiansToDegrees(Vector3.CalculateAngle(line[i] - line[i - 1], line[i + 1] - line[i])));
            if (t > 10 && t - last > .01) for (int i = 0; i < line.Length; i++) shake = Math.Max(shake, (line[i] - before[i]).Length / (float)(t - last));
            before = (Vector3[])line.Clone(); last = t;
        }
        Assert.True(shake < .03f, $"it shakes at {shake} m/s with both ends at rest");
        Assert.True(kink < 30, $"it is bent by {kink} degrees");
    }

    [Fact]
    public void OutOfSightTheLoadStartsAgainWhereTheSimulationHasIt()
    {
        var load = new WinchLoad(); double time = 0;
        var pieces = Bundle(2, WinchLoad.Carry);
        Run(load, ref time, 3, _ => (default, Vector3.UnitX), pieces);
        load.Advance(time + 60, new(40, 0, High), new(39.6f, 0, 0), Vector3.UnitX, Bundle(2, WinchLoad.Carry, 35), null, .75f, (_, _) => 0, NoPile, Matrix4.Identity);
        Assert.All(load.Stems, s => Assert.InRange(s.A.X, 37, 38));
        Assert.True(load.Free.Loose);
        load.Advance(time + 60.1, new(40, 0, High), new(39.6f, 0, 0), Vector3.UnitX, [], null, 0, (_, _) => 0, NoPile, Matrix4.Identity);
        Assert.Empty(load.Stems); Assert.Null(load.Free);
    }

    [Fact]
    public void ALongStemReachesThePlateAndAStandingTrunkLetsItPass()
    {
        var load = new WinchLoad(); var ahead = Vector3.UnitX; Vector3 plate = default, anchor = new(.4f, 0, High);
        // 22 m of oak, 40 m behind the winch, and a tree close to its way.
        var trunks = new List<(Vector2 At, float Radius)> { (new(-20, .1f), .2f) };
        float deepest = 0;
        double time = 0;
        for (; time < 45; time += 1d / 30) {
            float reel = (float)Math.Clamp((time - 1) / 38, 0, 1);
            load.Advance(time, anchor, plate, ahead, [new(7, 0, .5f, new(-40, 0, .25f), new(-62, 0, .1f), WinchLoad.Carry, reel) { Taper = .4f }], null, 0, (_, _) => 0, NoPile, Matrix4.Identity, trunks);
            var s = Assert.Single(load.Stems);
            for (int i = 0; i <= 40; i++) deepest = Math.Max(deepest, .2f + s.Thick(i / 40f) - (s.At(i / 40f).Xy - trunks[0].At).Length);
        }
        var stem = load.Stems[0];
        Assert.InRange((stem.A - stem.B).Length, 21.5f, 22.5f);
        Assert.True((stem.At(stem.Tied) - anchor).Length < WinchLoad.Carry + .15f, $"still {(stem.At(stem.Tied) - anchor).Length:0.0} m out");
        Assert.True(stem.A.X < .3f && stem.B.X < -18);
        Assert.True(deepest < .05f, $"{deepest * 100:0} cm into the trunk");
    }
}
