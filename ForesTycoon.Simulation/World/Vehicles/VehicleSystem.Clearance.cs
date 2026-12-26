using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

// The traffic planner needs the displayed bounds, including the overhang beyond the bogie.
// Positions and half extents are world coordinates, so the traffic and yard poses can be compared directly.
internal readonly record struct RigBox(Vector3 Centre, Vector3 Forward, Vector3 Left, Vector3 Up, Vector3 Half)
{
    internal static RigBox At(PlanPoint pivot, double yaw, double front, double rear, double width, double z = 0)
    {
        Vector3 f = new((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0);
        var origin = new Vector3((float)pivot.X, (float)pivot.Y, (float)(z + width * .65));
        return new(origin + f * (float)((front + rear) / 2), f, new(-f.Y, f.X, 0), Vector3.UnitZ,
            new((float)((front - rear) / 2), (float)(width / 2), (float)(width * .65)));
    }

    private float Radius(Vector3 axis) => Math.Abs(Vector3.Dot(axis, Forward)) * Half.X +
        Math.Abs(Vector3.Dot(axis, Left)) * Half.Y + Math.Abs(Vector3.Dot(axis, Up)) * Half.Z;

    private bool Apart(in RigBox b, Vector3 axis) =>
        axis.LengthSquared > 1e-12f && Math.Abs(Vector3.Dot(b.Centre - Centre, axis)) >= Radius(axis) + b.Radius(axis);

    private bool EdgesApart(in RigBox b, Vector3 axis) => Apart(b, Vector3.Cross(axis, b.Forward)) ||
        Apart(b, Vector3.Cross(axis, b.Left)) || Apart(b, Vector3.Cross(axis, b.Up));

    // Separating axes of two boxes: six face normals and the nine edge cross products.
    internal bool Touches(in RigBox b)
    {
        if (Apart(b, Forward) || Apart(b, Left) || Apart(b, b.Forward) || Apart(b, b.Left) || Apart(b, Up)) return false;
        if (Up == Vector3.UnitZ && b.Up == Vector3.UnitZ) return true;
        return !Apart(b, b.Up) && !EdgesApart(b, Forward) && !EdgesApart(b, Left) && !EdgesApart(b, Up);
    }

    internal static bool Touch(ReadOnlySpan<RigBox> a, ReadOnlySpan<RigBox> b)
    {
        foreach (ref readonly var first in a)
            foreach (ref readonly var second in b)
                if (first.Touches(second)) return true;
        return false;
    }
}

sealed partial class Vehicle
{
    internal const string YardWait = "Szabad helyre vár a manőverhez";
    internal bool YardBlocked;
    internal int RoadBoxes(Span<RigBox> boxes, double ahead = 0, bool departing = false)
    {
        var rig = Kinematics;
        if (RoadRoute == null || RoadRoute.Last == 0) return 0;
        double at = RoutePosition + ahead;
        var (axle, yaw) = rig.Units[0];
        bool leaving = LocalCargo && RoutePosition % RoadRoute.Last == 0 &&
            (departing || TransportState is VehicleTransportState.Returning or VehicleTransportState.Hauling);
        if (leaving) {
            axle = GuidePoint(RoutePosition);
            var start = GuidePoint(RoutePosition + .01) - axle;
            yaw = Math.Atan2(start.Y, start.X);
        }
        if (ahead > 0) {
            var next = GuidePoint(at);
            var delta = next - GuidePoint(RoutePosition);
            axle += delta;
            var tangent = GuidePoint(at + .01) - GuidePoint(at - .01);
            if (SteeringDriver.Reversing) tangent *= -1;
            yaw += VehicleKinematics.Wrap(Math.Atan2(tangent.Y, tangent.X) - yaw) * Math.Min(1, ahead * 3);
        }
        var predictedAxle = axle;
        axle *= WorldScale.MetresToWorld;
        var model = SpecSource?.TruckModel ?? TruckGeometry.Standard;
        var map = SpecSource?.Terrain;
        float z = map == null ? RoadRoute.Sample(VehicleRoadRoute.Directed(at, RoadRoute.Last, out _)).Z : 0;
        var tractor = new RigUnitPose(axle, yaw).GroundFrame(map, z);
        var cab = !model.Articulated && CargoAmount > 0 ? model.Cab.Union(model.Cargo) : model.Cab;
        boxes[0] = cab.Place(tractor, model.Rear, model.RoadScale);
        if (!model.Articulated) return 1;
        var (scale, trailerScale, hitchBias) = model.Scales(Spec.ModelBinding ?? GameTuning.Default.Truck.ModelBinding, model.RoadScale);
        for (int i = 0; i < rig.Profile.Trailers.Length; i++) {
            var joint = rig.Profile.Trailers[i];
            bool last = i == rig.Profile.Trailers.Length - 1;
            double hitch = joint.HitchX * scale + (i == 0 ? hitchBias : 0);
            var pin = axle + PlanPoint.Forward(yaw) * hitch;
            double length = joint.Length * (last ? trailerScale : scale);
            double target = leaving ? yaw : rig.Units[i + 1].Yaw;
            if (ahead > 0 && !leaving) {
                // In a sweep, roll the trailing axle along its mean heading
                // over the estimated hitch displacement. Never snap to a lane.
                var old = rig.Units[i];
                var nextPin = predictedAxle + PlanPoint.Forward(yaw) * joint.HitchX;
                var travel = nextPin - (old.Axle + PlanPoint.Forward(old.Yaw) * joint.HitchX);
                target += 2 * Math.Atan2(travel.Dot(PlanPoint.Left(target)),
                    2 * joint.Length + travel.Dot(PlanPoint.Forward(target)));
                target = joint.Constrain(yaw, target);
                predictedAxle = nextPin - PlanPoint.Forward(target) * joint.Length;
            }
            yaw = target;
            if (last) {
                var frame = new RigUnitPose(pin, yaw).GroundFrame(map, z);
                var body = CargoAmount > 0 ? model.Trailer.Union(model.Cargo) : model.Trailer;
                boxes[i + 1] = body.Place(frame, model.Kingpin, model.RoadScale);
            } else {
                if (map != null) map.TryGetDrivingSurfaceZ(pin.X, pin.Y, out z);
                boxes[i + 1] = RigBox.At(pin, yaw, 0, -length, WorldScale.TruckWidth, z);
            }
            axle = pin - PlanPoint.Forward(yaw) * length;
        }
        return 1 + rig.Profile.Trailers.Length;
    }
}

sealed partial class VehicleSystem
{
    internal TruckGeometry TruckModel = TruckGeometry.Standard;
    internal TerrainMap Terrain;
    internal Func<FleetTruck, (Vector3 Centre, float Yaw, float Tile)?> TruckBay;

    private const int MaxRigBoxes = 5; // The tractor and up to four trailers supported by RigProfile.
    private const string RigWait = "A szerelvény elhaladására vár";
    private static bool OnRoad(Vehicle v) => v.Kinematics != null && !v.AtDepotGate &&
        !v.TransitArrived && !v.DockQueued && v.FleetOwner?.Parking != true;

    // The reversing driver yields to traffic already on the apron. Once clear, keep approaching
    // traffic outside the remaining sweep until the last corner of the trailer has passed.
    private void ProtectManoeuvre(Vehicle v, double dt)
    {
        var truck = v.FleetOwner;
        if (truck == null || v.RoadRoute == null || v.DockQueued || TruckBay == null ||
            !(truck.Manoeuvring || v.AtDepotGate && truck.Home.Move == default && v.TrafficLimit > 0) ||
            TruckBay(truck) is not { } bay) return;
        var (centre, yaw, tile) = bay;
        const int steps = 64;
        Span<RigBox> sweep = stackalloc RigBox[2 * (steps + 1)];
        Span<RigBox> road = stackalloc RigBox[MaxRigBoxes];
        int count = 0;
        foreach (var other in vehicles) {
            if (other == v || !OnRoad(other)) continue;
            var at = other.Kinematics.Units[0].Axle * WorldScale.MetresToWorld;
            if ((at - new PlanPoint(centre.X, centre.Y)).Length > (5 + other.CurrentSpeed * dt) * tile) continue;
            if (count == 0) {
                float start = (float)truck.Home.Move.Progress;
                var path = Depot.TruckPath(v, TruckModel, centre, yaw, tile, truck.Parking);
                for (int i = 0; i <= steps; i++) {
                    var pose = path(start + (1 - start) * i / steps);
                    int bodies = TruckModel.YardBoxes(pose, sweep[count..], v.Spec);
                    // Reserve a quarter metre for mirrors and the swing between samples.
                    const float gap = .25f * WorldScale.MetresToWorld;
                    for (int j = count; j < count + bodies; j++)
                        sweep[j] = sweep[j] with { Half = sweep[j].Half + new Vector3(gap, gap, 0) };
                    count += bodies;
                }
            }
            if (RigBox.Touch(sweep[..count], road[..other.RoadBoxes(road)])) {
                v.YardBlocked = true;
                Limit(v, 0, Vehicle.YardWait, -1, other);
            } else if (truck.Manoeuvring && !other.Broken && !Transferring(other)) {
                CheckPair(other, v, sweep[..count], dt);
            }
        }
    }

    // The loading apron is off-road. Turning the rig for the outgoing leg puts its tail
    // behind the dock, where the incoming pose gave following traffic a clear lane.
    private bool CanLeaveApron(Vehicle v)
    {
        if (!v.LocalCargo || v.Kinematics == null || v.Transit || v.RouteBlocked || v.Broken ||
            v.RoutePosition % (v.Route.Length - 1) != 0) return true;
        // Once loading is underway keep the bay until the transfer is complete.
        if (Transferring(v) && !(v.TransportState == VehicleTransportState.Loading && v.CargoAmount == 0)) return true;
        Span<RigBox> rig = stackalloc RigBox[MaxRigBoxes], road = stackalloc RigBox[MaxRigBoxes];
        rig = rig[..v.RoadBoxes(rig, departing: true)];
        foreach (var other in vehicles) {
            if (other == v || !OnRoad(other) || Transferring(other)) continue;
            if (other.LocalCargo && other.RoutePosition % (other.Route.Length - 1) == 0) continue;
            if ((other.Kinematics.Units[0].Axle - v.Kinematics.Units[0].Axle).Length > 4 * v.MetresPerTile) continue;
            if (!RigBox.Touch(rig, road[..other.RoadBoxes(road)])) continue;
            Limit(v, 0, RigWait, -1, other);
            return false;
        }
        return true;
    }

    private IEnumerable<int> CheckClearance(double dt)
    {
        foreach (var v in vehicles) {
            ProtectManoeuvre(v, dt);
            if (!OnRoad(v) || v.Broken || v.RouteBlocked || Transferring(v) || v.TrafficLimit <= v.RoutePosition) continue;
            foreach (var other in vehicles) {
                if (other == v || !OnRoad(other)) continue;
                if ((other.Kinematics.Units[0].Axle - v.Kinematics.Units[0].Axle).Length > (4 + v.CurrentSpeed * dt) * v.MetresPerTile) continue;
                CheckPair(v, other, dt);
                yield return 1;
            }
        }
    }

    private static void CheckPair(Vehicle v, Vehicle other, double dt)
    {
        Span<RigBox> fixedBoxes = stackalloc RigBox[MaxRigBoxes];
        CheckPair(v, other, fixedBoxes[..other.RoadBoxes(fixedBoxes)], dt);
        // Leave space behind a loading truck for its trailer when it turns to depart.
        if (other.LocalCargo && other.TransportState == VehicleTransportState.Loading && other.CargoAmount > 0)
            CheckPair(v, other, fixedBoxes[..other.RoadBoxes(fixedBoxes, departing: true)], dt);
    }

    private static void CheckPair(Vehicle v, Vehicle other, ReadOnlySpan<RigBox> fixedBoxes, double dt)
    {
        Span<RigBox> moving = stackalloc RigBox[MaxRigBoxes];
        moving = moving[..v.RoadBoxes(moving)];
        // Vehicles already sharing a spawn point have to be able to separate.
        if (moving.IsEmpty || fixedBoxes.IsEmpty || RigBox.Touch(moving, fixedBoxes)) return;
        double end = v.RoadRoute.Last - v.RoutePosition % v.RoadRoute.Last;
        double reach = Math.Min(end - 1e-5, Math.Min(v.TrafficLimit - v.RoutePosition, Math.Max(.40, v.CurrentSpeed * dt + .10)));
        if (reach <= 0) return;
        for (double d = .08; d < reach + .08; d += .08) {
            v.RoadBoxes(moving, Math.Min(d, reach));
            if (!RigBox.Touch(moving, fixedBoxes)) continue;
            Limit(v, Math.Min(d, reach) - .10, RigWait, -1, other);
            return;
        }
    }
}
