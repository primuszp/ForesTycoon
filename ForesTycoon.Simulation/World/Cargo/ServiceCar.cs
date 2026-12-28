using System;
using System.Linq;
using ForesTycoon.Engine;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>
/// The fire engine and the forester's car. They keep to the right, follow what drives ahead of them, wait at closed
/// level crossings and swing out round what stands; trucks see them in turn.
/// </summary>
internal abstract class ServiceCar
{
    internal int Tile = -1;
    internal int[] Path = Array.Empty<int>();
    /// <summary>Along the path, in tiles.</summary>
    internal RouteMotion Motion;
    // Negative obstacle identifiers distinguish passenger cars from trucks.
    internal PassingMove Passing;
    internal double CruiseLimit;
    internal double Aside;

    internal int PathIndex => Math.Clamp((int)Motion.Position, 0, Math.Max(0, Path.Length - 1));
    internal double Progress => Motion.Position - PathIndex;
    internal bool AtEnd => PathIndex >= Path.Length - 1;

    // Axle centres and tyre sizes of the two CAD models, in metres.
    // Effective rolling radius includes the tread blocks above the 420 mm carcass.
    internal RigProfile Profile => this is FireTruck ? VehicleGeometryProfiles.FireEngine : VehicleGeometryProfiles.Forester;
    internal double RearAxleOffset => this is FireTruck ? 2.34 : 1.35;
    internal double EmptyMass => this is FireTruck ? 11000 : 2100;
    internal double Mass => EmptyMass + (this is FireTruck truck ? truck.Water * 1000 : 0);
    internal VehicleKinematics Ride;
    internal RigState PreviousRide;
    internal VehicleKinematics VisualRide(float alpha) =>
        (this as Forester)?.Presentation.Sample(alpha) ?? Ride?.Interpolated(PreviousRide, alpha);

    internal const double BodyHalfLength = 2.37;
    internal const double FollowingGap = .7, CarLength = .3, TruckLength = 1.4, ExitRoom = .8; // tiles
    internal RigBox BodyAt(TerrainMap map, PlanPoint axle, double yaw)
    {
        const double scale = WorldScale.MetresToWorld;
        var centre = (axle + PlanPoint.Forward(yaw) * RearAxleOffset) * scale;
        map.TryGetDrivingSurfaceZ(centre.X, centre.Y, out float z);
        return RigBox.At(centre, yaw, BodyHalfLength * scale, -BodyHalfLength * scale, 2.28 * scale, z);
    }

    internal static VehicleKinematics RestoreRide(RigState saved, RigProfile profile)
    {
        if (saved == null) return null;
        var ride = VehicleKinematics.Restore(saved);
        CheckpointGuard.Require(ride.Profile.Axles.SequenceEqual(profile.Axles) &&
            (ride.Profile with { Axles = profile.Axles, Trailers = profile.Trailers }) == profile &&
            ride.Profile.Trailers.Length == 0, "service vehicle geometry");
        return ride;
    }
    internal RigUnitPose RearAxle(Vector3 centre, Vector3 heading)
    {
        double yaw = Math.Atan2(heading.Y, heading.X);
        var point = new PlanPoint(centre.X / WorldScale.MetresToWorld, centre.Y / WorldScale.MetresToWorld);
        return new(point - PlanPoint.Forward(yaw) * RearAxleOffset, yaw);
    }

    internal void Follow(int[] path)
    {
        if (path == null || path.Length < 2 || path[0] != Tile) {
            Ride = null;
            if (this is Forester f) f.Presentation.Reset();
        }
        Passing = null;
        Ride?.CancelTurn();
        Path = path ?? Array.Empty<int>(); Motion.Place(0); Aside = 0; PreviousRide = null;
    }
}

internal sealed partial class ForestryLogistics
{
    private const double CarAcceleration = .5, CarBraking = .8, CarStep = 1d / 30;

    /// <summary>The estate's service cars on the road, with the share of their own step that has passed; the world adds the fire engines.</summary>
    internal Func<System.Collections.Generic.IEnumerable<(ServiceCar Car, float Phase)>> FireEngines;

    internal System.Collections.Generic.IEnumerable<(ServiceCar Car, float Phase)> ServiceCars()
    {
        foreach (var office in Offices)
            foreach (var forester in office.Foresters)
                if (forester.WorkingOnSite && forester.Ride != null ||
                    forester.Phase is ForesterPhase.Driving or ForesterPhase.Returning && !forester.AtEnd)
                    yield return (forester, 1);
        if (FireEngines != null)
            foreach (var engine in FireEngines()) yield return engine;
    }

    /// <summary>Moves a car along its path. False when the next link is closed: the caller plans again from the car's tile.</summary>
    internal bool DriveCar(ServiceCar car, double topSpeed, double seconds, Func<int, int, bool> open)
    {
        if (car.AtEnd || seconds <= 0) return true;
        if (car.CruiseLimit > 0) topSpeed = Math.Min(topSpeed, car.CruiseLimit);
        double tile = TileMetres, radius = car.Profile.CornerRadius;
        bool Corner(int i) => MachineGuide.Corner(car.Path, i);
        PlanPoint Point(int i) => MachineGuide.Tile(terrain, car.Path[i]);
        // Pull onto the right shoulder on the final approach to a field job.
        // Keep the parked body in traffic, including older saves stopped in the lane.
        bool pullOver = car is Forester { Phase: ForesterPhase.Driving, Job: not null } &&
            terrain.IsRoadTile(car.Path[^1]) && terrain.RailEdges(car.Path[^1]) == RoadEdge.None &&
            Vehicles?.IsJunction?.Invoke(car.Path[^1]) != true;
        double Offset(int i) => pullOver && i == car.Path.Length - 1
            ? Math.Min(tile * .36, 5.6) : Lane(terrain, car.Path[i]) * (1 - 2 * car.Aside);
        (PlanPoint Axle, double Yaw) Guide(double position)
        {
            double at = position - car.RearAxleOffset / tile;
            var (point, yaw) = MachineGuide.Sample(Point, car.Path.Length, at, radius, Corner);
            int i = Math.Clamp((int)at, 0, car.Path.Length - 2);
            double t = Math.Clamp(at - i, 0, 1), start = Offset(i);
            double lane = start + (Offset(i + 1) - start) * t * t * (3 - 2 * t);
            lane = MachineGuide.InsideOffset(car.Path, Point, at, lane, radius, tile);
            return (point - PlanPoint.Left(yaw) * lane, yaw);
        }
        if (car.Ride == null) {
            var start = Guide(car.Motion.Position);
            car.Ride = new(car.Profile, start.Axle, start.Yaw);
        }
        var rig = car.Ride;
        car.PreviousRide = rig.CapturePresentation();
        // A cab can have turned onto the next link while its trailer is still across this lane.
        // During this driver's substeps the other vehicles have fixed poses.
        var obstacles = car is Forester ? NearbyBodies(car) : null;
        while (!car.AtEnd) {
            int index = car.PathIndex;
            if (!open(car.Tile, car.Path[index + 1])) { car.Motion.Speed = 0; return false; }
            if (seconds <= 1e-9) return true;
            // Do not commit to a bend if the exit beyond the next turn has closed.
            if (MachineGuide.Corner(car.Path, index) && index + 3 < car.Path.Length &&
                (!open(car.Path[index + 1], car.Path[index + 2]) || !open(car.Path[index + 2], car.Path[index + 3]))) {
                car.Motion.Speed = 0;
                return false;
            }
            double dt = Math.Min(seconds, CarStep), free = ClearRoad(car, topSpeed);
            if (obstacles != null) {
                if (car.Motion.Position == 0 && free > 0) {
                    var start = Guide(0);
                    free = Math.Min(free, TurnaroundSpace(car, start.Axle, start.Yaw, obstacles));
                }
                double scan = Math.Min(free, .4 + car.Motion.Speed * car.Motion.Speed / (2 * CarBraking));
                // Keep the entire turn free before committing. A trailer can still
                // cover the exit while the tractor has already left the junction.
                double turn = -1;
                for (int i = index + 1; i < car.Path.Length && i - car.Motion.Position <= scan + 1; i++) {
                    if (!Corner(i) || i - car.Motion.Position < .8) continue;
                    turn = i - car.Motion.Position;
                    scan = Math.Min(free, turn + 1.6);
                    break;
                }
                for (double d = .05; d < scan + .05; d += .05) {
                    var (axle, direction) = Guide(car.Motion.Position + Math.Min(d, scan));
                    var body = car.BodyAt(terrain, axle, direction);
                    bool occupied = false;
                    foreach (var other in obstacles)
                        if (other.Touches(body)) { occupied = true; break; }
                    if (!occupied) continue;
                    free = Math.Min(free, Math.Max(0, turn > 0 && d >= turn - .8 ? turn - .85 : d - .12));
                    break;
                }
            }
            seconds -= dt;
            int next = car.Path[index + 1];
            double grade = SegmentGrade(DrivingCentre(car.Tile), DrivingCentre(next));
            // Small changes in bearing on firm ground do not require a speed change.
            double loss = Math.Max(0, SurfaceLoss(car.Tile) - .1);
            double grip = (1 - .5 * loss) * (1 - rig.DriveSlip * loss);
            double power = grip * car.EmptyMass / car.Mass;
            double cruise = topSpeed * grip / (1 + uphillDelay * Math.Max(0, grade));
            double speed = MachineGuide.ApproachSpeed(car.Path, Point, car.Motion.Position, tile, tile,
                cruise * tile, CarBraking * grip * tile, dt, 1 - car.EmptyMass / car.Mass, i => MachineGuide.InsideOffset(car.Path, Point, i, Offset(i), radius, tile), arcTravel: true, radius: radius);
            double travel = car.Motion.Step(speed / tile, free, CarAcceleration * power, CarBraking * grip, dt);
            if (car.Motion.Position == 0) {
                var start = Guide(0);
                var prior = rig.Units[0];
                if (rig.TurnOut(start.Axle, start.Yaw, travel * tile, dt, fromShoulder: car is Forester)) {
                    // TurnOut limits actual travel to the turning circle. Do not accumulate
                    // cruise speed while the route cursor stays at the start of the return leg.
                    car.Motion.Speed = Math.Min(car.Motion.Speed, (rig.Units[0].Axle - prior.Axle).Length / (tile * dt));
                    rig.UpdateSuspension(terrain, prior, dt, car.EmptyMass, car.Mass, GroundTrafficability, surfaceDelay);
                    continue;
                }
            }
            double end = car.Motion.Position + travel;
            // Keep the rest of the step across tile edges, checking each new link before entering it.
            while (index + 1 < car.Path.Length && end >= index + 1 - 1e-9) {
                car.Motion.Position = ++index;
                car.Tile = car.Path[index];
                if (end > index + 1e-9 && !car.AtEnd && !open(car.Tile, car.Path[index + 1])) {
                    car.Motion.Speed = 0;
                    return false;
                }
            }
            car.Motion.Position = Math.Max(index, end);
            var before = rig.Units[0];
            var (goal, yaw) = Guide(car.Motion.Position);
            var look = Guide(car.Motion.Position + rig.Profile.PreviewDistance(car.Motion.Speed * tile) / tile);
            // Recover any small alignment error gradually as the car leaves the turn.
            double catchUp = 1 + .5 * Math.Min(1, car.Motion.Position);
            rig.Follow(goal, yaw, travel * tile * catchUp, dt, look.Axle);
            rig.UpdateSuspension(terrain, before, dt, car.EmptyMass, car.Mass, GroundTrafficability, surfaceDelay);
        }
        return true;
    }

    private bool WaitsToTurnBack(ServiceCar car)
    {
        if (car.Motion.Position > 0 || car.Ride is not { Turning: false } rig) return false;
        var way = MachineGuide.Tile(terrain, car.Path[1]) - MachineGuide.Tile(terrain, car.Path[0]);
        return rig.NeedsTurn(Math.Atan2(way.Y, way.X));
    }

    // During a U-turn the route cursor stays at zero. Probe the actual steering
    // arc behind it, including the front overhang, without changing the live rig.
    private double TurnaroundSpace(ServiceCar car, PlanPoint start, double yaw, System.Collections.Generic.List<RigBox> obstacles)
    {
        const double step = .1, clearance = .6; // seconds, metres
        var rig = car.Ride;
        if (!rig.NeedsTurn(yaw)) return double.PositiveInfinity;
        var probe = VehicleKinematics.FromPresentation(rig.CapturePresentation());
        double distance = 0;
        // Check the full swing before leaving the shoulder. Once underway
        // keep the short rolling safety check for unexpected obstructions.
        int samples = rig.Turning ? 6 : 160;
        for (int i = 0; i < samples && probe.TurnOut(start, yaw, 3 * step, step, fromShoulder: true); i++) {
            var pose = probe.Units[0];
            var body = car.BodyAt(terrain, pose.Axle, pose.Yaw);
            foreach (var other in obstacles)
                if (other.Touches(body)) return rig.Turning ? Math.Max(0, distance - clearance) / TileMetres : 0;
            distance = (pose.Axle - rig.Units[0].Axle).Length;
        }
        return double.PositiveInfinity;
    }

    private System.Collections.Generic.List<RigBox> NearbyBodies(ServiceCar car)
    {
        System.Collections.Generic.List<RigBox> bodies = null;
        var (axle, yaw) = car.Ride.Units[0];
        var here = car.BodyAt(terrain, axle, yaw);
        void Add(RigBox box)
        {
            if (!box.Touches(here)) (bodies ??= new()).Add(box);
        }
        Span<RigBox> rig = stackalloc RigBox[5];
        if (Vehicles != null) foreach (var other in Vehicles.Vehicles) {
            if (other.Kinematics == null || other.DockQueued || other.TransitArrived || other.AtDepotGate ||
                other.FleetOwner?.Parking == true || (other.Kinematics.Units[0].Axle - axle).Length > 4 * TileMetres) continue;
            int n = other.RoadBoxes(rig);
            for (int i = 0; i < n; i++) Add(rig[i]);
            // A turning nose can be caught by an approaching cab between ticks.
            // Include the truck's next half-second, up to its current stop line.
            if (car.Ride.Turning && other.CurrentSpeed > 0 && !other.Kinematics.Turning) {
                double ahead = Math.Min(other.CurrentSpeed * .5, other.TrafficLimit - other.RoutePosition);
                if (ahead <= 0) continue;
                n = other.RoadBoxes(rig, ahead);
                for (int i = 0; i < n; i++) Add(rig[i]);
            }
        }
        foreach (var (other, _) in ServiceCars()) {
            if (other == car || other is not Forester || other.Ride == null) continue;
            var pose = other.Ride.Units[0];
            if ((pose.Axle - axle).Length >= 3 * TileMetres) continue;
            Add(other.BodyAt(terrain, pose.Axle, pose.Yaw));
            // A driver about to turn back also waits for whoever can no longer stop short of the swing.
            if (car.Motion.Position == 0 && !car.Ride.Turning) {
                double speed = other.Motion.Speed, stop = speed * speed / (2 * CarBraking) + speed * .25;
                for (double d = .1; d < stop + .1; d += .1)
                    Add(other.BodyAt(terrain, pose.Axle + PlanPoint.Forward(pose.Yaw) * (Math.Min(d, stop) * TileMetres), pose.Yaw));
            }
            // An approaching queue must leave room for a car turning back
            // from a field job, including the part in the opposite lane.
            if (!other.Ride.Turning || other.Path.Length < 2 || car.Ride.Turning) continue;
            TurnaroundArc(terrain, other, Add);
        }
        return bodies;
    }

    // The same outbound tangent and steering model as Guide(0). The turning driver stops 60 cm short
    // of anything in the way (TurnaroundSpace), so the others have to leave that room as well.
    internal static void TurnaroundArc(TerrainMap map, ServiceCar car, Action<RigBox> add, float margin = .7f)
    {
        double tile = map.TileWidth / WorldScale.MetresToWorld;
        var (point, heading) = MachineGuide.Sample(i => MachineGuide.Tile(map, car.Path[i]),
            car.Path.Length, -car.RearAxleOffset / tile);
        var start = point - PlanPoint.Left(heading) * Lane(map, car.Path[0]);
        var preview = VehicleKinematics.FromPresentation(car.Ride.CapturePresentation());
        for (int i = 0; i < 80 && preview.TurnOut(start, heading, .6, .2, fromShoulder: true); i++) {
            var next = preview.Units[0];
            var body = car.BodyAt(map, next.Axle, next.Yaw);
            add(body);
            add(body with { Half = body.Half + new Vector3(margin, margin, 0) * WorldScale.MetresToWorld });
        }
    }

    /// <summary>Free way ahead of the car, in tiles.</summary>
    private double ClearRoad(ServiceCar car, double topSpeed)
    {
        double at = car.Motion.Position, free = car.Path.Length - 1 - at;
        if (car.Passing is { } active && at >= active.Centre + PassingMove.HalfLength) car.Passing = null;
        if (Vehicles != null) free = Math.Min(free, Vehicles.SharedRoadSpace(car, car.Path, at));
        for (int i = car.PathIndex + 1; i < car.Path.Length && i - at < 6; i++)
            if (i - at >= CrossingStop - StopMargin && CrossingClosed(car.Path[i])) { free = Math.Min(free, i - at - CrossingStop); break; }

        void Meet(int from, int to, double amount, double behind, bool stands, Vehicle truck = null, ForestMachine machine = null, Forester leader = null)
        {
            for (int i = car.PathIndex; i < car.Path.Length - 1 && i - at < 6; i++) {
                if (car.Path[i] != from || car.Path[i + 1] != to) continue;
                double gap = i + amount - at;
                // Still on the opposite shoulder: it turns only after we have passed. NearbyBodies guards its body.
                if (leader != null && car is Forester && WaitsToTurnBack(leader)) return;
                if (leader != null && car.Passing?.Obstacle == -leader.Id) return;
                // While alongside in the passing lane, neither car is following the other.
                if (leader is { Aside: > .5 } && car is Forester self && leader.Passing?.Obstacle == -self.Id) return;
                if (leader != null && car is Forester && car.Passing == null && Vehicles != null &&
                    gap is > 1.5 and < 2.6 && leader.Passing == null && leader.Motion.Speed > .15 &&
                    // A car braking briefly for a queue could accelerate again alongside us.
                    leader.CruiseLimit > 0 && leader.CruiseLimit < topSpeed * .5 &&
                    leader.Motion.Speed < topSpeed * .5 && car.Motion.Speed > leader.Motion.Speed + .25 &&
                    leader.Path.Length - leader.Motion.Position > 5) {
                    var pass = new PassingMove(-leader.Id, at + PassingMove.HalfLength);
                    if (CanOvertake(car, leader, pass)) { car.Passing = pass; return; }
                }
                if (stands && (car.Passing == null || car.Passing.Obstacle == (truck?.Id ?? 0))) {
                    var pass = new PassingMove(truck?.Id ?? 0, i + amount);
                    var axle = car.Ride.Units[0];
                    var forward = PlanPoint.Forward(axle.Yaw);
                    var centre = truck?.BodySample(.5) ?? machine?.Kinematics?.Units[0].Axle ?? axle.Axle + forward * (gap * TileMetres);
                    if (Vehicles == null || gap <= 0 || ClearPassingSection(car, pass) &&
                        // Two and a half tiles more: an oncoming car needs them to stop before the section.
                        (car.Aside > 0 || LaneFree(axle.Axle, centre + forward * (2.5 * TileMetres), forward, PlanPoint.Left(axle.Yaw), machine, truck, car))) {
                        if (gap > 0 && car.Passing == null && gap <= PassingMove.HalfLength) car.Passing = pass;
                        return;
                    }
                }
                if (gap > 0) {
                    double spacing = behind + ServiceCar.FollowingGap;
                    // Keep manoeuvring room for disabled trucks and turning cars.
                    if (car is Forester && Vehicles != null && (leader != null && leader.Ride?.Turning != true ||
                        truck is { Broken: false, RouteBlocked: false })) {
                        double speed = leader?.Motion.Speed ?? truck.CurrentSpeed;
                        // Do not open a full cruising gap the instant a queue starts.
                        spacing = Vehicles.CarSpacing(TileMetres, truck, Math.Min(speed, car.Motion.Speed));
                    }
                    double room = gap - spacing;
                    // A leader on the outgoing branch is not yet in our lane.
                    // Queue at the junction, then require the full following gap to enter.
                    if (car is Forester && Vehicles?.IsJunction != null) {
                        for (int j = car.PathIndex + 1; j <= i; j++) {
                            if (!MachineGuide.Corner(car.Path, j) || !Vehicles.IsJunction(car.Path[j])) continue;
                            double line = j - at - VehicleSystem.CarLine(TileMetres);
                            if (line >= -.01) room = Math.Max(room, line);
                            break;
                        }
                    }
                    free = Math.Min(free, room);
                }
                return;
            }
        }
        if (Vehicles != null)
            foreach (var truck in Vehicles.Vehicles) {
                if (truck.RoadRoute == null || truck.Route.Length < 2 || truck.DockQueued || truck.AtDepotGate || truck.TransitArrived) continue;
                truck.GetSegment(truck.RoutePosition, out int from, out int to, out float amount);
                // A truck waiting for a junction can set off again at any moment.
                Meet(from, to, amount, ServiceCar.TruckLength, Stands(truck), truck);
            }
        foreach (var machine in Machines) {
            if (machine.InYard || machine.Path is not { Length: > 1 } path) continue;
            int i = Math.Clamp((int)machine.PathPosition, 0, path.Length - 2);
            Meet(path[i], path[i + 1], machine.PathPosition - i, ForestMachine.FollowingGap, machine.State != ForestMachineState.Driving || machine.Standing, machine: machine);
        }
        foreach (var (other, _) in ServiceCars())
            if (other != car && !other.AtEnd) Meet(other.Path[other.PathIndex], other.Path[other.PathIndex + 1], other.Progress, ServiceCar.CarLength, false, leader: other as Forester);
        // Whoever is already passing keeps the lane: an oncoming car waits before that section, not nose to nose in it.
        if (car is Forester)
            foreach (var (other, _) in ServiceCars()) {
                if (other == car || other is not Forester { Passing: { } pass }) continue;
                for (int i = car.PathIndex + 1; i < car.Path.Length && i - at < 6; i++) {
                    int j = Array.IndexOf(other.Path, car.Path[i], other.PathIndex + 1);
                    if (j < 0 || j > pass.Centre + PassingMove.ReserveTiles || other.Path[j - 1] == car.Path[i - 1]) continue;
                    if (i - at >= VehicleSystem.StopLine - .01) free = Math.Min(free, i - at - VehicleSystem.StopLine);
                    break;
                }
            }
        // A queue beyond a junction must not leave the car sitting across the cross street.
        if (Vehicles?.IsJunction != null && free < car.Path.Length - 1 - at) {
            double stop = car is Forester ? VehicleSystem.CarLine(TileMetres) : VehicleSystem.StopLine;
            for (int i = Math.Min(car.Path.Length - 2, car.PathIndex + 5); i > car.PathIndex; i--) {
                double gap = i - at;
                if (gap >= stop - .01 && free < gap + ServiceCar.ExitRoom && free > gap - stop &&
                    terrain.RailEdges(car.Path[i]) == RoadEdge.None && Vehicles.IsJunction(car.Path[i])) free = gap - stop;
            }
        }
        car.Aside = car.Passing?.Offset(at) ?? 0;
        return Math.Max(0, free);
    }

    // The entire lane change and return must fit before the next conflict.
    private bool ClearPassingSection(ServiceCar car, PassingMove pass)
    {
        if (!CanPass(car.Path, pass)) return false;
        var (first, last) = pass.Section(car.Path.Length);
        for (int i = first; i <= last; i++)
            if (!terrain.IsRoadTile(car.Path[i]) || MachineGuide.Corner(car.Path, i) ||
                Vehicles.IsJunction?.Invoke(car.Path[i]) == true) return false;
        return true;
    }

    private bool CanOvertake(ServiceCar car, Forester leader, PassingMove pass)
    {
        if (pass.Centre + PassingMove.ReserveTiles >= car.Path.Length - 1 || !ClearPassingSection(car, pass)) return false;
        // Be straight in the own lane again before the line where a car waits for a turning truck (1.75),
        // or the tail blocks the very truck it waits for.
        for (int i = (int)pass.Centre; i < pass.Centre + PassingMove.HalfLength + 2.75 && i < car.Path.Length; i++)
            if (MachineGuide.Corner(car.Path, i) || Vehicles.PassingForbidden(car.Path[i]) || Vehicles.IsJunction?.Invoke(car.Path[i]) == true) return false;
        var axle = car.Ride.Units[0];
        var forward = PlanPoint.Forward(axle.Yaw);
        var left = PlanPoint.Left(axle.Yaw);
        // Include the distance an approaching vehicle can cover before we are back on the right.
        const int sight = 18;
        var limit = axle.Axle + forward * ((sight - PassingMove.ReserveTiles) * TileMetres);
        foreach (var (other, _) in ServiceCars()) {
            if (other == car || other == leader || other.Ride == null) continue;
            var d = other.Ride.Units[0].Axle - axle.Axle;
            if (Math.Abs(d.Dot(left)) < .6 * TileMetres && d.Dot(forward) >= -TileMetres && d.Dot(forward) < sight * TileMetres) return false;
        }
        return LaneFree(axle.Axle, limit, forward, left, null, null, car);
    }

    private static double Lane(TerrainMap map, int id) => map.IsRoadTile(id) && (map.GetRoadPaving(id) != RoadPaving.Dirt || map.HasPassingWidth(id))
        ? WorldScale.LaneOffset / WorldScale.MetresToWorld : .5;

    internal static bool CarPose(TerrainMap map, ServiceCar car, float alpha, out Vector3 at, out Vector3 heading)
    {
        heading = Vector3.UnitX;
        if (!map.TryGetTileCenter(car.Tile, out at)) return false;
        PlanPoint centre;
        double yaw;
        if (car.VisualRide(alpha) is { } rig) {
            var axle = rig.Units[0];
            yaw = axle.Yaw;
            centre = axle.Axle + PlanPoint.Forward(yaw) * car.RearAxleOffset;
        } else {
            if (car.Path.Length < 2) return true;
            (centre, yaw) = MachineGuide.Sample(i => MachineGuide.Tile(map, car.Path[i]), car.Path.Length, car.Motion.At(alpha));
            centre -= PlanPoint.Left(yaw) * Lane(map, car.Tile);
        }
        heading = new((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0);
        at.Xy = new Vector2((float)centre.X, (float)centre.Y) * WorldScale.MetresToWorld;
        return true;
    }

    /// <summary>Points, in metres, where trucks have to look out for a service car.</summary>
    internal System.Collections.Generic.IEnumerable<PlanPoint> ServiceCarPoints()
    {
        foreach (var (car, phase) in ServiceCars())
            if ((car is Forester ? car.Ride : car.VisualRide(phase)) is { } rig) {
                var axle = rig.Units[0];
                yield return axle.Axle;
                yield return axle.Axle + PlanPoint.Forward(axle.Yaw) * rig.Profile.FrontLength;
            } else if (CarPose(terrain, car, phase, out var at, out _))
                yield return new(at.X / WorldScale.MetresToWorld, at.Y / WorldScale.MetresToWorld);
    }
}
