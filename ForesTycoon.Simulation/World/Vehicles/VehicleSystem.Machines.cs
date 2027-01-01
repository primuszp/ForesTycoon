using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// Trucks and forest machines share the road. Every decision follows from present positions alone, so none is saved.
sealed partial class VehicleSystem
{
    /// <summary>The forest machines of the estate, which move before the trucks in every tick.</summary>
    internal IReadOnlyList<ForestMachine> Machines;
    /// <summary>Where the fire engines and foresters' cars on the road are, in metres.</summary>
    internal Func<IEnumerable<PlanPoint>> ServiceCars;

    internal const double BodyPass = 2.75;   // metres between the centre lines of a machine and a truck side by side, one of them standing
    /// <summary>Lateral distance, in metres, at which a truck and a machine touch, with a hand's breadth to spare.</summary>
    internal const double MachineWidth = 3.3; // metres, including clearance
    /// <summary>A truck stops this far from the point where it would touch a machine.</summary>
    private const double MachineGap = .7;
    private const double MachineStep = .1;

    private IEnumerable<int> KeepSideWhenMeeting()
    {
        // Both drivers see the same axles, before either starts steering towards the new lane.
        static PlanPoint Axle(Vehicle v) => v.Kinematics?.Units[0].Axle ?? v.LanePoint(0);
        var cars = ServiceCars?.Invoke().ToArray() ?? [];
        foreach (var truck in vehicles) {
            yield return 1;
            if (truck.RoadRoute?.SingleLane == null || truck.Route.Length < 2) { truck.Meeting = 0; continue; }
            var here = Axle(truck);
            double nearest = double.PositiveInfinity;
            // The approaches have already been indexed. Parallel roads share
            // no tile and cannot cause an unnecessary lateral manoeuvre.
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, truck.Route.Length - 1, out _);
            for (int i = Math.Max(0, (int)at - 5); i <= Math.Min(truck.Route.Length - 1, (int)at + 5); i++) {
                if (!trafficIndex.TryGetValue(truck.Route[i], out int group)) continue;
                foreach (var approach in traffic[group])
                    if (approach.Truck != truck && Math.Abs(approach.Distance) < 6)
                        nearest = Math.Min(nearest, (Axle(approach.Truck) - here).Length);
            }
            // A rig turning at its door is missing from that index, but it will be on this road next.
            foreach (var other in vehicles) {
                if (other == truck || !other.LocalCargo || other.Kinematics?.Turning != true) continue;
                for (int i = Math.Max(0, (int)at - 5); i <= Math.Min(truck.Route.Length - 1, (int)at + 5); i++)
                    if (Array.IndexOf(other.Route, truck.Route[i]) >= 0) { nearest = Math.Min(nearest, (Axle(other) - here).Length); break; }
            }
            foreach (var car in cars) nearest = Math.Min(nearest, (car - here).Length);
            if (Machines != null) foreach (var machine in Machines)
                if (!machine.InYard && machine.Kinematics != null) nearest = Math.Min(nearest, (machine.Kinematics.Units[0].Axle - here).Length);
            int current = Math.Clamp((int)Math.Round(at), 0, truck.Route.Length - 1);
            // Turning and unloading rigs are absent from the approach index.
            // Stay on the shoulder near a through bay or an occupied terminal.
            // Drifting back to the middle while the other rig turns leaves
            // both cabs facing each other with no room to finish steering.
            if (truck.RoadRoute.SingleLane[current] && !Narrow(truck.Route[current])) {
                for (int i = Math.Max(0, current - 8); i <= Math.Min(current + 8, truck.Route.Length - 1); i++) {
                    int tile = truck.Route[i];
                    if (cargoDocks.Contains(tile) && (ThroughBay(tile) ||
                        claimedBays.TryGetValue(tile, out var owner) && owner != truck))
                        nearest = Math.Min(nearest, Math.Abs(i - at) * truck.MetresPerTile);
                }
            }
            // A 2.55 m body on the 6.6 m crown has slightly less lateral
            // room than on asphalt. Preserve the mirror gap for wide cabs.
            double maximum = 1;
            if (Terrain != null && double.IsFinite(nearest) && truck.RoadRoute.SingleLane[current] &&
                Terrain.IsRoadTile(truck.Route[current]) && StraightVerge(truck, current)) {
                double width = truck.BodyGeometry.Width * truck.BodyGeometry.RoadScale;
                double available = Terrain.RoadWidth(truck.Route[current]) - width - .5 * WorldScale.MetresToWorld;
                if (available >= width + .5 * WorldScale.MetresToWorld)
                    maximum = Math.Min(1, available / WorldScale.LaneWidth);
            }
            // Fully aside before the six tiles within which a machine is looked for on the truck's lane.
            truck.Meeting = maximum * Math.Clamp((8.5 - nearest / truck.MetresPerTile) / 2, 0, 1);
        }
    }

    // A bend or junction already has an approach curve. Preserve its full
    // lane offset until the complete rig is on a straight stretch of verge.
    private bool StraightVerge(Vehicle truck, int current)
    {
        const int room = 3;
        if (current < room || current + room >= truck.Route.Length) return false;
        for (int i = current - room; i <= current + room; i++)
            if (!truck.RoadRoute.SingleLane[i] || truck.RoadRoute.IsCorner(i) ||
                IsJunction?.Invoke(truck.Route[i]) == true) return false;
        return true;
    }

    /// <summary>
    /// Working seconds (two minutes of play) after which a truck and a machine that stand in each other's way on a road drive on as if the other were not there.
    /// shortcut: for these few metres they can overlap; replace it when drivers can back out of a knot.
    /// </summary>
    internal const double KnotSeconds = 480, KnotTiles = 3;
    // A new route starts from 0 again: a mark left over from the last one does not count.
    internal static bool Squeezes(double position, double until) => position < until && position > until - KnotTiles - 1e-6;

    private IEnumerable<int> MeetMachines()
    {
        foreach (var truck in vehicles) truck.Aside = null;
        var cars = ServiceCars?.Invoke().ToArray() ?? [];
        if (cars.Length == 0 && (Machines == null || Machines.Count == 0)) yield break;
        var contacts = Machines?.Where(m => !m.InYard && m.Kinematics != null)
            .Select(m => (Machine: m, Points: m.RoadContacts().ToArray())).ToArray() ?? [];
        foreach (var truck in vehicles) {
            yield return 1;
            if (truck.RoadRoute == null || truck.Route.Length < 2 || truck.TransitArrived || truck.Broken || truck.RouteBlocked ||
                truck.DockQueued || !(truck.LocalCargo || truck.Transit) || Transferring(truck)) continue;
            var here = truck.BodyPoint(0);
            double range = 6 * truck.MetresPerTile;
            foreach (var car in cars) {
                if ((car - here).Length > range) continue;
                // A passenger car is narrower than a working forestry machine.
                double contact = Contact(truck, [car], 2.65).First;
                yield return 1;
                if (contact > 0) Limit(truck, contact - MachineGap, ServiceCarWait, -1);
            }
            foreach (var (machine, points) in contacts) {
                if (machine.YieldsTo == truck.Id || (points[0] - here).Length > range) continue;
                var (contact, nearest) = Contact(truck, points, machine.State == ForestMachineState.Parked ? BodyPass : MachineWidth);
                yield return 1;
                if (double.IsNaN(contact)) continue;
                bool driving = machine.State == ForestMachineState.Driving && !machine.Standing && machine.YieldsTo < 0;
                if (!driving && TryAside(truck, nearest)) continue;
                if (machine.State is ForestMachineState.Driving or ForestMachineState.Parked && !machine.Upkeep.Broken && contact > 0) {
                    if (truck.TrafficWait > KnotSeconds) truck.SqueezeUntil = truck.RoutePosition + KnotTiles;
                    if (Squeezes(truck.RoutePosition, truck.SqueezeUntil)) continue;
                }
                // A parked machine or a queue on the carriageway still occupies space.
                // At a shared landing the rig itself may be needed to empty a full stack.
                if (contact > 0 && (machine.State is ForestMachineState.Driving or ForestMachineState.Parked ||
                    machine.Transferring && truck.TrafficWait < 20 && contact >= MachineGap - 1e-6))
                    Limit(truck, contact - MachineGap, "Munkagépre vár", machine.Tile);
            }
        }
    }

    /// <summary>Tiles to the first point of the truck's lane where it would touch one of the points, NaN when it does not, and to the nearest one.</summary>
    private static (double First, double Nearest) Contact(Vehicle truck, ReadOnlySpan<PlanPoint> points, double reach = MachineWidth)
    {
        double tile = truck.MetresPerTile;
        double end = (Math.Floor(truck.RoutePosition / truck.RoadRoute.Last) + 1) * truck.RoadRoute.Last;
        // A fixed grid along the road keeps the contact with a standing machine where it is while the truck draws near.
        double first = Math.Floor((truck.RoutePosition - PassingMove.HalfLength) / MachineStep);
        double contact = double.NaN, nearest = 0, best = double.MaxValue;
        for (double k = first; k * MachineStep <= Math.Min(end, truck.RoutePosition + 5); k++) {
            double ahead = k * MachineStep - truck.RoutePosition;
            var at = truck.LanePoint(-ahead);
            foreach (var point in points) {
                double distance = (point - at).Length;
                if (distance < reach && double.IsNaN(contact)) contact = ahead;
                if (distance < best) { best = distance; nearest = ahead; }
            }
        }
        return (contact, nearest);
    }

    private bool TryAside(Vehicle truck, double gap)
    {
        if (truck.Passing != null || truck.Aside != null) return false;
        double centre = truck.RoutePosition + gap;
        var pass = new PassingMove(0, centre);
        int middle = (int)Math.Round(VehicleRoadRoute.Directed(centre, truck.Route.Length - 1, out int sign));
        if (middle < PassingMove.ReserveTiles || middle + PassingMove.ReserveTiles >= truck.Route.Length) return false;
        var (first, last) = pass.Section(truck.Route.Length, shuttle: true);
        for (int i = first; i <= last; i++)
            if (truck.RoadRoute.IsCorner(i) || PassingForbidden(truck.Route[i]) ||
                Math.Abs(i - middle) <= 1 && IsJunction?.Invoke(truck.Route[i]) == true) return false;
        if (pass.Offset(truck.RoutePosition) > .25) {
            // Too near to swing out, unless it is doing so already.
            if ((truck.Kinematics.Units[0].Axle - truck.LanePoint(0)).Length < .05 * truck.MetresPerTile) return false;
        } else
            for (int i = first; i <= last; i++) {
                // The marks of the previous tick, this truck's own among them.
                if (passingLane.TryGetValue(truck.Route[i], out var owner) && owner.Driver != truck) return WaitFor(owner.Driver);
                if (!trafficIndex.TryGetValue(truck.Route[i], out int group)) continue;
                foreach (var a in traffic[group]) {
                    if (a.Truck == truck || Math.Abs(a.Distance) >= Spacing) continue;
                    // A follower queued behind us must not prevent us from pulling out.
                    int previous = i - sign;
                    if ((uint)previous < truck.Route.Length && a.From == truck.Route[previous] &&
                        a.Distance > gap + (i - middle) * sign) continue;
                    return WaitFor(a.Truck);
                }
            }
        truck.Aside = pass;
        return true;

        bool WaitFor(Vehicle driver)
        {
            // Leave enough road to steer out once the opposite lane clears.
            Limit(truck, gap - PassingMove.HalfLength, "Kikerülésre vár", truck.Route[middle], driver);
            return true;
        }
    }
}
