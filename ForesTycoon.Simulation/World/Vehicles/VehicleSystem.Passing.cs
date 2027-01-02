using System;
using System.Collections.Generic;

namespace ForesTycoon;

internal sealed record PassingMove(int Obstacle, double Centre)
{
    internal const double HalfLength = 3.6;
    internal const int ReserveTiles = 4;
    internal (int First, int Last) Section(int length, bool shuttle = false)
    {
        int centre = (int)Math.Round(shuttle ? VehicleRoadRoute.Directed(Centre, length - 1, out _) : Centre);
        return (Math.Max(0, centre - ReserveTiles), Math.Min(length - 1, centre + ReserveTiles));
    }

    internal double Offset(double at)
    {
        double t = Math.Clamp((HalfLength - Math.Abs(at - Centre)) / (HalfLength - 1.6), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

sealed partial class VehicleSystem
{
    private readonly HashSet<int> cargoDocks = new();
    private readonly Dictionary<int, (Vehicle Driver, int Obstacle)> passingLane = new();

    private IEnumerable<int> ProtectPassingLane()
    {
        passingLane.Clear();
        foreach (var v in vehicles) {
            if ((v.Passing ?? v.Aside) is not {} pass) continue;
            MarkPassingLane(v.Route, pass, v);
            yield return 1;
        }
        // A forest machine already swinging out owns the same stretch as a
        // passing truck. Stop late arrivals before they reach either end.
        if (Machines != null) foreach (var machine in Machines) {
            if (machine.Passing is not { } pass) continue;
            // One that has to stop in the middle of it, for its bay say, keeps only the tiles it stands on: what holds it up may have to come in from the other end.
            MarkPassingLane(machine.Path, pass, until: machine.AwaitsBay || machine.Standing && machine.WorkTime > KnotSeconds ? (int)machine.PathPosition + 1 : int.MaxValue);
            yield return 1;
        }
        foreach (var (tile, owner) in passingLane) {
            if (!trafficIndex.TryGetValue(tile, out int index)) continue;
            foreach (var a in traffic[index]) {
                if (a.Truck == owner.Driver || a.Distance < 0) continue;
                bool obstacle = owner.Obstacle == a.Truck.Id;
                Limit(a.Truck, obstacle ? 0 : a.Distance - StopLine, "Kikerülésre vár", tile, owner.Driver);
            }
            yield return 1;
        }
    }

    private void MarkPassingLane(int[] route, PassingMove pass, Vehicle driver = null, int until = int.MaxValue)
    {
        var (first, last) = pass.Section(route.Length, shuttle: driver != null);
        for (int i = first; i <= Math.Min(last, until); i++) passingLane[route[i]] = (driver, pass.Obstacle);
    }

    internal bool PassingForbidden(int tile) => Narrow(tile) || Terrain != null && Terrain.RailEdges(tile) != RoadEdge.None;

    private bool TryPassing(Vehicle v, Vehicle broken, double gap)
    {
        if (v.Passing != null || v.Broken || v.RouteBlocked || gap < PassingMove.HalfLength - .01 ||
            gap > PassingMove.HalfLength + 1 || !(v.LocalCargo || v.Transit)) return false;
        double centre = v.RoutePosition + gap;
        double at = VehicleRoadRoute.Directed(centre, v.Route.Length - 1, out int sign);
        int index = (int)Math.Round(at);
        if (index < 5 || index + 5 >= v.Route.Length) return false;
        // A queue can stop the truck before it returns to its own lane.
        // Leave the entire merge clear of the next junction's longest stop line.
        for (int i = index + sign * (PassingMove.ReserveTiles + 1);
            (uint)i < v.Route.Length && (i - at) * sign < PassingMove.HalfLength + BendClearance; i += sign)
            if (IsJunction?.Invoke(v.Route[i]) == true || v.RoadRoute.IsCorner(i)) return false;
        bool clear = true;
        // The extra tile on each side protects the entrances, including other routes' bays.
        for (int i = index - 5; i <= index + 5; i++)
            if (cargoDocks.Contains(v.Route[i])) clear = false;
        for (int i = index - PassingMove.ReserveTiles; i <= index + PassingMove.ReserveTiles; i++) {
            int tile = v.Route[i];
            if (PassingForbidden(tile) || IsJunction?.Invoke(tile) == true || v.RoadRoute.IsCorner(i)) return false;
            if (passingLane.ContainsKey(tile)) clear = false;
            if (!trafficIndex.TryGetValue(tile, out int group)) continue;
            foreach (var a in traffic[group]) {
                var other = a.Truck;
                if (other == v || other == broken) continue;
                if (Math.Abs(a.Distance) < Spacing) { clear = false; continue; }
                if (a.Distance <= 0 || other.Broken || other.RouteBlocked) continue;
                // A late arrival must still be able to brake comfortably before
                // the swept area, allowing one second for the change of lane.
                double speed = other.CurrentSpeed * other.MetresPerTile;
                double brake = Math.Min(other.Spec.Braking, other.Spec.ComfortableBraking);
                double available = (a.Distance - a.StopAt(false)) * other.MetresPerTile;
                if (available < speed + speed * speed / (2 * brake)) clear = false;
            }
        }
        if (clear && v.TrafficWait >= 5 && gap <= PassingMove.HalfLength + .01) {
            v.Passing = new(broken.Id, centre);
            MarkPassingLane(v.Route, v.Passing, v);
        } else Limit(v, gap - PassingMove.HalfLength, "Kikerülésre vár", v.Route[index], broken);
        return true;
    }
}
