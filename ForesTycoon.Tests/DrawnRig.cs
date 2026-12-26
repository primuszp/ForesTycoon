namespace ForesTycoon.Tests;

/// <summary>Independent metre envelope for the nominal truck, relative to its guiding axle.</summary>
internal static class DrawnRig
{

    internal static bool Touch(Vehicle a, Vehicle b)
    {
        foreach (var one in Boxes(a))
            foreach (var other in Boxes(b))
                if (one.Touches(other)) return true;
        return false;
    }

    private static IEnumerable<RigBox> Boxes(Vehicle v)
    {
        var (axle, yaw) = v.Kinematics.Units[0];
        double trailer = v.Kinematics.Units.Count > 1 ? v.Kinematics.Units[1].Yaw : yaw;
        // A rig in its bay still faces the way it came, as its simulated heading does.
        trailer = v.TrailerYaw(v.RoutePosition, axle * WorldScale.MetresToWorld, 8.74 * WorldScale.MetresToWorld, trailer);
        yield return Box(yaw, 5.32, -1.33, 3.3);
        yield return Box(trailer, 1.18, -11.1, 2.55);
        RigBox Box(double heading, double front, double rear, double width) =>
            RigBox.At(axle, heading, front, rear, width);
    }
}
