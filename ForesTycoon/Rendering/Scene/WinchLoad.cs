using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>
/// The stems behind a cable skidder and the wire ropes that hold them, in metres. A stem is a stiff rod with weight, ground friction
/// and contact with its neighbours and the pile; a rope only ever pulls: it hangs when slack, lies on the ground and lifts what it holds when reeled in.
/// The simulation decides which stem is where; this only moves them there, so nothing of it is saved.
/// </summary>
internal sealed class WinchLoad
{
    /// <summary>Rope between the fairlead and a stem: reeled in for the drive, drawn up to the plate while the next is fetched, and let out until the butts lie on the ground.</summary>
    internal const float Carry = 1.3f, Drawn = 1.8f, Slack = 2.9f;
    /// <summary>How far from its end a stem is choked.</summary>
    internal const float Choke = .35f;
    private const float Gravity = 9.81f, WoodFriction = .55f, RopeFriction = .5f, RopeRadius = .03f, Brake = 14, Plough = 1.5f, Fastest = 40;
    // Always the same small step, whatever the frame rate: a correction divided by a near-empty frame would shoot the rope away.
    private const float Step = 1f / 240;
    /// <summary>How fast the drum takes up slack, metres a second, and the sharpest bend between two pieces of wire rope, radians.</summary>
    private const float TakeUp = 4, Bend = .25f;
    private const float Give = .03f; // the most a contact moves a body in one step, so an overlap opens instead of bursting
    private const int Nodes = 14, MostSteps = 64, Rounds = 2, Feet = 7;

    /// <summary>A stem the machine has now. <paramref name="Butt"/> and <paramref name="Tail"/> say where it lies if it was not here before.</summary>
    /// <param name="Reel">How much of the rope paid out to it has been wound in down to <paramref name="Rope"/>, 0 to 1.</param>
    internal readonly record struct Piece(ulong Tree, float Start, float Diameter, Vector3 Butt, Vector3 Tail, float Rope, float Reel = 1)
    {
        /// <summary>How thick the stem is at <paramref name="Tail"/>, as a part of its butt.</summary>
        internal float Taper { get; init; } = 1;
        /// <summary>How far the stem has come to rest where it is put down, Butt to Tail, 0 to 1.</summary>
        internal float Settled { get; init; }
    }

    /// <summary>A stem of the pile beside the machine, in the frame of the pile: its middle and its half length along X.</summary>
    internal readonly record struct Lying(Vector3 Centre, float Half, float Radius);

    internal sealed class Line
    {
        internal readonly Vector3[] At = new Vector3[Nodes];
        internal readonly Vector3[] Speed = new Vector3[Nodes];
        internal readonly Vector3[] Now = new Vector3[Nodes], Was = new Vector3[Nodes]; // the last two steps; At is drawn, between them
        internal readonly float[] Ground = new float[Nodes];
        internal float Length;
        internal bool Loose; // its end hangs free

        internal Line(Vector3 from, Vector3 to) { for (int i = 0; i < Nodes; i++) At[i] = Now[i] = Was[i] = Vector3.Lerp(from, to, i / (Nodes - 1f)); }
    }

    internal sealed class Stem
    {
        internal ulong Tree;
        internal float Start, Length, Radius, Rope, Paid;
        /// <summary>The radius at B; <see cref="Radius"/> is the one at A.</summary>
        internal float RadiusB;
        internal float Thick(float t) => Radius + (RadiusB - Radius) * t;
        /// <summary>The two ends as they are drawn, between the last two steps.</summary>
        internal Vector3 A, B;
        internal Vector3 SpeedA, SpeedB, WasA, WasB, NowA, NowB;
        internal readonly float[] Ground = new float[Feet];
        internal Line Line;
        internal float Tied => Math.Min(.5f, Choke / Length);
        internal Vector3 At(float t) => Vector3.Lerp(A, B, t);
        internal bool Seen, Winched, Stepped;
        /// <summary>Where it lay when it was let down.</summary>
        internal (Vector3 A, Vector3 B)? LetDown;
    }

    internal readonly List<Stem> Stems = new();
    /// <summary>The rope that holds no stem: on its way to the next one, or hanging from the fairlead.</summary>
    internal Line Free { get; private set; }
    /// <summary>All rope off the drum, metres.</summary>
    internal float PaidOut { get; private set; }

    private double last = double.NaN, left;
    private Vector3 fairlead, rear, facing;
    private Vector3? end;
    private List<Lying> pile;
    private List<(Vector2 At, float Radius)> trunks;
    private Matrix4 pileFrame, pileInverse;

    /// <param name="seconds">The machine's own clock.</param>
    /// <param name="plate">The middle of the machine's rear plate and <paramref name="ahead"/> the way it faces: no stem passes it.</param>
    /// <param name="hook">Where the free rope ends; null lets it hang. <paramref name="free"/> is the least rope it needs: more is pulled off the drum at once, slack is wound in at the drum's pace; 0 means there is none.</param>
    internal void Advance(double seconds, Vector3 anchor, Vector3 plate, Vector3 ahead, List<Piece> pieces, Vector3? hook, float free,
        Func<float, float, float> ground, List<Lying> pile, Matrix4 pileFrame, List<(Vector2 At, float Radius)> trunks = null)
    {
        double elapsed = seconds - last;
        // Out of sight for a while, another world, or set down elsewhere: start again from where the simulation has the load.
        if (!(elapsed >= 0 && elapsed < 2) || (anchor - fairlead).Length > 10) { Stems.Clear(); Free = null; elapsed = left = 0; fairlead = anchor; rear = plate; facing = ahead; end = hook; }
        last = seconds;
        foreach (var s in Stems) { s.A = s.NowA; s.B = s.NowB; }
        this.pile = pile; this.trunks = trunks; this.pileFrame = pileFrame; pileInverse = pileFrame.Inverted();

        foreach (var s in Stems) s.Seen = false;
        foreach (var piece in pieces) Take(piece, anchor);
        Stems.RemoveAll(s => !s.Seen);
        PaidOut = 0;
        if (free <= 0) Free = null;
        else {
            Free ??= new(anchor, hook ?? anchor - Vector3.UnitZ * free);
            Free.Length = Math.Max(free, Free.Length - TakeUp * (float)elapsed); Free.Loose = hook == null;
            PaidOut = Free.Length;
        }
        foreach (var s in Stems) {
            PaidOut += s.Rope;
            for (int i = 0; i < Feet; i++) { var p = s.At(i / (Feet - 1f)); s.Ground[i] = ground(p.X, p.Y); }
            Survey(s.Line, ground);
        }
        if (Free != null) Survey(Free, ground);

        ahead.Z = 0; ahead.Normalize();
        left += elapsed;
        float h = Math.Max(Step, (float)left / MostSteps);
        while (left >= h) {
            left -= h;
            // Everything that holds or pushes is led through the frame. Jumping there in one step would whip the rope.
            float part = elapsed > 0 ? (float)Math.Clamp(1 - left / elapsed, 0, 1) : 1;
            var at = Vector3.Lerp(fairlead, anchor, part);
            Move(h, at, Vector3.Lerp(rear, plate, part), Vector3.Lerp(facing, ahead, part));
            foreach (var s in Stems) Move(s.Line, h, at, s.At(s.Tied));
            if (Free != null) Move(Free, h, at, hook is { } to ? Vector3.Lerp(end ?? to, to, part) : default);
        }
        fairlead = anchor; rear = plate; facing = ahead; end = hook;
        // Drawn between the last two steps, so an uneven frame does not show.
        float seen = (float)(left / h);
        foreach (var s in Stems) {
            (s.NowA, s.NowB) = (s.A, s.B);
            if (s.Stepped) { s.A = Vector3.Lerp(s.WasA, s.A, seen); s.B = Vector3.Lerp(s.WasB, s.B, seen); }
            Between(s.Line);
        }
        if (Free != null) Between(Free);
        void Between(Line line) { for (int i = 0; i < Nodes; i++) line.At[i] = Vector3.Lerp(line.Was[i], line.Now[i], seen); }
        foreach (var piece in pieces) {
            var s = Find(piece);
            if (piece.Settled <= 0) { s.LetDown = null; continue; }
            bool turned = Vector3.Dot(s.A - s.B, piece.Butt - piece.Tail) < 0;
            var (a, b) = s.LetDown ??= (s.A, s.B);
            var (toA, toB) = turned ? (piece.Tail, piece.Butt) : (piece.Butt, piece.Tail);
            // Swung round its near end, as long as it is, not drawn through the air on the shortest way.
            float yaw = MathF.Atan2(b.Y - a.Y, b.X - a.X), turn = MathF.IEEERemainder(MathF.Atan2(toB.Y - toA.Y, toB.X - toA.X) - yaw, MathF.Tau);
            float flat = MathHelper.Lerp((b - a).Xy.Length, (toB - toA).Xy.Length, piece.Settled);
            yaw += turn * piece.Settled;
            s.A = Vector3.Lerp(a, toA, piece.Settled);
            s.B = new(s.A.X + MathF.Cos(yaw) * flat, s.A.Y + MathF.Sin(yaw) * flat, MathHelper.Lerp(b.Z, toB.Z, piece.Settled));
            (s.NowA, s.NowB) = (s.A, s.B); s.SpeedA = s.SpeedB = default;
        }
        // What is drawn ends exactly at the fairlead and at the wood.
        foreach (var s in Stems) { s.Line.At[0] = anchor; s.Line.At[^1] = s.At(s.Tied); }
        if (Free != null) { Free.At[0] = anchor; if (hook is { } end) Free.At[^1] = end; }
    }

    private Stem Find(Piece piece) => Stems.Find(s => s.Tree == piece.Tree && s.Start == piece.Start);

    private void Take(Piece piece, Vector3 anchor)
    {
        var s = Find(piece);
        if (s == null) {
            // It is choked at the end that lies nearer.
            bool turned = (piece.Tail - anchor).LengthSquared < (piece.Butt - anchor).LengthSquared;
            Stems.Add(s = new() { Tree = piece.Tree, Start = piece.Start, A = turned ? piece.Tail : piece.Butt, B = turned ? piece.Butt : piece.Tail });
            s.Length = (s.B - s.A).Length; (s.NowA, s.NowB) = (s.A, s.B);
            s.Paid = (s.At(s.Tied) - anchor).Length;
            // The rope that was carried to it is the one that now holds it.
            s.Line = piece.Reel < 1 && Free != null ? Free : new(anchor, s.At(s.Tied));
            if (s.Line == Free) Free = null;
        }
        s.Seen = true; s.Winched = piece.Reel < 1;
        bool tail = Vector3.Dot(s.A - s.B, piece.Butt - piece.Tail) < 0;
        s.Radius = piece.Diameter / 2 * (tail ? piece.Taper : 1); s.RadiusB = piece.Diameter / 2 * (tail ? 1 : piece.Taper);
        s.Rope = MathHelper.Lerp(Math.Max(s.Paid, piece.Rope), piece.Rope, piece.Reel);
        s.Line.Length = s.Rope; s.Line.Loose = false;
    }

    private static void Survey(Line line, Func<float, float, float> ground)
    {
        for (int i = 0; i < Nodes; i++) line.Ground[i] = ground(line.Now[i].X, line.Now[i].Y);
    }

    private void Move(float h, Vector3 anchor, Vector3 plate, Vector3 ahead)
    {
        foreach (var s in Stems) {
            s.WasA = s.A; s.WasB = s.B; s.Stepped = true;
            s.SpeedA.Z -= Gravity * h; s.SpeedB.Z -= Gravity * h;
            s.A += s.SpeedA * h; s.B += s.SpeedB * h;
        }
        var left = new Vector3(-ahead.Y, ahead.X, 0);
        for (int round = 0; round < Rounds; round++) {
            for (int i = 0; i < Stems.Count; i++)
                for (int j = i + 1; j < Stems.Count; j++) Part(Stems[i], Stems[j]);
            foreach (var s in Stems) {
                for (int i = 0; i < Feet; i++) {
                    float t = i / (Feet - 1f);
                    var p = s.At(t);
                    // Pushed back only: a stem that comes in from the side slides round the wheel to the back of the plate.
                    // Under way the wheels keep the whole stem behind them, however sharply the machine turns.
                    float past = Vector3.Dot(p - plate, ahead);
                    if (past > 0 && (s.Rope < Drawn || Math.Abs(Vector3.Dot(p - plate, left)) < 1.6f)) Shift(s, t, -ahead * Math.Min(past, Give), 0);
                }
                var rope = s.At(s.Tied) - anchor;
                float over = rope.Length - s.Rope;
                if (over > 0) Shift(s, s.Tied, -rope.Normalized() * over, 0);
                var axis = s.B - s.A;
                var stretch = axis * (.5f * (axis.Length - s.Length) / axis.Length);
                s.A += stretch; s.B -= stretch;
                for (int i = 0; i < Feet; i++) {
                    float t = i / (Feet - 1f), deep = s.Ground[i] + s.Thick(t) - s.At(t).Z;
                    if (deep > 0) Shift(s, t, Vector3.UnitZ * Math.Min(deep, Give), WoodFriction);
                    if (pile != null) Shift(s, t, Pile(s.At(t), s.Thick(t)), WoodFriction);
                }
                if (trunks != null) foreach (var trunk in trunks) Clear(s, trunk.At, trunk.Radius);
            }
        }
        foreach (var s in Stems) {
            s.SpeedA = Speed(s.A - s.WasA, h); s.SpeedB = Speed(s.B - s.WasB, h);
            // A winch creeps: what it pulls gathers no swing that would carry it past the machine once the drum stops.
            // Otherwise the ploughed soil slows it, and half a ton of wood does not hop.
            float brake = s.Winched ? Brake : Plough;
            s.SpeedA = Braked(s.SpeedA, brake, h); s.SpeedB = Braked(s.SpeedB, brake, h);
        }
    }

    private static Vector3 Braked(Vector3 v, float brake, float h)
    {
        float keep = MathF.Exp(-brake * h);
        return new(v.X * keep, v.Y * keep, v.Z > 0 ? v.Z * MathF.Exp(-Brake * h) : v.Z);
    }

    private static Vector3 Speed(Vector3 moved, float h, float fastest = Fastest)
    {
        var v = moved / h;
        return v.LengthSquared > fastest * fastest ? v.Normalized() * fastest : v;
    }

    /// <summary>Moves the point at <paramref name="t"/> of a stem; a contact also holds it back sideways, as far as it presses.</summary>
    private static void Shift(Stem s, float t, Vector3 by, float friction)
    {
        float a = 1 - t, share = 1 / (a * a + t * t);
        s.A += by * (a * share); s.B += by * (t * share);
        if (friction == 0) return;
        float press = by.Length;
        if (press < 1e-7f) return;
        var normal = by / press;
        var slip = s.At(t) - Vector3.Lerp(s.WasA, s.WasB, t);
        slip -= normal * Vector3.Dot(slip, normal);
        float slid = slip.Length;
        if (slid < 1e-7f) return;
        slip *= Math.Min(1, friction * press / slid);
        s.A -= slip * (a * share); s.B -= slip * (t * share);
    }

    // A standing tree does not give way: the stem slides round it.
    private static void Clear(Stem s, Vector2 trunk, float radius)
    {
        Vector2 a = s.A.Xy, along = s.B.Xy - a;
        float length = along.LengthSquared, t = length < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(trunk - a, along) / length, 0, 1);
        var away = a + along * t - trunk;
        float gap = away.Length, deep = radius + s.Thick(t) - gap;
        if (deep <= 0) return;
        // Met head on it goes to one side, always the same.
        away = gap > .001f ? away / gap : new Vector2(-along.Y, along.X).Normalized();
        if (t <= 0 || t >= 1) away = (away + .35f * new Vector2(-away.Y, away.X)).Normalized();
        Shift(s, t, new Vector3(away * Math.Min(deep, Give)), 0);
    }

    // Out of the log of the pile it is deepest in.
    private Vector3 Pile(Vector3 p, float radius)
    {
        var at = Vector3.TransformPosition(p, pileInverse);
        float deepest = 0;
        Vector2 push = default;
        foreach (var log in pile) {
            if (Math.Abs(at.X - log.Centre.X) > log.Half) continue;
            var away = at.Yz - log.Centre.Yz;
            float gap = away.Length, deep = radius + log.Radius - gap;
            if (deep <= deepest || gap < .001f) continue;
            deepest = deep;
            push = away * (Math.Min(deep, Give) / gap);
        }
        return pileFrame.Row1.Xyz * push.X + pileFrame.Row2.Xyz * push.Y;
    }

    // The nearest points of two stems, pushed apart to their radii.
    private static void Part(Stem p, Stem q)
    {
        Vector3 u = p.B - p.A, v = q.B - q.A, w = p.A - q.A;
        float a = u.LengthSquared, b = Vector3.Dot(u, v), c = v.LengthSquared, d = Vector3.Dot(u, w), e = Vector3.Dot(v, w), det = a * c - b * b;
        float s = det > 1e-5f * a * c ? Math.Clamp((b * e - c * d) / det, 0, 1) : .5f;
        float t = Math.Clamp((b * s + e) / c, 0, 1);
        s = Math.Clamp((b * t - d) / a, 0, 1);
        var gap = w + u * s - v * t;
        float distance = gap.Length, deep = p.Thick(s) + q.Thick(t) - distance;
        if (deep <= 0 || distance < .001f) return;
        gap *= .5f * Math.Min(deep, Give) / distance;
        Shift(p, s, gap, 0); Shift(q, t, -gap, 0);
    }

    // shortcut: the rope follows the wood and its own weight does not pull on it; couple them when a rope is ever long enough to matter
    private void Move(Line line, float h, Vector3 from, Vector3 to)
    {
        var at = line.Now; var was = line.Was;
        at.CopyTo(was, 0);
        int end = line.Loose ? Nodes : Nodes - 1;
        float keep = MathF.Exp(-6 * h); // the strands rub on each other: a wire rope does not whip
        for (int i = 1; i < end; i++) { line.Speed[i] *= keep; line.Speed[i].Z -= Gravity * h; at[i] += line.Speed[i] * h; }
        at[0] = from;
        if (!line.Loose) at[^1] = to;
        float link = line.Length / (Nodes - 1);
        // It may swing faster than it is drawn, but not by much.
        float fastest = Math.Max(3, 2.5f * Math.Max((from - was[0]).Length, line.Loose ? 0 : (to - was[^1]).Length) / h);
        static void Hold(ref Vector3 p, Vector3 centre, float reach)
        {
            var d = p - centre;
            if (d.LengthSquared > reach * reach) p = centre + d * (reach / d.Length);
        }
        for (int i = 1; i < Nodes - 1; i++) {
            var kink = (at[i - 1] + at[i + 1]) * .5f - at[i];
            float sharp = kink.Length, most = (at[i + 1] - at[i - 1]).Length * .125f * Bend;
            if (sharp <= most) continue; // it lies in a curve as it likes, only a kink springs back
            kink *= .4f * (1 - most / sharp);
            at[i] += kink;
            if (i > 1) at[i - 1] -= kink * .25f;
            if (i + 1 < end) at[i + 1] -= kink * .25f;
        }
        for (int round = 0; round < 2; round++) {
            for (int n = 0; n < Nodes - 1; n++) {
                int i = round == 0 ? n : Nodes - 2 - n; // there and back, so that neither end is favoured
                var d = at[i + 1] - at[i];
                float over = d.Length - link;
                if (over <= 0) continue;
                d *= over / d.Length;
                bool first = i == 0, final = i + 1 == end;
                if (!first) at[i] += final ? d : d * .5f;
                if (!final) at[i + 1] -= first ? d : d * .5f;
            }
            // No point can be farther from either end than the rope between them: a taut rope is straight at once.
            for (int i = 1; i < end; i++) {
                Hold(ref at[i], from, link * i);
                if (!line.Loose) Hold(ref at[i], to, link * (Nodes - 1 - i));
            }
        }
        for (int i = 1; i < end; i++) {
            float deep = line.Ground[i] + RopeRadius - at[i].Z;
            if (deep > 0) Touch(ref at[i], was[i], Vector3.UnitZ * deep);
            if (pile != null) Touch(ref at[i], was[i], Pile(at[i], RopeRadius));
            line.Speed[i] = Speed(at[i] - was[i], h, fastest);
        }
        static void Touch(ref Vector3 p, Vector3 before, Vector3 push)
        {
            p += push;
            float press = push.Length;
            if (press < 1e-7f) return;
            var normal = push / press;
            var slip = p - before;
            slip -= normal * Vector3.Dot(slip, normal);
            float slid = slip.Length;
            if (slid > 1e-7f) p -= slip * Math.Min(1, RopeFriction * press / slid);
        }
    }
}
