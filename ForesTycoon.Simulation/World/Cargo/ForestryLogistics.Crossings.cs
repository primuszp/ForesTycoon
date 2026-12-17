using System;
using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>Where the train stands along its route. RailwayTrack.Train draws it from these, the simulation reserves
/// track and closes barriers by them. Indices put tile centres at whole numbers; distances run along the rails in
/// tiles from the outer end of tile 0.</summary>
internal static class TrainGeometry
{
    // Room kept at both buffer stops, and each car's centre and half wheelbase from the train centre.
    internal const float Overhang = .92f, EngineOffset = .41f, EngineHalfBase = .24f, WagonOffset = -.46f, WagonHalfBase = .22f;
    // The drawn cars reach .37 either side of their centre (the engine's lamps); the coupling opens up to .085 on bends.
    internal const float HalfCar = .37f, BendGap = .085f;
    internal const double FrontReach = EngineOffset + HalfCar + BendGap, RearReach = -WagonOffset + HalfCar + BendGap;

    // RailwayTrack lays a bend as a quarter circle of half a tile radius, a straight tile as one tile.
    private static double TileLength(int[] route, int i) =>
        i > 0 && i < route.Length - 1 && route[i] - route[i - 1] != route[i + 1] - route[i] ? Math.PI / 4 : 1;

    internal static double Distance(int[] route, double index)
    {
        double rest = Math.Clamp(index + .5, 0, route.Length), d = 0;
        for (int i = 0; rest > 0; i++, rest--) d += Math.Min(rest, 1) * TileLength(route, i);
        return d;
    }

    internal static double Index(int[] route, double distance)
    {
        double rest = Math.Max(distance, 0);
        for (int i = 0; i < route.Length; i++) {
            double length = TileLength(route, i);
            if (rest <= length) return i - .5 + rest / length;
            rest -= length;
        }
        return route.Length - .5;
    }

    /// <summary>The train centre as a distance: Position spread over the route less the overhangs.</summary>
    internal static double Centre(int[] route, double position)
    {
        int last = route.Length - 1;
        return Overhang + Math.Clamp(position / last, 0, 1) * (Distance(route, last + .5) - 2 * Overhang);
    }

    internal static double PositionAt(int[] route, double centre)
    {
        int last = route.Length - 1;
        return (centre - Overhang) * last / (Distance(route, last + .5) - 2 * Overhang);
    }

    internal static (double Rear, double Front) Body(int[] route, double position)
    {
        double centre = Centre(route, position);
        return (Index(route, centre - RearReach), Index(route, centre + FrontReach));
    }
}

internal sealed partial class ForestryLogistics
{
    private const double BarrierReach = 2;
    // Rolling stock reaches about a tile ahead of Position; hold it this far before a blocked crossing.
    private const double CrossingHold = 1.5;
    // Visual only; restarts from BarrierDown after a load.
    private readonly Dictionary<int, float> barriers = new();

    internal bool BarrierDown(int tile)
    {
        foreach (var line in Railways) {
            int i = Array.IndexOf(line.Route, tile);
            if (i >= 0 && (UnderTrain(line, i) || Moving(line) && Math.Abs(i - line.Position) <= BarrierReach)) return true;
        }
        return false;
    }

    // A standing train over the crossing keeps it closed whatever it is waiting for.
    private static bool UnderTrain(RailService line, int i) => Covers(TrainBody(line, line.Position), i);

    /// <summary>The drawn body in route tile indices.</summary>
    internal static (double Rear, double Front) TrainBody(RailService line, double position) => TrainGeometry.Body(line.Route, position);

    // Touching a tile edge is not covering it, so a train clamped to an edge stays off the tile.
    internal static bool Covers((double Rear, double Front) body, int i) => i + .5 > body.Rear + 1e-9 && i - .5 < body.Front - 1e-9;

    // The Position whose drawn body has the given front or rear: TrainBody inverted.
    private static double PositionWithFront(RailService line, double front) =>
        TrainGeometry.PositionAt(line.Route, TrainGeometry.Distance(line.Route, front) - TrainGeometry.FrontReach);
    private static double PositionWithRear(RailService line, double rear) =>
        TrainGeometry.PositionAt(line.Route, TrainGeometry.Distance(line.Route, rear) + TrainGeometry.RearReach);

    // Only a train about to move lowers barriers; one idle, dwelling at a terminal or held for shared track leaves the road open.
    private static bool Moving(RailService line) => line.Running && line.Dwell == 0 && !line.Waiting &&
        (line.Returning || line.Cargo > 0 && line.Position < line.Route.Length - 1);

    // Machines by tile, road rigs by the whole body: a rig whose cab has cleared can still block with its trailer.
    private bool CrossingOccupied(int tile) => terrain.HasMobileObject(tile) || Vehicles?.RigCovers(tile) == true;

    /// <summary>0 open … 1 closed.</summary>
    internal float BarrierClosure(int tile) =>
        barriers.TryGetValue(tile, out float closure) ? closure : BarrierDown(tile) ? 1 : 0;

    private readonly HashSet<int> crossingsOnRoutes = new();

    // Rescanned each tick without allocating: a road drawn across a track makes a crossing without a rail rebuild.
    private void AdvanceBarriers(double seconds)
    {
        crossingsOnRoutes.Clear();
        foreach (var line in Railways)
            foreach (int tile in line.Route)
                if (terrain.IsLevelCrossing(tile) && crossingsOnRoutes.Add(tile)) {
                    float now = BarrierClosure(tile), target = BarrierDown(tile) ? 1 : 0;
                    barriers[tile] = now + Math.Clamp(target - now, -(float)seconds, (float)seconds);
                }
        foreach (int tile in barriers.Keys)
            if (!crossingsOnRoutes.Contains(tile)) barriers.Remove(tile);
    }

    /// <summary>Clamps a move from <paramref name="old"/> to <paramref name="next"/> short of an occupied crossing.
    /// Rechecked every tick until the train has entered the crossing tile.</summary>
    private double HoldBeforeBlockedCrossing(RailService line, double old, double next)
    {
        int sign = Math.Sign(next - old);
        if (sign == 0) return next;
        for (int i = sign > 0 ? (int)Math.Floor(old) : (int)Math.Ceiling(old);
             i >= 0 && i < line.Route.Length && sign * (i - next) <= CrossingHold + 1e-9; i += sign) {
            if (sign * (i - old) <= .5) continue; // already on it
            int tile = line.Route[i];
            if (terrain.IsLevelCrossing(tile) && CrossingOccupied(tile))
                return sign > 0 ? Math.Max(old, Math.Min(next, i - CrossingHold)) : Math.Min(old, Math.Max(next, i + CrossingHold));
        }
        return next;
    }
}
