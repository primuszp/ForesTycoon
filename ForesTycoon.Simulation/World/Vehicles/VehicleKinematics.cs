using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal enum SteeringGeometry { Axle, Articulated, Tracked }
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
internal sealed record RigTrailer(double HitchX, double Length, double MaxAngle)
{
    internal double Constrain(double parent, double yaw) =>
        VehicleKinematics.Wrap(parent + Math.Clamp(VehicleKinematics.Wrap(yaw - parent), -MaxAngle, MaxAngle));
}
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
        if (Steering == SteeringGeometry.Tracked && (Axles.Any(a => a.Steered) || Trailers.Length != 0 ||
            !Axles.Any(a => a.X > 0) || !Axles.Any(a => a.X < 0)))
            throw new ArgumentException("Tracks need front and rear supports.");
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
            if (Steering == SteeringGeometry.Tracked) return FrontLength / Math.Tan(MaxSteer);
            if (Steering == SteeringGeometry.Articulated) return (RearLength + FrontLength * Math.Cos(MaxSteer)) / Math.Sin(MaxSteer);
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
    internal int SupportGroup(RigAxle axle) => Steering == SteeringGeometry.Articulated ? axle.Unit :
        axle.Unit > 0 ? 1 + axle.Unit : axle.Steered || Steering == SteeringGeometry.Tracked && axle.X > 0 ? 0 : 1;

    // At constant yaw rate each passive hitch needs R sin(angle) + hitchX cos(angle)
    // metres to reach its trailing axle. Reserve some lock for entry and recovery.
    internal double CornerRadius {
        get {
            double radius = MinimumRadius * 1.15, loss = 0;
            foreach (var t in Trailers) {
                double angle = .8 * t.MaxAngle;
                double needed = Math.Max(0, (t.Length - t.HitchX * Math.Cos(angle)) / Math.Sin(angle));
                radius = Math.Max(radius, Math.Sqrt(Math.Max(0, needed * needed + loss)));
                loss += t.Length * t.Length - t.HitchX * t.HitchX;
            }
            return radius;
        }
    }

    // Give the steering enough road to unwind before accelerating out of a bend.
    internal double PreviewDistance(double speed) =>
        Math.Max(MinimumRadius, Math.Abs(speed) * EquivalentSteerLimit / SteerRate);

    // The inner Ackermann wheel reaches its mechanical stop before the equivalent bicycle wheel does.
    internal double EquivalentSteerLimit => Steering == SteeringGeometry.Axle ? Math.Atan(FrontLength / MinimumRadius) : MaxSteer;
}

internal readonly record struct RigUnitPose(PlanPoint Axle, double Yaw)
{
    internal Matrix4 GroundFrame(TerrainMap map, float elevation = 0)
    {
        float x = (float)Axle.X, y = (float)Axle.Y;
        if (map == null) return Matrix4.CreateRotationZ((float)Yaw) * Matrix4.CreateTranslation(x, y, elevation + .025f);
        map.TryGetDrivingSurfaceZ(x, y, out float z);
        Vector3 forward = new((float)Math.Cos(Yaw), (float)Math.Sin(Yaw), 0);
        Vector3 left = new(-forward.Y, forward.X, 0);
        const float span = .5f;
        if (map.TryGetDrivingSurfaceZ(x + forward.X * span, y + forward.Y * span, out float front) &&
            map.TryGetDrivingSurfaceZ(x - forward.X * span, y - forward.Y * span, out float rear)) forward.Z = (front - rear) / (2 * span);
        if (map.TryGetDrivingSurfaceZ(x + left.X * span, y + left.Y * span, out float side) &&
            map.TryGetDrivingSurfaceZ(x - left.X * span, y - left.Y * span, out float other)) left.Z = (side - other) / (2 * span);
        return Support(Yaw, forward.Z, left.Z, new(x, y, z + .025f));
    }

    internal static Matrix4 Support(double yaw, float grade, float bank, Vector3 at)
    {
        var forward = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), grade);
        var up = Vector3.Cross(forward, new(-forward.Y, forward.X, bank)).Normalized();
        forward.Normalize();
        return new(new Vector4(forward, 0), new Vector4(Vector3.Cross(up, forward), 0), new Vector4(up, 0), new Vector4(at, 1));
    }
}
internal readonly record struct RigWheelPose(string AxleId, bool Left, PlanPoint Position, double Yaw, double Roll);
// Both frames pitch around the same physical joint. Body roll is independent
// on each side of the joint, leaving all wheel hubs on the sampled terrain.
internal readonly record struct SuspensionPose(float Heave, float Pitch, float FrontRoll, float RearRoll)
{
    internal (Matrix4 Front, Matrix4 Rear) Apply(Matrix4 front, Matrix4 rear, Vector3 pivot, float scale)
    {
        if (this == default) return (front, rear);
        var origin = Matrix4.CreateTranslation(-pivot);
        var tilt = Matrix4.CreateRotationY(-Pitch) * Matrix4.CreateTranslation(pivot);
        var lift = Matrix4.CreateTranslation(0, 0, Heave * scale);
        return (origin * Matrix4.CreateRotationX(FrontRoll) * tilt * front * lift,
            origin * Matrix4.CreateRotationX(RearRoll) * tilt * rear * lift);
    }
}

internal sealed record RigState(RigProfile Profile, RigUnitPose[] Units, double Steer, double[] Rolls, int DriveGear = 0, long DriveLeg = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WheelSuspension[] Suspension = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double RideSpeed = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double AppliedSpeed = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int TurnPhase = 0);

/// <summary>Low-speed planar no-slip model. No renderer, tile scale or road sampling participates in these constraints.</summary>
internal sealed class VehicleKinematics
{
    internal RigProfile Profile { get; }
    internal RigAppearance? WheelFit { get; set; }
    private double? guidedTrailerCurvature;
    private RigUnitPose[] units;
    private double[] rolls;
    private WheelSuspension[] suspension;
    private double rideSpeed;
    private int turnPhase;
    internal bool Turning => turnPhase != 0;
    internal bool NeedsTurn(double heading) => Turning || Math.Abs(Wrap(heading - units[0].Yaw)) > 1.86;
    internal void CancelTurn() => turnPhase = 0;
    internal ReadOnlySpan<WheelSuspension> Suspension => suspension;
    internal double DriveSlip {
        get {
            if (suspension == null) return 0;
            double sum = 0;
            int driven = 0;
            for (int i = 0; i < suspension.Length; i++) {
                if (Profile.SupportGroup(Profile.Axles[i / 2]) >= 2) continue;
                sum += Math.Max(0, suspension[i].Slip);
                driven++;
            }
            return sum / driven;
        }
    }
    internal double Steer { get; private set; }
    // The joint may reach its stop and start straightening again within the same simulation step.
    internal bool JointLimited { get; private set; }
    internal IReadOnlyList<RigUnitPose> Units => units;
    internal bool Jackknifed { get; private set; }
    private VehicleKinematics(RigState state)
    {
        Profile = state.Profile; units = state.Units; rolls = state.Rolls; Steer = state.Steer;
        suspension = state.Suspension; rideSpeed = state.RideSpeed; turnPhase = state.TurnPhase;
    }
    internal static VehicleKinematics FromPresentation(RigState state) => new(state);
    internal RigState CapturePresentation() => new(Profile, (RigUnitPose[])units.Clone(), Steer, (double[])rolls.Clone(),
        Suspension: (WheelSuspension[])suspension?.Clone(), RideSpeed: rideSpeed, TurnPhase: turnPhase);

    internal VehicleKinematics(RigProfile profile, PlanPoint axle, double yaw)
    {
        profile.Validate(); Profile = profile.Copy();
        if (!double.IsFinite(axle.X) || !double.IsFinite(axle.Y) || !double.IsFinite(yaw)) throw new ArgumentException("Invalid vehicle pose.");
        units = new RigUnitPose[(profile.Steering == SteeringGeometry.Articulated ? 2 : 1) + profile.Trailers.Length];
        rolls = new double[profile.Axles.Length * 2];
        AlignUnits(axle, yaw);
    }

    // A prescribed manoeuvre supplies both headings. Rates are per signed metre
    // of tractor travel so the same path can be rolled in either direction.
    internal void AimOnTrack(double distance, double turn, double swing)
    {
        if (Math.Abs(distance) < 1e-6) return;
        Steer = Math.Clamp(Math.Atan(Profile.FrontLength * turn / distance), -Profile.EquivalentSteerLimit, Profile.EquivalentSteerLimit);
        guidedTrailerCurvature = swing / distance;
    }

    internal double MoveOnTrack(PlanPoint next, double? facing = null, double? articulation = null)
    {
        var delta = next - units[0].Axle;
        double distance = delta.Length;
        if (distance <= 0 && facing == null) return 0;
        double yaw = facing ?? Math.Atan2(delta.Y, delta.X);
        if (articulation.HasValue && Profile.Steering == SteeringGeometry.Axle && Profile.Trailers.Length == 1) {
            var joint = Profile.Trailers[0];
            double trailer = joint.Constrain(yaw, yaw + articulation.Value);
            double turn = Wrap(yaw - units[0].Yaw), swing = Wrap(trailer - units[1].Yaw);
            double signed = delta.Dot(PlanPoint.Forward(units[0].Yaw + turn * .5));
            if (Math.Abs(signed) > 1e-6) {
                AimOnTrack(signed, turn, swing);
                Span<RigUnitPose> mid = stackalloc RigUnitPose[2];
                mid[0] = new(default, units[0].Yaw + turn * .5);
                mid[1] = new(default, units[1].Yaw + swing * .5);
                Span<PlanPoint> v = stackalloc PlanPoint[2];
                Span<double> w = stackalloc double[2];
                Derivative(mid, signed, Steer, 0, v, w, guidedTrailerCurvature);
                SpinWheels(mid, v, w, 1);
            }
            units[0] = new(next, yaw);
            var pin = next + PlanPoint.Forward(yaw) * joint.HitchX;
            units[1] = new(pin - PlanPoint.Forward(trailer) * joint.Length, trailer);
            return distance;
        }
        guidedTrailerCurvature = null;
        if (Profile.Steering == SteeringGeometry.Axle && units.Length == 1) {
            double turn = Wrap(yaw - units[0].Yaw);
            if (distance > 1e-6) Steer = Math.Clamp(Math.Atan(Profile.FrontLength * turn / distance), -Profile.MaxSteer, Profile.MaxSteer);
            Publish([new(next, Wrap(yaw))]);
            return distance;
        }
        AlignUnits(next, yaw);
        Steer = 0; Jackknifed = false;
        for (int i = 0; i < Profile.Axles.Length; i++) {
            double angle = distance / Profile.Axles[i].Radius;
            if (facing != null && delta.Dot(PlanPoint.Forward(facing.Value)) < 0) angle = -angle;
            rolls[2 * i] = Wrap(rolls[2 * i] + angle);
            rolls[2 * i + 1] = Wrap(rolls[2 * i + 1] + angle);
        }
        return distance;
    }

    internal double TurnPerMetre => Math.Min(.35, 1 / Profile.MinimumRadius);

    // Turn back onto the outbound tangent before advancing the route clock.
    // The sign selects the turning side. The axle and hitch geometry decide when to change lock.
    internal bool TurnOut(PlanPoint start, double heading, double travel, double dt, bool fromShoulder = false, TerrainMap apron = null, int side = 0)
    {
        var front = units[0];
        double error = Wrap(heading - front.Yaw);
        if (!Turning) {
            if (travel <= 0 || !NeedsTurn(heading)) return false;
            // From the roadside, the shorter swing is on the side of the
            // parked car. A slight angle to the verge must not reverse the lock.
            double sideOffset = (front.Axle - start).Dot(PlanPoint.Left(heading));
            turnPhase = fromShoulder && Math.Abs(error) > 2.7 && Math.Abs(sideOffset) > Profile.CornerRadius
                ? Math.Sign(sideOffset) : Math.Sign(error);
            if (side != 0) turnPhase = side;
            else if (apron != null && Math.Abs(error) > 2.7) {
                // In the outbound frame the main loop lies to the left for
                // positive lock. Pick its side once, before the first roll.
                bool Blocked(int way) {
                    var offset = PlanPoint.Left(heading) * (way * apron.TileWidth / WorldScale.MetresToWorld);
                    var back = PlanPoint.Forward(heading) * (apron.TileWidth / WorldScale.MetresToWorld);
                    for (int i = 0; i <= 1; i++) {
                        var at = (start + offset - back * i) * WorldScale.MetresToWorld;
                        if (!apron.TryGetTileCoordinates(at.X, at.Y, out int x, out int y, out _, out _) ||
                            apron.IsBuildingTile(x * apron.TilesPerSide + y)) return true;
                    }
                    return false;
                }
                if (Blocked(turnPhase) && !Blocked(-turnPhase)) turnPhase = -turnPhase;
            }
        }
        if (travel <= 0) return true;
        side = Math.Sign(turnPhase);
        double radius = Profile.CornerRadius;
        double ds = Math.Min(travel, dt * Math.Min(3, Math.Sqrt(1.2 * radius)));
        var offset = front.Axle - start;
        double cross = offset.Dot(PlanPoint.Left(heading));
        double along = offset.Dot(PlanPoint.Forward(heading));
        // Swing out until the return circle will touch the exit lane. Allow for the
        // distance the vehicle rolls while the steering changes from lock to lock.
        double lead = Math.Min(.5 * radius, ds / dt * Math.Abs(Steer) / Profile.SteerRate);
        if (Math.Abs(turnPhase) == 1 && side * cross + radius * Math.Cos(error) >= radius - lead)
            turnPhase = 2 * side;
        if (Math.Abs(turnPhase) == 2 && Math.Abs(error) < .35) turnPhase = 3 * side;
        double curvature = (Math.Abs(turnPhase) == 1 ? -side : side) / radius;
        if (Math.Abs(turnPhase) == 3) {
            if (along >= -.1) { turnPhase = 0; return false; }
            double ahead = Math.Max(2, radius * .75);
            var target = PlanPoint.Forward(heading) * ahead - PlanPoint.Left(heading) * cross;
            curvature = Math.Clamp(2 * target.Dot(PlanPoint.Left(front.Yaw)) / target.Dot(target), -1 / radius, 1 / radius);
        }
        Roll(ds, ds * curvature, dt);
        return true;
    }

    // Guide positions refer to the front axle even in reverse. Look beyond the leading
    // bogie when backing out so that its tyres, rather than the cab, lead through the bend.
    internal void Follow(PlanPoint next, double heading, double maxStep, double dt, PlanPoint? preview = null)
    {
        if (maxStep <= 0 || dt <= 0) return;
        var forward = PlanPoint.Forward(heading);
        bool reverse = Math.Cos(heading - units[0].Yaw) < -.3;
        bool rear = reverse && Profile.Steering == SteeringGeometry.Articulated;
        var lead = units[rear ? 1 : 0];
        double distance = Math.Clamp((next - units[0].Axle).Dot(forward), 0, maxStep);
        double ds = reverse ? -distance : distance;
        double lookahead = Math.Clamp(maxStep / dt * .55, 2.5, 7);
        var to = (preview ?? next + forward * (lookahead + (rear ? Profile.FrontLength + Profile.RearLength : 0))) - lead.Axle;
        double curvature = 2 * to.Dot(PlanPoint.Left(lead.Yaw)) / Math.Max(.01, to.Dot(to));
        Roll(ds, ds * curvature, dt);
    }

    // Invert the articulated yaw equation for the leading frame. Limit joint travel
    // by distance as well as by time so changing lock never pivots a stopped machine.
    internal double SteeringCommand(double ds, double curvature)
    {
        if (Profile.Steering != SteeringGeometry.Articulated) return Math.Atan(Profile.FrontLength * curvature);
        double c = Math.Cos(Steer), s = Math.Sin(Steer);
        double f = Profile.FrontLength, r = Profile.RearLength;
        double yaw = ds * curvature;
        double bend = ds > 0 ? (yaw * (r + f * c) - ds * s) / r :
            (ds * s - yaw * (r + f * c)) / (f * c);
        double limit = .32 * Math.Abs(ds);
        return Steer + Math.Clamp(bend, -limit, limit);
    }

    internal void Roll(double ds, double turn, double dt)
    {
        if (dt <= 0 || Math.Abs(ds) <= 1e-10) return;
        double command = SteeringCommand(ds, turn / ds);
        JointLimited = Profile.Steering == SteeringGeometry.Articulated && Math.Abs(command) >= Profile.MaxSteer;
        Advance(ds / dt, command, dt);
    }

    // A crane can work with 10 cm of positioning tolerance. Keep the actual pose
    // instead of making another full forward/reverse pass to gain a centimetre.
    internal bool BesideLanding(PlanPoint front, double yaw)
    {
        if (Profile.Steering != SteeringGeometry.Articulated || (units[0].Axle - front).Length > .1) return false;
        var rear = front - PlanPoint.Forward(yaw) * (Profile.FrontLength + Profile.RearLength);
        return (units[1].Axle - rear).Length <= .1 && Math.Abs(Steer) < .04;
    }

    /// <summary>Puts the rig on its standing place over the last step or two: a rolling wheel never ends exactly on a
    /// mark. Getting near is <see cref="RigPathFollower.Park"/>'s work.</summary>
    internal bool Settle(PlanPoint axle, double yaw, double maxStep, double maxTurn)
    {
        var way = axle - units[0].Axle;
        double turn = Wrap(yaw - units[0].Yaw);
        bool there = way.Length <= maxStep + 1e-9 && Math.Abs(turn) <= maxTurn + 1e-9;
        if (Profile.Steering == SteeringGeometry.Articulated) {
            // Only close a rolling approach. Never slide or yaw a frame into place while stopped.
            if (!there || Math.Abs(Steer) > maxTurn || Math.Abs(turn) + Math.Abs(Steer) > .4 * way.Length + 1e-9) return false;
            Publish([new(axle, Wrap(yaw)), new(axle - PlanPoint.Forward(yaw) * (Profile.FrontLength + Profile.RearLength), Wrap(yaw))]);
            Steer = 0;
            return true;
        }
        var pose = (RigUnitPose[])units.Clone();
        pose[0] = there ? new(axle, Wrap(yaw)) :
            new(way.Length <= maxStep ? axle : pose[0].Axle + way * (maxStep / way.Length), Wrap(pose[0].Yaw + Math.Clamp(turn, -maxTurn, maxTurn)));
        Publish(pose); Steer = 0;
        return there;
    }

    /// <summary>Moves the whole rig towards a place, its trailers still on their hitches; true once all of it stands in line there.</summary>
    internal bool SettleInLine(PlanPoint axle, double yaw, double maxStep, double maxTurn)
    {
        var way = axle - units[0].Axle;
        bool there = way.Length <= maxStep + 1e-9;
        var pose = (RigUnitPose[])units.Clone();
        pose[0] = new(there ? axle : units[0].Axle + way * (maxStep / way.Length), Turned(units[0].Yaw));
        for (int i = 0, first = pose.Length - Profile.Trailers.Length; i < Profile.Trailers.Length; i++) {
            var t = Profile.Trailers[i]; var before = pose[first + i - 1];
            double heading = Turned(units[first + i].Yaw);
            pose[first + i] = new(before.Axle + PlanPoint.Forward(before.Yaw) * t.HitchX - PlanPoint.Forward(heading) * t.Length, heading);
        }
        Publish(pose); Steer = 0;
        return there;

        double Turned(double from)
        {
            double turn = Wrap(yaw - from);
            if (Math.Abs(turn) > maxTurn + 1e-9) there = false;
            return Wrap(from + Math.Clamp(turn, -maxTurn, maxTurn));
        }
    }

    // Resolve each contact in metres, then transfer weight between bogies and across
    // the track. Only the sprung frames move relative to the terrain, not the tyres.
    internal void UpdateSuspension(TerrainMap map, RigUnitPose before, double dt, double emptyMass, double mass,
        Func<int, float> trafficability, double response)
    {
        if (dt <= 0 || emptyMass <= 0 || mass <= 0) return;
        const double scale = WorldScale.MetresToWorld, g = VehicleDynamics.Gravity;
        var front = units[0];
        double speed = (front.Axle - before.Axle).Dot(PlanPoint.Forward(front.Yaw)) / dt;
        // Filter acceleration over the tyre response time. Differencing successive
        // slip-limited speeds directly caused alternating spin and braking on mud.
        double acceleration = Math.Clamp((speed - rideSpeed) / (.22 + dt), -3, 3);
        rideSpeed = Math.Clamp(rideSpeed + acceleration * dt, -100, 100);
        double lateral = Math.Clamp(speed * Wrap(front.Yaw - before.Yaw) / dt, -4, 4);
        Span<double> heights = stackalloc double[rolls.Length];
        Span<double> soft = stackalloc double[rolls.Length];
        Span<int> count = stackalloc int[2 + Profile.Trailers.Length];
        Span<double> level = stackalloc double[count.Length];
        count.Clear(); level.Clear();
        int lastTile = -1;
        double mud = 0;
        for (int i = 0; i < rolls.Length; i++) {
            var a = Profile.Axles[i / 2];
            var at = Hub(units[a.Unit], a, i) * scale;
            heights[i] = map.TryGetDrivingSurfaceZ(at.X, at.Y, out var z) ? z / scale : suspension?[i].Ground ?? 0;
            int group = Profile.SupportGroup(a);
            count[group]++;
            level[group] += heights[i];
            soft[i] = 0;
            if (trafficability == null || response <= 0 || Math.Abs(speed) < .001 ||
                !map.TryGetTileCoordinates(at.X, at.Y, out int u, out int v, out _, out _)) continue;
            int tile = u * map.TilesPerSide + v;
            if (lastTile != tile) {
                lastTile = tile;
                mud = map.IsRoadTile(tile) && map.GetRoadPaving(tile) != RoadPaving.Dirt ? 0 :
                    Math.Clamp(1 - trafficability(tile), 0, 1) * Math.Min(1, response / .65);
            }
            soft[i] = mud;
        }
        if (count[0] == 0 || count[1] == 0) return;
        bool articulated = Profile.Steering == SteeringGeometry.Articulated;
        double length = Profile.FrontLength + (articulated ? Profile.RearLength : 0);
        double grade = (level[0] / count[0] - level[1] / count[1]) / length;
        double weight = mass * g / Math.Sqrt(1 + grade * grade);
        double payload = Math.Clamp(1 - emptyMass / mass, 0, 1);
        // Fixed centres of mass for the empty chassis and payload. A semi carries
        // part of its cargo at the kingpin, a drawbar trailer on its own axles.
        double trailerTare = Profile.Trailers.Length == 0 ? 0 : .36;
        double trailerLoad = Profile.Trailers.Length switch { 0 => 0, 1 => .72, _ => 1 };
        double towed = trailerTare * (1 - payload) + trailerLoad * payload;
        double frontTare = articulated ? .56 : .46;
        double cg = 1.25 + .8 * payload;
        double frontShare = ((1 - trailerTare) * frontTare * (1 - payload) + (1 - trailerLoad) * .14 * payload) / (1 - towed);
        frontShare = Math.Clamp(frontShare - cg * (grade + acceleration / g) / length, .12, .88);
        double demand = VehicleDynamics.DefaultRollingDirt + Math.Sign(speed) * (grade + acceleration / g);
        bool initial = suspension == null;
        suspension ??= new WheelSuspension[rolls.Length];
        for (int i = 0; i < rolls.Length; i++) {
            var a = Profile.Axles[i / 2];
            double cross = (heights[i & ~1] - heights[i | 1]) / a.Track;
            double transfer = Math.Clamp(cg * (cross + lateral / g) / a.Track, -.42, .42);
            double split = 1 + ((i & 1) == 0 ? -2 : 2) * transfer;
            int group = Profile.SupportGroup(a);
            double share = group < 2 ? (1 - towed) * (group == 0 ? frontShare : 1 - frontShare) : towed / Profile.Trailers.Length;
            double tare = group < 2 ? (1 - trailerTare) * (group == 0 ? frontTare : 1 - frontTare) : trailerTare / Profile.Trailers.Length;
            double load = weight * share * split / count[group];
            double preload = emptyMass * g * tare / count[group];
            var wheel = VehicleDynamics.Spring(initial ? null : suspension[i], heights[i], preload, load, dt);
            double slip = VehicleDynamics.MudSlip(soft[i], wheel.Newtons, preload, demand, weight / rolls.Length);
            if (group >= 2) slip = Math.Min(0, slip);
            double prior = initial ? 0 : suspension[i].Slip;
            suspension[i] = wheel with { Slip = soft[i] == 0 ? 0 : prior + (slip - prior) * dt / (.12 + dt) };
        }
    }

    internal (float Rise, float Roll) AxleRide(int group)
    {
        if (suspension == null) return default;
        double rise = 0, bank = 0;
        int count = 0;
        for (int i = 0; i < Profile.Axles.Length; i++) {
            var a = Profile.Axles[i];
            if (Profile.SupportGroup(a) != group) continue;
            double left = suspension[2 * i].Offset, right = suspension[2 * i + 1].Offset;
            rise += .5 * (left + right);
            bank += (left - right) / a.Track;
            count++;
        }
        return count == 0 ? default : ((float)(rise / count), (float)Math.Atan(bank / count));
    }

    internal SuspensionPose SprungBody()
    {
        if (suspension == null) return default;
        var front = AxleRide(0);
        var rear = AxleRide(1);
        bool hinged = Profile.Steering == SteeringGeometry.Articulated;
        double grade = (front.Rise - rear.Rise) / (Profile.FrontLength + (hinged ? Profile.RearLength : 0));
        double height = hinged ? front.Rise - grade * Profile.FrontLength : .5 * (front.Rise + rear.Rise);
        float bank = .5f * (front.Roll + rear.Roll);
        return new((float)height, (float)Math.Atan(grade), hinged ? front.Roll : bank, hinged ? rear.Roll : bank);
    }

    private static PlanPoint Hub(RigUnitPose unit, RigAxle axle, int index) =>
        unit.Axle + PlanPoint.Forward(unit.Yaw) * axle.X + PlanPoint.Left(unit.Yaw) * ((index & 1) == 0 ? .5 * axle.Track : -.5 * axle.Track);

    private void Spin(int index, double angle)
    {
        double slip = suspension?[index].Slip ?? 0;
        rolls[index] = Wrap(rolls[index] + angle * (slip < 0 ? 1 + slip : 1 / (1 - slip)));
    }

    private void Publish(RigUnitPose[] pose)
    {
        for (int i = 0; i < Profile.Axles.Length; i++) {
            var a = Profile.Axles[i]; var from = units[a.Unit]; var to = pose[a.Unit];
            for (int side = 0; side < 2; side++) {
                double rolled = (Hub(to, a, side) - Hub(from, a, side)).Dot(PlanPoint.Forward(from.Yaw + Wrap(to.Yaw - from.Yaw) * .5));
                Spin(i * 2 + side, rolled / a.Radius);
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
        if (speed == 0 && Profile.Steering == SteeringGeometry.Articulated) return true;
        guidedTrailerCurvature = null;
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
                SpinWheels(mid, v, w, h);
                next.CopyTo(pose); changed = true; Steer = nextSteer; dt -= h; Jackknifed = false;
            }
            return true;
        } finally {
            // Publish once per call. Previously returned Units arrays and captured presentation states stay detached.
            if (changed) units = pose.ToArray();
        }
    }

    private void Derivative(ReadOnlySpan<RigUnitPose> pose, double speed, double steer, double rate, Span<PlanPoint> v, Span<double> w,
        double? trailerCurvature = null)
    {
        v[0] = PlanPoint.Forward(pose[0].Yaw) * speed;
        int start = 1;
        if (Profile.Steering != SteeringGeometry.Articulated) w[0] = speed * Math.Tan(steer) / Profile.FrontLength;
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
            if (trailerCurvature is double curvature) {
                w[j] = speed * curvature;
                v[j] = hitchVelocity - PlanPoint.Left(pose[j].Yaw) * (t.Length * w[j]);
                continue;
            }
            w[j] = hitchVelocity.Dot(PlanPoint.Left(pose[j].Yaw)) / t.Length;
            v[j] = PlanPoint.Forward(pose[j].Yaw) * hitchVelocity.Dot(PlanPoint.Forward(pose[j].Yaw));
        }
    }

    private void SpinWheels(ReadOnlySpan<RigUnitPose> mid, ReadOnlySpan<PlanPoint> v, ReadOnlySpan<double> w, double dt)
    {
        for (int i = 0; i < Profile.Axles.Length; i++)
            for (int side = 0; side < 2; side++) {
                var wheel = WheelMotion(Profile.Axles[i], side, mid, v, w, WheelFit);
                Spin(i * 2 + side, wheel.RollRate * dt);
            }
    }

    // Resolve each wheel's velocity at its own hub. The equivalent axle of a
    // steered semi-trailer can be well ahead of the visible tandem. Its wheels
    // follow the kingpin velocity plus the trailer's rotation about that pin.
    private (double Angle, double RollRate) WheelMotion(RigAxle a, int side, ReadOnlySpan<RigUnitPose> pose,
        ReadOnlySpan<PlanPoint> v, ReadOnlySpan<double> w, RigAppearance? fit)
    {
        int j = a.Unit;
        var f = PlanPoint.Forward(pose[j].Yaw);
        var n = PlanPoint.Left(pose[j].Yaw);
        double x = a.X, y = (side == 0 ? 1 : -1) * a.Track * .5, radius = a.Radius;
        var origin = v[j];
        if (Profile.Steering == SteeringGeometry.Axle && Profile.Trailers.Length == 1 && fit is { TrailerLengthScale: > 0 } g) {
            const double metre = WorldScale.MetresToWorld;
            x *= g.LongScale / metre;
            if (j == 1 && a.Steered) {
                var t = Profile.Trailers[0];
                double pin = (t.HitchX * g.LongScale + g.HitchBias) / metre;
                origin = v[0] + PlanPoint.Left(pose[0].Yaw) * (pin * w[0]);
                x -= t.Length * g.TrailerLengthScale / metre;
            }
            if (g.TrackScale > 0) y *= g.TrackScale / metre;
            if (g.RadiusScale > 0) radius *= g.RadiusScale / metre;
        }
        var velocity = origin + (n * x - f * y) * w[j];
        double along = velocity.Dot(f), lateral = velocity.Dot(n);
        double angle = a.Steered ? HalfTurn(Math.Atan2(lateral, along)) : 0;
        if (j > 0 || Profile.Steering == SteeringGeometry.Axle) angle = Math.Clamp(angle, -Profile.MaxSteer, Profile.MaxSteer);
        return (angle, (along * Math.Cos(angle) + lateral * Math.Sin(angle)) / radius);
    }

    internal RigWheelPose[] Wheels(double speed = 1, RigAppearance? fit = null)
    {
        Span<PlanPoint> v = stackalloc PlanPoint[units.Length];
        Span<double> w = stackalloc double[units.Length];
        Derivative(units, speed, Steer, 0, v, w, guidedTrailerCurvature); var result = new RigWheelPose[rolls.Length];
        for (int i = 0; i < Profile.Axles.Length; i++) {
            var a = Profile.Axles[i]; var unit = units[a.Unit];
            for (int side = 0; side < 2; side++) {
                double angle = WheelMotion(a, side, units, v, w, fit ?? WheelFit).Angle;
                result[i * 2 + side] = new(a.Id, side == 0, Hub(unit, a, side), Wrap(unit.Yaw + angle), rolls[i * 2 + side]);
            }
        }
        return result;
    }

    internal RigState Capture() => CapturePresentation() with { Profile = Profile.Copy() };
    internal VehicleKinematics Interpolated(RigState previous, double alpha, double maximumAlpha = 1)
    {
        if (previous == null || previous.Units.Length != units.Length || previous.Rolls.Length != rolls.Length) return this;
        alpha = Math.Clamp(alpha, 0, maximumAlpha);
        // The published state is exact: re-closing its joints would only add rounding to a vehicle at rest.
        if (alpha == 1) return this;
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
            yaw = t.Constrain(result.units[j - 1].Yaw, yaw);
            var hitch = result.units[j - 1].Axle + PlanPoint.Forward(result.units[j - 1].Yaw) * t.HitchX;
            result.units[j] = new(hitch - PlanPoint.Forward(yaw) * t.Length, yaw);
        }
        for (int i = 0; i < rolls.Length; i++) result.rolls[i] = Angle(previous.Rolls[i], rolls[i]);
        if (suspension != null) {
            result.suspension = (WheelSuspension[])suspension.Clone();
            result.rideSpeed = rideSpeed;
            if (previous.Suspension?.Length == suspension.Length)
                for (int i = 0; i < suspension.Length; i++) {
                    var before = previous.Suspension[i];
                    result.suspension[i] = suspension[i] with {
                        Offset = before.Offset + (suspension[i].Offset - before.Offset) * Math.Min(1, alpha)
                    };
                }
        }
        return result;
    }
    internal static VehicleKinematics Restore(RigState state)
    {
        if (state == null || state.Profile == null || state.Units == null || state.Rolls == null || state.DriveGear is < -RigPathFollower.ParkingPasses - 1 or > RigPathFollower.ParkingPasses + 1 || state.DriveLeg < 0) throw new ArgumentException("Missing vehicle geometry state.");
        if (state.TurnPhase is < -3 or > 3 || !double.IsFinite(state.AppliedSpeed) || state.AppliedSpeed < 0) throw new ArgumentException("Invalid route speed.");
        state.Profile.Validate();
        var rig = new VehicleKinematics(state.Profile, default, 0);
        if (state.Units.Length != rig.units.Length || state.Rolls.Length != rig.rolls.Length || !double.IsFinite(state.Steer) || Math.Abs(state.Steer) > state.Profile.EquivalentSteerLimit + 1e-12 ||
            state.Units.Any(p => !double.IsFinite(p.Axle.X) || !double.IsFinite(p.Axle.Y) || !double.IsFinite(p.Yaw)) || state.Rolls.Any(r => !double.IsFinite(r)))
            throw new ArgumentException("Invalid vehicle geometry state.");
        if (state.Suspension is { } springs) {
            if (springs.Length != rig.rolls.Length ||
                !double.IsFinite(state.RideSpeed) || Math.Abs(state.RideSpeed) > 100 ||
                springs.Any(w => !double.IsFinite(w.Ground) || !(w.Offset is >= -.19 and <= .13) ||
                    !(w.Velocity is >= -6 and <= 6) || !(w.Newtons >= 0 && double.IsFinite(w.Newtons)) || !(w.Slip is >= -.4 and <= .4)))
                throw new ArgumentException("Invalid wheel suspension.");
            rig.suspension = (WheelSuspension[])springs.Clone();
            rig.rideSpeed = state.RideSpeed;
        }
        rig.turnPhase = state.TurnPhase;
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
