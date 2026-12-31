using System;
using System.Collections.Generic;
using ForesTycoon.Engine;

namespace ForesTycoon;

internal sealed record HaulRouteEstimate(int Segments, double Score, double? Seconds);
internal readonly record struct LoadedHaulActual(double Seconds, double Litres, bool Arrived);
internal sealed record ForwarderRouteDecision(int From, int Via, int To, float Cargo, HaulRouteEstimate Selected,
    HaulRouteEstimate Shorter);

partial class ForestryLogistics
{
    // At a pile just beyond the rails the trailer belongs beside the pile, the cab one tile ahead.
    private bool CabClearsCrossing(int dock, int cab)
    {
        int crossing = 2 * dock - cab;
        return terrain.IsRail(crossing) && terrain.AreNetworkNeighbours(crossing, dock) &&
            terrain.AreNetworkNeighbours(dock, cab) && !terrain.IsRail(dock) && !terrain.IsRail(cab);
    }

    private bool IsSourceDock(Vehicle truck, int source)
    {
        int cab = truck.Route[0];
        if (terrain.IsNetworkDock(cab, [source])) return true;
        if (truck.Route.Length < 2) return false;
        int dock = 2 * cab - truck.Route[1];
        return CabClearsCrossing(dock, cab) && terrain.IsNetworkDock(dock, [source]);
    }

    private bool AtDock(Vehicle vehicle, ReadOnlySpan<int> footprint, bool loading = false)
    {
        vehicle.GetSegment(vehicle.RoutePosition, out int from, out int to, out float amount);
        int tile = amount < 1e-6f ? from : amount > 1 - 1e-6f ? to : -1;
        if (tile < 0) return false;
        return loading && tile == vehicle.Route[0] ? IsSourceDock(vehicle, footprint[0]) : terrain.IsNetworkDock(tile, footprint);
    }

    private bool CanMachineTraverse(ForestMachine machine, int from, int to)
    {
        if (!terrain.IsValidTileId(from) || !terrain.IsValidTileId(to)) return false;
        Span<int> neighbours = stackalloc int[4];
        int count = terrain.GetTileNeighbours(from, neighbours);
        if (!neighbours[..count].Contains(to) || !CanDriveBetween(from, to)) return false;
        if (machine.Kind == ForestMachineKind.Forwarder)
            return (terrain.IsNetworkTile(from) || IsDepotTile(from) || StackAt(from) != null)
                && (terrain.IsNetworkTile(to) || IsDepotTile(to));
        return Passable(machine.Site, from) && Passable(machine.Site, to);
    }

    private IEnumerable<int> MachineContinuationWork(ForestMachine machine, int from, WorkResult<int[]> result)
    {
        result.Value = null;
        if (machine.Kind == ForestMachineKind.Forwarder && machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading) {
            int target = machine.Goal == ForestMachineState.Loading ? machine.Source?.Tile ?? -1 : machine.Destination;
            foreach (int unit in ForwarderPathWork(machine, from, target, result)) yield return unit;
        } else {
            int target = machine.Goal == ForestMachineState.Unloading && machine.Target != null ? machine.Target.Tile : machine.Path[^1];
            foreach (int unit in FindPathWork(machine.Site, from, t => t == target, result,
                networkOnly: machine.Kind == ForestMachineKind.Forwarder, agent: machine)) yield return unit;
        }
    }

    private IEnumerable<int> ForwarderOrderPathWork(ForestMachine machine, int source, int destination, WorkResult<int[]> result)
    {
        var approach = new WorkResult<int[]>();
        foreach (int unit in ForwarderPathWork(machine, OrderOrigin(machine), source, approach)) yield return unit;
        if (approach.Value == null) { result.Value = null; yield break; }
        foreach (int unit in ForwarderPathWork(machine, approach.Value[^1], destination, result)) yield return unit;
    }

    private IEnumerable<int> DescribeLoadedRoute(ForestMachine machine, int[] path)
    {
        int from = path[0], rows = terrain.Settings.TileRows;
        var docks = DestinationDocks(machine.Destination);
        // A Manhattan-length winner cannot have a shorter permitted competitor.
        bool shorterPossible = docks.Exists(d => Math.Abs(from / rows - d / rows) + Math.Abs(from % rows - d % rows) < path.Length - 1);
        var shortest = new WorkResult<int[]>();
        if (shorterPossible)
            foreach (int unit in FindPathWork(null, from, t => terrain.IsNetworkTile(t) && docks.Contains(t),
                shortest, networkOnly: true, agent: machine, maxSegments: path.Length - 2)) yield return unit;
        int via = path.Length > 1 ? path[1] : from;
        var selected = new WorkResult<HaulRouteEstimate>();
        var other = new WorkResult<HaulRouteEstimate>();
        const double dt = FixedStepClock.DefaultStepSeconds;
        double pace = machine.Rule("machine.pace", dt);
        double speed = machine.Rule("machine.speed", pace) * pace / dt * Tuning[Tune.VehicleTimeScale];
        foreach (int unit in Estimate(path, selected)) yield return unit;
        if (shortest.Value is { } alternate && alternate.Length < path.Length) {
            int branch = 1;
            while (branch < alternate.Length && path[branch] == alternate[branch]) { branch++; yield return 1; }
            via = path[branch];
            foreach (int unit in Estimate(alternate, other)) yield return unit;
        }
        machine.LastHaulActual = new(0, 0, path.Length == 1);
        machine.LastLoadedRoute = new(from, via, path[^1], machine.Cargo, selected.Value, other.Value);

        IEnumerable<int> Estimate(int[] tiles, WorkResult<HaulRouteEstimate> result)
        {
            double score = 0, duration = 0;
            for (int i = 1; i < tiles.Length; i++) {
                int a = tiles[i - 1], b = tiles[i];
                score += RouteCost("forwarder", machine.Id, machine.Cargo, machine.Capacity, a, b, 1);
                float grade = SegmentGrade(DrivingCentre(a), DrivingCentre(b));
                duration += TravelTimeFactor(b, grade, machine.CargoFill, terrain.GetSkidTrailWear(b));
                yield return 1;
            }
            result.Value = new(tiles.Length - 1, score, speed > 0 ? duration / speed : null);
        }
    }

    private int[] DestinationFootprint(int destination)
    {
        if (!terrain.IsValidTileId(destination)) return [];
        if (MillAt(destination) is { } mill) return mill.Footprint;
        foreach (var depot in Depots)
            if (Array.IndexOf(depot.Footprint, destination) >= 0) return depot.Footprint;
        return [destination];
    }

    internal List<int> DestinationDocks(int destination) => terrain.FindNetworkDocks(DestinationFootprint(destination), timber: true);

    private IEnumerable<int> BestTruckPathWork(FleetTruck truck, int from, IEnumerable<int> ends, WorkResult<(int[] Path, float Cost)> result)
    {
        result.Value = (Array.Empty<int>(), float.PositiveInfinity);
        foreach (int end in ends) {
            var candidate = new WorkResult<(int[] Path, float Cost)>();
            foreach (int unit in TruckPathWork(truck, from, end, candidate)) yield return unit;
            if (candidate.Value.Path.Length > 0 && candidate.Value.Cost < result.Value.Cost) result.Value = candidate.Value;
            yield return 1;
        }
    }

    private readonly record struct TruckJourney(int[] Route, int[] Approach, float Cost, float Load = 0);

    // Express one competing service in equivalent road tiles, scaled by the
    // local edge cost. A route intent affects the estimate but never locks a bay.
    private float AccessCost(FleetTruck truck, int tile, float edge)
    {
        int ahead = 0;
        foreach (var t in Trucks) {
            if (t == truck || t.Vehicle is not {} v || t.Phase == TruckPhase.ToHome) continue;
            if (v.Route[^1] == tile || !v.Transit && v.Route[0] == tile) ahead++;
        }
        if (ForwarderAt(tile)) ahead++;
        return edge * ahead * (float)VehicleSystem.BendClearance * 2;
    }

    // Inspect only stationary road traffic once per search, outside the pathfinder's edge loop.
    private HashSet<int> DelayedRoadTiles(FleetTruck truck)
    {
        HashSet<int> delayed = null;
        foreach (var other in Trucks) {
            if (other == truck || other.Vehicle is not {} v || v.TransitArrived ||
                !v.Broken && !v.RouteBlocked && v.TrafficWait < 5 ||
                !v.Transit && v.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning)) continue;
            v.GetSegment(v.RoutePosition, out int a, out int b, out float fraction);
            (delayed ??= new()).Add(fraction < .5f ? a : b);
        }
        return delayed;
    }

    // Lost seconds count as so many more nominal segments, whatever unit the authored cost has.
    private float ApproachCost(float cost, HashSet<int> delayed, int from, int tile) =>
        cost * (1 + (delayed?.Contains(tile) == true ? 2 * (float)VehicleSystem.BendClearance : 0)
            + (float)((Vehicles?.RoadDelaySeconds(from, tile) ?? 0) * VehicleSystem.NominalPace));

    private bool CargoRouting => Behaviors is WorldBehaviorPolicy p ? p.TruckCargoRouting : Behaviors != null;
    private bool CheckAccess => Behaviors is WorldBehaviorPolicy p ? p.TruckAccessRules : Behaviors != null;

    private float LoadLimit(FleetTruck truck, int source, int destination, float carried)
    {
        float capacity = truck?.Vehicle?.CargoCapacity ?? Vehicle.StandardCapacity;
        float stock = (StackAt(source)?.Available(DestinationGrade(destination)) ?? 0) + carried;
        float space = IncomingSpace(truck, StackAt(destination));
        // An empty landing still needs a route for future deliveries.
        return Math.Min(capacity, Math.Min(stock > 0 ? stock : capacity, space));
    }

    private IEnumerable<int> TruckJourneyWork(FleetTruck truck, int source, int destination, WorkResult<TruckJourney> result, int fixedSource = -1, float carried = 0)
    {
        result.Value = new(null, null, float.PositiveInfinity);
        var starts = DestinationDocks(source); var ends = DestinationDocks(destination);
        var homes = truck?.Home != null && truck.Phase == TruckPhase.Parked && fixedSource < 0
            ? truck.Home.TruckDocks(terrain) : null;
        var delayed = DelayedRoadTiles(truck);
        float limit = LoadLimit(truck, source, destination, carried);
        if (limit < carried || limit <= 0) yield break;
        foreach (int dock in starts) {
            int start = dock;
            if (fixedSource >= 0 && start != fixedSource) {
                if (!CabClearsCrossing(dock, fixedSource)) continue;
                start = fixedSource;
            }
            int[] approach = new[] { start }; float approachCost = 0;
            if (homes != null) {
                approach = null; approachCost = float.PositiveInfinity;
                bool clearGate = false;
                foreach (int home in homes) {
                    var candidate = new WorkResult<(int[] Path, float Cost)>();
                    foreach (int unit in TruckPathWork(truck, home, start, candidate, delayed: delayed)) yield return unit;
                    if (candidate.Value.Path.Length == 0) continue;
                    // Reserve junctions and level crossings for through traffic when another exit can reach the landing.
                    bool clear = Vehicles?.IsJunction?.Invoke(home) != true;
                    if ((clear && !clearGate) || clear == clearGate && candidate.Value.Cost < approachCost) {
                        approach = candidate.Value.Path; approachCost = candidate.Value.Cost;
                        clearGate = clear;
                    }
                }
                if (approach == null) continue;
            }
            foreach (int end in ends) {
                var path = new WorkResult<(int[] Path, float Cost)>();
                if (CheckAccess) {
                    foreach (int unit in TruckPathWork(truck, end, start, path)) yield return unit;
                    if (path.Value.Path.Length == 0) continue;
                }
                // An authored permission may accept disjoint bands. Always try the exact remainder first.
                for (float load = limit; load > 0 && load >= carried && load >= result.Value.Load;) {
                    foreach (int unit in TruckPathWork(truck, start, end, path, load, delayed)) yield return unit;
                    if (path.Value.Path.Length > 0) {
                        float cost = approachCost + path.Value.Cost;
                        float edge = path.Value.Cost / Math.Max(1, path.Value.Path.Length - 1);
                        // Driving through another bay still joins its queue.
                        if (starts.Count > 1 && fixedSource < 0) {
                            cost += AccessCost(truck, start, edge);
                            foreach (int tile in approach)
                                if (tile != start && starts.Contains(tile)) cost += AccessCost(truck, tile, edge);
                        }
                        if (ends.Count > 1)
                            foreach (int tile in path.Value.Path)
                                if (ends.Contains(tile)) cost += AccessCost(truck, tile, edge);
                        if (load > result.Value.Load || cost < result.Value.Cost)
                            result.Value = new(path.Value.Path, approach, cost, load);
                        break;
                    }
                    if (!CargoRouting || load == carried) break;
                    load = Math.Max(carried, (MathF.Ceiling(load * 10) - 1) / 10);
                    yield return 1;
                }
            }
        }
    }

    private bool RoutePermitted(FleetTruck truck, float load, bool back = false)
    {
        var v = truck.Vehicle;
        int last = v.Route.Length - 1;
        double at = last == 0 ? 0 : VehicleRoadRoute.Directed(v.RoutePosition, last, out _);
        int step = back ? -1 : 1;
        for (int i = back ? (int)Math.Ceiling(at) : (int)at; i != (back ? 0 : last); i += step)
            if (terrain.AgainstLane(v.Route[i], v.Route[i + step]) || CheckAccess && !float.IsFinite(RouteCost("truck", truck.Id, load, v.CargoCapacity, v.Route[i], v.Route[i + step], 1))) return false;
        return true;
    }

    private IEnumerable<int> PlanLoadWork(FleetTruck truck)
    {
        var v = truck.Vehicle;
        var plan = new WorkResult<TruckJourney>();
        foreach (int unit in TruckJourneyWork(truck, truck.Source.Tile, truck.Destination, plan, v.Route[0], v.CargoAmount)) yield return unit;
        truck.PlannedLoad = plan.Value.Load;
        v.RouteBlocked = plan.Value.Route == null;
        if (v.RouteBlocked) { v.Hold(); yield break; }
        if (!v.Route.AsSpan().SequenceEqual(plan.Value.Route))
            foreach (int unit in Vehicles.ReplaceRouteWork(v, plan.Value.Route, 0)) yield return unit;
    }

    private readonly Dictionary<int, (ulong Version, int[] Route, bool Connected, IBehaviorPolicy Policy)> truckNavigation = new();

    private IEnumerable<int> RefreshTruckNavigationWork(FleetTruck truck)
    {
        var vehicle = truck.Vehicle;
        bool networkChanged = truckNavigation.TryGetValue(truck.Id, out var cached) && cached.Version != terrain.NavigationVersion;
        bool policyChanged = cached.Route != null && cached.Policy != Behaviors;
        if (networkChanged || policyChanged || cached.Route != vehicle.Route) {
            bool connected = true;
            for (int i = 0; i < vehicle.Route.Length; i++) {
                if (!terrain.IsNetworkTile(vehicle.Route[i]) || i > 0 && !terrain.AreNetworkNeighbours(vehicle.Route[i - 1], vehicle.Route[i])) connected = false;
                yield return 1;
            }
            cached = (terrain.NavigationVersion, vehicle.Route, connected, Behaviors); truckNavigation[truck.Id] = cached;
        }
        bool sourceEndpoint = vehicle.Transit || IsSourceDock(vehicle, truck.Source.Tile);
        bool destinationEndpoint = vehicle.Transit || terrain.IsNetworkDock(vehicle.Route[^1], DestinationFootprint(truck.Destination));
        // A loaded truck can finish delivery even when its source is no longer connected behind it.
        bool endpoints = vehicle.Transit || vehicle.TransportState switch {
            VehicleTransportState.Hauling or VehicleTransportState.Unloading => destinationEndpoint,
            VehicleTransportState.Returning => sourceEndpoint,
            _ => sourceEndpoint && destinationEndpoint
        };
        if (!vehicle.Transit && vehicle.TransportState is VehicleTransportState.Loading or VehicleTransportState.Waiting && sourceEndpoint) {
            if (vehicle.CargoAmount == 0 && AvailableFor(truck) <= 0) {
                truck.PlannedLoad = 0;
                yield break;
            }
            if (networkChanged || policyChanged || !cached.Connected || !destinationEndpoint || vehicle.RouteBlocked
                || !RoutePermitted(truck, truck.PlannedLoad)
                || CargoRouting && (truck.PlannedLoad == 0 ||
                    truck.PlannedLoad > LoadLimit(truck, truck.Source.Tile, truck.Destination, vehicle.CargoAmount) + .0001f))
                foreach (int unit in PlanLoadWork(truck)) yield return unit;
            yield break;
        }
        if (cached.Connected && endpoints && (vehicle.TransportState == VehicleTransportState.Unloading
            || RoutePermitted(truck, vehicle.CargoAmount, vehicle.TransportState == VehicleTransportState.Returning))) {
            vehicle.RouteBlocked = false;
            if (vehicle.Passing == null && vehicle.Kinematics?.Turning != true && !vehicle.TransitArrived && vehicle.TransportState != VehicleTransportState.Unloading &&
                vehicle.TrafficWait >= 5 && vehicle.DetourCooldown <= 0) {
                int delayedTile = -1;
                if (Vehicles.Find(vehicle.BlockingVehicle) is {} blocked && !blocked.DockQueued && (blocked.Broken || blocked.RouteBlocked || blocked.TrafficWait >= 5)) {
                    blocked.GetSegment(blocked.RoutePosition, out int a, out int b, out float fraction);
                    delayedTile = fraction < .5f ? a : b;
                }
                if (networkChanged || delayedTile >= 0) {
                    vehicle.DetourCooldown = 10;
                    foreach (int unit in RerouteTruckWork(truck, delayedTile)) yield return unit;
                }
            }
            // Before leaving the bay any way out is still open, so the learned delays may choose another one.
            if (!vehicle.Transit && vehicle.DetourCooldown <= 0 && vehicle.Route.Length > 1 &&
                vehicle.RoutePosition % (vehicle.Route.Length - 1) == 0 &&
                vehicle.Kinematics?.Turning != true && vehicle.TransportState is VehicleTransportState.Hauling or VehicleTransportState.Returning) {
                vehicle.DetourCooldown = 10;
                foreach (int unit in RerouteTruckWork(truck)) yield return unit;
            }
            yield break;
        }
        vehicle.RouteBlocked = true; vehicle.Hold();
        foreach (int unit in RerouteTruckWork(truck)) yield return unit;
    }

    private IEnumerable<int> RerouteTruckWork(FleetTruck truck, int delayedTile = -1)
    {
        var vehicle = truck.Vehicle;
        vehicle.GetSegment(vehicle.RoutePosition, out int from, out int to, out float fraction);
        if (fraction >= 1 - 1e-6f) { from = to; fraction = 0; }
        bool between = fraction > 1e-6f;
        if (!terrain.IsNetworkTile(from) || between && !terrain.AreNetworkNeighbours(from, to)) yield break;
        if (between && !float.IsFinite(RouteCost("truck", truck.Id, vehicle.CargoAmount, vehicle.CargoCapacity, from, to, 1))) yield break;
        bool outbound = vehicle.TransportState is VehicleTransportState.Hauling or VehicleTransportState.Unloading
            || !vehicle.Transit && vehicle.TransportState is VehicleTransportState.Loading or VehicleTransportState.Waiting
                && AtDock(vehicle, [truck.Source.Tile], loading: true);
        var targets = vehicle.Transit && truck.Phase == TruckPhase.ToHome ? truck.Home.TruckDocks(terrain)
            : !vehicle.Transit && outbound ? DestinationDocks(truck.Destination) : terrain.FindNetworkDocks([truck.Source.Tile]);
        var ahead = new WorkResult<(int[] Path, float Cost)>();
        int next = between ? to : from;
        // A road closure and a traffic detour must both preserve the committed direction.
        int last = vehicle.Route.Length - 1;
        double at = VehicleRoadRoute.Directed(vehicle.RoutePosition, last, out int sign);
        int index = sign > 0 ? (int)Math.Ceiling(at) : (int)Math.Floor(at);
        if (vehicle.Route[index] != next) yield break;
        var delayed = DelayedRoadTiles(truck);
        float delay = (float)(1 + vehicle.TrafficWait * vehicle.SpeedTilesPerSecond);
        float Score(int a, int b, float unused) {
            if (a == next && (between ? b == from : index != (sign > 0 ? 0 : last) && b == vehicle.Route[index - sign]))
                return float.PositiveInfinity;
            float cost = RouteCost("truck", truck.Id, vehicle.CargoAmount, vehicle.CargoCapacity, a, b, unused);
            if (!float.IsFinite(cost)) return cost;
            return (b == delayedTile ? cost * delay : ApproachCost(cost, delayed, a, b))
                + (targets.Count > 1 && targets.Contains(b) ? AccessCost(truck, b, cost) : 0);
        }
        foreach (int unit in terrain.FindNetworkPathWork(new HashSet<int> { next }, new HashSet<int>(targets), ahead, Score))
            yield return unit;
        if (!vehicle.RouteBlocked) {
            float original = 0;
            for (int i = index; i != (sign > 0 ? last : 0); i += sign) {
                original += Score(vehicle.Route[i], vehicle.Route[i + sign], 1);
                yield return 1;
            }
            if (ahead.Value.Cost > .85f * original) yield break;
        }
        if (ahead.Value.Path.Length == 0) yield break;
        // A congestion detour cannot change the exit after the driver has entered a protected bend.
        // Replanning from the bay and compulsory detours around a closure remain possible.
        if (delayedTile >= 0 && !vehicle.RouteBlocked && last > 0 && vehicle.RoutePosition % last > .01) {
            double distance = Math.Abs(index - at);
            for (int i = 1; distance < VehicleSystem.BendClearance; i++, distance++) {
                int old = index + sign * i;
                bool ends = old < 0 || old > last;
                // Stopping at a nearer bay changes the exit as well.
                if (ends != i >= ahead.Value.Path.Length || !ends && vehicle.Route[old] != ahead.Value.Path[i]) yield break;
                if (ends) break;
            }
        }
        var active = new List<int>(); if (between) active.Add(from);
        foreach (int tile in ahead.Value.Path) { active.Add(tile); yield return 1; }
        if (active.Count == 1) {
            // Unloading is legal here even if a road behind the truck has disappeared.
            if (!vehicle.Transit && vehicle.TransportState == VehicleTransportState.Unloading || vehicle.Transit && vehicle.TransitArrived)
                vehicle.RouteBlocked = false;
            yield break;
        }
        var route = new List<int>(); double position = fraction;
        if (vehicle.Transit) {
            foreach (int tile in active) { route.Add(tile); yield return 1; }
        } else if (outbound) {
            int[] prefix = null; float best = float.PositiveInfinity;
            foreach (int source in terrain.FindNetworkDocks([truck.Source.Tile])) {
                var candidate = new WorkResult<(int[] Path, float Cost)>();
                foreach (int unit in TruckPathWork(truck, source, from, candidate)) yield return unit;
                if (candidate.Value.Path.Length > 0 && candidate.Value.Cost < best
                    && !(between && candidate.Value.Path.Length > 1 && candidate.Value.Path[^2] == to)) {
                    prefix = candidate.Value.Path; best = candidate.Value.Cost;
                }
            }
            if (prefix != null) foreach (int tile in prefix) { route.Add(tile); yield return 1; }
            else route.Add(from);
            position += route.Count - 1;
            for (int i = 1; i < active.Count; i++) { route.Add(active[i]); yield return 1; }
        } else {
            for (int i = active.Count - 1; i >= 0; i--) { route.Add(active[i]); yield return 1; }
            var behind = new WorkResult<(int[] Path, float Cost)>();
            foreach (int unit in BestTruckPathWork(truck, from, DestinationDocks(truck.Destination), behind)) yield return unit;
            double directed = route.Count - 1 - fraction;
            for (int i = 1; i < behind.Value.Path.Length && !(between && behind.Value.Path[1] == to); i++) { route.Add(behind.Value.Path[i]); yield return 1; }
            position = 2 * (route.Count - 1) - directed;
        }
        foreach (int unit in Vehicles.ReplaceRouteWork(vehicle, route.ToArray(), position)) yield return unit;
        vehicle.RouteChanges++;
        vehicle.TrafficWait = 0;
    }
}
