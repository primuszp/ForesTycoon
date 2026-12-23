using System;
using System.Collections.Generic;

namespace ForesTycoon;

internal sealed record PassingMove(int Obstacle, double Centre)
{
    internal const double HalfLength = 3.6;
    internal double Offset(double at)
    {
        double t = Math.Clamp((HalfLength - Math.Abs(at - Centre)) / (HalfLength - 1.6), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

sealed partial class VehicleSystem
{
    private readonly HashSet<int> cargoDocks = new();
    private readonly Dictionary<int, Vehicle> passingLane = new();

    private IEnumerable<int> ProtectPassingLane()
    {
        passingLane.Clear();
        foreach (var v in vehicles) {
            if ((v.Passing ?? v.Aside) is not {} pass) continue;
            MarkPassingLane(v, pass);
            yield return 1;
        }
        foreach (var (tile, driver) in passingLane) {
            if (!trafficIndex.TryGetValue(tile, out int index)) continue;
            foreach (var a in traffic[index]) {
                if (a.Truck == driver || a.Distance < 0) continue;
                bool obstacle = driver.Passing?.Obstacle == a.Truck.Id;
                Limit(a.Truck, obstacle ? 0 : a.Distance - StopLine, "Kikerülésre vár", tile, driver);
            }
            yield return 1;
        }
    }

    private void MarkPassingLane(Vehicle v, PassingMove pass)
    {
        int centre = (int)Math.Round(VehicleRoadRoute.Directed(pass.Centre, v.Route.Length - 1, out _));
        for (int i = centre - 4; i <= centre + 4; i++)
            if (i >= 0 && i < v.Route.Length) passingLane[v.Route[i]] = v;
    }

    private bool TryPassing(Vehicle v, Vehicle broken, double gap)
    {
        if (v.Passing != null || v.Broken || v.RouteBlocked || gap < PassingMove.HalfLength - .01 ||
            gap > PassingMove.HalfLength + 1 || !(v.LocalCargo || v.Transit)) return false;
        double centre = v.RoutePosition + gap;
        int index = (int)Math.Round(VehicleRoadRoute.Directed(centre, v.Route.Length - 1, out _));
        if (index < 5 || index + 5 >= v.Route.Length) return false;
        bool clear = true;
        // The extra tile on each side protects the entrances, including other routes' bays.
        for (int i = index - 5; i <= index + 5; i++)
            if (cargoDocks.Contains(v.Route[i])) clear = false;
        for (int i = index - 4; i <= index + 4; i++) {
            int tile = v.Route[i];
            if (Narrow(tile) || IsJunction?.Invoke(tile) == true || v.RoadRoute.IsCorner(i)) return false;
            if (passingLane.ContainsKey(tile)) clear = false;
            if (!trafficIndex.TryGetValue(tile, out int group)) continue;
            foreach (var a in traffic[group])
                if (a.Truck != v && a.Truck != broken && Math.Abs(a.Distance) < Spacing) clear = false;
        }
        if (clear && v.TrafficWait >= 5 && gap <= PassingMove.HalfLength + .01) {
            v.Passing = new(broken.Id, centre);
            MarkPassingLane(v, v.Passing);
        } else Limit(v, gap - PassingMove.HalfLength, "Kikerülésre vár", v.Route[index], broken);
        return true;
    }
}
