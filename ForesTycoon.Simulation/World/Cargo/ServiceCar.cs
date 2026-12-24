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

    internal void Follow(int[] path) { Path = path ?? Array.Empty<int>(); Motion.Place(0); Aside = 0; }
}

internal sealed partial class ForestryLogistics
{
    private const double CarAcceleration = .5, CarBraking = .8, CarGap = .7, CarStep = .25;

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
        while (!car.AtEnd) {
            int index = car.PathIndex;
            if (!open(car.Tile, car.Path[index + 1])) return false;
            if (seconds <= 1e-9) return true;
            double dt = Math.Min(seconds, CarStep), free = ClearRoad(car);
            seconds -= dt;
            double covered = car.Motion.Step(topSpeed, free, CarAcceleration, CarBraking, dt);
            // Every link is checked before the car drives on to it.
            car.Motion.Position = Math.Min(index + 1, car.Motion.Position + covered);
            if (index + 1 - car.Motion.Position < 1e-9) car.Motion.Position = index + 1;
            car.Tile = car.Path[car.PathIndex];
        }
        return true;
    }

    /// <summary>Free way ahead of the car, in tiles.</summary>
    private double ClearRoad(ServiceCar car)
    {
        double at = car.Motion.Position, free = car.Path.Length - 1 - at, aside = 0;
        for (int i = car.PathIndex + 1; i < car.Path.Length && i - at < 6; i++)
            if (i - at >= CrossingStop && CrossingClosed(car.Path[i])) { free = Math.Min(free, i - at - CrossingStop); break; }

        void Meet(int from, int to, double amount, double behind, bool stands)
        {
            for (int i = car.PathIndex; i < car.Path.Length - 1 && i - at < 6; i++) {
                if (car.Path[i] != from || car.Path[i + 1] != to) continue;
                double gap = i + amount - at;
                if (stands) aside = Math.Max(aside, new PassingMove(0, 0).Offset(gap));
                else if (gap > 0) free = Math.Min(free, gap - behind - CarGap);
                return;
            }
        }
        if (Vehicles != null)
            foreach (var truck in Vehicles.Vehicles) {
                if (truck.RoadRoute == null || truck.Route.Length < 2 || truck.DockQueued || truck.TransitArrived) continue;
                truck.GetSegment(truck.RoutePosition, out int from, out int to, out float amount);
                // One held up for long does not hold up the car as well, so no circle can close for ever.
                Meet(from, to, amount, 1.4, Stands(truck) || truck.TrafficWait > 20);
            }
        foreach (var machine in Machines) {
            if (machine.Path is not { Length: > 1 } path) continue;
            int i = Math.Clamp((int)machine.PathPosition, 0, path.Length - 2);
            Meet(path[i], path[i + 1], machine.PathPosition - i, 1.1, machine.State != ForestMachineState.Driving || machine.Standing);
        }
        foreach (var (other, _) in ServiceCars())
            if (other != car && !other.AtEnd) Meet(other.Path[other.PathIndex], other.Path[other.PathIndex + 1], other.Progress, .3, false);
        car.Aside = aside;
        return Math.Max(0, free);
    }

    /// <summary>Where the car is and which way it faces, on its own side of the road; rounds the corners of the path.</summary>
    internal static bool CarPose(TerrainMap map, ServiceCar car, float alpha, out Vector3 at, out Vector3 heading)
    {
        heading = Vector3.UnitX;
        if (!map.TryGetTileCenter(car.Tile, out at)) return false;
        if (car.Path.Length < 2) return true;
        double position = Math.Clamp(car.Motion.At(alpha), 0, car.Path.Length - 1);
        Vector3 Centre(int i) => map.TryGetTileCenter(car.Path[Math.Clamp(i, 0, car.Path.Length - 1)], out var c) ? c : Vector3.Zero;
        // Between two middles of tile edges the car follows the curve bent round the tile centre.
        int bend = Math.Min((int)(position + .5), car.Path.Length - 1);
        float t = (float)(position + .5 - bend);
        var middle = Centre(bend);
        var before = bend > 0 ? Centre(bend - 1) : 2 * middle - Centre(bend + 1);
        var after = bend < car.Path.Length - 1 ? Centre(bend + 1) : 2 * middle - Centre(bend - 1);
        Vector3 a = (before + middle) * .5f, b = (middle + after) * .5f;
        at = Vector3.Lerp(Vector3.Lerp(a, middle, t), Vector3.Lerp(middle, b, t), t);
        var way = Vector3.Lerp(middle - a, b - middle, t);
        if (way.LengthSquared > 1e-8f) heading = way.Normalized();
        float Lane(int i) => map.IsRoadTile(car.Path[i]) && map.GetRoadPaving(car.Path[i]) != RoadPaving.Dirt ? (float)RoadLane : .1f;
        int from = (int)position, to = Math.Min(from + 1, car.Path.Length - 1);
        float lane = MathHelper.Lerp(Lane(from), Lane(to), (float)(position - from)) * (1 - 2 * (float)car.Aside);
        at += new Vector3(heading.Y, -heading.X, 0) * (lane * map.TileWidth);
        return true;
    }

    /// <summary>Points, in metres, where trucks have to look out for a service car.</summary>
    internal System.Collections.Generic.IEnumerable<PlanPoint> ServiceCarPoints()
    {
        foreach (var (car, phase) in ServiceCars())
            if (CarPose(terrain, car, phase, out var at, out _)) yield return new(at.X / WorldScale.MetresToWorld, at.Y / WorldScale.MetresToWorld);
    }
}
