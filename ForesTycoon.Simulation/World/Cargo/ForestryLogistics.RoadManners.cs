using System;

namespace ForesTycoon;

// A forest machine on a road keeps to the right, lets trucks through and goes round one that stands.
// Every decision follows from present positions alone, so none is saved.
internal sealed partial class ForestryLogistics
{
    private const double RoadLane = .235, MachineLookAhead = .9;
    internal double TileMetres => terrain.TileWidth / Engine.WorldScale.MetresToWorld;

    /// <summary>How far right of the middle of the road the machine drives, in tiles; <paramref name="aside"/> 1 takes the other lane.</summary>
    private double LaneOffset(ForestMachine machine, double position, double aside)
    {
        int last = machine.Path.Length - 1, i = Math.Clamp((int)Math.Floor(position), 0, last - 1);
        double t = Math.Clamp(position - i, 0, 1);
        double a = LaneWeight(machine, i), b = LaneWeight(machine, i + 1);
        return RoadLane * (a + (b - a) * t * t * (3 - 2 * t)) * (1 - 2 * aside);
    }

    private double LaneWeight(ForestMachine machine, int i)
    {
        int last = machine.Path.Length - 1;
        if (!terrain.IsRoadTile(machine.Path[i]) || i == 0 && machine.WorkDeparture != null) return 0;
        // The work place decides where the machine stands at the end.
        if (machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading && i >= last - 1 ||
            machine.Goal == ForestMachineState.Felling && i == last) return 0;
        if (i == 0 || i == last) return 1;
        var into = (DrivingCentre(machine.Path[i]) - DrivingCentre(machine.Path[i - 1])).Xy;
        var away = (DrivingCentre(machine.Path[i + 1]) - DrivingCentre(machine.Path[i])).Xy;
        float along = OpenTK.Mathematics.Vector2.Dot(into, away), turn = into.X * away.Y - into.Y * away.X;
        if (along < -.5f * into.LengthSquared) return 0;
        // The inside of a right-hand bend is too tight for an articulated frame.
        return Math.Abs(turn) > .3f * into.LengthSquared && turn < 0 ? .35 : 1;
    }

    private PlanPoint LanePoint(ForestMachine machine, double position, double aside)
    {
        PlanPoint Guide(int i) {
            var centre = DrivingCentre(machine.Path[i]);
            return new(centre.X / Engine.WorldScale.MetresToWorld, centre.Y / Engine.WorldScale.MetresToWorld);
        }
        var (point, yaw) = MachineGuide.Sample(Guide, machine.Path.Length, position);
        return point - PlanPoint.Left(yaw) * (LaneOffset(machine, position, aside) * TileMetres);
    }

    // A truck that may stand for long: broken down, cut off, or working in its bay.
    private static bool Stands(Vehicle v) => v.Broken || v.RouteBlocked || v.TransitArrived ||
        !v.Transit && v.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning);

    /// <summary>Whether the machine waits for a vehicle on the road ahead; otherwise how far it swings out round a standing one.</summary>
    private bool MustYield(ForestMachine machine, out double aside)
    {
        aside = 0;
        int last = machine.Path.Length - 1, segment = Math.Clamp((int)Math.Floor(machine.PathPosition), 0, last - 1);
        if (machine.Kinematics == null || !terrain.IsRoadTile(machine.Path[segment + 1])) return false;
        double swingNow = 0, tile = TileMetres, touch = VehicleSystem.MachineWidth * tile;
        var here = machine.Kinematics.Units[0].Axle;
        var forward = LanePoint(machine, Math.Min(last, machine.PathPosition + .05), 0) - LanePoint(machine, Math.Max(0, machine.PathPosition - .05), 0);
        if (forward.Length < 1e-9) return false;
        forward *= 1 / forward.Length;
        bool straight = StraightAhead(machine, segment);

        if (Vehicles != null) {
            foreach (var truck in Vehicles.Vehicles) {
                if (truck.RoadRoute == null || truck.DockQueued || !Stands(truck) || !straight || !Near(truck)) continue;
                var way = truck.BodyPoint(.45) - here;
                double ahead = way.Dot(forward) / tile, right = -way.Dot(PlanPoint.Left(Math.Atan2(forward.Y, forward.X))) / tile;
                double offset = new PassingMove(0, 0).Offset(ahead);
                // Only for one in this lane, and only while the other lane is free.
                if (offset > aside && right + LaneOffset(machine, machine.PathPosition, 0) > 0 && LaneFree(machine, truck, forward)) aside = offset;
            }
            swingNow = aside;
            foreach (var truck in Vehicles.Vehicles) {
                // A rig held up for long does not hold up the machine as well, so no circle can close for ever.
                if (truck.RoadRoute == null || truck.DockQueued || Stands(truck) || truck.TrafficWait > 20 || !Near(truck)) continue;
                if (Touches(truck, machine.PathPosition) || !Touches(truck, machine.PathPosition + .3) &&
                    !Touches(truck, machine.PathPosition + .6) && !Touches(truck, machine.PathPosition + MachineLookAhead)) continue;
                machine.YieldsTo = truck.Id;
                return true;
            }
        }
        // A machine behind another one keeps its distance; the one in front never waits for it.
        return Machines.Exists(other => {
            if (other == machine || other.Kinematics == null || other.State != ForestMachineState.Driving || other.Standing || other.YieldsTo >= 0) return false;
            var pose = other.Kinematics.Units[0]; var way = pose.Axle - here;
            return way.Length < 1.1 * tile && way.Length > .2 * tile && way.Dot(forward) > .8 * way.Length &&
                PlanPoint.Forward(pose.Yaw).Dot(forward) > .5 && swingNow == 0;
        });

        bool Near(Vehicle truck) => (truck.BodyPoint(.45) - here).Length < 5 * tile;
        bool Touches(Vehicle truck, double position)
        {
            if (position > last) return false;
            var at = position == machine.PathPosition ? here : LanePoint(machine, position, swingNow);
            for (double behind = -.5; behind <= 1.45; behind += .15)
                if ((truck.BodyPoint(behind) - at).Length < touch) return true;
            return false;
        }
    }

    private bool StraightAhead(ForestMachine machine, int segment)
    {
        int step = machine.Path[segment + 1] - machine.Path[segment];
        for (int i = segment + 1; i < Math.Min(machine.Path.Length, segment + 4); i++)
            if (machine.Path[i] - machine.Path[i - 1] != step || !terrain.IsRoadTile(machine.Path[i])) return false;
        return true;
    }

    private bool LaneFree(ForestMachine machine, Vehicle standing, PlanPoint forward)
    {
        double tile = TileMetres;
        var here = machine.Kinematics.Units[0].Axle;
        foreach (var other in Vehicles.Vehicles) {
            if (other == standing || other.RoadRoute == null || other.DockQueued || other.TransitArrived) continue;
            for (double behind = -.5; behind <= 1.45; behind += .4) {
                var way = other.BodyPoint(behind) - here;
                double ahead = way.Dot(forward) / tile;
                if (ahead is > -.5 and < 5 && Math.Abs(way.Dot(PlanPoint.Left(Math.Atan2(forward.Y, forward.X)))) < .6 * tile) return false;
            }
        }
        return true;
    }
}
