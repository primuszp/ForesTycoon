using System;
using System.Collections.Generic;

namespace ForesTycoon;

// Bends, junctions and narrow tiles too close together to stop between form one zone. A truck enters
// a zone only when it can reach the free road or the bay behind it: a rig that stops inside holds the
// very space another one needs, and such a circle never opens. Claims follow from positions alone.
sealed partial class VehicleSystem
{
    // Queue spacing reserves the rig and enough room to pull away from a dock.
    private const double Spacing = 2.15, ClaimAhead = 3;
    /// <summary>A rig in a bay, or one that has not drawn its trailer out of it yet, keeps the next one this far away.</summary>
    internal const double BayLine = Spacing;
    internal static bool InsideBayLine(double gap) => gap < BayLine - 1e-6;

    // Distances are tiles from the end of the route the truck departed from.
    private sealed class ZonePass
    {
        internal Vehicle Truck;
        internal int Start, Sign, Last, First = -1, Final;
        internal double At, Gate, Clear, Room;
        /// <summary>The zone reaches the bay, so the bay has to be free as well.</summary>
        internal bool Bay, Claimed;
        internal int Tile(int k) => k < 0 || k > Last ? -1 : Truck.Route[Start + Sign * k];
        internal bool Corner(int k) => Truck.RoadRoute.IsCorner(Start + Sign * k);
        internal bool Stopped => Truck.Broken || Truck.RouteBlocked;
    }

    private readonly List<ZonePass> passages = new();
    private readonly HashSet<(int Tile, int Side)> bendSides = new();
    private readonly HashSet<int> usedBays = new();
    /// <summary>Bays where an empty rig waits for wood: no second one comes for it, but wood and leaving rigs pass.</summary>
    private readonly HashSet<int> emptyBays = new();
    private readonly Dictionary<int, Vehicle> claimedBays = new();
    /// <summary>Trucks held at the entrance of a zone, with the distance of its first tile.</summary>
    private readonly Dictionary<Vehicle, double> waiting = new();

    private static bool Transferring(Vehicle v) => !v.Transit && (v.LocalCargo || v.CargoStopsEnabled) &&
        v.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning);
    private static bool LeavesBay(Vehicle v) => v.LocalCargo && !v.Transit || v.FleetOwner?.Phase == TruckPhase.ToHome;
    private static bool NeedsBay(Vehicle v) => (v.LocalCargo || v.FleetOwner != null) && v.FleetOwner?.Phase != TruckPhase.ToHome;
    private static bool NoSpace(Vehicle v) => v.TransportState == VehicleTransportState.Hauling &&
        v.FleetOwner?.Target is {} target && target.FreeSpace < v.CargoAmount;
    // An empty rig that could load, or one waiting for more wood, lets the others use the bay.
    private bool Working(Vehicle v) => v.TransportState == VehicleTransportState.Unloading ||
        v.CargoAmount > 0 && !(SourceStock?.Invoke(v) <= 0);

    /// <summary>An empty rig on the apron of an empty landing: it stands there until wood comes or it is sent home.</summary>
    private bool HoldsEmptyBay(Vehicle v) => v.FleetOwner != null && v.CargoAmount == 0 && v.TransportState != VehicleTransportState.Unloading &&
        SourceStock?.Invoke(v) <= 0 && (v.TransportState == VehicleTransportState.Waiting || v.RoutePosition > 0 || v.Broken);

    private IEnumerable<int> ClaimZones()
    {
        passages.Clear(); bendSides.Clear(); usedBays.Clear(); emptyBays.Clear(); claimedBays.Clear(); waiting.Clear();
        foreach (var v in vehicles) {
            int last = v.Route.Length - 1;
            if (v.RoadRoute == null || v.TransitArrived || v.DockQueued) continue;
            if (v.Kinematics?.Turning == true && v.LocalCargo) {
                int bay = v.Route[(int)VehicleRoadRoute.Directed(v.RoutePosition, last, out _)];
                claimedBays.TryAdd(bay, v);
                continue;
            }
            if (Transferring(v)) {
                if (v.LocalCargo && Working(v)) usedBays.Add(v.Route[v.TransportState == VehicleTransportState.Unloading ? last : 0]);
                else if (v.LocalCargo && HoldsEmptyBay(v)) emptyBays.Add(v.Route[0]);
            }
            else if (last > 0) {
                double at = VehicleRoadRoute.Directed(v.RoutePosition, last, out int sign);
                int start = sign > 0 ? 0 : last;
                passages.Add(new() { Truck = v, Start = start, Sign = sign, Last = last, At = Math.Abs(at - start) });
            }
            for (int i = 1; i < last; i++)
                if (v.RoadRoute.IsCorner(i)) {
                    bendSides.Add((v.Route[i], v.Route[i - 1]));
                    bendSides.Add((v.Route[i], v.Route[i + 1]));
                }
            yield return 1;
        }
        foreach (var p in passages) {
            FindZone(p);
            // At the stop line of a junction right before the bay it is still outside.
            if (NeedsBay(p.Truck) && InsideBayLine(p.Last - p.At) && (p.First < 0 || p.At > p.Gate + .01)) usedBays.Add(p.Tile(p.Last));
            // Two rigs that stopped half out of each other's bays (older saves) must not wait for ever.
            if (LeavesBay(p.Truck) && p.At > .01 && InsideBayLine(p.At) && p.Truck.TrafficWait < 20) usedBays.Add(p.Tile(0));
            // Already past the entrance: it can only be let out.
            if (p.First >= 0 && p.At > p.Gate + (p.Gate == 0 ? 1e-5 : .01)) Claim(p);
            yield return 1;
        }
        passages.Sort(static (a, b) => (-a.Truck.TrafficWait, a.Gate - a.At, a.Truck.Id)
            .CompareTo((-b.Truck.TrafficWait, b.Gate - b.At, b.Truck.Id)));
        foreach (var p in passages) {
            if (p.First < 0) continue;
            Vehicle blocker = null;
            if (!p.Claimed && !p.Stopped && p.Gate - p.At <= ClaimAhead && CanPass(p, out blocker)) Claim(p);
            if (!p.Claimed) {
                waiting.Add(p.Truck, p.First - p.At);
                // A rig leaves its bay only when it can draw its trailer out as well.
                double gate = p.At <= .01 && LeavesBay(p.Truck) && InsideBayLine(p.Gate) ? 0 : p.Gate;
                Limit(p.Truck, gate - p.At, "Szabad útra vár", p.Tile(p.First), blocker);
            }
            else if (!p.Bay && p.Room < p.Last - BayLine) Limit(p.Truck, p.Room - p.At, "Szabad útra vár", p.Tile(p.Final));
            yield return passages.Count;
        }
        // A rig still standing in its bay makes room for the one working there or leaving the road.
        foreach (var p in passages)
            if (waiting.ContainsKey(p.Truck) && p.At <= .01 && LeavesBay(p.Truck) &&
                (claimedBays.TryGetValue(p.Tile(0), out var owner) | usedBays.Contains(p.Tile(0)))) {
                Limit(p.Truck, 0, "Rakodóra vár", p.Tile(0), owner);
                p.Truck.DockQueued = true;
            }
    }

    private void Claim(ZonePass p)
    {
        p.Claimed = true;
        if (p.Bay) claimedBays.TryAdd(p.Tile(p.Last), p.Truck);
        if (InsideBayLine(p.At) && LeavesBay(p.Truck)) claimedBays.TryAdd(p.Tile(0), p.Truck);
    }

    private void FindZone(ZonePass p)
    {
        p.Room = NeedsBay(p.Truck) ? p.Last - BayLine : double.PositiveInfinity;
        for (int k = Math.Max(1, (int)Math.Ceiling(p.At - BendClearance)); k <= p.Last; k++) {
            if (p.First < 0 && k > p.At + 9) return;
            int tile = p.Tile(k);
            // A bay immediately before an oncoming turn shares the space used by the turning cab.
            if (k == p.Last) {
                int step = tile - p.Tile(k - 1);
                if (!NeedsBay(p.Truck) || !(bendSides.Contains((tile + step, tile)) ||
                    bendSides.Contains((tile + 2 * step, tile + step)))) break;
            }
            bool bend = k == p.Last || bendSides.Contains((tile, p.Tile(k - 1))) || bendSides.Contains((tile, p.Tile(k + 1)));
            if (!bend && IsJunction?.Invoke(tile) != true && !Narrow(tile)) continue;
            double line = k - (bend ? BendClearance : Narrow(tile) ? StopLine : JunctionLine(p.Truck)), clear = k + (bend ? BendClearance : CrossingRear);
            // A rig stops up to 1e-5 short of its limit; held right where this zone ends, it has left the zone.
            if (clear <= p.At + 1e-4) continue;
            if (p.First < 0) { p.First = k; p.Gate = Math.Max(0, line); }
            else if (line >= p.Clear - 1e-6) { p.Room = line; break; }
            p.Final = k; p.Clear = clear;
        }
        if (p.First >= 0 && NeedsBay(p.Truck) && p.Room >= p.Last - BayLine - 1e-6 && p.Clear > p.Room + 1e-6) p.Bay = true;
    }

    private bool CanPass(ZonePass p, out Vehicle blocker)
    {
        blocker = null;
        if (p.At <= .01 && LeavesBay(p.Truck) && (usedBays.Contains(p.Tile(0)) || claimedBays.ContainsKey(p.Tile(0)))) return false;
        int bay = p.Tile(p.Last);
        if (p.Bay && (usedBays.Contains(bay) || p.Truck.CargoAmount == 0 && emptyBays.Contains(bay) || claimedBays.TryGetValue(bay, out blocker) ||
            ForwarderAt?.Invoke(bay) == true || NoSpace(p.Truck))) return false;
        int ahead = 0, moving = 0;
        double stopped = double.PositiveInfinity;
        foreach (var other in passages) {
            if (other == p) continue;
            blocker = other.Truck;
            if (other.Claimed && Conflict(p, other)) return false;
            double at = PositionOn(p, other);
            if (at > p.At + 1e-6 && at < p.Room) {
                if (!other.Claimed && at < p.First) return false;
                ahead++;
                if (other.Stopped || !other.Claimed && other.At <= .01) stopped = Math.Min(stopped, at); else moving++;
            } else if (other.Claimed && other.Tile(other.Final) == p.Tile(p.Final) && other.Tile(other.Final + 1) == p.Tile(p.Final + 1)) {
                ahead++; moving++;
            }
        }
        blocker = null;
        // Everyone ahead may have to queue between this zone and the next one.
        return p.Bay || p.Clear <= Math.Min(p.Room - Spacing * ahead, stopped - Spacing * (1 + moving)) + 1e-6;
    }

    /// <summary>Where the other truck stands along this truck's way ahead, or -1.</summary>
    private static double PositionOn(ZonePass p, ZonePass other)
    {
        int tile = Math.Min((int)other.At, other.Last - 1);
        for (int k = (int)p.At; k < p.Last && k <= p.Clear + 9; k++)
            if (p.Tile(k) == other.Tile(tile) && p.Tile(k + 1) == other.Tile(tile + 1)) return k + other.At - tile;
        return -1;
    }

    private bool Conflict(ZonePass a, ZonePass b)
    {
        // The turning rig's last protected tile can be the corner itself. Its nose is already
        // in the next tile, which may be the opposing driver's destination.
        if (TurnsIntoBay(a, b) || TurnsIntoBay(b, a)) return true;
        // Two adjacent, opposing bays share the inside of a turn. Reserve them before either
        // vehicle noses across the boundary and the two drivers can no longer back out.
        if (a.Bay && b.Bay && (a.Corner(a.Last - 1) || b.Corner(b.Last - 1)) &&
            2 * a.Tile(a.Last) - a.Tile(a.Last - 1) == b.Tile(b.Last) &&
            2 * b.Tile(b.Last) - b.Tile(b.Last - 1) == a.Tile(a.Last)) return true;
        for (int i = a.First; i <= a.Final; i++)
            for (int j = b.First; j <= b.Final; j++) {
                if (a.Tile(i) != b.Tile(j)) continue;
                int from = a.Tile(i - 1), to = a.Tile(i + 1), otherFrom = b.Tile(j - 1), otherTo = b.Tile(j + 1);
                if (from == otherFrom || to == otherTo) continue;
                bool facing = from == otherTo || to == otherFrom, bend = facing && (a.Corner(i) || b.Corner(j));
                if (facing && !bend && !Narrow(a.Tile(i))) continue;
                if (j + (bend ? BendClearance : CrossingRear) > b.At) return true;
            }
        return false;

        static bool TurnsIntoBay(ZonePass turn, ZonePass bay)
        {
            if (bay.Final != bay.Last) return false;
            for (int i = turn.First; i <= turn.Final; i++)
                if (turn.Corner(i) && turn.Tile(i + 1) == bay.Tile(bay.Last) && turn.Tile(i + 2) == bay.Tile(bay.Last - 1))
                    return true;
            return false;
        }
    }
}
