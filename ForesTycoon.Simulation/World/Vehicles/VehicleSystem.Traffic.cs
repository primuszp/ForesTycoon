using System;
using System.Collections.Generic;

namespace ForesTycoon;

sealed partial class VehicleSystem
{
    // One snapshot for all drivers in a tick. Distances are signed, in route tiles,
    // positive before the crossing and negative once the reference axle has passed.
    private readonly record struct Approach(Vehicle Truck, int From, int To, double Distance, bool Corner, int FromStart, int BendDepth)
    {
        internal double StopAt(bool bend) => Math.Min(FromStart, bend ? BendDepth + BendClearance : StopLine);
    }
    private readonly Dictionary<int, int> trafficIndex = new();
    private readonly List<List<Approach>> traffic = new();
    internal const double StopLine = 1.05;
    private const double RearClearance = 2 - StopLine;
    internal static bool InsideStopLine(double gap) => gap < StopLine - 1e-6;
    internal const double BendClearance = 2.7;
    internal Func<int, bool> IsJunction;
    /// <summary>Level crossings a train has closed: trucks stop at their stop line, those already past it drive on.</summary>
    internal Func<int, bool> CrossingClosed;

    /// <summary>Whether a truck is past a tile's stop line and has not cleared it yet.</summary>
    internal bool Occupies(int tile)
    {
        foreach (var truck in vehicles) {
            int last = truck.Route.Length - 1;
            if (last == 0 || truck.RoadRoute == null || truck.TransitArrived) continue;
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, last, out int sign);
            for (int i = 0; i <= last; i++)
                if (truck.Route[i] == tile && (i - at) * sign is var d && d > -RearClearance && d < StopLine - .01) return true;
        }
        return false;
    }

    private IEnumerable<int> PlanTraffic()
    {
        trafficIndex.Clear();
        cargoDocks.Clear();
        crossings.Clear();
        foreach (var truck in vehicles) truck.BeginTrafficStep();
        foreach (int unit in ClaimZones()) yield return unit;
        foreach (var truck in vehicles) {
            int last = truck.Route.Length - 1;
            if (truck.LocalCargo && !truck.Transit) {
                cargoDocks.Add(truck.Route[0]);
                cargoDocks.Add(truck.Route[last]);
            }
            if (last == 0 || truck.RoadRoute == null || truck.TransitArrived || truck.DockQueued) continue;
            if (!truck.Transit && truck.CargoStopsEnabled &&
                truck.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning)) {
                // A transfer can end mid-tick. Wait for arbitration before moving off the bay.
                truck.TrafficLimit = truck.RoutePosition;
                continue;
            }
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, last, out int sign);
            int first = Math.Max(0, (int)Math.Ceiling(at - (sign > 0 ? BendClearance : 9)));
            int final = Math.Min(last, (int)Math.Floor(at + (sign > 0 ? 9 : BendClearance)));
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
                    to < 0 || to > last ? -1 : truck.Route[to], (i - at) * sign, truck.RoadRoute.IsCorner(i),
                    sign > 0 ? i : last - i, truck.RoadRoute.BendDepth(i, sign)));
            }
            yield return 1;
        }

        foreach (int unit in MeetMachines()) yield return unit;
        foreach (int unit in ProtectPassingLane()) yield return unit;
        // Calculate headway first so a queue at the exit also blocks entry.
        foreach (var (tile, index) in trafficIndex) {
            var group = traffic[index];
            if (group.Count < 2) continue;
            foreach (var a in group) {
                foreach (var b in group) {
                    // A leader that cleared a fork cannot block the other branch via its old approach.
                    if (a.Truck == b.Truck || b.Distance < -RearClearance || !SameLane(a, b) || !Ahead(b, a)) continue;
                    if (a.Truck.Passing?.Obstacle == b.Truck.Id) continue;
                    // A rig waiting on the side road does not hold up the one let through before it.
                    if (!waiting.ContainsKey(a.Truck) && waiting.TryGetValue(b.Truck, out double zone) && b.Distance > zone - 1e-6) continue;
                    double gap = a.Distance - b.Distance;
                    if (b.Truck.Broken && TryPassing(a.Truck, b.Truck, gap)) continue;
                    Limit(a.Truck, gap - Spacing, "Követési távolság", tile, b.Truck);
                }
                yield return group.Count;
            }
        }
        if (CrossingClosed != null)
            foreach (var (tile, index) in trafficIndex) {
                if (!CrossingClosed(tile)) continue;
                foreach (var a in traffic[index])
                    if (a.Distance >= a.StopAt(false) - .01) Limit(a.Truck, a.Distance - a.StopAt(false), "Zárt sorompó", tile);
                yield return traffic[index].Count;
            }
        foreach (int unit in ReserveRoadSpace()) yield return unit;
        foreach (var (tile, index) in trafficIndex) {
            var group = traffic[index];
            bool junction = false;
            if (group.Count == 1 && double.IsPositiveInfinity(group[0].Truck.TrafficLimit)) continue;
            if (IsJunction != null) junction = IsJunction(tile);
            foreach (var a in group) {
                if (a.From < 0 || a.To < 0 || a.Distance < a.StopAt(false) - .01) continue;
                bool blocked = !ExitFree(a);
                foreach (var b in group) {
                    if (a.Truck == b.Truck || b.From < 0 || b.To < 0 || SameLane(a, b)) continue;
                    if (a.From == b.To && a.To == b.From && !a.Corner) continue;
                    junction = true;
                    // Oncoming rigs share the centre arc until they reach the straight verge.
                    bool bend = (a.Corner || b.Corner) && (a.From == b.To || a.To == b.From);
                    if (b.Distance < -(bend ? BendClearance : RearClearance)) continue;
                    if (a.Distance < a.StopAt(bend) - .01) continue;
                    bool first = bend ? Ahead(b with { Distance = b.Distance - b.BendDepth },
                        a with { Distance = a.Distance - a.BendDepth }) : Ahead(b, a);
                    if (b.Distance < b.StopAt(bend) - .01 || !blocked && ExitFree(b) && first) {
                        Limit(a.Truck, a.Distance - a.StopAt(bend), bend ? "Kitér a kanyarban" : "Elsőbbséget ad", tile, b.Truck);
                        break;
                    }
                }
                yield return group.Count;
            }
            if (junction) crossings.Add((tile, index));
        }
        // A later bend can stop a rig before it clears an earlier junction.
        foreach (var (tile, index) in crossings) {
            foreach (var a in traffic[index]) {
                if (a.From >= 0 && a.To >= 0 && a.Distance >= a.StopAt(false) - .01 && !ExitFree(a))
                    Limit(a.Truck, a.Distance - a.StopAt(false), "A kijárat foglalt", tile);
                yield return 1;
            }
        }
    }

    private readonly List<(int Tile, int Index)> crossings = new();

    private static bool SameLane(Approach a, Approach b) =>
        a.From >= 0 && a.From == b.From || a.To >= 0 && a.To == b.To;
    private static bool Ahead(Approach b, Approach a) =>
        b.Distance < a.Distance || b.Distance == a.Distance && b.Truck.Id < a.Truck.Id;
    private static bool ExitFree(Approach a) => !a.Truck.Broken && !a.Truck.RouteBlocked &&
        a.Truck.TrafficLimit >= a.Truck.RoutePosition + a.Distance + RearClearance;
    private static void Limit(Vehicle truck, double gap, string reason, int tile, Vehicle blocker = null)
    {
        double stop = truck.RoutePosition + Math.Max(0, gap);
        if (stop > truck.TrafficLimit || stop == truck.TrafficLimit && truck.TrafficReason != null) return;
        truck.TrafficLimit = stop;
        truck.TrafficReason = reason;
        truck.TrafficTile = tile;
        if (blocker != null) truck.BlockingVehicle = blocker.Id;
    }
}
