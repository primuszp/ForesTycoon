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

    /// <summary>Lateral distance, in metres, at which a truck and a machine touch, with a hand's breadth to spare.</summary>
    internal const double MachineWidth = 3.3; // metres, including clearance
    /// <summary>A truck stops this far from the point where it would touch a machine.</summary>
    private const double MachineGap = .7;
    private const double MachineStep = .1;

    /// <summary>A truck alone on a single lane drives in its middle; whatever else comes near on the road sends it to its own side.</summary>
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
            foreach (var other in vehicles)
                if (other != truck && other.RoadRoute != null && other.Route.Length >= 2 && !other.TransitArrived && !other.DockQueued)
                    nearest = Math.Min(nearest, (Axle(other) - here).Length);
            foreach (var car in cars) nearest = Math.Min(nearest, (car - here).Length);
            if (Machines != null) foreach (var machine in Machines)
                if (!machine.InYard && machine.Kinematics != null) nearest = Math.Min(nearest, (machine.Kinematics.Units[0].Axle - here).Length);
            // Fully aside before the six tiles within which a machine is looked for on the truck's lane.
            truck.Meeting = Math.Clamp((8.5 - nearest / truck.MetresPerTile) / 2, 0, 1);
        }
    }

    private IEnumerable<int> MeetMachines()
    {
        foreach (var truck in vehicles) truck.Aside = null;
        var cars = ServiceCars?.Invoke().ToArray() ?? [];
        if (cars.Length == 0 && (Machines == null || Machines.Count == 0)) yield break;
        foreach (var truck in vehicles) {
            yield return 1;
            if (truck.RoadRoute == null || truck.Route.Length < 2 || truck.TransitArrived || truck.Broken || truck.RouteBlocked ||
                truck.DockQueued || !(truck.LocalCargo || truck.Transit) || Transferring(truck)) continue;
            foreach (var car in cars) {
                double contact = Contact(truck, [car]).First;
                yield return 1;
                if (contact > 0) Limit(truck, contact - MachineGap, "Szolgálati autóra vár", -1);
            }
            if (Machines != null) foreach (var machine in Machines) {
                if (machine.InYard || machine.Kinematics == null || machine.YieldsTo == truck.Id) continue;
                var (contact, nearest) = Contact(truck, machine.Kinematics.Units.Select(unit => unit.Axle).ToArray());
                yield return 1;
                if (double.IsNaN(contact)) continue;
                bool driving = machine.State == ForestMachineState.Driving && !machine.Standing && machine.YieldsTo < 0;
                if (!driving && TryAside(truck, nearest)) continue;
                // A parked machine or a queue on the carriageway still occupies space.
                // At a shared landing the rig itself may be needed to empty a full stack.
                if (contact > 0 && (machine.State is ForestMachineState.Driving or ForestMachineState.Parked ||
                    machine.Transferring && truck.TrafficWait < 20 && contact >= MachineGap - 1e-6))
                    Limit(truck, contact - MachineGap, "Munkagépre vár", machine.Tile);
            }
        }
    }

    /// <summary>Tiles to the first point of the truck's lane where it would touch one of the points, NaN when it does not, and to the nearest one.</summary>
    private static (double First, double Nearest) Contact(Vehicle truck, PlanPoint[] points)
    {
        double tile = truck.MetresPerTile, reach = MachineWidth;
        if ((points[0] - truck.BodyPoint(0)).Length > 6 * tile) return (double.NaN, 0);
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
