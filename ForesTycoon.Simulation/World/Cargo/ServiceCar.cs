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
    /// <summary>How far it swings out round a standing vehicle, 0 … 1; follows from present positions, so it is not saved.</summary>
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
    internal VehicleKinematics VisualRide(float alpha) => Motion.Position == Motion.Previous ? Ride :
        Ride?.Interpolated(PreviousRide, alpha);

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
        if (path == null || path.Length < 2 || path[0] != Tile) Ride = null;
        Ride?.CancelTurn();
        Path = path ?? Array.Empty<int>(); Motion.Place(0); Aside = 0; PreviousRide = null;
    }
}

internal sealed partial class ForestryLogistics
{
    private const double CarAcceleration = .5, CarBraking = .8, CarGap = .7, CarStep = 1d / 30;

    /// <summary>The estate's service cars on the road, with the share of their own step that has passed; the world adds the fire engines.</summary>
    internal Func<System.Collections.Generic.IEnumerable<(ServiceCar Car, float Phase)>> FireEngines;

    internal System.Collections.Generic.IEnumerable<(ServiceCar Car, float Phase)> ServiceCars()
    {
        foreach (var office in Offices)
            foreach (var forester in office.Foresters)
                if (forester.Phase is ForesterPhase.Driving or ForesterPhase.Returning && !forester.AtEnd) yield return (forester, 1);
        if (FireEngines != null)
            foreach (var engine in FireEngines()) yield return engine;
    }

    /// <summary>Moves a car along its path. False when the next link is closed: the caller plans again from the car's tile.</summary>
    internal bool DriveCar(ServiceCar car, double topSpeed, double seconds, Func<int, int, bool> open)
    {
        if (car.AtEnd || seconds <= 0) return true;
        double tile = TileMetres, radius = car.Profile.CornerRadius;
        bool Corner(int i) => MachineGuide.Corner(car.Path, i);
        PlanPoint Point(int i) => MachineGuide.Tile(terrain, car.Path[i]);
        double Offset(int i) => Lane(terrain, car.Path[i]) * (1 - 2 * car.Aside);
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
            double dt = Math.Min(seconds, CarStep), free = ClearRoad(car);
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
                if (rig.TurnOut(start.Axle, start.Yaw, travel * tile, dt)) {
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
            rig.Follow(goal, yaw, travel * tile * 1.5, dt, look.Axle);
            rig.UpdateSuspension(terrain, before, dt, car.EmptyMass, car.Mass, GroundTrafficability, surfaceDelay);
        }
        return true;
    }

    /// <summary>Free way ahead of the car, in tiles.</summary>
    private double ClearRoad(ServiceCar car)
    {
        double at = car.Motion.Position, free = car.Path.Length - 1 - at, aside = 0;
        for (int i = car.PathIndex + 1; i < car.Path.Length && i - at < 6; i++)
            if (i - at >= CrossingStop - StopMargin && CrossingClosed(car.Path[i])) { free = Math.Min(free, i - at - CrossingStop); break; }

        void Meet(int from, int to, double amount, double behind, bool stands, Vehicle truck = null, ForestMachine machine = null)
        {
            for (int i = car.PathIndex; i < car.Path.Length - 1 && i - at < 6; i++) {
                if (car.Path[i] != from || car.Path[i + 1] != to) continue;
                double gap = i + amount - at;
                if (stands) {
                    var pass = new PassingMove(truck?.Id ?? 0, i + amount);
                    var axle = car.Ride.Units[0];
                    var forward = PlanPoint.Forward(axle.Yaw);
                    var centre = truck?.BodySample(.5) ?? machine?.Kinematics?.Units[0].Axle ?? axle.Axle + forward * (gap * TileMetres);
                    if (Vehicles == null || gap <= 0 || CanPass(car.Path, pass) &&
                        (car.Aside > 0 || LaneFree(axle.Axle, centre, forward, PlanPoint.Left(axle.Yaw), machine, truck, car))) {
                        aside = Math.Max(aside, pass.Offset(at));
                        return;
                    }
                }
                if (gap > 0) free = Math.Min(free, gap - behind - CarGap);
                return;
            }
        }
        if (Vehicles != null)
            foreach (var truck in Vehicles.Vehicles) {
                if (truck.RoadRoute == null || truck.Route.Length < 2 || truck.DockQueued || truck.AtDepotGate || truck.TransitArrived) continue;
                truck.GetSegment(truck.RoutePosition, out int from, out int to, out float amount);
                // One held up for long does not hold up the car as well, so no circle can close for ever.
                Meet(from, to, amount, 1.4, Stands(truck) || truck.TrafficWait > 20, truck);
            }
        foreach (var machine in Machines) {
            if (machine.InYard || machine.Path is not { Length: > 1 } path) continue;
            int i = Math.Clamp((int)machine.PathPosition, 0, path.Length - 2);
            Meet(path[i], path[i + 1], machine.PathPosition - i, ForestMachine.FollowingGap, machine.State != ForestMachineState.Driving || machine.Standing, machine: machine);
        }
        foreach (var (other, _) in ServiceCars())
            if (other != car && !other.AtEnd) Meet(other.Path[other.PathIndex], other.Path[other.PathIndex + 1], other.Progress, .3, false);
        car.Aside = aside;
        return Math.Max(0, free);
    }

    private static double Lane(TerrainMap map, int id) => map.IsRoadTile(id) && map.GetRoadPaving(id) != RoadPaving.Dirt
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
            if (car.VisualRide(phase) is { } rig) {
                var axle = rig.Units[0];
                yield return axle.Axle;
                yield return axle.Axle + PlanPoint.Forward(axle.Yaw) * rig.Profile.FrontLength;
            } else if (CarPose(terrain, car, phase, out var at, out _))
                yield return new(at.X / WorldScale.MetresToWorld, at.Y / WorldScale.MetresToWorld);
    }
}
