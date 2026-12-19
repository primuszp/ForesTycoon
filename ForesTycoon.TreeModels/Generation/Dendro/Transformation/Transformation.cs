#nullable enable
using System;
using OpenTK.Mathematics;

namespace ForesTycoon.TreeModels.Generation.Dendro.Geom;

internal sealed class Transformation(Matrix3d rotation, Vector3d position)
{
    internal Transformation() : this(Matrix3d.Identity, Vector3d.Zero) { }

    internal Vector3d Direction => rotation.Column2;
    internal Vector3d Position => position;
    internal Vector3d Apply(Vector3d point) => rotation * point + position;
    internal Transformation Translate(Vector3d offset) => new(rotation, position + offset);

    internal Transformation RotX(double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180;
        var rm = new Matrix3d(1, 0, 0,
                             0,  Math.Cos(rad), -Math.Sin(rad),
                             0,  Math.Sin(rad),  Math.Cos(rad));
        return new Transformation(rotation * rm, position);
    }

    internal Transformation RotXZ(double delta, double rho)
    {
        double rd = delta * Math.PI / 180;
        double rr = rho   * Math.PI / 180;
        double sir = Math.Sin(rr), cor = Math.Cos(rr);
        double sid = Math.Sin(rd), cod = Math.Cos(rd);
        var rm = new Matrix3d(cor,  -sir*cod, sir*sid,
                             sir,   cor*cod,-cor*sid,
                             0,     sid,     cod);
        return new Transformation(rotation * rm, position);
    }

    internal Transformation RotAxisZ(double delta, double rho)
    {
        double rd = delta * Math.PI / 180;
        double rr = rho   * Math.PI / 180;
        double a = Math.Cos(rr), b = Math.Sin(rr);
        double si = Math.Sin(rd), co = Math.Cos(rd);
        var rm = new Matrix3d(
            co + a*a*(1-co),  b*a*(1-co),   b*si,
            a*b*(1-co),       co+b*b*(1-co),-a*si,
            -b*si,            a*si,          co);
        return new Transformation(rotation * rm, position);
    }

    internal Transformation RotAxis(double angleDeg, Vector3d axis)
    {
        double rad = angleDeg * Math.PI / 180;
        double length = axis.Length;
        double a = axis.X / length, b = axis.Y / length, c = axis.Z / length;
        double si = Math.Sin(rad), co = Math.Cos(rad);
        var rm = new Matrix3d(
             co+a*a*(1-co),    -c*si+b*a*(1-co),  b*si+c*a*(1-co),
             c*si+a*b*(1-co),   co+b*b*(1-co),    -a*si+c*b*(1-co),
            -b*si+a*c*(1-co),   a*si+b*c*(1-co),   co+c*c*(1-co));
        return new Transformation(rm * rotation, position);
    }
}
