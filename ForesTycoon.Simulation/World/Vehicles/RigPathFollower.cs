using System;

namespace ForesTycoon;

/// <summary>Pure-pursuit steering of the physical reference axle; progress is projected from its actual position.</summary>
internal sealed class RigPathFollower
{
    internal VehicleKinematics Rig { get; }
    internal double CornerRadius { get; }
    internal double BendSwing { get; }
    internal string BlockedReason { get; private set; }
    internal double AppliedSpeed { get; private set; }
    internal double TravelledDistance { get; private set; }
    private int gear;
    internal bool Reversing => gear < 0;
    internal long Leg { get; private set; }
    internal RigPathFollower(VehicleKinematics rig, int gear = 0, long leg = 0, double speed = 0)
    {
        CornerRadius = rig.Profile.CornerRadius;
        double loss = 0;
        foreach (var t in rig.Profile.Trailers) loss += t.Length * t.Length - t.HitchX * t.HitchX;
        // Split the steady offtracking between cab and bogie, reserving
        // space for the front overhang on the outside of the bend.
        BendSwing = Math.Clamp(loss / (4 * CornerRadius) * WorldScale.MetresToWorld, 0, WorldScale.LaneWidth * .2);
        Rig = rig; this.gear = gear; Leg = leg; AppliedSpeed = speed;
    }
    internal RigState Capture() => Rig.Capture() with { DriveGear = gear, DriveLeg = Leg, AppliedSpeed = AppliedSpeed };
    internal void Stop() => AppliedSpeed = 0;

    // Integrate in metres, including approaches from a loading bay outside the tile centre.
    internal double MachineTravel(double target, double remaining, double acceleration, double braking, double dt)
    {
        var motion = new Engine.RouteMotion { Speed = AppliedSpeed };
        double travel = motion.Step(target, remaining, acceleration, braking, dt);
        AppliedSpeed = motion.Speed;
        return travel;
    }
    internal void NewLeg(long leg = 0) { gear = 0; Leg = leg; BlockedReason = null; }

    // Gear and parking pass are saved with the rig, including a reverse approach.
    internal const int ParkingPasses = 6;
    internal bool Park(PlanPoint place, double yaw, double step, double turn, double dt)
    {
        if (step <= 0 || dt <= 0) return false;
        if (Rig.Profile.Steering == SteeringGeometry.Articulated) {
            int steps = Math.Max(1, (int)Math.Ceiling(dt * 30));
            for (int i = 0; i < steps; i++)
                if (ParkArticulated(place, yaw, step / steps, dt / steps)) return true;
            return false;
        }
        var unit = Rig.Units[0];
        var way = place - unit.Axle;
        double along = way.Dot(PlanPoint.Forward(yaw)), side = way.Dot(PlanPoint.Left(yaw)), error = VehicleKinematics.Wrap(yaw - unit.Yaw);
        // Lined up with the place, the rest is a straight creep to it, forwards or back.
        if (Math.Abs(gear) > ParkingPasses || Math.Abs(side) <= .15 && Math.Abs(error) <= .15) {
            if (!Rig.Settle(place, yaw, step, turn)) return false;
            gear = 0; return true;
        }
        // The run-up an S-bend of this width takes at the machine's turning circle.
        double room = 2.6 * Math.Sqrt(Math.Abs(side) / Rig.TurnPerMetre) + .5;
        if (gear == 0) gear = along > 1 ? 1 : -1;
        else if (gear > 0 && along < .3) gear = -gear - 1;
        else if (gear < 0 && (along >= room && Math.Abs(error) <= .1 || along >= room + 6)) gear = -gear + 1;
        const double lookahead = 2.5;
        var aim = place - PlanPoint.Forward(yaw) * Math.Max(0, along - lookahead) - unit.Axle;
        double ds = gear < 0 ? -step : Math.Min(step, Math.Max(along, .05));
        // Creep while changing lock, so the tyres can turn before the short reverse pass runs out of space.
        double curvature = gear < 0 ? -error / 1.1 : 2 * aim.Dot(PlanPoint.Left(unit.Yaw)) / Math.Max(.25, aim.Dot(aim));
        double steer = Math.Clamp(Math.Atan(Rig.Profile.FrontLength * curvature), -Rig.Profile.EquivalentSteerLimit, Rig.Profile.EquivalentSteerLimit);
        ds *= Math.Clamp(Rig.Profile.SteerRate * dt / Math.Max(.001, Math.Abs(steer - Rig.Steer)), .08, 1);
        Rig.Roll(ds, ds * curvature, dt);
        return false;
    }

    private bool ParkArticulated(PlanPoint place, double yaw, double step, double dt)
    {
        var line = PlanPoint.Forward(yaw);
        var left = PlanPoint.Left(yaw);
        var front = Rig.Units[0];
        var way = place - front.Axle;
        double along = way.Dot(line), side = way.Dot(left);
        double error = VehicleKinematics.Wrap(yaw - front.Yaw);
        if (Math.Abs(side) <= .015 && Rig.Settle(place, yaw, step, Math.Min(.012, Rig.Profile.SteerRate * dt))) {
            gear = 0;
            return true;
        }
        // Line up on the approach, then change gear once both bogies face the landing.
        if (gear == 0) gear = along >= 0 ? 1 : -1;
        if (gear * along <= -7 && Math.Abs(side) < .25 && Math.Abs(error) < .08 && Math.Abs(Rig.Steer) < .12)
            gear = -Math.Sign(gear);
        int direction = Math.Sign(gear);
        var lead = Rig.Units[direction > 0 ? 0 : 1];
        double offset = (place - lead.Axle).Dot(left);
        double target = yaw + direction * Math.Atan2(offset, 3);
        double bend = VehicleKinematics.Wrap(target - lead.Yaw);
        Rig.Roll(direction * step, step * bend * .7, dt);
        return false;
    }

    internal double Advance(Func<double, PlanPoint> sample, double position, double end, double metresPerPosition,
        double distance, double dt, double maxPosition = double.PositiveInfinity, double manoeuvreRoom = 0)
    {
        TravelledDistance = 0;
        if (distance <= 0 || dt <= 0 || position >= end) return position;
        double remaining = dt;
        double speed = distance / dt;
        while (remaining > 1e-10) {
            double h = Math.Min(remaining, Math.Min(1.0 / 60, .05 / Math.Max(.01, speed)));
            var unit = Rig.Units[0];
            double lookahead = Math.Max(2, Rig.Profile.MinimumRadius * 1.2);
            double targetAt = Math.Min(end, position + lookahead / metresPerPosition);
            PlanPoint target = sample(targetAt), local = target - unit.Axle;
            var f = PlanPoint.Forward(unit.Yaw);
            if (gear == 0) {
                var departure = sample(Math.Min(end, position + .01)) - sample(position);
                gear = departure.Dot(f) >= (manoeuvreRoom > 0 ? -.866 : -.2) * departure.Length ? 1 : -1;
            }
            double sign = gear;
            if (gear < 0 && Rig.Profile.Steering == SteeringGeometry.Articulated) {
                // In reverse the rear frame is the leading unit. Aim its axle ahead of the front axle's
                // target, preserving the same logical reference point and avoiding a position jump.
                var tangent = sample(Math.Min(end, targetAt + .01)) - sample(Math.Max(0, targetAt - .01));
                if (tangent.Length > 1e-8) target += tangent * ((Rig.Profile.FrontLength + Rig.Profile.RearLength) / tangent.Length);
                unit = Rig.Units[1]; local = target - unit.Axle;
            }
            double curvature = 2 * local.Dot(PlanPoint.Left(unit.Yaw)) / Math.Max(.01, local.Dot(local));
            double alignment = sign * local.Dot(PlanPoint.Forward(unit.Yaw)) / Math.Max(.01, local.Length);
            if (alignment < 0 && Math.Abs(curvature) < .01)
                curvature = Math.CopySign(1 / Rig.Profile.MinimumRadius, local.Dot(PlanPoint.Left(unit.Yaw)) + 1e-12);
            // Short departures and sharp bends need time to steer. Without this, a fast machine travels a
            // complete turning radius before its steering actuator can reach the requested angle.
            double turnSpeed = Math.Abs(curvature) > 1e-5 ? Math.Sqrt(1.2 / Math.Abs(curvature)) : speed;
            double actualSpeed = Math.Min(speed, turnSpeed) * Math.Clamp(alignment, .1, 1);
            double command = Rig.SteeringCommand(sign * actualSpeed * h, curvature);
            // Construction clears the complete network cell, including its verge. Keep the reference axle
            // within that corridor after reserving half the track width; long rigs still can reject tight turns.
            double maxOffset = Math.Max(manoeuvreRoom, Math.Max(1, metresPerPosition * .5 - Rig.Profile.Axles[0].Track * .5));
            if ((sample(position) - Rig.Units[0].Axle).Length > maxOffset) {
                AppliedSpeed = 0; BlockedReason = "A jármű kanyarodási geometriájához az út túl szűk; fordulóhely vagy másik út szükséges."; return position;
            }
            if (!Rig.Advance(sign * actualSpeed, command, h)) {
                AppliedSpeed = 0; BlockedReason = "A szerelvény elérte a csukló szöghatárát; fordulóhely vagy másik út szükséges."; return position;
            }
            TravelledDistance += actualSpeed * h;
            // A bounded local projection prevents skipping intersections or jumping to a later parallel road.
            double lo = position, hi = Math.Min(Math.Min(end, maxPosition), position + Math.Max(.05, actualSpeed * h * 2) / metresPerPosition);
            for (int i = 0; i < 18; i++) {
                double a = lo + (hi - lo) / 3, b = hi - (hi - lo) / 3;
                if ((sample(a) - Rig.Units[0].Axle).Length < (sample(b) - Rig.Units[0].Axle).Length) hi = b; else lo = a;
            }
            double candidate = (lo + hi) * .5;
            if ((sample(candidate) - Rig.Units[0].Axle).Length < (sample(position) - Rig.Units[0].Axle).Length) position = candidate;
            if ((sample(end) - Rig.Units[0].Axle).Length < .15 && (end - position) * metresPerPosition < .3) position = end;
            remaining -= h; BlockedReason = null; AppliedSpeed = actualSpeed;
        }
        return position;
    }
}
