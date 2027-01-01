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
    // A resumed haul keeps its measured silhouette even if a different GLB is installed.
    internal TruckGeometry SavedBody;
    internal TruckGeometry BodyGeometry => SavedBody ?? SpecSource?.TruckModel ?? TruckGeometry.Standard;
    // A conservative sphere around the tractor axle. Its radius is valid for
    // every possible steering and hitch angle during this traffic step.
    private double? reachRadius;
    internal double ReachRadius => reachRadius ??= ComputeRadius();
    private double ComputeRadius()
    {
        var model = BodyGeometry;
        double Radius(BodyBounds body, float pivot) =>
            Vector3.ComponentMax(Vector3.Abs(body.Min - Vector3.UnitX * pivot),
                Vector3.Abs(body.Max - Vector3.UnitX * pivot)).Length * model.RoadScale;
        double radius = Radius(model.Articulated ? model.Cab : model.Cab.Union(model.Cargo), model.Rear);
        if (!model.Articulated) return radius;
        var (scale, _, bias) = model.Scales(Spec.ModelBinding ?? GameTuning.Default.Truck.ModelBinding, model.RoadScale);
        var joints = Kinematics.Profile.Trailers;
        double offset = 0;
        for (int i = 0; i < joints.Length; i++) {
            offset += Math.Abs(joints[i].HitchX * scale + (i == 0 ? bias : 0));
            if (i == joints.Length - 1)
                radius = Math.Max(radius, offset + Radius(model.Trailer.Union(model.Cargo), model.Kingpin));
            else {
                offset += joints[i].Length * scale;
                radius = Math.Max(radius, offset + WorldScale.TruckWidth);
            }
        }
        return radius;
    }

    internal const string YardWait = "Szabad helyre vár a manőverhez";
    internal bool YardBlocked;
    internal int RoadBoxes(Span<RigBox> boxes, double ahead = 0, bool departing = false, VehicleKinematics candidate = null)
    {
        var rig = candidate ?? Kinematics;
        if (RoadRoute == null || RoadRoute.Last == 0) return 0;
        double at = RoutePosition + ahead;
        var (axle, yaw) = rig.Units[0];
        bool leaving = LocalCargo && departing && RoutePosition % RoadRoute.Last == 0 && !rig.Turning;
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
        var model = BodyGeometry;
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

    // Snapshot once before trucks move. Includes vans still standing at a job.
    private readonly List<RigBox> carBodies = new();

    private void SnapshotCarBodies()
    {
        carBodies.Clear();
        if (Terrain == null || CarsOnRoad == null) return;
        foreach (var (car, _) in CarsOnRoad())
            if (car is Forester && car.Ride != null) {
                var pose = car.Ride.Units[0];
                carBodies.Add(car.BodyAt(Terrain, pose.Axle, pose.Yaw));
                if (car.Ride.Turning && car.Path.Length > 1)
                    ForestryLogistics.TurnaroundArc(Terrain, car, carBodies.Add);
            }
    }

    private const int MaxRigBoxes = 5; // The tractor and up to four trailers supported by RigProfile.
    private const string RigWait = "A szerelvény elhaladására vár";
    private static bool OnRoad(Vehicle v) => v.Kinematics != null && !v.AtDepotGate &&
        !v.TransitArrived && !v.DockQueued && v.FleetOwner?.Parking != true;

    private static bool Held(Vehicle v) => v.Traffic is { DockQueued: true, Reason: not null };

    /// <summary>Whether the truck is left undrawn: it is held in its bay, and another one works there, drives through or is held there before it.</summary>
    internal bool Hidden(Vehicle v)
    {
        if (!Held(v)) return false;
        if (v.RoadRoute == null || v.RoadRoute.Last == 0) return true;
        Span<RigBox> own = stackalloc RigBox[MaxRigBoxes], theirs = stackalloc RigBox[MaxRigBoxes];
        var mine = own[..v.RoadBoxes(own, candidate: v.Kinematics ?? v.Straight())];
        var at = v.GuidePoint(v.RoutePosition);
        foreach (var other in vehicles) {
            if (other == v || other.RoadRoute == null || other.RoadRoute.Last == 0 || other.AtDepotGate || other.FleetOwner?.Parking == true ||
                Held(other) && other.Id > v.Id || (other.GuidePoint(other.RoutePosition) - at).Length > 3 * v.MetresPerTile) continue;
            if (RigBox.Touch(mine, theirs[..other.RoadBoxes(theirs, candidate: other.Kinematics ?? other.Straight())])) return true;
        }
        return false;
    }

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
                var path = Depot.TruckPath(v, v.BodyGeometry, centre, yaw, tile, truck.Parking);
                for (int i = 0; i <= steps; i++) {
                    var pose = path(start + (1 - start) * i / steps);
                    int bodies = v.BodyGeometry.YardBoxes(pose, sweep[count..], v.Spec);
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

    private bool Adjoining(Vehicle a, Vehicle b)
    {
        static int Bay(Vehicle v) => v.Route[(int)Math.Round(VehicleRoadRoute.Directed(v.RoutePosition, v.Route.Length - 1, out _))];
        int one = Bay(a), two = Bay(b), size = Terrain?.Settings.TileRows ?? 0;
        return size > 0 && Math.Abs(one / size - two / size) + Math.Abs(one % size - two % size) == 1;
    }

    // The loading apron is off-road. Turning the rig for the outgoing leg puts its tail
    // behind the dock, where the incoming pose gave following traffic a clear lane.
    private bool CanLeaveApron(Vehicle v)
    {
        if (!v.LocalCargo || v.Kinematics == null || v.Transit || v.RouteBlocked || v.Broken ||
            v.RoutePosition % (v.Route.Length - 1) > .01) return true;
        // A rig can roll a few centimetres as its turn ends. ClaimZones
        // still queues it on the apron, so check re-entry over the same range.
        if (v.RoutePosition % (v.Route.Length - 1) > 0 && v.TrafficWait == 0) return true;
        // Once loading is underway keep the bay until the transfer is complete.
        if (Transferring(v) && !(v.TransportState == VehicleTransportState.Loading && v.CargoAmount == 0)) return true;
        Span<RigBox> rig = stackalloc RigBox[MaxRigBoxes], road = stackalloc RigBox[MaxRigBoxes];
        // A queued driver reappears in the incoming pose before starting
        // the turn. A clear outbound lane does not imply a clear trailer.
        Span<RigBox> incoming = stackalloc RigBox[MaxRigBoxes];
        incoming = incoming[..v.RoadBoxes(incoming)];
        rig = rig[..v.RoadBoxes(rig, departing: true)];
        foreach (var car in carBodies) {
            if (!RigBox.Touch(incoming, [car]) && !RigBox.Touch(rig, [car])) continue;
            Limit(v, 0, ServiceCarWait, -1);
            return false;
        }
        foreach (var other in vehicles) {
            if (other == v || !OnRoad(other)) continue;
            // Two rigs that turn round on adjoining bays sweep the same ground, though their end poses clear each other.
            if (other.LocalCargo && other.Kinematics.Turning && Adjoining(v, other)) {
                Limit(v, 0, RigWait, -1, other);
                return false;
            }
            // An empty truck waiting to load has no claim on the bay.
            if (Transferring(other) && !Working(other)) continue;
            if (other.LocalCargo && !other.Kinematics.Turning && !Transferring(other) &&
                other.RoutePosition % (other.Route.Length - 1) == 0) continue;
            if ((other.Kinematics.Units[0].Axle - v.Kinematics.Units[0].Axle).Length > 4 * v.MetresPerTile) continue;
            var occupied = road[..other.RoadBoxes(road)];
            if (!RigBox.Touch(rig, occupied) && !RigBox.Touch(incoming, occupied) || SqueezesPast(v, other)) continue;
            Limit(v, 0, RigWait, -1, other);
            return false;
        }
        return true;
    }

    // Route position stays fixed during a U-turn. Its tangent alone cannot predict
    // either the incoming cab or the path swept by the trailer on the apron.
    private RigBox[] turnSweep;
    // A through road has room for a queue on both sides of the bay.
    // End bays also need the sweep check because a turn can reach another road.
    internal bool ThroughBay(int tile)
    {
        int step = Terrain?.PassingAxis(tile) ?? 0;
        if (step == 0) return false;
        for (int i = 1; i < BayLine; i++)
            if (Terrain.PassingAxis(tile - i * step) != step || Terrain.PassingAxis(tile + i * step) != step) return false;
        return true;
    }
    /// <summary>Whether this rig has to turn round first; its swept arc is then checked here.</summary>
    private bool ProtectTurn(Vehicle v, double dt)
    {
        if (!v.LocalCargo || !OnRoad(v) || v.Transit || Transferring(v) || v.Broken ||
            v.Route.Length < 2 || v.RoutePosition % (v.Route.Length - 1) != 0 || v.TrafficLimit <= v.RoutePosition) return false;
        int dock = (int)VehicleRoadRoute.Directed(v.RoutePosition, v.Route.Length - 1, out _);
        bool through = ThroughBay(v.Route[dock]);
        var origin = v.GuidePoint(v.RoutePosition);
        var delta = v.GuidePoint(v.RoutePosition + .01) - origin;
        double yaw = Math.Atan2(delta.Y, delta.X);
        var front = v.Kinematics.Units[0];
        bool turning = v.Kinematics.Turning;
        if (!v.Kinematics.NeedsTurn(yaw)) return false;
        int count = 0, boxesPerPose = 0;
        Span<RigBox> road = stackalloc RigBox[MaxRigBoxes];
        foreach (var other in vehicles) {
            if (other == v || other.Kinematics == null || SqueezesPast(v, other) || (front.Axle - other.Kinematics.Units[0].Axle).Length > 5 * v.MetresPerTile) continue;
            // Adjacent doors share an apron. The first rig may still sweep back
            // across the second door even when its cab is currently clear.
            if (through && !turning && other.LocalCargo && other.Route.Length > 1 &&
                other.TransportState == VehicleTransportState.Returning &&
                Terrain.AreNetworkNeighbours(v.Route[dock], other.Route[^1]) &&
                other.Route.Length - 1 - VehicleRoadRoute.Directed(other.RoutePosition, other.Route.Length - 1, out _) < 1.5 &&
                (other.Kinematics.Turning || ((!other.DockQueued || other.TrafficWait < 20) &&
                    (other.Kinematics.Units[0].Axle - other.LanePoint(0)).Length < 1))) {
                Limit(v, 0, RigWait, -1, other);
                v.DockQueued = true;
                return true;
            }
            // A bay claim can change for one step even after departure.
            // A rig already on the road still occupies the turning arc.
            bool departed = other.DockQueued && other.LocalCargo && !Transferring(other) &&
                other.Route.Length > 1 && other.RoutePosition % (other.Route.Length - 1) > .01;
            if (!OnRoad(other) && !departed) continue;
            if (count == 0) {
                turnSweep ??= new RigBox[160 * MaxRigBoxes];
                var preview = VehicleKinematics.FromPresentation(v.Kinematics.CapturePresentation());
                do {
                    boxesPerPose = v.RoadBoxes(turnSweep.AsSpan(count), candidate: preview);
                    count += boxesPerPose;
                } while (count <= turnSweep.Length - MaxRigBoxes && preview.TurnOut(origin, yaw, .45, .15, apron: through ? Terrain : null));
                const float margin = .7f * WorldScale.MetresToWorld;
                for (int i = 0; i < count; i++)
                    turnSweep[i] = turnSweep[i] with { Half = turnSweep[i].Half + new Vector3(margin, margin, 0) };
            }
            var sweep = turnSweep.AsSpan(0, count);
            if (!turning && RigBox.Touch(sweep, road[..other.RoadBoxes(road)])) {
                Limit(v, 0, RigWait, -1, other);
                v.DockQueued = true;
                return true;
            }
            if (turning && !Transferring(other) && !other.Kinematics.Turning) {
                // A neighbouring bay can reopen while the first rig is still
                // turning. Do not release a parked rig into the remaining arc.
                if (other.LocalCargo && other.RoutePosition % (other.Route.Length - 1) == 0 &&
                    Terrain?.AreNetworkNeighbours(v.Route[dock], other.Route[(int)VehicleRoadRoute.Directed(other.RoutePosition, other.Route.Length - 1, out _)]) == true &&
                    RigBox.Touch(sweep, road[..other.RoadBoxes(road)])) {
                    Limit(other, 0, RigWait, -1, v);
                    other.DockQueued = true;
                } else if (other.LocalCargo && other.TransportState == VehicleTransportState.Hauling &&
                    Terrain?.AreNetworkNeighbours(v.Route[dock], other.Route[^1]) == true &&
                    other.Route.Length - 1 - VehicleRoadRoute.Directed(other.RoutePosition, other.Route.Length - 1, out _) < BayLine &&
                    RigBox.Touch(sweep, road[..other.RoadBoxes(road)])) {
                    // A truck approaching another door may already touch the
                    // safety margin. Hold it before it commits to unloading.
                    Limit(other, 0, RigWait, -1, v);
                } else {
                    // A through vehicle may already be inside the safety margin
                    // when the cab swings back. Let its moving tail clear the
                    // next 90 cm of the arc before continuing the turn.
                    int next = Math.Min(count, 3 * boxesPerPose);
                    if (other.CurrentSpeed > .01 && RigBox.Touch(sweep[..next], road[..other.RoadBoxes(road)])) {
                        Limit(v, 0, RigWait, -1, other);
                        return true;
                    }
                    CheckPair(other, v, sweep, dt);
                }
            }
        }
        return true;
    }

    private readonly HashSet<Vehicle> turningFirst = new();

    private IEnumerable<int> CheckClearance(double dt)
    {
        // Settle every departure first. A rig sent back to its bay must not hold up the one it waits for.
        turningFirst.Clear();
        foreach (var v in vehicles) {
            ProtectManoeuvre(v, dt);
            if (ProtectTurn(v, dt)) turningFirst.Add(v);
        }
        foreach (var v in vehicles) {
            if (v.Correction != null && OnRoad(v)) { ProtectCorrection(v, dt); continue; }
            if (v.Kinematics?.Turning == true || !OnRoad(v) || v.Broken || v.RouteBlocked || Transferring(v) || v.TrafficLimit <= v.RoutePosition) continue;
            CheckCarClearance(v, dt);
            // Sliding the unturned rig along its route would hit traffic that the real arc misses.
            if (turningFirst.Contains(v)) continue;
            foreach (var other in vehicles) {
                if (other == v || !OnRoad(other)) continue;
                if ((other.Kinematics.Units[0].Axle - v.Kinematics.Units[0].Axle).Length > (4 + v.CurrentSpeed * dt) * v.MetresPerTile) continue;
                if (SqueezesPast(v, other)) continue;
                CheckPair(v, other, dt);
                yield return 1;
            }
        }
    }

    private void CheckCarClearance(Vehicle truck, double dt)
    {
        var here = truck.Kinematics.Units[0].Axle * WorldScale.MetresToWorld;
        double range = (3 + truck.CurrentSpeed * dt) * truck.RoadRoute.TileLength;
        foreach (var car in carBodies) {
            if ((here - new PlanPoint(car.Centre.X, car.Centre.Y)).Length > range) continue;
            CheckPair(truck, null, [car], dt);
        }
    }

    private static double SweepLength(Vehicle v, double dt)
    {
        double end = v.RoadRoute.Last - v.RoutePosition % v.RoadRoute.Last;
        return Math.Min(end - 1e-5, Math.Min(v.TrafficLimit - v.RoutePosition, Math.Max(.40, v.CurrentSpeed * dt + .10)));
    }

    private static void CheckPair(Vehicle v, Vehicle other, double dt)
    {
        // Only reject if every sampled axle is too far for even a folded rig
        // to touch. Departures can change the pivot, so keep their full check.
        if (!Transferring(other)) {
            var delta = other.Kinematics.Units[0].Axle - v.Kinematics.Units[0].Axle;
            double radius = (v.ReachRadius + other.ReachRadius + .01) / WorldScale.MetresToWorld;
            if (delta.Length > radius) {
                double reach = SweepLength(v, dt);
                var origin = v.GuidePoint(v.RoutePosition);
                bool near = false;
                for (double d = .08; d < reach + .08; d += .08)
                    if ((delta - (v.GuidePoint(v.RoutePosition + Math.Min(d, reach)) - origin)).Length <= radius) {
                        near = true;
                        break;
                    }
                if (!near) return;
            }
        }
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
        double reach = SweepLength(v, dt);
        if (reach <= 0) return;
        for (double d = .08; d < reach + .08; d += .08) {
            v.RoadBoxes(moving, Math.Min(d, reach));
            if (!RigBox.Touch(moving, fixedBoxes)) continue;
            Limit(v, Math.Min(d, reach) - .10, other == null ? ServiceCarWait : RigWait, -1, other);
            return;
        }
    }
}
