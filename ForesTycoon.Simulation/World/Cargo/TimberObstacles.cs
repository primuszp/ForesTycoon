using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

// Coordinates are map units throughout. A and B are the two end-cap centres.
internal readonly record struct TimberBody(Vector3 A, Vector3 B, float Radius)
{
    internal static TimberBody Piece(Vector3 centre, Vector3 axis, float fraction, float diameter = .4f)
    {
        float radius = diameter * .5f * TimberHandlingPose.Scale;
        var half = axis * Math.Max(0, 2.5f * fraction * TimberHandlingPose.Scale - radius);
        return new(centre - half, centre + half, radius);
    }

    internal TimberBody Shift(Vector3 delta) => new(A + delta, B + delta, Radius);

    internal float DistanceSquared(TimberBody other)
    {
        var u = B - A;
        var v = other.B - other.A;
        var w = A - other.A;
        float a = u.LengthSquared, b = Vector3.Dot(u, v), c = v.LengthSquared;
        float d = Vector3.Dot(u, w), e = Vector3.Dot(v, w);
        float det = a * c - b * b;
        float s = det > 1e-8f * a * c ? Math.Clamp((b * e - c * d) / det, 0, 1) : 0;
        float t = c > 0 ? Math.Clamp((b * s + e) / c, 0, 1) : 0;
        if (a > 0) s = Math.Clamp((b * t - d) / a, 0, 1);
        return (w + u * s - v * t).LengthSquared;
    }
}

internal sealed class TimberObstacles
{
    // Allow exact contact and sub-millimetre roundoff when a piece rests against its neighbours.
    private const float Skin = .00035f;
    private readonly List<TimberBody> wood = new();
    private readonly List<(Matrix4 Inverse, Vector3 Min, Vector3 Max)> boxes = new();

    internal void Clear() { wood.Clear(); boxes.Clear(); }
    internal void Add(TimberBody body) => wood.Add(body);

    internal void Machine(ForestMachineKind kind, Matrix4 front, Matrix4 trailer, bool skidder = false)
    {
        const float k = TimberHandlingPose.Scale;
        var inverse = front.Inverted();
        void Box(Vector3 min, Vector3 max) => boxes.Add((inverse, min * k, max * k));
        if (kind == ForestMachineKind.Harvester) {
            Box(new(-3.15f, -1.5f, 0), new(2.65f, 1.5f, 2.4f));
            Box(new(-1.1f, -1.22f, 2.4f), new(1.3f, 1.22f, 3.85f));
            return;
        }
        Box(new(-2, -1.52f, 0), new(2.75f, 1.52f, 2.2f));
        Box(new(-1.45f, -1.24f, 2.2f), new(1.45f, 1.24f, 3.85f));
        if (skidder) return; // the dragged pieces themselves are added by GatherMachines
        inverse = trailer.Inverted();
        Box(new(-8.45f, -1.45f, 0), new(-2.2f, 1.45f, 2));
        Box(new(-3.3f, -1.25f, 2), new(-2.8f, 1.25f, 4));
        for (int i = 0; i < 4; i++) {
            float x = -8.1f + i * 1.46f;
            for (int sign = -1; sign <= 1; sign += 2) {
                float y = sign * 1.17f;
                Box(new(x - .08f, y - .08f, 2), new(x + .08f, y + .08f, 4.12f));
            }
        }
    }

    private TimberObstacles sweepCandidates;

    internal bool Blocks(TimberBody log) => Blocks(log, null);

    // Collect all possible contacts once at the root. Subdivision then tests only
    // those bodies, even when a grapple is sliding very close to a neighbouring log.
    private bool Blocks(TimberBody log, TimberObstacles collect)
    {
        collect?.Clear();
        foreach (var other in wood) {
            float distance = log.Radius + other.Radius - Skin;
            if (log.DistanceSquared(other) < distance * distance) {
                if (collect == null) return true;
                collect.wood.Add(other);
            }
        }
        // Clip the centre line against each oriented box expanded by the log radius.
        foreach (var box in boxes) {
            var start = Vector3.TransformPosition(log.A, box.Inverse);
            var delta = Vector3.TransformVector(log.B - log.A, box.Inverse);
            float lo = 0, hi = 1;
            for (int axis = 0; axis < 3; axis++) {
                float min = box.Min[axis] - log.Radius + Skin - start[axis];
                float max = box.Max[axis] + log.Radius - Skin - start[axis];
                float d = delta[axis];
                if (Math.Abs(d) < 1e-7f) {
                    if (min > 0 || max < 0) { lo = 1; hi = 0; break; }
                } else {
                    lo = Math.Max(lo, (d > 0 ? min : max) / d);
                    hi = Math.Min(hi, (d > 0 ? max : min) / d);
                    if (lo > hi) break;
                }
            }
            if (lo <= hi) {
                if (collect == null) return true;
                collect.boxes.Add(box);
            }
        }
        return collect != null && (collect.wood.Count != 0 || collect.boxes.Count != 0);
    }

    // The inflated midpoint encloses both halves of a linear sweep. Subdivide only near contact.
    internal bool BlocksSweep(TimberBody from, TimberBody to) =>
        Sweep(from, to, sweepCandidates ??= new TimberObstacles());

    private bool Sweep(TimberBody from, TimberBody to, TimberObstacles collect = null)
    {
        float travel = Math.Max((from.A - to.A).Length, (from.B - to.B).Length) * .5f;
        var mid = new TimberBody((from.A + to.A) * .5f, (from.B + to.B) * .5f, Math.Max(from.Radius, to.Radius));
        if (!Blocks(mid with { Radius = mid.Radius + travel }, collect)) return false;
        if (travel <= Skin * .5f) return true;
        var candidates = collect ?? this;
        return candidates.Blocks(mid) || candidates.Sweep(from, mid) || candidates.Sweep(mid, to);
    }
}
