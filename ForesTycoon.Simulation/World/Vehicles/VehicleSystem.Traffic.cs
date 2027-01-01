using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

sealed partial class VehicleSystem
{
    // One snapshot for all drivers in a tick. Distances are signed, in route tiles,
    // positive before the crossing and negative once the reference axle has passed.
    private readonly record struct Approach(Vehicle Truck, int From, int To, double Distance, bool Corner, int FromStart, int BendDepth)
    {
        internal double StopAt(bool bend) => bend ? Math.Min(FromStart, BendDepth + BendClearance) : StopDistance(Truck, FromStart);
    }
    private readonly Dictionary<int, int> trafficIndex = new();
    private readonly List<List<Approach>> traffic = new();
    internal const double StopLine = 1.05, LookAhead = 9;
    // Route position tracks the rear axle. Stop the nose just outside the intersection
    // tile, with more room only where the turning cab needs to swing out.
    internal static double CarLine(double tileMetres) => .5 + (ServiceCar.BodyHalfLength + .75) / tileMetres;
    // Reference points are the car centre and the truck rear axle. Braking
    // distance is already accounted for by RouteMotion.Step.
    internal double CarSpacing(double metres, Vehicle lead, double speed)
    {
        double rear = lead == null ? ServiceCar.BodyHalfLength :
            lead.Kinematics == null || lead.RoadRoute == null ? ServiceCar.TruckLength * metres :
            (lead.TrafficExtents ??= Extents(lead)).Rear;
        double gap = Math.Max(Spec.StandstillGap / metres, Math.Min(ServiceCar.FollowingGap, speed * Spec.FollowingTime));
        return (ServiceCar.BodyHalfLength + rear) / metres + gap;
    }

    private static double TurnLine(Vehicle truck) => Math.Max(1.75, JunctionLine(truck));
    private static double JunctionLine(Vehicle truck)
    {
        var m = truck.BodyGeometry;
        double nose = (m.Cab.Max.X - m.Rear) * m.RoadScale;
        return Math.Max(StopLine, .5 + (nose + .75 * WorldScale.MetresToWorld) / truck.RoadRoute.TileLength);
    }

    private static double StopDistance(Vehicle truck, int fromStart) => Math.Min(fromStart, JunctionLine(truck));
    private const double RearClearance = 2 - StopLine;
    // Reserve the whole crossing and its exit until the rig has cleared the junction.
    private const double CrossingRear = 1.45 + .5;

    // The historic stop lines are lower bounds. A long load or a second
    // drawbar can leave the last body over the rails well beyond those lines.
    private static double Tail(Vehicle truck)
    {
        if (truck.RoadRoute == null) return RearClearance;
        var body = truck.BodyGeometry;
        var end = body.Articulated ? body.Trailer : body.Cab;
        if (truck.CargoAmount > 0) end = end.Union(body.Cargo);
        double length = (body.Rear - end.Min.X) * body.RoadScale;
        var joints = truck.Kinematics?.Profile.Trailers ?? truck.Spec.Geometry?.Trailers;
        if (body.Articulated && joints is { Length: > 0 }) {
            var fit = body.Scales(truck.Spec.ModelBinding ?? GameTuning.Default.Truck.ModelBinding, body.RoadScale);
            length = (body.Kingpin - end.Min.X) * body.RoadScale - fit.HitchBias;
            for (int i = 0; i < joints.Length; i++)
                length += ((i + 1 == joints.Length ? 0 : joints[i].Length) - joints[i].HitchX) * fit.Long;
        }
        return Math.Max(RearClearance, length / truck.RoadRoute.TileLength);
    }

    private static double ExitLine(Vehicle truck, bool bend = false) =>
        Math.Max(bend ? BendClearance : CrossingRear, Tail(truck) + .5);
    internal const double BendClearance = 2.7;
    internal Func<int, bool> IsJunction;
    /// <summary>Level crossings a train has closed: trucks stop at their stop line, those already past it drive on.</summary>
    internal Func<int, bool> CrossingClosed;

    /// <summary>Whether a truck is past a tile's stop line and has not cleared it yet.</summary>
    internal bool Occupies(int tile)
    {
        foreach (var truck in vehicles) {
            int last = truck.Route.Length - 1;
            if (last == 0 || truck.RoadRoute == null || truck.TransitArrived || truck.AtDepotGate || truck.DockQueued) continue;
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, last, out int sign);
            // At a loading bay the trailer can project one tile beyond the start of this leg.
            int start = sign > 0 ? 0 : last;
            if (truck.LocalCargo && Math.Abs(at - start) < ExitLine(truck) - 1 &&
                tile + truck.Route[start + sign] == 2 * truck.Route[start]) return true;
            for (int i = 0; i <= last; i++)
                if (truck.Route[i] == tile && (i - at) * sign is var d && d > -ExitLine(truck) &&
                    d < StopDistance(truck, sign > 0 ? i : last - i) - .01) return true;
        }
        return false;
    }

    // A gate can open straight onto a bend or junction. Whoever has entered it clears it first.
    private static bool Passing(Vehicle lead, int gate)
    {
        int last = lead.Route.Length - 1;
        if (last == 0 || lead.RoadRoute == null || lead.TransitArrived || lead.AtDepotGate || lead.DockQueued || Transferring(lead)) return false;
        double at = VehicleRoadRoute.Directed(lead.RoutePosition, last, out int sign);
        for (int i = 0; i <= last; i++)
            if (lead.Route[i] == gate && (i - at) * sign is var d && d > -ExitLine(lead) &&
                d < (lead.CurrentSpeed < .001 ? JunctionLine(lead) : BendClearance) - .01) return true;
        return false;
    }

    /// <summary>
    /// Whether another contract lorry is on its way to a stand. Only one at a time is: a queue before the lane would stand
    /// in the way of those that leave it.
    /// </summary>
    internal static bool HeadsFor(Vehicle lead, int stand, Vehicle after) => lead.HeadsForStand && lead.Transit && !lead.TransitArrived &&
        lead.Route[^1] == stand && (lead.RoutePosition > 0 || lead.Id < after.Id);

    private static bool BlocksDeparture(Vehicle truck, Vehicle lead)
    {
        if (truck == lead) return false;
        int gate = truck.Route[0];
        if (truck.Freight != null) return lead.Freight != null && lead.Route[0] == gate && lead.AtDepotGate && lead.Id < truck.Id || HeadsFor(lead, truck.Route[^1], truck);
        if (lead.FleetOwner?.Home != truck.FleetOwner.Home) return false;
        bool shortApproach = InsideBayLine(truck.Route.Length - 1);
        if (lead.FleetOwner?.Phase == TruckPhase.ToWork && lead.Route[0] == gate) {
            if (lead.AtDepotGate && lead.Id > truck.Id) return false;
            if (InsideBayLine(lead.RoutePosition)) return true;
            // Adjacent landings share the space needed to turn a loaded rig back towards the gate.
            int dock = shortApproach ? Array.IndexOf(lead.Route, truck.Route[^1]) : -1;
            return dock >= 0 && InsideBayLine(lead.Route.Length - 1 - dock);
        }
        if (!shortApproach || !lead.LocalCargo || lead.TransportState is not
            (VehicleTransportState.Loading or VehicleTransportState.Hauling)) return false;
        // On a one- or two-tile approach, a driver still at the gate is
        // inside BayLine by distance alone. Let the truck already on the apron
        // load and clear the bay before sending another one to the same spot.
        if (lead.Route[0] == truck.Route[^1] && !lead.Transit && lead.RoutePosition == 0 &&
            lead.TransportState == VehicleTransportState.Loading && lead.FleetOwner != null) return true;
        int exit = Array.IndexOf(lead.Route, gate, 0, Math.Min(lead.Route.Length, 1 + (int)(2 * BayLine)));
        return exit >= 0 && InsideBayLine(lead.RoutePosition - exit);
    }

    private IEnumerable<int> PlanTraffic(double dt)
    {
        SnapshotCarBodies();
        trafficIndex.Clear();
        cargoDocks.Clear();
        crossings.Clear();
        foreach (var truck in vehicles) truck.BeginTrafficStep();
        UntieKnots();
        foreach (var v in vehicles) {
            if (!v.AtDepotGate) continue;
            foreach (var lead in vehicles) {
                if (!BlocksDeparture(v, lead) && !Passing(lead, v.Route[0])) continue;
                v.DockQueued = true;
                Limit(v, 0, GateWait, v.Route[0], lead);
                break;
            }
            yield return 1;
        }
        foreach (int unit in ClaimZones()) yield return unit;
        foreach (var truck in vehicles) {
            int last = truck.Route.Length - 1;
            if (truck.LocalCargo && !truck.Transit) {
                cargoDocks.Add(truck.Route[0]);
                cargoDocks.Add(truck.Route[last]);
            }
            if (last == 0 || truck.RoadRoute == null || truck.TransitArrived || truck.DockQueued) continue;
            if (truck.LocalCargo && truck.Kinematics?.Turning == true) continue;
            if (!CanLeaveApron(truck)) {
                truck.DockQueued = true;
                continue;
            }
            if (!truck.Transit && truck.CargoStopsEnabled &&
                truck.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning)) {
                // A transfer can end mid-tick. Wait for arbitration before moving off the bay.
                truck.TrafficLimit = truck.RoutePosition;
                continue;
            }
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, last, out int sign);
            double behind = ExitLine(truck, true);
            int first = Math.Max(0, (int)Math.Ceiling(at - (sign > 0 ? behind : LookAhead)));
            int final = Math.Min(last, (int)Math.Floor(at + (sign > 0 ? LookAhead : behind)));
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

        foreach (int unit in KeepSideWhenMeeting()) yield return unit;
        foreach (int unit in MeetMachines()) yield return unit;
        foreach (int unit in ProtectPassingLane()) yield return unit;
        // Calculate headway first so a queue at the exit also blocks entry.
        foreach (var (tile, index) in trafficIndex) {
            var group = traffic[index];
            if (group.Count < 2) continue;
            foreach (var a in group) {
                foreach (var b in group) {
                    if (a.Truck == b.Truck || !SameLane(a, b) || !Ahead(b, a)) continue;
                    bool merge = a.From != b.From && b.Distance > 0;
                    bool fork = a.To != b.To;
                    if (!merge && (b.Distance > 0 || b.Distance < -(fork ? BendClearance : 1))) continue;
                    if (a.Truck.Leader?.Id == b.Truck.Id || !SameLevel(a, b)) continue;
                    if (a.Truck.Passing?.Obstacle == b.Truck.Id) continue;
                    // A driver still waiting on the apron is not a leader on the through lane.
                    if (LeavesBay(b.Truck) && b.Truck.RoutePosition % (b.Truck.Route.Length - 1) == 0 &&
                        (b.Truck.DepartureHeld || waiting.ContainsKey(b.Truck) && b.Truck.TrafficLimit <= b.Truck.RoutePosition) && !b.Truck.Broken && !b.Truck.RouteBlocked) continue;
                    // A rig waiting on the side road does not hold up the one let through before it.
                    if (!waiting.ContainsKey(a.Truck) && waiting.TryGetValue(b.Truck, out double zone) && b.Distance > zone - 1e-6) continue;
                    double gap = a.Distance - b.Distance;
                    // Approaching from a different branch: reserve the merge without following a side-road truck.
                    if (merge) {
                        Limit(a.Truck, Math.Max(a.Distance - a.StopAt(a.Corner || b.Corner), gap - Spacing), "Elsőbbséget ad", tile, b.Truck);
                        continue;
                    }
                    if (b.Truck.Broken && TryPassing(a.Truck, b.Truck, gap)) continue;
                    Follow(a.Truck, b.Truck, tile, gap, fork ? -b.Distance : 0);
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
        if (entries.Count > 0) foreach (int unit in ProtectSharedRoad()) yield return unit;
        foreach (int unit in ReserveRoadSpace()) yield return unit;
        // Nobody gives way to a driver who has to stop at the line anyway.
        if (IsJunction != null)
            foreach (var (tile, index) in trafficIndex) if (IsJunction(tile)) crossings.Add((tile, index));
        foreach (int unit in StopAtBlockedExits()) yield return unit;
        crossings.Clear();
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
                    // A driver still outside its reserved group cannot also
                    // block the winner at a later bend in that same group, nor
                    // from its curb when the winner leaves by another road.
                    if (!waiting.ContainsKey(a.Truck) && waiting.TryGetValue(b.Truck, out double gate) &&
                        (b.Distance > gate + .01 || a.To != b.From && b.Distance >= JunctionLine(b.Truck) - .01)) continue;
                    bool bend = SharesBend(a, b);
                    if (b.Distance < -ExitLine(b.Truck, bend)) continue;
                    if (a.Distance < a.StopAt(bend) - .01) continue;
                    bool first = bend ? Ahead(b with { Distance = b.Distance - b.BendDepth },
                        a with { Distance = a.Distance - a.BendDepth }) : CrossesFirst(b, a);
                    if (b.Distance < b.StopAt(bend) - .01 || !blocked && ExitFree(b) && first) {
                        Limit(a.Truck, a.Distance - a.StopAt(bend), bend ? "Kitér a kanyarban" : "Elsőbbséget ad", tile, b.Truck);
                        break;
                    }
                }
                yield return group.Count;
            }
            if (junction) crossings.Add((tile, index));
        }
        foreach (int unit in StopAtBlockedExits()) yield return unit;
        // A rig held on its apron still has the incoming pose until the outgoing leg begins.
        foreach (var v in vehicles)
            if (v.LocalCargo && v.Route.Length > 1 && v.RoutePosition % (v.Route.Length - 1) == 0 &&
                !Transferring(v) && !v.Broken && !v.RouteBlocked && v.TrafficLimit <= v.RoutePosition && v.TrafficReason != null)
                v.DockQueued = true;
        foreach (int unit in CheckClearance(dt)) yield return unit;
    }

    private readonly List<(int Tile, int Index)> crossings = new();

    // A later bend can stop a rig before it clears an earlier junction, whatever order the tiles come in.
    private IEnumerable<int> StopAtBlockedExits()
    {
        for (bool changed = true; changed;) {
            changed = false;
            foreach (var (tile, index) in crossings)
                foreach (var a in traffic[index]) {
                    double before = a.Truck.TrafficLimit;
                    if (a.From >= 0 && a.To >= 0 && a.Distance >= a.StopAt(false) - .01 && !ExitFree(a))
                    {
                        double stop = a.Distance - BlockedLine(a, traffic[index], tile);
                        // Keeping clear of a turn here must not bring it to a stand in the junction it has claimed before this one.
                        if (claimedTo.TryGetValue(a.Truck, out double clear) && a.Distance - a.StopAt(false) >= clear - 1e-6) stop = Math.Max(stop, clear);
                        Limit(a.Truck, stop, ExitWait, tile, ahead: Find(a.Truck.Ahead));
                    }
                    changed |= a.Truck.TrafficLimit < before;
                    yield return 1;
                }
        }
    }

    // Whoever waits for its exit leaves the junction to the others, so it has to stay clear of their way through.
    private double BlockedLine(Approach a, List<Approach> group, int tile)
    {
        foreach (var b in group)
            if (a.Truck != b.Truck && b.From >= 0 && b.To >= 0 && !SameLane(a, b) && SharesBend(a, b) &&
                b.Distance >= -ExitLine(b.Truck, true) && a.Distance >= a.StopAt(true) - .01) return a.StopAt(true);
        // Beyond the turn line the cab has swung out of its lane, into the way of a car that is let through.
        return a.Corner && a.Distance >= TurnLine(a.Truck) - .01 && CarComing(tile) ? TurnLine(a.Truck) : a.StopAt(false);
    }

    // Oncoming rigs share the centre arc until they reach the straight verge.
    private static bool SharesBend(Approach a, Approach b) => (a.Corner || b.Corner) && (a.From == b.To || a.To == b.From);

    private static bool SameLevel(Approach a, Approach b)
    {
        static float Height(Approach p)
        {
            var route = p.Truck.RoadRoute;
            double at = VehicleRoadRoute.Directed(p.Truck.RoutePosition, route.Last, out int sign);
            return route.Sample(at + sign * p.Distance).Z;
        }
        return Math.Abs(Height(a) - Height(b)) < WorldScale.MetresToWorld * 4;
    }

    private const string FollowingReason = "Követési távolság";
    private static void Follow(Vehicle truck, Vehicle lead, int tile, double distance, double beyondFork)
    {
        double metres = truck.MetresPerTile;
        double standstill = truck.Spec.StandstillGap;
        double gap = (distance - Spacing) * metres + standstill;
        double rear = RearClearance;
        if (truck.Kinematics != null && lead.Kinematics != null) {
            var a = truck.TrafficExtents ??= Extents(truck);
            var b = lead.TrafficExtents ??= Extents(lead);
            rear = b.Rear / metres;
            gap = distance * metres - a.Front - b.Rear;
        }
        if (beyondFork > rear) return;
        gap = Math.Max(0, gap);
        if (truck.Leader is { } current && (current.Gap < gap || current.Gap == gap && current.Id < lead.Id)) return;
        double speed = lead.Broken || lead.RouteBlocked ? 0 : lead.CurrentSpeed * lead.MetresPerTile;
        truck.Leader = new(lead.Id, gap, speed, VehicleDynamics.DesiredGap(truck.Spec, truck.CurrentSpeed * metres, speed));
        Limit(truck, (gap - standstill) / metres, FollowingReason, tile, lead);
    }

    // Project every body on the route tangent at its own centre, including the inside of a bend.
    private static (double Front, double Rear) Extents(Vehicle truck)
    {
        Span<RigBox> boxes = stackalloc RigBox[MaxRigBoxes];
        int count = truck.RoadBoxes(boxes);
        var road = truck.RoadRoute;
        double at = VehicleRoadRoute.Directed(truck.RoutePosition, road.Last, out int sign);
        var origin = road.Sample(at);
        var tangent = (road.Sample(at + sign * .05) - road.Sample(at - sign * .05)).Xy.Normalized();
        double front = 0, rear = 0;
        foreach (ref readonly var box in boxes[..count]) {
            double along = Vector2.Dot((box.Centre - origin).Xy, tangent) / road.TileLength;
            double d = at + sign * along;
            var axis = (road.Sample(d + sign * .05) - road.Sample(d - sign * .05)).Xy.Normalized();
            double centre = along * road.TileLength + Vector2.Dot((box.Centre - road.Sample(d)).Xy, axis);
            double radius = Math.Abs(Vector2.Dot(axis, box.Forward.Xy)) * box.Half.X +
                Math.Abs(Vector2.Dot(axis, box.Left.Xy)) * box.Half.Y + Math.Abs(Vector2.Dot(axis, box.Up.Xy)) * box.Half.Z;
            front = Math.Max(front, centre + radius);
            rear = Math.Max(rear, radius - centre);
        }
        // A rigid replacement mesh can be shorter than the simulated
        // running gear. Keep following traffic behind the last wheel too.
        var rig = truck.Kinematics;
        if (!truck.BodyGeometry.Articulated && rig.Units.Count > 1) {
            var tail = rig.Units[^1];
            double offset = (rig.Units[0].Axle - tail.Axle).Length;
            foreach (var axle in rig.Profile.Axles)
                if (axle.Unit == rig.Units.Count - 1)
                    rear = Math.Max(rear, (offset - axle.X + axle.Radius) * WorldScale.MetresToWorld);
        }
        return (front / WorldScale.MetresToWorld, rear / WorldScale.MetresToWorld);
    }

    private static bool SameLane(Approach a, Approach b) =>
        a.From >= 0 && a.From == b.From || a.To >= 0 && a.To == b.To;
    private static bool Ahead(Approach b, Approach a) =>
        b.Distance < a.Distance || b.Distance == a.Distance && b.Truck.Id < a.Truck.Id;
    // Estimate arrival under full traction and clearance at the present
    // speed. Neither prediction grants entry or releases a physical claim.
    internal static (double Enter, double Leave) CrossingWindow(Vehicle truck, double toLine, double toExit)
    {
        double speed = truck.Broken || truck.RouteBlocked ? 0 : truck.CurrentSpeed * truck.MetresPerTile;
        double distance = Math.Max(0, toLine) * truck.MetresPerTile;
        double acceleration = truck.Spec.MaxTractiveForce / truck.Mass;
        double enter = distance == 0 ? 0 : 2 * distance / (speed + Math.Sqrt(speed * speed + 2 * acceleration * distance));
        return (enter, speed > 0 && truck.TrafficLimit >= truck.RoutePosition + toExit
            ? Math.Max(0, toExit) * truck.MetresPerTile / speed : double.PositiveInfinity);
    }

    private static bool CrossesFirst(Approach b, Approach a)
    {
        if (b.Distance < b.StopAt(false) || a.Distance < a.StopAt(false)) return Ahead(b, a);
        var left = CrossingWindow(b.Truck, b.Distance - b.StopAt(false), b.Distance + ExitLine(b.Truck));
        var right = CrossingWindow(a.Truck, a.Distance - a.StopAt(false), a.Distance + ExitLine(a.Truck));
        if (left.Leave < right.Enter) return true;
        if (right.Leave < left.Enter) return false;
        return Ahead(b, a);
    }

    private static bool ExitFree(Approach a) => !a.Truck.Broken && !a.Truck.RouteBlocked &&
        a.Truck.TrafficLimit >= a.Truck.RoutePosition + a.Distance + ExitLine(a.Truck) - 1e-6;   // as FindZone rounds
    /// <param name="blocker">The truck in the way; one that stands there long enough is driven round.</param>
    /// <param name="ahead">The truck it waits for in line, when that one is not in the way itself.</param>
    private static void Limit(Vehicle truck, double gap, string reason, int tile, Vehicle blocker = null, Vehicle ahead = null)
    {
        if (!InLine(reason) && SqueezesPast(truck, blocker)) return;
        if (truck.SqueezePast.Contains(Everyone) && Squeezes(truck.RoutePosition, truck.SqueezeUntil) && IsCourtesy(reason)) return;
        double stop = truck.RoutePosition + Math.Max(0, gap);
        if (stop > truck.TrafficLimit) return;
        // Follow already chose the nearer leader (or the lower ID). Two gaps can give the same hard stop.
        if (stop == truck.TrafficLimit && truck.TrafficReason != null &&
            !(reason == FollowingReason && truck.TrafficReason == FollowingReason)) return;
        // A full exit is only what the real hold further on looks like from the junction.
        if (reason != ExitWait || truck.TrafficReason == null) truck.StandsInLine = InLine(reason);
        truck.TrafficLimit = stop;
        truck.TrafficReason = reason;
        truck.TrafficTile = tile;
        truck.BlockingVehicle = blocker?.Id ?? -1;
        truck.Ahead = (ahead ?? blocker)?.Id ?? -1;
    }
}
