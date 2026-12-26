using System;

namespace ForesTycoon;

/// <summary>The line a forestry machine drives along its tile path: straight between tile centres, with every bend
/// rounded by the largest arc that fits between the neighbouring midpoints. Position counts tiles, as the path does.</summary>
internal static class MachineGuide
{
    internal static (PlanPoint Point, double Yaw) Sample(Func<int, PlanPoint> points, int count, double position)
    {
        if (count < 2) return (points(0), 0);
        int segment = Math.Clamp((int)Math.Floor(position), 0, count - 2);
        PlanPoint a = points(segment), b = points(segment + 1), along = b - a;
        double length = along.Length, at = (position - segment) * length, yaw = Math.Atan2(along.Y, along.X);
        if (length < 1e-9) return (a, segment > 0 ? Sample(points, segment + 1, segment).Yaw : 0);
        if (at < length * .5 && segment > 0) return Bend(points(segment - 1), a, b, at, (a + along * (at / length), yaw));
        if (at > length * .5 && segment + 2 < count) return Bend(a, b, points(segment + 2), at - length, (a + along * (at / length), yaw));
        return (a + along * (at / length), yaw);
    }

    private static double Radius(double tangent, double turn) => tangent / Math.Tan(Math.Abs(turn) * .5);

    // Anticipate the same arc as Sample. Distance along the path is measured on the
    // unrounded tile line. Leave one integration step in hand before turn-in.
    internal static double BendSpeed(PlanPoint before, PlanPoint corner, PlanPoint after,
        double distance, double braking, double load, double laneOffset)
    {
        var into = corner - before;
        var away = after - corner;
        double tangent = Math.Min(into.Length, away.Length) * .5;
        double turn = VehicleKinematics.Wrap(Math.Atan2(away.Y, away.X) - Math.Atan2(into.Y, into.X));
        if (tangent < 1e-9 || Math.Abs(turn) < 1e-6 || distance < -tangent) return double.PositiveInfinity;
        // Limit lateral acceleration on the inside line, more conservatively with a full bunk.
        double radius = Radius(tangent, turn);
        radius += Math.Min(0, Math.Sign(turn) * laneOffset);
        double speed = Math.Sqrt(Math.Max(1, radius) * 2.4 / (1 + .4 * load));
        return Engine.RouteMotion.SpeedFor(speed, distance - tangent, braking);
    }

    /// <summary>The arc at a corner; <paramref name="at"/> is the signed distance from it along the tile line.</summary>
    private static (PlanPoint, double) Bend(PlanPoint before, PlanPoint corner, PlanPoint after, double at, (PlanPoint, double) straight)
    {
        PlanPoint into = corner - before, away = after - corner;
        double tangent = Math.Min(into.Length, away.Length) * .5;
        if (tangent < 1e-9 || Math.Abs(at) >= tangent) return straight;
        double first = Math.Atan2(into.Y, into.X), turn = VehicleKinematics.Wrap(Math.Atan2(away.Y, away.X) - first);
        // Going straight on needs no arc; turning back on the same line has none.
        if (Math.Abs(turn) < 1e-6 || Math.Abs(turn) > 2.8) return straight;
        double radius = Radius(tangent, turn), side = Math.Sign(turn);
        double angle = turn * (at + tangent) / (2 * tangent);
        var start = corner - PlanPoint.Forward(first) * tangent;
        var centre = start + PlanPoint.Left(first) * (radius * side);
        return (centre - PlanPoint.Left(first + angle) * (radius * side), VehicleKinematics.Wrap(first + angle));
    }
}
