#nullable enable
using System;
using OpenTK.Mathematics;

using ForesTycoon.TreeModels.Generation.Dendro.Geom;

namespace ForesTycoon.TreeModels.Generation.Dendro.Tree;

internal sealed class SegmentImpl
{
    internal int Index { get; }
    internal Transformation Transform { get; }
    internal Vector3d LowerPosition => Transform.Position;
    internal Vector3d UpperPosition { get; }
    private readonly double Length;
    private readonly Vector3d[]? helix;

    internal SegmentImpl(int index, Transformation transform, double length, double curve)
    {
        Index = index;
        Transform = transform;
        Length = length;
        UpperPosition = LowerPosition + transform.Direction * length;
        if (curve < 0) helix = MakeHelix(curve, 10);
    }

    private Vector3d[] MakeHelix(double curve, int cnt)
    {
        var points = new Vector3d[cnt];
        double angle = Math.Abs(curve) / 180 * Math.PI;
        double rad   = Math.Sqrt(1.0 / (Math.Cos(angle) * Math.Cos(angle)) - 1) * Length / Math.PI / 2.0;
        for (int i = 1; i <= cnt; i++)
        {
            var pos = new Vector3d(
                rad * Math.Cos(2 * Math.PI * i / cnt) - rad,
                rad * Math.Sin(2 * Math.PI * i / cnt),
                i * Length / cnt);
            points[i - 1] = Transform.Apply(pos);
        }
        return points;
    }

    public Transformation SubstemPosition(Transformation trf, double where)
    {
        if (helix == null)
            return trf.Translate(Transform.Direction * (where * Length));

        int idx = (int)(where * (helix.Length - 1));
        var p1  = helix[idx];
        var p2  = helix[Math.Min(idx + 1, helix.Length - 1)];
        var pos = p1 + (p2 - p1) * (where - (double)idx / (helix.Length - 1));
        return trf.Translate(pos - LowerPosition);
    }
}
