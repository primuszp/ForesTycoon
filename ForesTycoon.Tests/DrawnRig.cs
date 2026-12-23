namespace ForesTycoon.Tests;

/// <summary>A truck as it is drawn: two tiles long, half a tile of it before the reference axle.</summary>
internal static class DrawnRig
{
    private const double Width = .38;

    internal static bool Touch(Vehicle a, Vehicle b)
    {
        foreach (var one in Boxes(a))
            foreach (var other in Boxes(b))
                if (!Apart(one, other) && !Apart(other, one)) return true;
        return false;
    }

    private static IEnumerable<(PlanPoint Centre, PlanPoint Forward, double Length, double Width)> Boxes(Vehicle v)
    {
        var (axle, yaw) = v.Kinematics.Units[0];
        double tile = v.MetresPerTile, trailer = v.Kinematics.Units.Count > 1 ? v.Kinematics.Units[1].Yaw : yaw;
        // A rig in its bay still faces the way it came, as its simulated heading does.
        trailer = v.TrailerYaw(v.RoutePosition, axle * WorldScale.MetresToWorld, 1.1 * v.RoadRoute.TileLength, trailer);
        yield return Box(yaw, .45, -.35);
        yield return Box(trailer, -.4, -1.45);
        (PlanPoint, PlanPoint, double, double) Box(double heading, double front, double rear)
        {
            var forward = PlanPoint.Forward(heading);
            return (axle + forward * ((front + rear) / 2 * tile), forward, (front - rear) * tile, Width * tile);
        }
    }

    private static bool Apart((PlanPoint Centre, PlanPoint Forward, double Length, double Width) a, (PlanPoint Centre, PlanPoint Forward, double Length, double Width) b)
    {
        PlanPoint f = a.Forward, l = new(-f.Y, f.X), d = b.Centre - a.Centre;
        double c = Math.Abs(f.Dot(b.Forward)), s = Math.Abs(l.Dot(b.Forward));
        return Math.Abs(d.Dot(f)) >= (a.Length + b.Length * c + b.Width * s) / 2 ||
            Math.Abs(d.Dot(l)) >= (a.Width + b.Length * s + b.Width * c) / 2;
    }
}
