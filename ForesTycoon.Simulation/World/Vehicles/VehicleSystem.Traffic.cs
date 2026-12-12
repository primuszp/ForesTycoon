using System;
using System.Collections.Generic;

namespace ForesTycoon;

sealed partial class VehicleSystem
{
    // One snapshot for all drivers in a tick. Distances are signed, in route tiles,
    // positive before the crossing and negative once the reference axle has passed.
    private readonly record struct Approach(Vehicle Truck, int From, int To, double Distance, bool Corner);
    private readonly Dictionary<int, int> trafficIndex = new();
    private readonly List<List<Approach>> traffic = new();
    private const double StopLine = 1.05, RearClearance = .95;
    internal Func<int, bool> IsJunction;

    private IEnumerable<int> PlanTraffic()
    {
        trafficIndex.Clear();
        foreach (var truck in vehicles) {
            truck.TrafficLimit = double.PositiveInfinity;
            int last = truck.Route.Length - 1;
            if (last == 0 || truck.RoadRoute == null || truck.TransitArrived) continue;
            if (!truck.Transit && truck.CargoStopsEnabled &&
                truck.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning)) continue;
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, last, out int sign);
            int first = Math.Max(0, (int)Math.Ceiling(at - (sign > 0 ? RearClearance : 9)));
            int final = Math.Min(last, (int)Math.Floor(at + (sign > 0 ? 9 : RearClearance)));
            for (int i = first; i <= final; i++) {
                int tile = truck.Route[i];
                if (!trafficIndex.TryGetValue(tile, out int index)) {
                    index = trafficIndex.Count;
                    trafficIndex.Add(tile, index);
                    if (index == traffic.Count) traffic.Add(new());
                    else traffic[index].Clear();
                }
                int from = i - sign, to = i + sign;
                traffic[index].Add(new(truck, from < 0 || from > last ? -1 : truck.Route[from],
                    to < 0 || to > last ? -1 : truck.Route[to], (i - at) * sign, truck.RoadRoute.IsCorner(i)));
            }
            yield return 1;
        }

        // Calculate headway first so a queue at the exit also blocks entry.
        for (int i = 0; i < trafficIndex.Count; i++) {
            var group = traffic[i];
            if (group.Count < 2) continue;
            foreach (var a in group) {
                foreach (var b in group) {
                    if (a.Truck == b.Truck || !SameLane(a, b) || !Ahead(b, a)) continue;
                    Limit(a.Truck, a.Distance - b.Distance - 1.15);
                }
                yield return group.Count;
            }
        }
        foreach (var (tile, index) in trafficIndex) {
            var group = traffic[index];
            bool junction = false;
            if (group.Count == 1 && double.IsPositiveInfinity(group[0].Truck.TrafficLimit)) continue;
            if (IsJunction != null) junction = IsJunction(tile);
            foreach (var a in group) {
                if (a.From < 0 || a.To < 0 || a.Distance < StopLine - .01) continue;
                bool blocked = !ExitFree(a);
                foreach (var b in group) {
                    if (a.Truck == b.Truck || b.From < 0 || b.To < 0 || SameLane(a, b)) continue;
                    if (a.From == b.To && a.To == b.From && !a.Corner) continue;
                    junction = true;
                    if (b.Distance < StopLine - .01 || !blocked && ExitFree(b) && Ahead(b, a)) {
                        Limit(a.Truck, a.Distance - StopLine);
                        break;
                    }
                }
                if (junction && blocked) Limit(a.Truck, a.Distance - StopLine);
                yield return group.Count;
            }
        }
    }

    private static bool SameLane(Approach a, Approach b) =>
        a.From >= 0 && a.From == b.From || a.To >= 0 && a.To == b.To;
    private static bool Ahead(Approach b, Approach a) =>
        b.Distance < a.Distance || b.Distance == a.Distance && b.Truck.Id < a.Truck.Id;
    private static bool ExitFree(Approach a) => !a.Truck.Broken && !a.Truck.RouteBlocked &&
        a.Truck.TrafficLimit >= a.Truck.RoutePosition + a.Distance + RearClearance;
    private static void Limit(Vehicle truck, double gap) =>
        truck.TrafficLimit = Math.Min(truck.TrafficLimit, truck.RoutePosition + Math.Max(0, gap));
}
