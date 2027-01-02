using System;

namespace ForesTycoon;

// A forest machine on a road keeps to the right, lets trucks through and goes round one that stands.
// Yielding is decided from current positions. Only a committed pass outlives a traffic step.
internal sealed partial class ForestryLogistics
{
    private const double MachineLookAhead = .9;
    private double RoadLane => WorldScale.LaneOffset / terrain.TileWidth;
    internal double TileMetres => terrain.TileWidth / Engine.WorldScale.MetresToWorld;

    /// <summary>How far right of the middle of the road the machine drives, in tiles; <paramref name="aside"/> 1 takes the other lane.</summary>
    private double LaneOffset(ForestMachine machine, double position, double aside)
    {
        int last = machine.Path.Length - 1, i = Math.Clamp((int)Math.Floor(position), 0, last - 1);
        double t = Math.Clamp(position - i, 0, 1);
        double a = LaneWeight(machine, i), b = LaneWeight(machine, i + 1);
        // Going round takes the other side of the road even where the machine itself has left its lane for the middle,
        // as it does before it turns off the road.
        double own = a + (b - a) * t * t * (3 - 2 * t);
        // A trail has no lanes: going round there clears a rig standing on the very same line.
        double reach = terrain.IsSkidTrail(machine.Path[i]) ? 2 : 1, next = terrain.IsSkidTrail(machine.Path[i + 1]) ? 2 : 1;
        double offset = RoadLane * (own * (1 - aside) - aside * (reach + (next - reach) * t));
        if (machine.SteeringDriver == null) return offset;
        return MachineGuide.InsideOffset(machine.Path, j => MachineGuide.Tile(terrain, machine.Path[j]), position,
            offset * TileMetres, machine.SteeringDriver.CornerRadius, TileMetres) / TileMetres;
    }

    private double LaneWeight(ForestMachine machine, int i)
    {
        int last = machine.Path.Length - 1;
        // In the mouth of a trail the machine still keeps right: a truck may be loading at the end of the road.
        if (!terrain.IsRoadTile(machine.Path[i]) && !(terrain.IsSkidTrail(machine.Path[i]) &&
            (i > 0 && terrain.IsRoadTile(machine.Path[i - 1]) || i < last && terrain.IsRoadTile(machine.Path[i + 1]))) ||
            i == 0 && machine.WorkDeparture != null) return 0;
        // The work place decides where the machine stands at the end.
        if (machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading && i >= last - 1 ||
            machine.Goal == ForestMachineState.Felling && i == last) return 0;
        // A skidder that is to back into a trail waits for it on the verge, where the trucks get past.
        if (machine.Crew is { Backing: true, Phase: SkidderPhase.ToStand } && i == (terrain.IsRoadTile(machine.Path[last]) ? last : 0)) return 3;
        if (i == 0 || i == last) return 1;
        var into = (DrivingCentre(machine.Path[i]) - DrivingCentre(machine.Path[i - 1])).Xy;
        var away = (DrivingCentre(machine.Path[i + 1]) - DrivingCentre(machine.Path[i])).Xy;
        return OpenTK.Mathematics.Vector2.Dot(into, away) < -.5f * into.LengthSquared ? 0 : 1;
    }

    private PlanPoint LanePoint(ForestMachine machine, double position, double aside)
    {
        PlanPoint Guide(int i) {
            var centre = DrivingCentre(machine.Path[i]);
            return new(centre.X / Engine.WorldScale.MetresToWorld, centre.Y / Engine.WorldScale.MetresToWorld);
        }
        var (point, yaw) = MachineGuide.Sample(Guide, machine.Path.Length, position,
            machine.SteeringDriver.CornerRadius, i => MachineGuide.Corner(machine.Path, i));
        return point - PlanPoint.Left(yaw) * (LaneOffset(machine, position, aside) * TileMetres);
    }

    /// <summary>The way the machine goes, which for one that backs up is not where its nose points.</summary>
    private PlanPoint Heading(ForestMachine machine)
    {
        var rig = machine.Kinematics;
        if (machine.State != ForestMachineState.Driving || machine.Arrived || rig.Turning) return PlanPoint.Forward(rig.Units[0].Yaw);
        var way = LanePoint(machine, Math.Min(machine.Path.Length - 1, machine.PathPosition + .05), 0) - LanePoint(machine, Math.Max(0, machine.PathPosition - .05), 0);
        return way.Length < 1e-9 ? PlanPoint.Forward(rig.Units[0].Yaw) : way * (1 / way.Length);
    }

    // A truck that may stand for long: broken down, cut off, or working in its bay.
    private static bool Stands(Vehicle v) => v.Broken || v.RouteBlocked || v.TransitArrived ||
        !v.Transit && v.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning);

    /// <summary>Metres available for braking, and how far to steer out around a stopped truck.</summary>
    private double ClearRoad(ForestMachine machine, out double aside)
    {
        aside = machine.Passing?.Offset(machine.PathPosition) ?? 0;
        if (machine.Blocked > VehicleSystem.KnotSeconds) machine.SqueezeUntil = machine.PathPosition + VehicleSystem.KnotTiles;
        bool squeezes = VehicleSystem.Squeezes(machine.PathPosition, machine.SqueezeUntil);
        // The one that leaves a bay and the one that waits for it can share a trail where only one fits.
        double free = squeezes ? double.PositiveInfinity : (Vehicles?.SharedRoadSpace(machine, machine.Path, machine.PathPosition) ?? double.PositiveInfinity) * TileMetres;
        int last = machine.Path.Length - 1, segment = Math.Clamp((int)Math.Floor(machine.PathPosition), 0, last - 1);
        if (machine.Kinematics == null) return free;
        if (!terrain.IsRoadTile(machine.Path[segment]) && !terrain.IsRoadTile(machine.Path[segment + 1])) return machine.InYard || squeezes ? free : ClearTrail(machine, free, ref aside);
        double swingNow = 0, tile = TileMetres, touch = VehicleSystem.MachineWidth;
        var here = machine.Kinematics.Units[0].Axle;
        var forward = LanePoint(machine, Math.Min(last, machine.PathPosition + .05), 0) - LanePoint(machine, Math.Max(0, machine.PathPosition - .05), 0);
        if (forward.Length < 1e-9) return free;
        forward *= 1 / forward.Length;
        var left = new PlanPoint(-forward.Y, forward.X);
        var lane = LanePoint(machine, machine.PathPosition, 0);

        if (Vehicles != null) {
            foreach (var truck in Vehicles.Vehicles) {
                if (machine.Passing != null) break;
                // One that waits for the yard or for timber may wait for this very machine.
                if (truck.RoadRoute == null || truck.AtDepotGate || truck.DockQueued || !Stands(truck) || !Near(truck) || squeezes && !truck.Broken && !truck.RouteBlocked) continue;
                var centre = truck.BodySample(.5);
                double ahead = (centre - here).Dot(forward) / tile;
                if (ahead < -PassingMove.HalfLength || Math.Abs((centre - lane).Dot(left)) >= touch) continue;
                var pass = new PassingMove(truck.Id, machine.PathPosition + ahead);
                // Round a truck that stands where the machine itself is to work there is nowhere to go: it waits in its lane, its load straight behind it.
                bool mine = last - pass.Centre < 1 && machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading;
                if (ahead > 0 && (mine || (truck.Broken || truck.RouteBlocked) && !CanPass(machine.Path, pass))) {
                    free = Math.Min(free, Math.Min((truck.BodySample(0) - here).Dot(forward),
                        (truck.BodySample(1) - here).Dot(forward)) - ForestMachine.FollowingGap * tile);
                    continue;
                }
                // Keep the entire run-up available while waiting. A following machine
                // can then stop behind us and both have room to steer out on release.
                if (ahead > 0 && !LaneFree(here, centre, forward, left, machine, truck)) {
                    free = Math.Min(free, (ahead - PassingMove.HalfLength) * tile);
                    continue;
                }
                double offset = pass.Offset(machine.PathPosition);
                if (offset > aside) {
                    aside = offset;
                    if (truck.Broken || truck.RouteBlocked) machine.Passing = pass;
                }
            }
            swingNow = aside;
            foreach (var truck in Vehicles.Vehicles) {
                if (squeezes || truck.RoadRoute == null || truck.AtDepotGate || truck.DockQueued || Stands(truck) ||
                    machine.Passing?.Obstacle == truck.Id || !Near(truck)) continue;
                // Follow the tail of a moving trailer, including just after a repair.
                var tail = truck.BodySample(1);
                var heading = truck.BodySample(0) - tail;
                double gap = (tail - here).Dot(forward);
                if (gap > 0 && Math.Abs((tail - here).Dot(left)) < touch && heading.Dot(forward) > .8 * heading.Length) {
                    free = Math.Min(free, gap - ForestMachine.FollowingGap * tile);
                    continue;
                }
                // Past a truck that stands it only has to keep the bodies apart: both would wait for each other otherwise.
                double reach = truck.CurrentSpeed > .001 ? touch : VehicleSystem.BodyPass;
                if (Touches(truck, machine.PathPosition, touch) || !Touches(truck, machine.PathPosition + .3, reach) &&
                    !Touches(truck, machine.PathPosition + .6, reach) && !Touches(truck, machine.PathPosition + MachineLookAhead, reach)) continue;
                machine.YieldsTo = truck.Id;
                return 0;
            }
        }
        // The queue still occupies the lane when its leader is waiting for traffic.
        foreach (var other in Machines) {
            if (other == machine || other.Kinematics == null || other.InYard) continue;
            var pose = other.Kinematics.Units[0];
            var way = pose.Axle - here;
            double along = way.Dot(forward);
            bool works = other.State is not (ForestMachineState.Parked or ForestMachineState.Driving);
            if (squeezes && !works && !other.Upkeep.Broken) continue;
            if (works || other.State == ForestMachineState.Parked || other.Upkeep.Broken) {
                double ahead = along / tile;
                // BayUnavailable shares out the work place itself.
                if (works && machine.PathPosition + ahead > last - .6) continue;
                if (Vehicles == null || machine.Passing != null || ahead <= 0 || ahead > PassingMove.HalfLength ||
                    machine.PathPosition + ahead > last || Math.Abs((pose.Axle - lane).Dot(left)) >= touch) continue;
                // Truck ids are positive. Keep a machine pass distinct even after a reload.
                var detour = new PassingMove(-other.Id, machine.PathPosition + ahead);
                if (CanPass(machine.Path, detour) && !WaitsBeside(detour) && LaneFree(here, pose.Axle, forward, left, machine, null, obstacle: other)) {
                    machine.Passing = detour;
                    aside = detour.Offset(machine.PathPosition);
                } else free = Math.Min(free, along - PassingMove.HalfLength * tile);
                continue;
            }
            if (other.State != ForestMachineState.Driving || along <= .8 * way.Length) continue;
            double alignment = Heading(other).Dot(forward);
            if (alignment > .5)
                free = Math.Min(free, along - ForestMachine.FollowingGap * tile);
            else if (alignment < -.5 && other.Passing is { } pass && Math.Abs(way.Dot(left)) < .6 * tile)
                free = Math.Min(free, along - (pass.Centre - other.PathPosition + PassingMove.ReserveTiles + VehicleSystem.StopLine) * tile);
        }
        return free;

        // It would have to stop for its bay while still on the wrong side, in the way of the truck that is to leave that bay.
        bool WaitsBeside(PassingMove pass) => machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading &&
            machine.PathPosition <= BayWait(machine) && pass.Centre + PassingMove.HalfLength > BayWait(machine) && BayUnavailable(machine, machine.Path[^1]);
        bool Near(Vehicle truck) => (truck.BodySample(.5) - here).Length < 5 * tile;
        bool Touches(Vehicle truck, double position, double reach)
        {
            if (position > last) return false;
            var at = position == machine.PathPosition ? here : LanePoint(machine, position, swingNow);
            for (int i = 0; i <= 8; i++)
                if ((truck.BodySample(i / 8d) - at).Length < reach) return true;
            return false;
        }
    }

    private bool CanPass(int[] path, PassingMove pass)
    {
        var (first, last) = pass.Section(path.Length);
        for (int i = first; i <= last; i++) {
            if (Vehicles.PassingForbidden(path[i])) return false;
        }
        return true;
    }

    private bool LaneFree(PlanPoint here, PlanPoint centre, PlanPoint forward, PlanPoint left,
        ForestMachine machine, Vehicle standing, ServiceCar driver = null, ForestMachine obstacle = null)
    {
        double tile = TileMetres;
        foreach (var (car, _) in ServiceCars()) {
            if (driver == car || car.Ride == null) continue;
            var axle = car.Ride.Units[0];
            if (PlanPoint.Forward(axle.Yaw).Dot(forward) < .5 && OccupiesLane(axle.Axle)) return false;
        }
        foreach (var other in Machines) {
            if (other == machine || other == obstacle || other.Kinematics == null || other.InYard) continue;
            if (Heading(other).Dot(forward) > .5 && other.State == ForestMachineState.Driving) continue;
            foreach (var point in other.RoadContacts())
                if (OccupiesLane(point)) return false;
        }
        foreach (var other in Vehicles.Vehicles) {
            if (other == standing || other.RoadRoute == null || other.DockQueued || other.TransitArrived || other.AtDepotGate) continue;
            for (int i = 0; i <= 4; i++)
                if (OccupiesLane(other.BodySample(i / 4d))) return false;
        }
        return true;

        bool OccupiesLane(PlanPoint point)
        {
            var way = point - centre;
            return (point - here).Dot(forward) > -.5 * tile && way.Dot(forward) < PassingMove.ReserveTiles * tile &&
                Math.Abs(way.Dot(left)) < .6 * tile;
        }
    }
}
