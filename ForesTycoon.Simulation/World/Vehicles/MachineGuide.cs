using System;

namespace ForesTycoon;

/// <summary>The line a forestry machine drives along its tile path: straight between tile centres, with every bend
/// rounded to suit the rig and the available straight approaches. Position counts tiles, as the path does.</summary>
internal static class MachineGuide
{
    internal static (PlanPoint Point, double Yaw) Sample(Func<int, PlanPoint> points, int count, double position,
        double radius = 0, Func<int, bool> corner = null)
    {
        if (count < 2) return (points(0), 0);
        int segment = Math.Clamp((int)Math.Floor(position), 0, count - 2);
        PlanPoint a = points(segment), b = points(segment + 1), along = b - a;
        double length = along.Length, at = (position - segment) * length, yaw = Math.Atan2(along.Y, along.X);
        if (length < 1e-9) return (a, segment > 0 ? Sample(points, segment + 1, segment).Yaw : 0);
        var straight = (a + along * (at / length), yaw);
        // Borrow space only on straight approaches. Adjacent bends must still
        // meet at their shared midpoint, including a one-tile S turn.
        // The two links can differ at a landing. Let Bend choose the tangent
        // from the shorter link on both sides of the vertex.
        if (radius > 0 && corner != null) {
            if (corner(segment) && !corner(segment + 1) && !corner(segment - 1))
                return Bend(points(segment - 1), a, b, at, straight, radius);
            if (corner(segment + 1) && !corner(segment) && !corner(segment + 2))
                return Bend(a, b, points(segment + 2), at - length, straight, radius);
        }
        if (at < length * .5 && segment > 0) return Bend(points(segment - 1), a, b, at, straight);
        if (at > length * .5 && segment + 2 < count) return Bend(a, b, points(segment + 2), at - length, straight);
        return straight;
    }

    internal static PlanPoint Tile(TerrainMap map, int id)
    {
        if (!map.TryGetTileCenter(id, out var centre)) throw new ArgumentOutOfRangeException(nameof(id));
        return new(centre.X / WorldScale.MetresToWorld, centre.Y / WorldScale.MetresToWorld);
    }

    internal static bool Corner(int[] path, int i) => i > 0 && i < path.Length - 1 &&
        path[i] - path[i - 1] != path[i + 1] - path[i];

    // Reduce the right-hand offset where the inside lane would be tighter
    // than the steering permits. The rest of the approach stays in its own lane.
    internal static double InsideOffset(int[] path, Func<int, PlanPoint> point, double at, double offset, double radius, double tile)
    {
        if (offset <= 0 || radius + offset <= tile * .5) return offset;
        int nearest = (int)Math.Round(at);
        for (int i = nearest - 2; i <= nearest + 2; i++) {
            if (!Corner(path, i)) continue;
            var centre = point(i);
            var into = centre - point(i - 1);
            var away = point(i + 1) - centre;
            if (into.X * away.Y - into.Y * away.X >= -.3 * into.Dot(into)) continue;
            double own = Math.Max(0, tile * .5 - radius);
            double t = LaneBlend(at - i, radius / tile);
            offset -= Math.Max(0, offset - own) * (1 - t);
        }
        return offset;
    }

    internal static double LaneBlend(double toCorner, double radiusInTiles)
    {
        double t = Math.Clamp(Math.Abs(toCorner) - Math.Clamp(radiusInTiles, .5, .75), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Keep speed and braking in SI units even when the route clock counts tiles.
    internal static double ApproachSpeed(int[] path, Func<int, PlanPoint> point, double position, double link,
        double tile, double target, double braking, double dt, double load, Func<int, double> offset, Func<int, bool> paved = null, bool arcTravel = false, double radius = 0)
    {
        int segment = (int)position;
        double lookAhead = Engine.RouteMotion.StoppingDistance(target, braking) + tile;
        for (int i = segment; i < path.Length - 1; i++) {
            double distance = i == segment ? -link * (position - segment)
                : link * (segment + 1 - position) + (i - segment - 1) * tile;
            if (distance > lookAhead) break;
            if (!Corner(path, i) || paved != null && !paved(i)) continue;
            target = Math.Min(target, BendSpeed(point(i - 1), point(i), point(i + 1),
                distance - target * dt, braking, load, offset?.Invoke(i) ?? 0, arcTravel,
                Corner(path, i - 1) || Corner(path, i + 1) ? 0 : radius));
        }
        return target;
    }

    // Keep the apex inside the cleared road. On a 90° turn every extra metre of
    // tangent cuts about 41 cm further inside the corner.
    private static double Tangent(double length, double radius) =>
        Math.Clamp(radius, length * .5, length * .75);

    private static double Radius(double tangent, double turn) => tangent / Math.Tan(Math.Abs(turn) * .5);

    // Anticipate the same arc as Sample. Distance along the path is measured on the
    // unrounded tile line. Leave one integration step in hand before turn-in.
    private static double BendSpeed(PlanPoint before, PlanPoint corner, PlanPoint after,
        double distance, double braking, double load, double laneOffset, bool arcTravel, double preferredRadius)
    {
        var into = corner - before;
        var away = after - corner;
        double turn = VehicleKinematics.Wrap(Math.Atan2(away.Y, away.X) - Math.Atan2(into.Y, into.X));
        // A reversal stays on its segment. There is no wider arc to brake for.
        double tangent = Tangent(Math.Min(into.Length, away.Length), Math.Abs(turn) > 2.8 ? 0 : preferredRadius);
        if (tangent < 1e-9 || Math.Abs(turn) < 1e-6 || distance < -tangent) return double.PositiveInfinity;
        // Limit lateral acceleration on the inside line, more conservatively with a full bunk.
        // The trailer follows the tighter road arc even when the tractor starts
        // earlier. Keep the road's speed limit and start braking at the new tangent.
        double radius = Radius(Math.Min(into.Length, away.Length) * .5, turn);
        radius += Math.Min(0, Math.Sign(turn) * laneOffset);
        double speed = Math.Sqrt(Math.Max(1, radius) * 2.4 / (1 + .4 * load));
        // An axle on an inside arc covers fewer metres than the tile counter.
        if (arcTravel && Math.Abs(turn) <= 2.8)
            speed /= Math.Clamp(Math.Abs(turn) * radius / (2 * tangent), .5, 1);
        return Engine.RouteMotion.SpeedFor(speed, distance - tangent, braking);
    }

    /// <summary>The arc at a corner; <paramref name="at"/> is the signed distance from it along the tile line.</summary>
    private static (PlanPoint, double) Bend(PlanPoint before, PlanPoint corner, PlanPoint after, double at, (PlanPoint, double) straight, double preferredRadius = 0)
    {
        PlanPoint into = corner - before, away = after - corner;
        double tangent = Tangent(Math.Min(into.Length, away.Length), preferredRadius);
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
