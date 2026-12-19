#nullable enable
using System;
using OpenTK.Mathematics;
using System.Collections.Generic;

using ForesTycoon.TreeModels.Generation.Dendro.Params;
using ForesTycoon.TreeModels.Generation.Dendro.Geom;

namespace ForesTycoon.TreeModels.Generation.Dendro.Tree;

public sealed class TreeImpl
{
    internal readonly TreeParams Params;
    private  readonly int        _seed;

    internal readonly List<StemImpl> Trunks = new();
    public double Height { get; private set; }

    private double _trunkRotAngle;

    public TreeImpl(int seed, TreeParams @params)
    {
        Params = @params;
        _seed  = seed;
    }

    internal void IncludeHeight(double z)
    {
        if (z > Height) Height = z;
    }

    public void Make()
    {
        Trunks.Clear();
        Height = 0;
        Params.LeavesErrorValue = 0;
        Params.Prepare(_seed);

        var origin = new Transformation();
        var lpar  = Params.GetLevelParams(0);
        for (int i = 0; i < lpar.NBranches; i++)
        {
            var branchTrf = TrunkDirection(origin, lpar);
            double angle  = lpar.Var(360);
            double dist   = lpar.Var(lpar.NBranchDist);
            branchTrf = branchTrf.Translate(
                new Vector3d(dist * Math.Sin(angle), dist * Math.Cos(angle), 0));

            var trunk = new StemImpl(this, null, 0, branchTrf, 0);
            Trunks.Add(trunk);
            trunk.Make();
        }
    }

    private Transformation TrunkDirection(Transformation origin, LevelParams lpar)
    {
        double rotAngle;
        if (lpar.NRotate >= 0)
        {
            _trunkRotAngle = (_trunkRotAngle + lpar.NRotate + lpar.Var(lpar.NRotateV) + 360) % 360;
            rotAngle = _trunkRotAngle;
        }
        else
        {
            if (Math.Abs(_trunkRotAngle) != 1) _trunkRotAngle = 1;
            _trunkRotAngle = -_trunkRotAngle;
            rotAngle = _trunkRotAngle * (180 + lpar.NRotate + lpar.Var(lpar.NRotateV));
        }
        double downAngle = lpar.NDownAngle + lpar.Var(lpar.NDownAngleV);
        return origin.RotXZ(downAngle, rotAngle);
    }
}
