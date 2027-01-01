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
        internal int Beyond = -1;   // where the next zone begins, when the room ends there
        /// <summary>The zone reaches the bay, so the bay has to be free as well.</summary>
        internal bool Bay, Claimed, Yielding;
        internal int Tile(int k) => k < 0 || k > Last ? -1 : Truck.Route[Start + Sign * k];
        internal bool Holds(int tile) { for (int k = First; k >= 0 && k <= Final; k++) if (Tile(k) == tile) return true; return false; }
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
    /// <summary>Trucks that hold a zone, with the distance at which they have cleared it.</summary>
    private readonly Dictionary<Vehicle, double> claimedTo = new();

    private static bool Transferring(Vehicle v) => !v.Transit && (v.LocalCargo || v.CargoStopsEnabled) &&
        v.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning);
    private static bool LeavesBay(Vehicle v) => v.LocalCargo && !v.Transit || v.LeavesStand || v.FleetOwner?.Phase == TruckPhase.ToHome;
    private static bool NeedsBay(Vehicle v) => (v.LocalCargo || v.FleetOwner != null || v.HeadsForStand) && v.FleetOwner?.Phase != TruckPhase.ToHome;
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
        passages.Clear(); bendSides.Clear(); usedBays.Clear(); emptyBays.Clear(); claimedBays.Clear(); waiting.Clear(); claimedTo.Clear();
        foreach (var v in vehicles) {
            int last = v.Route.Length - 1;
            if (v.RoadRoute == null || v.TransitArrived || v.DockQueued) continue;
            if (v.Kinematics?.Turning == true && v.LocalCargo) {
                int bay = v.Route[(int)VehicleRoadRoute.Directed(v.RoutePosition, last, out _)];
                claimedBays.TryAdd(bay, v);
                continue;
            }
            if (Transferring(v)) {
                if (v.LocalCargo && Working(v)) {
                    // A route change can move a waiting truck inside the newly computed zone.
                    // It may clear the crossing but must not evict a rig mid-transfer.
                    int dock = v.Route[v.TransportState == VehicleTransportState.Unloading ? last : 0];
                    usedBays.Add(dock);
                    claimedBays.TryAdd(dock, v);
                }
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
            if (NeedsBay(p.Truck) && InsideBayLine(p.Last - p.At) && (p.First < 0 || p.At > p.Gate + .01)) {
                usedBays.Add(p.Tile(p.Last));
                // After clearing its last junction the leader has no more
                // zones to claim, but still physically owns the approach.
                if (p.First < 0 && p.At > .01) ClaimDestination(p);
            }
            // Two rigs that stopped half out of each other's bays (older saves) must not wait for ever.
            if (LeavesBay(p.Truck) && p.At > .01 && InsideBayLine(p.At) && p.Truck.TrafficWait < 20) usedBays.Add(p.Tile(0));
            // The bend reservation can start well before the physical stop line.
            // A truck still waiting there for a car must not own the crossing
            // indefinitely while the car needs another approach to drain first,
            // or waits for a truck that this very claim keeps out.
            if (p.First >= 0 && p.Truck.TrafficWait >= 5 && p.Truck.CurrentSpeed < .001 &&
                holds.TryGetValue(p.Truck, out var hold) && hold.Request.Wide && !hold.Request.Inside &&
                hold.Request.Path == p.Truck.Route && hold.Request.Tile == p.Tile(p.First) &&
                hold.Blocker.Driver is Forester car && holds.TryGetValue(car, out var queue) &&
                queue.Blocker.Driver != p.Truck && p.First - p.At >= TurnLine(p.Truck) - .01)
                p.Yielding = true;
            // Already past the entrance, or unable to stop at it: it can only be let out. One standing at the curb is not in yet:
            // its exit may stay full until the truck it would hold up has gone.
            if (p.First >= 0 && !p.Yielding && !HeldAtCurb(p) && !(p.At <= .01 && p.Truck.DepartureHeld) &&
                (p.At > p.Gate + (p.Gate == 0 ? 1e-5 : .01) || CannotStop(p))) Claim(p);
            yield return 1;
        }
        // A queue of empty trucks still parked at the mill must not reserve the
        // approach ahead of loads trying to reach it. After one minute
        // restore normal age order so a busy mill can discharge its empties.
        // CanPass still protects occupied bays and older waiting loads.
        // On a one-way lane rigs come one behind the other, and each emptied one would go before the one held there: that one gets its turn after a minute too.
        // Round away millimetres of axle projection noise on opposite approaches.
        (bool, bool, double, bool, double, int) Priority(ZonePass p) =>
            (p.At <= .01 && p.Truck.DepartureHeld && (p.Truck.TrafficWait < 60 || Terrain?.IsLaneTile(p.Tile(0)) != true), p.Bay && p.At <= .01 && p.Truck.TransportState == VehicleTransportState.Returning &&
                LeavesBay(p.Truck) && p.Truck.TrafficWait < 60,
                -p.Truck.TrafficWait, p.Truck.CargoAmount <= 0, Math.Round(p.Gate - p.At, 3), p.Truck.Id);
        passages.Sort((a, b) => Priority(a).CompareTo(Priority(b)));
        foreach (var p in passages) {
            if (p.First < 0) continue;
            Vehicle blocker = null;
            string reason = FreeWay;
            if (!p.Claimed && !p.Yielding && !p.Stopped && p.Gate - p.At <= ClaimAhead && CanPass(p, out blocker, out reason)) Claim(p);
            if (!p.Claimed) {
                waiting.Add(p.Truck, p.First - p.At);
                // A rig leaves its bay only when it can draw its trailer out as well.
                double gate = p.At <= .01 && LeavesBay(p.Truck) && InsideBayLine(p.Gate) ? 0 : p.Gate;
                Limit(p.Truck, gate - p.At, reason, p.Tile(p.First), reason == RoomWait ? null : blocker, blocker);
            }
            else if (!p.Bay) claimedTo[p.Truck] = p.Clear - p.At;
            if (p.Claimed && !p.Bay && p.Room < p.Last - BayLine) Limit(p.Truck, p.Room - p.At, FreeWay, p.Tile(p.Final), ahead: p.Beyond < 0 ? null : passages.Find(o => o != p && o.Claimed && o.Holds(p.Tile(p.Beyond)))?.Truck);
            yield return passages.Count;
        }
        // A rig still standing in its bay makes room for the one working there or leaving the road.
        foreach (var p in passages)
            if (p.At <= .01 && LeavesBay(p.Truck) && (InboundNextDoor(p) is {} owner ||
                waiting.ContainsKey(p.Truck) && (claimedBays.TryGetValue(p.Tile(0), out owner) | usedBays.Contains(p.Tile(0))))) {
                Limit(p.Truck, 0, "Rakodóra vár", p.Tile(0), owner);
                p.Truck.DockQueued = !SqueezesPast(p.Truck, owner);
            }
    }

    private void Claim(ZonePass p)
    {
        p.Claimed = true;
        if (p.Bay) ClaimDestination(p);
        // A rig pulling out still stands in the bay: one on its way there cannot take it over, or both wait for ever.
        if (InsideBayLine(p.At) && LeavesBay(p.Truck) && !claimedBays.TryAdd(p.Tile(0), p.Truck) &&
            p.At > .01 && !InsideBayLine(Inbound(claimedBays[p.Tile(0)], p.Tile(0)))) claimedBays[p.Tile(0)] = p.Truck;
    }

    /// <summary>Tiles a truck still has to drive to the bay it is heading for, 0 when it is not on its way there.</summary>
    private static double Inbound(Vehicle v, int bay)
    {
        int last = v.Route.Length - 1;
        double at = VehicleRoadRoute.Directed(v.RoutePosition, last, out int sign);
        return !Transferring(v) && v.Kinematics?.Turning != true && v.Route[sign > 0 ? last : 0] == bay ? sign > 0 ? last - at : at : 0;
    }

    private void ClaimDestination(ZonePass p)
    {
        int bay = p.Tile(p.Last);
        // A changing turn group can include two rigs already past the gate.
        // Resolve duplicate inbound claims in road order, not fleet order.
        if (!claimedBays.TryAdd(bay, p.Truck) && p.Last - p.At < Inbound(claimedBays[bay], bay)) claimedBays[bay] = p.Truck;
    }

    private void FindZone(ZonePass p)
    {
        p.Room = NeedsBay(p.Truck) ? p.Last - BayLine : double.PositiveInfinity;
        for (int k = Math.Max(1, (int)Math.Ceiling(p.At - ExitLine(p.Truck, true))); k <= p.Last; k++) {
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
            double line = k - (bend ? BendClearance : Narrow(tile) ? StopLine : JunctionLine(p.Truck)), clear = k + ExitLine(p.Truck, bend);
            // A rig stops up to 1e-5 short of its limit; held right where this zone ends, it has left the zone.
            if (clear <= p.At + 1e-4) continue;
            if (p.First < 0) { p.First = k; p.Gate = Math.Max(0, line); }
            else if (line >= p.Clear - 1e-6) { (p.Room, p.Beyond) = (line, k); break; }
            p.Final = k; p.Clear = clear;
        }
        // The reservation may span several junctions. Stop at the first
        // curb unless the group also protects a bay or an opposing turn.
        if (p.First > 0 && (p.First == p.Final || p.Clear <= p.Room) && p.Final < p.Last && p.First - p.Gate > StopLine &&
            IsJunction?.Invoke(p.Tile(p.First)) == true && p.Truck.RoadRoute.SingleLane is { } single &&
            !single[p.Start + p.Sign * (p.First - 1)] && !single[p.Start + p.Sign * p.First] && !OpposingTurn(p))
            p.Gate = Math.Max(0, p.First - JunctionLine(p.Truck));
        if (p.First >= 0 && NeedsBay(p.Truck) && p.Room >= p.Last - BayLine - 1e-6 && p.Clear > p.Room + 1e-6) p.Bay = true;
    }

    // The way it was given cannot be taken back once full braking no longer stops the rig at the line.
    private static bool CannotStop(ZonePass p)
    {
        double metres = p.Truck.MetresPerTile, speed = p.Truck.CurrentSpeed * metres;
        return speed * speed > 2 * p.Truck.Spec.Braking * ((p.Gate - p.At) * metres + .1);
    }

    private bool HeldAtCurb(ZonePass p) => p.Truck.CurrentSpeed < .001 && p.First == p.Final && p.First < p.Last &&
        p.First - p.At >= JunctionLine(p.Truck) - .01 && IsJunction?.Invoke(p.Tile(p.First)) == true && !OpposingTurn(p, intoItsLeg: true);

    private bool OpposingTurn(ZonePass p, bool intoItsLeg = false)
    {
        int i = p.First;
        foreach (var other in passages) {
            if (other == p) continue;
            for (int j = Math.Max(1, (int)other.At - 3); j < other.Last && j < other.At + LookAhead; j++) {
                if (other.Tile(j) != p.Tile(i) || !(p.Corner(i) || other.Corner(j))) continue;
                if (other.Tile(j + 1) == p.Tile(i - 1) || !intoItsLeg && other.Tile(j - 1) == p.Tile(i + 1)) return true;
            }
        }
        return false;
    }

    // A rig let into the bend for the next door cannot back out, so the one still at its own door lets it in first.
    private Vehicle InboundNextDoor(ZonePass p) => p.Truck.TransportState == VehicleTransportState.Returning
        ? NextDoorOwner(p.Truck, p.Tile(0), claimedBays, inboundOnly: true) : null;

    // Every load let in next door stands in the turning arc of the emptied rig until it is unloaded.
    // After a minute that rig goes first, or a busy mill would keep it at its door for good.
    private Vehicle OverdueNextDoor(Vehicle load, int bay)
    {
        if (load.FleetOwner is not { Destination: >= 0 } order || !ThroughBay(bay)) return null;
        foreach (var other in vehicles)
            if (other.DepartureHeld && other.TransportState == VehicleTransportState.Returning && other.TrafficWait >= Math.Max(60, load.TrafficWait) &&
                other.FleetOwner?.Destination == order.Destination && Terrain.AreNetworkNeighbours(bay, other.Route[^1])) return other;
        return null;
    }

    private const string FreeWay = "Szabad útra vár", BayWait = "Rakodóra vár";
    private Vehicle AtBay(int bay) => claimedBays.GetValueOrDefault(bay) ?? vehicles.Find(v => !v.TransitArrived && v.Route[(int)VehicleRoadRoute.Directed(v.RoutePosition, v.Route.Length - 1, out _)] == bay);

    // Nobody waits on the lane behind a lorry at an earlier stand: its tail would stay on the public road, where the ones leaving have to pass.
    // So that one goes in first which stops further on.
    private Vehicle OtherStandOwner(int bay)
    {
        if (Terrain?.LaneOf(bay) is not { Stands.Length: > 1 } lane) return null;
        int own = Array.IndexOf(lane.Tiles, bay);
        foreach (int stand in lane.Stands) {
            int tile = lane.Tiles[stand];
            if (stand == own || !usedBays.Contains(tile) && !claimedBays.ContainsKey(tile)) continue;
            var owner = AtBay(tile);
            if (stand < own || owner != null && Inbound(owner, tile) > stand - own) return owner;
        }
        return null;
    }

    private bool CanPass(ZonePass p, out Vehicle blocker, out string reason)
    {
        blocker = null; reason = BayWait;
        if (p.At <= .01 && LeavesBay(p.Truck) && (blocker = InboundNextDoor(p)) != null) return false;
        if (p.At <= .01 && LeavesBay(p.Truck) && (usedBays.Contains(p.Tile(0)) || claimedBays.ContainsKey(p.Tile(0)))) { blocker = AtBay(p.Tile(0)); return false; }
        int bay = p.Tile(p.Last);
        if (p.Bay && NoSpace(p.Truck)) { reason = "Tele rakodóra vár"; return false; }
        if (p.Bay && ForwarderAt?.Invoke(bay) == true) { reason = "Forwarder rakodik"; return false; }
        if (p.Bay && (usedBays.Contains(bay) || p.Truck.CargoAmount == 0 && emptyBays.Contains(bay) || claimedBays.ContainsKey(bay))) { blocker = AtBay(bay); return false; }
        if (p.Bay && OtherStandOwner(bay) is { } sharing) { blocker = sharing; return false; }
        if (p.Bay && p.Truck.TransportState == VehicleTransportState.Hauling &&
            (blocker = NextDoorOwner(p.Truck, bay, claimedBays) ?? OverdueNextDoor(p.Truck, bay)) != null) return false;
        // A remote empty rig still on its unloading apron must not book
        // the entire return corridor ahead of an older, unstarted load.
        // Once either truck is on the road, physical claims take precedence.
        if (p.Bay && p.At <= .01 && p.Truck.TransportState == VehicleTransportState.Returning && p.Last > BayLine) {
            foreach (var queued in vehicles) {
                if (queued.TransportState == VehicleTransportState.Loading && queued.Route[0] == bay &&
                    queued.RoutePosition == 0 && queued.LocalCargo && !queued.Broken && !queued.RouteBlocked && SourceStock?.Invoke(queued) > 0 &&
                    BayOrder(queued, 0).CompareTo(BayOrder(p.Truck, p.Last)) < 0) {
                    blocker = queued;
                    return false;
                }
            }
        }
        reason = FreeWay;
        int ahead = 0, moving = 0;
        double stopped = double.PositiveInfinity, nearest = double.PositiveInfinity;
        Vehicle inFront = null;
        foreach (var other in passages) {
            if (other == p) continue;
            blocker = other.Truck;
            if (other.Claimed && Conflict(p, other)) return false;
            // One parked at its bay is off the road until it claims its way out.
            if (!other.Claimed && other.At <= .01 && LeavesBay(other.Truck)) continue;
            double at = PositionOn(p, other);
            if (at > p.At + 1e-6 && at < p.Room) {
                // A following truck cannot reserve the leader's destination.
                if (p.Bay && other.At > .01 && other.Tile(other.Last) == bay && NeedsBay(other.Truck)) return false;
                if (!other.Claimed && at < p.First) return false;
                ahead++;
                if (at < nearest) (nearest, inFront) = (at, other.Truck);
                if (other.Stopped) stopped = Math.Min(stopped, at); else moving++;
            // One that booked the junction while this truck stood right in front of it can only follow: it takes no room ahead.
            } else if (other.Claimed && other.Tile(other.Final) == p.Tile(p.Final) && other.Tile(other.Final + 1) == p.Tile(p.Final + 1) && PositionOn(other, p) <= other.At) {
                ahead++; moving++; inFront ??= other.Truck;
            }
        }
        blocker = inFront;
        reason = RoomWait;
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
                if (j + ExitLine(b.Truck, bend) > b.At) return true;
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
