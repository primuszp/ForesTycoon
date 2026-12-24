using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal enum SteeringGeometry { Axle, Articulated }
internal readonly record struct PlanPoint(double X, double Y)
{
    public static PlanPoint operator +(PlanPoint a, PlanPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static PlanPoint operator -(PlanPoint a, PlanPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static PlanPoint operator *(PlanPoint a, double b) => new(a.X * b, a.Y * b);
    internal double Length => Math.Sqrt(X * X + Y * Y);
    internal double Dot(PlanPoint b) => X * b.X + Y * b.Y;
    internal static PlanPoint Forward(double yaw) => new(Math.Cos(yaw), Math.Sin(yaw));
    internal static PlanPoint Left(double yaw) => new(-Math.Sin(yaw), Math.Cos(yaw));
}

/// <summary>Axle coordinates are metres relative to its unit's equivalent axle; +X forward, +Y left.</summary>
internal sealed record RigAxle(string Id, int Unit, double X, double Track, double Radius, bool Steered = false);
/// <summary>A passive unit. HitchX is measured on the preceding unit, Length from hitch to its axle group.</summary>
internal sealed record RigTrailer(double HitchX, double Length, double MaxAngle);
internal sealed record RigProfile(SteeringGeometry Steering, double FrontLength, double RearLength,
    double MaxSteer, double SteerRate, RigAxle[] Axles, RigTrailer[] Trailers)
{
    internal void Validate()
    {
        static bool Positive(double v) => double.IsFinite(v) && v > 0;
        if (!Enum.IsDefined(Steering) || !Positive(FrontLength) || FrontLength > 20 ||
            !double.IsFinite(RearLength) || RearLength < 0 || RearLength > 20 ||
            Steering == SteeringGeometry.Articulated && RearLength == 0 ||
            !Positive(MaxSteer) || MaxSteer >= Math.PI / 2 || !Positive(SteerRate) || SteerRate > 10 ||
            Axles == null || Axles.Length is < 2 or > 24 || Trailers == null || Trailers.Length > 4)
            throw new ArgumentException("Invalid vehicle steering geometry.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int units = (Steering == SteeringGeometry.Articulated ? 2 : 1) + Trailers.Length;
        foreach (var a in Axles)
            if (a == null || string.IsNullOrWhiteSpace(a.Id) || !ids.Add(a.Id) || a.Unit < 0 || a.Unit >= units ||
                !double.IsFinite(a.X) || Math.Abs(a.X) > 20 || !Positive(a.Track) || a.Track > 5 || !Positive(a.Radius) || a.Radius > 2)
                throw new ArgumentException("Invalid vehicle axle.");
        for (int i = 0; i < units; i++)
            if (!Axles.Any(a => a.Unit == i)) throw new ArgumentException("Every vehicle unit needs an axle group.");
        if (Steering == SteeringGeometry.Axle && !Axles.Any(a => a.Unit == 0 && a.Steered && Math.Abs(a.X) > .01))
            throw new ArgumentException("Axle steering needs a steered axle away from the reference axle.");
        foreach (var t in Trailers)
            if (t == null || !double.IsFinite(t.HitchX) || Math.Abs(t.HitchX) > 20 || !Positive(t.Length) || t.Length > 25 ||
                !Positive(t.MaxAngle) || t.MaxAngle >= Math.PI / 2)
                throw new ArgumentException("Invalid vehicle hitch.");
    }
    /// <summary>A profile can be valid to integrate and still be no vehicle: these are the designer's warnings, in plain words.</summary>
    internal string[] Warnings()
    {
        var result = new List<string>();
        foreach (var group in Axles.GroupBy(a => VehiclePathStudy.AxleGroup(a.Id)).Where(g => g.Count() > 1)) {
            var axles = group.OrderBy(a => a.X).ToArray();
            for (int i = 1; i < axles.Length; i++)
                if (axles[i].X - axles[i - 1].X < axles[i].Radius + axles[i - 1].Radius - 1e-9) {
                    result.Add($"{VehiclePathStudy.AxleName(axles[i].Id)}: a szomszédos kerekek átfedik egymást; a tengelyosztás legalább {axles[i].Radius + axles[i - 1].Radius:F2} m legyen.");
                    break;
                }
        }
        var body = Axles.Where(a => a.Unit == 0).ToArray();
        if (Steering == SteeringGeometry.Axle) {
            double steered = body.Where(a => a.Steered).Min(a => a.X), fixedAxle = body.Where(a => !a.Steered).Max(a => a.X);
            if (steered - fixedAxle < body[0].Radius * 2) result.Add("A kormányzott és a merev tengelycsoport egymásba ér; növeld a tengelytávot vagy csökkentsd a tengelyosztást.");
            if (Trailers.Length > 0 && Trailers[0].HitchX >= steered) result.Add("A vonópont a kormányzott tengely elé került.");
        }
        foreach (var (trailer, i) in Trailers.Select((t, i) => (t, i))) {
            var group = Axles.Where(a => a.Unit == i + (Steering == SteeringGeometry.Articulated ? 2 : 1)).ToArray();
            if (group.Max(a => a.X) + group[0].Radius > trailer.Length) result.Add("A pótkocsi tengelycsoportja eléri a kapcsolópontot; növeld a pótkocsi hosszát.");
        }
        return result.ToArray();
    }
    internal RigProfile Copy() => this with { Axles = (RigAxle[])Axles.Clone(), Trailers = (RigTrailer[])Trailers.Clone() };
    internal double MinimumRadius {
        get {
            if (Steering != SteeringGeometry.Axle) return (RearLength + FrontLength * Math.Cos(MaxSteer)) / Math.Sin(MaxSteer);
            double radius = double.NegativeInfinity, tangent = Math.Tan(MaxSteer); bool found = false;
            foreach (var axle in Axles) if (axle.Unit == 0 && axle.Steered) {
                double value = Math.Abs(axle.X) / tangent + axle.Track * .5;
                if (!found || value > radius || double.IsNaN(radius)) radius = value;
                found = true;
            }
            if (!found) throw new InvalidOperationException("No steered axle.");
            return radius;
        }
    }
    // The inner Ackermann wheel reaches its mechanical stop before the equivalent bicycle wheel does.
    internal double EquivalentSteerLimit => Steering == SteeringGeometry.Axle ? Math.Atan(FrontLength / MinimumRadius) : MaxSteer;
}

internal readonly record struct RigUnitPose(PlanPoint Axle, double Yaw);
internal readonly record struct RigWheelPose(string AxleId, bool Left, PlanPoint Position, double Yaw, double Roll);
internal sealed record RigState(RigProfile Profile, RigUnitPose[] Units, double Steer, double[] Rolls, int DriveGear = 0, long DriveLeg = 0);

/// <summary>Low-speed planar no-slip model. No renderer, tile scale or road sampling participates in these constraints.</summary>
internal sealed class VehicleKinematics
{
    internal RigProfile Profile { get; }
    private RigUnitPose[] units;
    private double[] rolls;
    internal double Steer { get; private set; }
    internal IReadOnlyList<RigUnitPose> Units => units;
    internal bool Jackknifed { get; private set; }
    private VehicleKinematics(RigState state)
    {
        Profile = state.Profile; units = state.Units; rolls = state.Rolls; Steer = state.Steer;
    }
    internal static VehicleKinematics FromPresentation(RigState state) => new(state);
    internal RigState CapturePresentation() => new(Profile, (RigUnitPose[])units.Clone(), Steer, (double[])rolls.Clone());

    internal VehicleKinematics(RigProfile profile, PlanPoint axle, double yaw)
    {
        profile.Validate(); Profile = profile.Copy();
        if (!double.IsFinite(axle.X) || !double.IsFinite(axle.Y) || !double.IsFinite(yaw)) throw new ArgumentException("Invalid vehicle pose.");
        units = new RigUnitPose[(profile.Steering == SteeringGeometry.Articulated ? 2 : 1) + profile.Trailers.Length];
        rolls = new double[profile.Axles.Length * 2];
        AlignUnits(axle, yaw);
    }

    // Puts the whole rig down in a straight line; driving goes through Follow and Settle.
    internal double MoveOnTrack(PlanPoint next, double? facing = null)
    {
        var delta = next - units[0].Axle;
        double distance = delta.Length;
        if (distance <= 0 && facing == null) return 0;
        AlignUnits(next, facing ?? Math.Atan2(delta.Y, delta.X));
        Steer = 0; Jackknifed = false;
        for (int i = 0; i < Profile.Axles.Length; i++) {
            double angle = distance / Profile.Axles[i].Radius;
            if (facing != null && delta.Dot(PlanPoint.Forward(facing.Value)) < 0) angle = -angle;
            rolls[2 * i] = Wrap(rolls[2 * i] + angle);
            rolls[2 * i + 1] = Wrap(rolls[2 * i + 1] + angle);
        }
        return distance;
    }

    /// <summary>The sharpest turn of the leading frame, radians per metre: a machine leaving at an angle swings onto its line.</summary>
    internal const double TurnPerMetre = .35;

    /// <summary>How far ahead of its guide point the leading frame aims, and how far off it may fall before it is put back, metres.</summary>
    private const double Lookahead = 2.5, Lost = 20;

    /// <summary>
    /// Drives the rig after a guide point on its line. The leading frame rolls only along its own heading and steers
    /// for a point ahead on the line; the following frame is pulled at the joint. A rig facing away from the line turns
    /// round on the spot, the game's one licence, and then drives forwards: it never backs along a road.
    /// </summary>
    internal void Follow(PlanPoint next, double heading, double maxStep, double dt)
    {
        if ((next - units[0].Axle).Length > Lost) { MoveOnTrack(next, heading); return; }
        if (Math.Cos(heading - units[0].Yaw) < -.3) TurnRound();
        var pose = (RigUnitPose[])units.Clone();
        var aim = next + PlanPoint.Forward(heading) * Lookahead;
        // It drives only as far as its guide point has got ahead of it: one behind it is waited for, not circled back to.
        double distance = Math.Clamp((next - pose[0].Axle).Dot(PlanPoint.Forward(heading)), 0, maxStep), bend = 0;
        if (distance > 1e-12) {
            int steps = Math.Max(1, (int)Math.Ceiling(distance / .1));
            double ds = distance / steps;
            for (int i = 0; i < steps; i++) {
                var to = aim - pose[0].Axle;
                double turn = Math.Clamp(Wrap(Math.Atan2(to.Y, to.X) - pose[0].Yaw), -TurnPerMetre * ds, TurnPerMetre * ds);
                bend += turn;
                pose[0] = Rolled(pose[0], ds, turn);
                if (Profile.Steering == SteeringGeometry.Articulated) Trail(pose, 0);
            }
        }
        Publish(pose);
        Steered(bend, distance, dt);
    }

    // One step along an arc: the axle moves along the mean heading of the step, never across it.
    private static RigUnitPose Rolled(RigUnitPose unit, double ds, double turn) =>
        new(unit.Axle + PlanPoint.Forward(unit.Yaw + turn * .5) * ds, Wrap(unit.Yaw + turn));

    private void Steered(double bend, double distance, double dt)
    {
        if (Profile.Steering == SteeringGeometry.Articulated) Steer = Wrap(units[0].Yaw - units[1].Yaw);
        else if (Math.Abs(distance) > 1e-9) {
            double wanted = Math.Clamp(Math.Atan(Profile.FrontLength * bend / distance), -Profile.EquivalentSteerLimit, Profile.EquivalentSteerLimit);
            Steer += Math.Clamp(wanted - Steer, -Profile.SteerRate * dt, Profile.SteerRate * dt);
        }
    }

    /// <summary>The rig swaps ends where it stands: the game's one licence, in place of a turn in a tight spot.</summary>
    internal void TurnRound()
    {
        var front = units[0];
        // The far end of the body becomes the leading axle, so the machine covers the same ground afterwards.
        if (Profile.Steering == SteeringGeometry.Articulated) AlignUnits(units[1].Axle, units[1].Yaw + Math.PI);
        else AlignUnits(front.Axle + PlanPoint.Forward(front.Yaw) * Profile.FrontLength, front.Yaw + Math.PI);
        Steer = 0;
    }

    /// <summary>Rolls the leading axle <paramref name="ds"/> metres along its heading, backwards when negative, while the
    /// heading turns by <paramref name="turn"/>; the turn is held to what the steering can do over that distance.</summary>
    internal void Roll(double ds, double turn, double dt)
    {
        var pose = (RigUnitPose[])units.Clone();
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(ds) / .1));
        turn = Math.Clamp(turn, -TurnPerMetre * Math.Abs(ds), TurnPerMetre * Math.Abs(ds));
        for (int i = 0; i < steps; i++) {
            pose[0] = Rolled(pose[0], ds / steps, turn / steps);
            if (Profile.Steering == SteeringGeometry.Articulated) Trail(pose, 0);
        }
        Publish(pose);
        Steered(ds < 0 ? -turn : turn, Math.Abs(ds), dt);
    }

    /// <summary>Puts the rig on its standing place over the last step or two: a rolling wheel never ends exactly on a
    /// mark. Getting near is <see cref="RigPathFollower.Park"/>'s work. True once there, and with
    /// <paramref name="straighten"/> once the trailer stands in line as well.</summary>
    internal bool Settle(PlanPoint axle, double yaw, double maxStep, double maxTurn, bool straighten = false)
    {
        var way = axle - units[0].Axle;
        double turn = Wrap(yaw - units[0].Yaw);
        bool there = way.Length <= maxStep + 1e-9 && Math.Abs(turn) <= maxTurn + 1e-9;
        var pose = (RigUnitPose[])units.Clone();
        pose[0] = there ? new(axle, Wrap(yaw)) :
            new(way.Length <= maxStep ? axle : pose[0].Axle + way * (maxStep / way.Length), Wrap(pose[0].Yaw + Math.Clamp(turn, -maxTurn, maxTurn)));
        if (Profile.Steering == SteeringGeometry.Articulated) {
            Trail(pose, 0);
            if (straighten) {
                double bend = Wrap(pose[0].Yaw - pose[1].Yaw);
                there &= Math.Abs(bend) <= maxTurn + 1e-9;
                double rear = Wrap(pose[1].Yaw + Math.Clamp(bend, -maxTurn, maxTurn));
                pose[1] = new(pose[0].Axle - PlanPoint.Forward(pose[0].Yaw) * Profile.FrontLength - PlanPoint.Forward(rear) * Profile.RearLength, rear);
            }
            Publish(pose); Steer = Wrap(units[0].Yaw - units[1].Yaw);
        }
        else { Publish(pose); Steer = 0; }
        return there;
    }

    // The other frame is pulled at the joint: its axle rolls only along its own heading, up to the joint's stop.
    private void Trail(RigUnitPose[] pose, int lead)
    {
        if (lead == 0) {
            var joint = pose[0].Axle - PlanPoint.Forward(pose[0].Yaw) * Profile.FrontLength;
            var pull = joint - pose[1].Axle;
            double yaw = Wrap(pose[0].Yaw - Math.Clamp(Wrap(pose[0].Yaw - Math.Atan2(pull.Y, pull.X)), -Profile.MaxSteer, Profile.MaxSteer));
            pose[1] = new(joint - PlanPoint.Forward(yaw) * Profile.RearLength, yaw);
        } else {
            var joint = pose[1].Axle + PlanPoint.Forward(pose[1].Yaw) * Profile.RearLength;
            var pull = pose[0].Axle - joint;
            double yaw = Wrap(pose[1].Yaw + Math.Clamp(Wrap(Math.Atan2(pull.Y, pull.X) - pose[1].Yaw), -Profile.MaxSteer, Profile.MaxSteer));
            pose[0] = new(joint + PlanPoint.Forward(yaw) * Profile.FrontLength, yaw);
        }
    }

    private void Publish(RigUnitPose[] pose)
    {
        for (int i = 0; i < Profile.Axles.Length; i++) {
            var a = Profile.Axles[i]; var from = units[a.Unit]; var to = pose[a.Unit];
            for (int side = 0; side < 2; side++) {
                double y = (side == 0 ? 1 : -1) * a.Track * .5;
                PlanPoint Hub(RigUnitPose u) => u.Axle + PlanPoint.Forward(u.Yaw) * a.X + PlanPoint.Left(u.Yaw) * y;
                double rolled = (Hub(to) - Hub(from)).Dot(PlanPoint.Forward(from.Yaw + Wrap(to.Yaw - from.Yaw) * .5));
                rolls[i * 2 + side] = Wrap(rolls[i * 2 + side] + rolled / a.Radius);
            }
        }
        units = pose; Jackknifed = false;
    }

    private void AlignUnits(PlanPoint axle, double yaw)
    {
        var profile = Profile;
        units[0] = new(axle, Wrap(yaw));
        int start = 1;
        if (profile.Steering == SteeringGeometry.Articulated) {
            units[1] = new(axle - PlanPoint.Forward(yaw) * (profile.FrontLength + profile.RearLength), Wrap(yaw)); start++;
        }
        for (int i = 0; i < profile.Trailers.Length; i++) {
            var t = profile.Trailers[i]; var before = units[start + i - 1];
            units[start + i] = new(before.Axle + PlanPoint.Forward(yaw) * (t.HitchX - t.Length), Wrap(yaw));
        }
    }

    /// <summary>Signed m/s; steering command is wheel angle or active frame angle, radians. Returns false at a hitch limit.</summary>
    internal bool Advance(double speed, double command, double dt)
    {
        if (!double.IsFinite(speed) || !double.IsFinite(command) || !double.IsFinite(dt) || dt < 0 || dt > 60)
            throw new ArgumentOutOfRangeException(nameof(dt));
        command = Math.Clamp(command, -Profile.EquivalentSteerLimit, Profile.EquivalentSteerLimit);
        // Profiles have at most six units. All RK2 substeps share bounded stack workspace.
        Span<RigUnitPose> pose = stackalloc RigUnitPose[units.Length]; units.AsSpan().CopyTo(pose);
        Span<RigUnitPose> mid = stackalloc RigUnitPose[units.Length];
        Span<RigUnitPose> next = stackalloc RigUnitPose[units.Length];
        Span<PlanPoint> v = stackalloc PlanPoint[units.Length];
        Span<double> w = stackalloc double[units.Length];
        bool changed = false;
        try {
            while (dt > 1e-12) {
                double h = Math.Min(dt, Math.Min(1.0 / 60, .05 / Math.Max(.01, Math.Abs(speed))));
                double nextSteer = Steer + Math.Clamp(command - Steer, -Profile.SteerRate * h, Profile.SteerRate * h);
                double rate = (nextSteer - Steer) / h;
                Derivative(pose, speed, Steer, rate, v, w);
                for (int i = 0; i < units.Length; i++) mid[i] = new(pose[i].Axle + v[i] * (h * .5), pose[i].Yaw + w[i] * (h * .5));
                Derivative(mid, speed, (Steer + nextSteer) * .5, rate, v, w);
                next[0] = new(pose[0].Axle + v[0] * h, Wrap(pose[0].Yaw + w[0] * h));
                int start = 1;
                if (Profile.Steering == SteeringGeometry.Articulated) {
                    double yaw = Wrap(next[0].Yaw - nextSteer);
                    var joint = next[0].Axle - PlanPoint.Forward(next[0].Yaw) * Profile.FrontLength;
                    next[1] = new(joint - PlanPoint.Forward(yaw) * Profile.RearLength, yaw); start++;
                }
                for (int i = 0; i < Profile.Trailers.Length; i++) {
                    int j = start + i; var t = Profile.Trailers[i];
                    double yaw = Wrap(pose[j].Yaw + w[j] * h);
                    if (Math.Abs(Wrap(yaw - next[j - 1].Yaw)) > t.MaxAngle) { Jackknifed = true; return false; }
                    var hitch = next[j - 1].Axle + PlanPoint.Forward(next[j - 1].Yaw) * t.HitchX;
                    next[j] = new(hitch - PlanPoint.Forward(yaw) * t.Length, yaw);
                }
                for (int i = 0; i < Profile.Axles.Length; i++) {
                    var a = Profile.Axles[i]; int j = a.Unit;
                    var f = PlanPoint.Forward(mid[j].Yaw); var n = PlanPoint.Left(mid[j].Yaw);
                    for (int side = 0; side < 2; side++) {
                        double y = (side == 0 ? 1 : -1) * a.Track * .5;
                        var velocity = v[j] + (n * a.X - f * y) * w[j];
                        double u = velocity.Dot(f), lateral = velocity.Dot(n);
                        double angle = a.Steered ? HalfTurn(Math.Atan2(lateral, u)) : 0;
                        double rolling = u * Math.Cos(angle) + lateral * Math.Sin(angle);
                        rolls[i * 2 + side] = Wrap(rolls[i * 2 + side] + rolling * h / a.Radius);
                    }
                }
                next.CopyTo(pose); changed = true; Steer = nextSteer; dt -= h; Jackknifed = false;
            }
            return true;
        } finally {
            // Publish once per call. Previously returned Units arrays and captured presentation states stay detached.
            if (changed) units = pose.ToArray();
        }
    }

    private void Derivative(ReadOnlySpan<RigUnitPose> pose, double speed, double steer, double rate, Span<PlanPoint> v, Span<double> w)
    {
        v[0] = PlanPoint.Forward(pose[0].Yaw) * speed;
        int start = 1;
        if (Profile.Steering == SteeringGeometry.Axle) w[0] = speed * Math.Tan(steer) / Profile.FrontLength;
        else {
            w[0] = (speed * Math.Sin(steer) + Profile.RearLength * rate) /
                (Profile.RearLength + Profile.FrontLength * Math.Cos(steer));
            w[1] = w[0] - rate;
            v[1] = v[0] - PlanPoint.Left(pose[0].Yaw) * (Profile.FrontLength * w[0])
                - PlanPoint.Left(pose[1].Yaw) * (Profile.RearLength * w[1]); start++;
        }
        for (int i = 0; i < Profile.Trailers.Length; i++) {
            int j = start + i; var t = Profile.Trailers[i];
            var hitchVelocity = v[j - 1] + PlanPoint.Left(pose[j - 1].Yaw) * (t.HitchX * w[j - 1]);
            w[j] = hitchVelocity.Dot(PlanPoint.Left(pose[j].Yaw)) / t.Length;
            v[j] = PlanPoint.Forward(pose[j].Yaw) * hitchVelocity.Dot(PlanPoint.Forward(pose[j].Yaw));
        }
    }

    internal RigWheelPose[] Wheels(double speed = 1)
    {
        Span<PlanPoint> v = stackalloc PlanPoint[units.Length];
        Span<double> w = stackalloc double[units.Length];
        Derivative(units, speed, Steer, 0, v, w); var result = new RigWheelPose[rolls.Length];
        for (int i = 0; i < Profile.Axles.Length; i++) {
            var a = Profile.Axles[i]; var unit = units[a.Unit];
            var f = PlanPoint.Forward(unit.Yaw); var n = PlanPoint.Left(unit.Yaw);
            for (int side = 0; side < 2; side++) {
                double y = (side == 0 ? 1 : -1) * a.Track * .5;
                var velocity = v[a.Unit] + (n * a.X - f * y) * w[a.Unit];
                double angle = a.Steered ? HalfTurn(Math.Atan2(velocity.Dot(n), velocity.Dot(f))) : 0;
                result[i * 2 + side] = new(a.Id, side == 0, unit.Axle + f * a.X + n * y, Wrap(unit.Yaw + angle), rolls[i * 2 + side]);
            }
        }
        return result;
    }

    internal RigState Capture() => new(Profile.Copy(), (RigUnitPose[])units.Clone(), Steer, (double[])rolls.Clone());
    internal VehicleKinematics Interpolated(RigState previous, double alpha, double maximumAlpha = 1)
    {
        if (previous == null || previous.Units.Length != units.Length || previous.Rolls.Length != rolls.Length) return this;
        alpha = Math.Clamp(alpha, 0, maximumAlpha);
        // The published state is exact: re-closing its joints would only add rounding to a vehicle at rest.
        if (alpha == 1) return this;
        // A turn on the spot is one cut, not a spin through the frames between.
        if (Math.Abs(Wrap(units[0].Yaw - previous.Units[0].Yaw)) > 2) return this;
        double Angle(double a, double b) => Wrap(a + Wrap(b - a) * alpha);
        var result = new VehicleKinematics(new RigState(Profile, new RigUnitPose[units.Length], 0, new double[rolls.Length]));
        result.Steer = Math.Clamp(previous.Steer + (Steer - previous.Steer) * alpha, -Profile.EquivalentSteerLimit, Profile.EquivalentSteerLimit);
        // Between two published poses the axle follows the arc that joins them, so the body points the way it travels.
        var chord = units[0].Axle - previous.Units[0].Axle;
        double turn = Wrap(units[0].Yaw - previous.Units[0].Yaw);
        var axle = Math.Abs(turn) < 1e-4 ? previous.Units[0].Axle + chord * alpha : previous.Units[0].Axle +
            PlanPoint.Forward(Math.Atan2(chord.Y, chord.X) + turn * (alpha - 1) * .5) * (chord.Length * Math.Sin(alpha * turn * .5) / Math.Sin(turn * .5));
        result.units[0] = new(axle, Angle(previous.Units[0].Yaw, units[0].Yaw));
        int start = 1;
        if (Profile.Steering == SteeringGeometry.Articulated) {
            double yaw = Wrap(result.units[0].Yaw - result.Steer);
            var joint = result.units[0].Axle - PlanPoint.Forward(result.units[0].Yaw) * Profile.FrontLength;
            result.units[1] = new(joint - PlanPoint.Forward(yaw) * Profile.RearLength, yaw); start++;
        }
        for (int i = 0; i < Profile.Trailers.Length; i++) {
            int j = start + i; var t = Profile.Trailers[i];
            double yaw = Angle(previous.Units[j].Yaw, units[j].Yaw);
            yaw = Wrap(result.units[j - 1].Yaw + Math.Clamp(Wrap(yaw - result.units[j - 1].Yaw), -t.MaxAngle, t.MaxAngle));
            var hitch = result.units[j - 1].Axle + PlanPoint.Forward(result.units[j - 1].Yaw) * t.HitchX;
            result.units[j] = new(hitch - PlanPoint.Forward(yaw) * t.Length, yaw);
        }
        for (int i = 0; i < rolls.Length; i++) result.rolls[i] = Angle(previous.Rolls[i], rolls[i]);
        return result;
    }
    internal static VehicleKinematics Restore(RigState state)
    {
        if (state == null || state.Profile == null || state.Units == null || state.Rolls == null || state.DriveGear is < -RigPathFollower.ParkingPasses - 1 or > RigPathFollower.ParkingPasses + 1 || state.DriveLeg < 0) throw new ArgumentException("Missing vehicle geometry state.");
        state.Profile.Validate();
        var rig = new VehicleKinematics(state.Profile, default, 0);
        if (state.Units.Length != rig.units.Length || state.Rolls.Length != rig.rolls.Length || !double.IsFinite(state.Steer) || Math.Abs(state.Steer) > state.Profile.EquivalentSteerLimit + 1e-12 ||
            state.Units.Any(p => !double.IsFinite(p.Axle.X) || !double.IsFinite(p.Axle.Y) || !double.IsFinite(p.Yaw)) || state.Rolls.Any(r => !double.IsFinite(r)))
            throw new ArgumentException("Invalid vehicle geometry state.");
        rig.units = (RigUnitPose[])state.Units.Clone(); rig.rolls = (double[])state.Rolls.Clone(); rig.Steer = state.Steer;
        // Reject disconnected saved joints rather than projecting corrupt data to a different physical position.
        int start = state.Profile.Steering == SteeringGeometry.Articulated ? 2 : 1;
        if (start == 2) {
            var frontJoint = rig.units[0].Axle - PlanPoint.Forward(rig.units[0].Yaw) * state.Profile.FrontLength;
            var rearJoint = rig.units[1].Axle + PlanPoint.Forward(rig.units[1].Yaw) * state.Profile.RearLength;
            if ((frontJoint - rearJoint).Length > 1e-5 || Math.Abs(Wrap(rig.units[0].Yaw - rig.units[1].Yaw - rig.Steer)) > 1e-6)
                throw new ArgumentException("Disconnected saved active joint.");
        }
        for (int i = 0; i < state.Profile.Trailers.Length; i++) {
            int j = start + i; var t = state.Profile.Trailers[i];
            var hitch = rig.units[j - 1].Axle + PlanPoint.Forward(rig.units[j - 1].Yaw) * t.HitchX;
            var axle = hitch - PlanPoint.Forward(rig.units[j].Yaw) * t.Length;
            if ((axle - rig.units[j].Axle).Length > 1e-5 || Math.Abs(Wrap(rig.units[j].Yaw - rig.units[j - 1].Yaw)) > t.MaxAngle)
                throw new ArgumentException("Disconnected saved passive joint.");
        }
        return rig;
    }

    internal static double Wrap(double angle) => Math.IEEERemainder(angle, 2 * Math.PI);
    private static double HalfTurn(double angle) => Math.IEEERemainder(angle, Math.PI);
}

/// <summary>Steady circular-path oracle from the forest-road text, front axle radius R1, all dimensions in metres.</summary>
internal static class ForestRoadSweptPath
{
    internal static double RearRadius(double frontRadius, double wheelbase, double rearHitch, double drawbar, double trailerWheelbase)
    {
        double[] values = [frontRadius, wheelbase, rearHitch, drawbar, trailerWheelbase];
        if (values.Any(v => !double.IsFinite(v) || v < 0) || frontRadius == 0) throw new ArgumentException("Invalid turning dimensions.");
        double square = frontRadius * frontRadius - wheelbase * wheelbase + rearHitch * rearHitch - drawbar * drawbar - trailerWheelbase * trailerWheelbase;
        return square < 0 ? double.NaN : Math.Sqrt(square);
    }
}
