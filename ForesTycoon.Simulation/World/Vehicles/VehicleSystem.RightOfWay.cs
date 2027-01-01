using System;
using System.Collections.Generic;

namespace ForesTycoon;

sealed partial class VehicleSystem
{
    // Requests refer to route indices. Locks refer to physical tiles shared by all routes.
    private readonly record struct Request(Vehicle Truck, int First, int Last, double Gap, bool Inside, bool Dock, double Line = BayLine);
    private readonly List<Request> requests = new();
    private readonly Dictionary<int, Vehicle> reservations = new();
    private readonly Dictionary<int, Vehicle> loadingApproach = new();
    internal Func<int, bool> IsNarrow;
    internal Func<int, bool> ForwarderAt;

    internal static (double Wait, double Gap, int Id, int Kind) BayOrder(Vehicle v, double gap) =>
        (-(v.TrafficWait + (v.FleetOwner?.BayPriority ?? 0)), gap, v.FleetOwner?.Id ?? v.Id, 0);

    private bool Narrow(int tile) => IsNarrow?.Invoke(tile) ?? RoadState?.Invoke(tile).Surface == RoadSurface.Dirt;

    // Queue space already committed beyond the last narrow tile, keyed by
    // the outgoing edge (shared across routes). Rebuilt with the claims.
    private readonly Dictionary<(int Exit, int Previous), double> exitQueue = new();
    private static double QueueLength(Vehicle truck) => Math.Max(Spacing, Tail(truck) +
        ((truck.BodyGeometry.Cab.Max.X - truck.BodyGeometry.Rear) * truck.BodyGeometry.RoadScale /
        WorldScale.MetresToWorld + truck.Spec.StandstillGap) / truck.MetresPerTile);

    private bool CanJoinConvoy(Request next, Vehicle lead)
    {
        if (next.First == next.Last || lead.Broken || lead.RouteBlocked || waiting.ContainsKey(next.Truck)) return false;
        int sign = Math.Sign(next.Last - next.First);
        int exit = next.Truck.Route[next.Last], previous = next.Truck.Route[next.Last - sign];
        int remaining = sign > 0 ? next.Truck.Route.Length - 1 - next.Last : next.Last;
        double committed = exitQueue.GetValueOrDefault((exit, previous));
        double room = committed + Tail(next.Truck);
        if (remaining < room || next.Truck.TrafficLimit < next.Truck.RoutePosition + next.Gap +
            Math.Abs(next.Last - next.First) + Tail(next.Truck) && next.Truck.Leader?.Id != next.Truck.BlockingVehicle) return false;
        double at = VehicleRoadRoute.Directed(lead.RoutePosition, lead.Route.Length - 1, out int ahead);
        int index = Array.IndexOf(lead.Route, exit);
        if (index < 0 || (uint)(index - ahead) >= lead.Route.Length || lead.Route[index - ahead] != previous) return false;
        // The leader must have room to take the follower's place beyond the exit.
        if (lead.TrafficLimit < lead.RoutePosition + (index - at) * ahead + room) return false;
        foreach (var other in requests) {
            if (other.Dock || other.Inside || other.Truck == next.Truck || other.Truck == lead) continue;
            if (other.Truck.Route[other.First] == exit) return false;
        }
        // Never bypass another owner (a loading bay, for example).
        for (int i = next.First; i != next.Last + sign; i += sign)
            if (reservations.TryGetValue(next.Truck.Route[i], out var owner) && owner != lead) return false;
        exitQueue[(exit, previous)] = committed + QueueLength(next.Truck);
        return true;
    }

    // Adjacent doors on the same road frontage share a turning apron.
    // A second rig may use a different road, but not the next door
    // while a trailer is still swinging across it.
    private Vehicle NextDoorOwner(Vehicle v, int door, Dictionary<int, Vehicle> owners, double gap = double.PositiveInfinity, bool inboundOnly = false)
    {
        if (v.FleetOwner is not { Destination: >= 0 } order || !ThroughBay(door)) return null;
        foreach (var (neighbour, owner) in owners) {
            if (owner == v || owner.FleetOwner?.Destination != order.Destination || owner.Route[^1] != neighbour ||
                inboundOnly && owner.TransportState != VehicleTransportState.Hauling || !Terrain.AreNetworkNeighbours(door, neighbour)) continue;
            // Two approach zones may both have booked a door. The nearer
            // driver clears the apron first, with a stable tie break.
            double remaining = owner.Route.Length - 1 - VehicleRoadRoute.Directed(owner.RoutePosition, owner.Route.Length - 1, out _);
            if (remaining > gap || remaining == gap && owner.Id > v.Id) continue;
            return owner;
        }
        return null;
    }

    private IEnumerable<int> ReserveRoadSpace()
    {
        requests.Clear();
        exitQueue.Clear();
        reservations.Clear();
        loadingApproach.Clear();
        foreach (var (tile, owner) in claimedBays) reservations[tile] = owner;
        foreach (var v in vehicles) {
            if (v.RoadRoute == null || v.TransitArrived || v.DockQueued) continue;
            yield return 1;
            int last = v.Route.Length - 1;
            double at = VehicleRoadRoute.Directed(v.RoutePosition, last, out int sign);
            int start = sign > 0 ? 0 : last, end = last - start;
            // A departure held off-road by ClaimZones cannot reserve the far approach or
            // the apron against the very truck that must clear its route.
            bool queued = Math.Abs(at - start) <= .01 && waiting.ContainsKey(v) && v.TrafficLimit <= v.RoutePosition && !v.Broken && !v.RouteBlocked;
            // A short approach has no place for a queue. The next rig starts loading once this one has
            // passed the bend or junction behind the bay; ClaimZones then decides when it may leave.
            if (!queued && v.LocalCargo && !v.Transit && v.TransportState is VehicleTransportState.Hauling or VehicleTransportState.Returning or VehicleTransportState.Unloading) {
                for (int i = 1; i < last && i < 2 * BendClearance; i++) {
                    if (!v.RoadRoute.IsCorner(i) && IsJunction?.Invoke(v.Route[i]) != true) continue;
                    if (at < i + BendClearance) {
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
                    if (HoldsEmptyBay(v)) {
                        v.TransportState = VehicleTransportState.Waiting;
                        requests.Add(new(v, dock, dock, 0, true, true));
                    } else v.DockQueued = true;
                    continue;
                }
                requests.Add(new(v, dock, dock, 0, engaged, true));
                continue;
            }
            if (v.LocalCargo || v.FleetOwner != null) {
                if (!queued && LeavesBay(v) && InsideBayLine(Math.Abs(at - start)))
                    requests.Add(new(v, start, start, 0, true, true));
                double gap = Math.Abs(end - at);
                if (gap <= 9 && v.FleetOwner?.Phase != TruckPhase.ToHome) requests.Add(new(v, end, end, gap, InsideBayLine(gap), true));
            }
            // A short wide island or junction cannot hold a full articulated truck.
            int first = Math.Clamp((int)Math.Ceiling(sign * at - Tail(v)) * sign, 0, last);
            while (first >= 0 && first <= last && (first - at) * sign < 4) {
                if (Narrow(v.Route[first])) {
                    int tail = SectionEnd(v.Route, first, sign, Tail(v));
                    yield return 1 + Math.Abs(tail - first);
                    double gap = (first - at) * sign;
                    // A fresh departure one tile before the line has not entered the section.
                    double line = NarrowLine(v, v.Route, first, sign);
                    bool inside = gap <= 0 || at != start && gap < line - .01;
                    requests.Add(new(v, first, tail, gap, inside, false, line));
                    break;
                }
                first += sign;
            }
        }
        // A single ordering covers both docks and the road in front of them.
        requests.Sort(static (a, b) => Priority(a).CompareTo(Priority(b)));
        static (bool, double, bool, double, int, int) Priority(Request r) =>
            (!r.Inside, r.Inside ? 0 : BayOrder(r.Truck, r.Gap).Wait,
                !r.Inside && !r.Dock && r.Truck.CargoAmount <= 0, r.Gap, r.Truck.FleetOwner?.Id ?? r.Truck.Id, r.Truck.Id);
        foreach (var request in requests) {
            var (v, first, last, gap, inside, dock, line) = request;
            int low = Math.Min(first, last), high = Math.Max(first, last);
            int tile = v.Route[first];
            Vehicle blocker = null;
            if (dock && !inside && gap == 0) loadingApproach.TryGetValue(tile, out blocker);
            for (int i = low; i <= high; i++) {
                if (reservations.TryGetValue(v.Route[i], out var owner) && owner != v) { blocker = owner; break; }
                yield return 1;
            }
            if (dock && !inside && first > 0) blocker = NextDoorOwner(v, tile, reservations, gap) ?? blocker;
            bool convoy = blocker != null && !dock && !inside && CanJoinConvoy(request, blocker);
            if (convoy) continue; // Keep the leader's claim. Following and clearance still cap this truck.
            if (!dock && !inside && v.TrafficLimit < v.RoutePosition + gap + Math.Abs(last - first) + Tail(v)) {
                Limit(v, gap - line, "A szűkület kijárata foglalt", tile);
                continue;
            }
            if (!dock && first != last && (inside || blocker == null)) {
                var key = (v.Route[last], v.Route[last - Math.Sign(last - first)]);
                exitQueue[key] = exitQueue.GetValueOrDefault(key) + QueueLength(v);
            }
            bool noSpace = dock && gap > 0 && NoSpace(v);
            bool machine = dock && !inside && ForwarderAt?.Invoke(tile) == true;
            if (blocker != null || noSpace || machine) {
                // Old saves may already have opposing traffic inside. Let those rigs clear on their original lanes.
                if (!dock && inside) continue;
                Limit(v, gap - line, noSpace ? "A fogadó sarang megtelt" :
                    dock ? "Rakodóra vár" : "Kitér a szűkület előtt", tile, blocker);
                if (dock && gap == 0 && v.LocalCargo && !SqueezesPast(v, blocker)) v.DockQueued = true;
                continue;
            }
            if (dock && gap > 3) continue;
            for (int i = low; i <= high; i++) { reservations[v.Route[i]] = v; yield return 1; }
        }
    }
}
