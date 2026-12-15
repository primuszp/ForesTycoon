using System;
using System.Collections.Generic;

namespace ForesTycoon;

sealed partial class VehicleSystem
{
    // Requests refer to route indices. Locks refer to physical tiles shared by all routes.
    private readonly record struct Request(Vehicle Truck, int First, int Last, double Gap, bool Inside, bool Dock);
    private readonly List<Request> requests = new();
    private readonly Dictionary<int, Vehicle> reservations = new();
    private readonly Dictionary<int, Vehicle> loadingApproach = new();
    internal Func<int, bool> IsNarrow;
    internal Func<int, bool> ForwarderAt;

    internal static (double Wait, double Gap, int Id, int Kind) BayOrder(Vehicle v, double gap) =>
        (-(v.TrafficWait + (v.FleetOwner?.BayPriority ?? 0)), gap, v.FleetOwner?.Id ?? v.Id, 0);

    private bool Narrow(int tile) => IsNarrow?.Invoke(tile) ?? RoadState?.Invoke(tile).Surface == RoadSurface.Dirt;

    private IEnumerable<int> ReserveRoadSpace()
    {
        requests.Clear();
        reservations.Clear();
        loadingApproach.Clear();
        foreach (var v in vehicles) {
            if (v.RoadRoute == null || v.TransitArrived) continue;
            yield return 1;
            int last = v.Route.Length - 1;
            double at = VehicleRoadRoute.Directed(v.RoutePosition, last, out int sign);
            int start = sign > 0 ? 0 : last, end = last - start;
            // A short approach between two bends has no place for a queue.
            // Keep the next load off the road until the first rig has cleared it.
            if (v.LocalCargo && !v.Transit && v.TransportState is VehicleTransportState.Hauling or VehicleTransportState.Returning or VehicleTransportState.Unloading) {
                for (int i = 1; i < last && i < 2 * BendClearance; i++) {
                    if (!v.RoadRoute.IsCorner(i) && IsJunction?.Invoke(v.Route[i]) != true) continue;
                    if (at < i + BendClearance || v.RoadRoute.IsCorner(i) && last - i < 2 * BendClearance) {
                        loadingApproach.TryAdd(v.Route[0], v);
                        break;
                    }
                }
            }
            bool transfer = v.LocalCargo && !v.Transit &&
                v.TransportState is VehicleTransportState.Loading or VehicleTransportState.Waiting or VehicleTransportState.Unloading;
            if (transfer) {
                int dock = v.TransportState == VehicleTransportState.Unloading ? last : 0;
                bool engaged = v.CargoAmount > 0 || v.TransportState == VehicleTransportState.Unloading;
                if (!engaged && v.FleetOwner != null && SourceStock?.Invoke(v) <= 0) {
                    // A rig already on the apron must clear it physically. Unstarted
                    // orders at the same depot stay off-road until stock exists.
                    if (v.TransportState == VehicleTransportState.Waiting || v.RoutePosition > 0 || v.Broken) {
                        v.TransportState = VehicleTransportState.Waiting;
                        requests.Add(new(v, dock, dock, 0, true, true));
                    } else v.DockQueued = true;
                    continue;
                }
                requests.Add(new(v, dock, dock, 0, engaged, true));
                continue;
            }
            if (v.LocalCargo || v.FleetOwner != null) {
                // Two tiles between a dock and a stop line leave exactly RearClearance.
                // Rounding the return position down must not lock both ends of that link.
                if ((v.LocalCargo || v.FleetOwner?.Phase == TruckPhase.ToHome) && Math.Abs(at - start) < RearClearance - 1e-6)
                    requests.Add(new(v, start, start, 0, true, true));
                double gap = Math.Abs(end - at);
                if (gap <= 9 && v.FleetOwner?.Phase != TruckPhase.ToHome) requests.Add(new(v, end, end, gap, InsideStopLine(gap), true));
            }
            // A short wide island or junction cannot hold a full articulated truck.
            int first = Math.Clamp((int)Math.Ceiling(sign * at - RearClearance) * sign, 0, last);
            while (first >= 0 && first <= last && (first - at) * sign < 4) {
                if (Narrow(v.Route[first])) {
                    int tail = first;
                    for (int i = first + sign; i >= 0 && i <= last && Math.Abs(i - tail) <= 2; i += sign) {
                        if (Narrow(v.Route[i]) || IsJunction?.Invoke(v.Route[i]) == true) tail = i;
                        yield return 1;
                    }
                    double gap = (first - at) * sign;
                    // A fresh departure one tile before the line has not entered the section.
                    bool inside = gap <= 0 || at != start && gap < StopLine - .01;
                    requests.Add(new(v, first, tail, gap, inside, false));
                    break;
                }
                first += sign;
            }
        }
        requests.Sort(static (a, b) => {
            int priority = b.Inside.CompareTo(a.Inside);
            if (priority == 0 && !a.Inside)
                return BayOrder(a.Truck, a.Gap).CompareTo(BayOrder(b.Truck, b.Gap));
            if (priority == 0) priority = a.Gap.CompareTo(b.Gap);
            return priority == 0 ? a.Truck.Id.CompareTo(b.Truck.Id) : priority;
        });
        foreach (var request in requests) {
            var (v, first, last, gap, inside, dock) = request;
            int low = Math.Min(first, last), high = Math.Max(first, last);
            int tile = v.Route[first];
            Vehicle blocker = null;
            if (dock && !inside && gap == 0) loadingApproach.TryGetValue(tile, out blocker);
            for (int i = low; i <= high; i++) {
                if (reservations.TryGetValue(v.Route[i], out var owner) && owner != v) { blocker = owner; break; }
                yield return 1;
            }
            if (!dock && !inside && v.TrafficLimit < v.RoutePosition + gap + Math.Abs(last - first) + RearClearance) {
                Limit(v, gap - StopLine, "A szűkület kijárata foglalt", tile);
                continue;
            }
            bool noSpace = dock && gap > 0 && v.TransportState == VehicleTransportState.Hauling &&
                v.FleetOwner?.Target is {} target && target.FreeSpace < v.CargoAmount;
            bool machine = dock && !inside && ForwarderAt?.Invoke(tile) == true;
            if (blocker != null || noSpace || machine) {
                // Old saves may already have opposing traffic inside. Let those rigs clear on their original lanes.
                if (!dock && inside) continue;
                double setback = StopLine;
                if (dock && gap > 0) {
                    // A trailer waiting for this bay must leave the approach bend free for the departing rig.
                    int step = first == 0 ? 1 : -1;
                    for (int d = 1; d <= StopLine + BendClearance && d < v.Route.Length - 1; d++)
                        if (v.RoadRoute.IsCorner(first + step * d) || IsJunction?.Invoke(v.Route[first + step * d]) == true)
                            setback = d + BendClearance;
                }
                Limit(v, gap - setback, noSpace ? "A fogadó sarang megtelt" :
                    dock ? "Rakodóra vár" : "Kitér a szűkület előtt", tile, blocker);
                if (dock && gap == 0 && v.LocalCargo) v.DockQueued = true;
                continue;
            }
            if (dock && gap > 3) continue;
            for (int i = low; i <= high; i++) { reservations[v.Route[i]] = v; yield return 1; }
        }
    }
}
