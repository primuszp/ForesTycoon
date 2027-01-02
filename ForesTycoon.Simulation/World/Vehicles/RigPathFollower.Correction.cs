using System;
using System.Collections.Generic;

namespace ForesTycoon;

internal readonly record struct SteeringStep(int Direction, double Angle);
internal sealed record PoseCorrection(SteeringStep[] Steps, int Index = 0, double Remaining = 1)
{
    internal void Validate(RigState rig)
    {
        CheckpointGuard.Require(rig != null && rig.Profile != null && Steps is { Length: > 0 and <= 32 } &&
            (uint)Index < Steps.Length && Remaining is > 0 and <= 1, "local steering manoeuvre");
        foreach (var s in Steps)
            CheckpointGuard.Require(s.Direction is -1 or 1 && Math.Abs(s.Angle) <= rig.Profile.EquivalentSteerLimit,
                "local steering command");
    }
}

internal sealed partial class RigPathFollower
{
    private sealed record SearchPose(VehicleKinematics State, SearchPose Parent, SteeringStep Step, int Depth, double Cost);

    // Hybrid A*: keep the continuous poses and hitch angles, quantise only the visited set.
    internal IEnumerable<int> Rejoin(PlanPoint target, double yaw, Func<VehicleKinematics, bool> clear,
        WorkResult<PoseCorrection> result)
    {
        if (Rig.Turning || !clear(Rig)) yield break;
        var open = new PriorityQueue<SearchPose, (double, int)>();
        var seen = new HashSet<(int X, int Y, int Yaw, int Steering, int Direction, long Joints)>();
        int order = 0;
        open.Enqueue(new(Rig, null, default, 0, 0), (0, order++));
        for (int n = 0; n < 4096 && open.TryDequeue(out var here, out _); n++) {
            if (n % 64 == 0) yield return 64;
            var pose = here.State.Units[0];
            var delta = pose.Axle - target;
            double error = VehicleKinematics.Wrap(pose.Yaw - yaw);
            if (here.Depth > 0 && delta.Length < .65 && Math.Abs(error) < .16 && Math.Abs(here.State.Steer) < .2) {
                var moves = new SteeringStep[here.Depth];
                for (var node = here; node.Parent != null; node = node.Parent) moves[node.Depth - 1] = node.Step;
                result.Value = new(moves);
                yield break;
            }
            if (here.Depth >= 32 || delta.Length > 20) continue;
            long joints = 0;
            for (int j = 1; j < here.State.Units.Count; j++)
                joints = joints * 128 + (int)Math.Round(VehicleKinematics.Wrap(here.State.Units[j].Yaw - pose.Yaw) * 12);
            if (!seen.Add(((int)Math.Round(delta.X * 2), (int)Math.Round(delta.Y * 2), (int)Math.Round(error * 12),
                (int)Math.Round(here.State.Steer * 10), here.Step.Direction, joints))) continue;
            for (int direction = 1; direction >= -1; direction -= 2)
                for (int turn = -1; turn <= 1; turn++) {
                    var next = VehicleKinematics.FromPresentation(here.State.CapturePresentation());
                    var move = new SteeringStep(direction, turn * Rig.Profile.EquivalentSteerLimit);
                    bool free = true;
                    for (int k = 0; k < 5; k++)
                        if (!next.Advance(direction, move.Angle, .2) || next.JointLimited || !clear(next)) { free = false; break; }
                    if (!free) continue;
                    double cost = here.Cost + (direction == 1 ? 1 : 1.25) + (direction * here.Step.Direction < 0 ? 2 : 0);
                    var front = next.Units[0];
                    double estimate = (front.Axle - target).Length + 2 * Math.Abs(VehicleKinematics.Wrap(front.Yaw - yaw));
                    open.Enqueue(new(next, here, move, here.Depth + 1, cost), (cost + estimate, order++));
                }
        }
    }

    internal double Correct(SteeringStep move, double seconds, bool finish)
    {
        if (gear != move.Direction) { gear = move.Direction; Stop(); return 0; }
        if (!Rig.Advance(move.Direction, move.Angle, seconds)) { Stop(); return 0; }
        AppliedSpeed = 1;
        if (finish) Rejoined();
        return seconds;
    }
    private void Rejoined() { Stop(); BlockedReason = null; gear = 1; }

    internal void SettleOnLane(PlanPoint place, double yaw, double dt)
    {
        if (Rig.SettleInLine(place, yaw, .5 * dt, .2 * dt)) Rejoined();
    }
}

sealed partial class Vehicle
{
    internal PoseCorrection Correction;
    private ulong? failedOn;

    // Rejoin the current route position, without skipping any traffic or cargo boundaries.
    internal IEnumerable<int> PlanCorrection(TerrainMap map)
    {
        if (Correction != null || failedOn == map.NavigationVersion || Kinematics == null || TrafficLimit <= RoutePosition) yield break;
        var origin = GuidePoint(RoutePosition);
        var tangent = GuidePoint(RoutePosition + .01) - origin;
        var result = new WorkResult<PoseCorrection>();
        foreach (int unit in SteeringDriver.Rejoin(origin, Math.Atan2(tangent.Y, tangent.X),
            candidate => InCorridor(map, candidate), result)) yield return unit;
        Correction = result.Value;
        if (Correction == null) failedOn = map.NavigationVersion;
    }

    // shortcut: with no way back onto the road by steering it is moved there bodily, slowly; replace it when a driver can go back to where he turned off.
    internal void SettleOnLane(double dt)
    {
        var origin = GuidePoint(RoutePosition);
        var tangent = GuidePoint(RoutePosition + .01) - origin;
        SteeringDriver.SettleOnLane(origin, Math.Atan2(tangent.Y, tangent.X), dt);
    }

    private bool InCorridor(TerrainMap map, VehicleKinematics candidate)
    {
        Span<RigBox> boxes = stackalloc RigBox[5];
        int count = RoadBoxes(boxes, candidate: candidate);
        int at = (int)Math.Round(VehicleRoadRoute.Directed(RoutePosition, RoadRoute.Last, out _));
        float half = RoadRoute.TileLength * .5f;
        for (int i = 0; i < count; i++) {
            var box = boxes[i];
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y += 2) {
                    var point = box.Centre + box.Forward * (x * box.Half.X) + box.Left * (y * box.Half.Y);
                    bool onRoad = false;
                    for (int j = Math.Max(0, at - 3); j <= Math.Min(RoadRoute.Last, at + 3); j++) {
                        if (!map.IsRoadTile(Route[j]) || map.IsRail(Route[j]) ||
                            !map.TryGetRoadTileCenter(Route[j], out var centre)) continue;
                        var d = point - centre;
                        if (Math.Abs(d.X) > half || Math.Abs(d.Y) > half) continue;
                        float verge = .5f * map.RoadWidth(Route[j]);
                        // Only the road crown is available, even on a cleared tile.
                        if (j > 0 && Fits(Route[j - 1]) || j < RoadRoute.Last && Fits(Route[j + 1])) {
                            onRoad = true;
                            break;
                        }
                        bool Fits(int adjacent) => Math.Abs(Route[j] - adjacent) == 1
                            ? Math.Abs(d.X) <= verge : Math.Abs(d.Y) <= verge;
                    }
                    if (!onRoad) return false;
                }
        }
        return true;
    }

    private void CorrectPose(TerrainMap map, double seconds)
    {
        Hold();
        while (seconds > 1e-8 && Correction is { } plan) {
            var move = plan.Steps[plan.Index];
            double dt = Math.Min(.2, Math.Min(seconds, plan.Remaining));
            var test = VehicleKinematics.FromPresentation(Kinematics.CapturePresentation());
            if (!test.Advance(move.Direction, move.Angle, dt) || test.JointLimited || !InCorridor(map, test)) {
                Correction = null;
                return;
            }
            if (!SpecSource.CorrectionAreaFree(this, test)) { Hold(); return; }
            bool done = plan.Remaining - dt < 1e-8, finish = done && plan.Index + 1 == plan.Steps.Length;
            double travelled = SteeringDriver.Correct(move, dt, finish);
            if (travelled <= 0) { Hold(); return; }
            Distance += travelled;
            var (surface, damage) = RoadUnderTruck();
            FuelUsed += VehicleDynamics.TractionFuel(Spec, Mass, move.Direction * RoadRoute.Grade(RoutePosition),
                surface, 1 - damage, travelled) + Spec.IdleFuelPerHour * dt / 3600;
            CurrentSpeed = SteeringDriver.AppliedSpeed / MetresPerTile;
            Correction = finish ? null : done ? new(plan.Steps, plan.Index + 1) : plan with { Remaining = plan.Remaining - dt };
            seconds -= dt;
        }
    }
}

sealed partial class VehicleSystem
{
    // Protect the remaining sweep before either driver moves. A stationary
    // vehicle in a parallel lane is harmless unless its actual body intersects.
    private void ProtectCorrection(Vehicle v, double dt)
    {
        var plan = v.Correction;
        var test = VehicleKinematics.FromPresentation(v.Kinematics.CapturePresentation());
        Span<RigBox> sample = stackalloc RigBox[MaxRigBoxes];
        Span<RigBox> parked = stackalloc RigBox[MaxRigBoxes];
        for (int i = plan.Index; i < plan.Steps.Length; i++) {
            var step = plan.Steps[i];
            for (double left = i == plan.Index ? plan.Remaining : 1; left > 1e-8; left -= .2) {
                if (!test.Advance(step.Direction, step.Angle, Math.Min(.2, left)) || test.JointLimited) return;
                int count = v.RoadBoxes(sample, candidate: test);
                for (int j = 0; j < count; j++)
                    sample[j] = sample[j] with { Half = sample[j].Half + new OpenTK.Mathematics.Vector3(.25f * WorldScale.MetresToWorld) };
                foreach (var other in vehicles) {
                    if (other == v || !OnRoad(other)) continue;
                    if (RigBox.Touch(sample[..count], parked[..other.RoadBoxes(parked)])) {
                        Limit(v, 0, Vehicle.YardWait, -1, other);
                        return;
                    }
                    if (!other.Broken && !Transferring(other)) CheckPair(other, v, sample[..count], dt);
                }
            }
        }
    }

    // Recheck the next physical pose after machines and earlier trucks move.
    internal bool CorrectionAreaFree(Vehicle v, VehicleKinematics candidate)
    {
        Span<RigBox> moving = stackalloc RigBox[MaxRigBoxes];
        Span<RigBox> parked = stackalloc RigBox[MaxRigBoxes];
        int count = v.RoadBoxes(moving, candidate: candidate);
        foreach (var other in vehicles)
            if (other != v && OnRoad(other) && RigBox.Touch(moving[..count], parked[..other.RoadBoxes(parked)])) return false;
        foreach (ref readonly var box in moving[..count]) {
            var centre = new PlanPoint(box.Centre.X, box.Centre.Y) * (1 / WorldScale.MetresToWorld);
            double radius = box.Half.Xy.Length / WorldScale.MetresToWorld + 5;
            if (Machines != null) foreach (var m in Machines)
                if (!m.InYard && m.Kinematics != null)
                    foreach (var unit in m.Kinematics.Units)
                        if ((centre - unit.Axle).Length < radius) return false;
            if (ServiceCars != null) foreach (var car in ServiceCars()) if ((centre - car).Length < radius) return false;
        }
        return true;
    }
}
