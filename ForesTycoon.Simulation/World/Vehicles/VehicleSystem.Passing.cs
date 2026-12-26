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
            MarkPassingLane(machine.Path, pass);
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

    private void MarkPassingLane(int[] route, PassingMove pass, Vehicle driver = null)
    {
        var (first, last) = pass.Section(route.Length, shuttle: driver != null);
        for (int i = first; i <= last; i++) passingLane[route[i]] = (driver, pass.Obstacle);
    }

    internal bool PassingForbidden(int tile) => Narrow(tile) || Terrain != null && Terrain.RailEdges(tile) != RoadEdge.None;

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
        for (int i = index - PassingMove.ReserveTiles; i <= index + PassingMove.ReserveTiles; i++) {
            int tile = v.Route[i];
            if (PassingForbidden(tile) || IsJunction?.Invoke(tile) == true || v.RoadRoute.IsCorner(i)) return false;
            if (passingLane.ContainsKey(tile)) clear = false;
            if (!trafficIndex.TryGetValue(tile, out int group)) continue;
            foreach (var a in traffic[group])
                if (a.Truck != v && a.Truck != broken && Math.Abs(a.Distance) < Spacing) clear = false;
        }
        if (clear && v.TrafficWait >= 5 && gap <= PassingMove.HalfLength + .01) {
            v.Passing = new(broken.Id, centre);
            MarkPassingLane(v.Route, v.Passing, v);
        } else Limit(v, gap - PassingMove.HalfLength, "Kikerülésre vár", v.Route[index], broken);
        return true;
    }
}
