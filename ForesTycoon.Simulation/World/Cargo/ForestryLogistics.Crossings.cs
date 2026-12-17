using System;
using System.Collections.Generic;

namespace ForesTycoon;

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

    // Rolling stock as RailwayTrack.Train draws it, in tiles: buffer overhang, engine front and wagon rear from the train centre.
    private const double TrainOverhang = .92, TrainFront = .65, TrainRear = .68;

    // A standing train over the crossing keeps it closed whatever it is waiting for.
    private static bool UnderTrain(RailService line, int i) => Covers(TrainBody(line, line.Position), i);

    /// <summary>The drawn body in route tile indices: the renderer spreads Position over the route less the overhangs.</summary>
    internal static (double Rear, double Front) TrainBody(RailService line, double position)
    {
        int last = line.Route.Length - 1;
        double centre = TrainOverhang + position / last * (last - 2 * TrainOverhang);
        return (centre - TrainRear, centre + TrainFront);
    }

    // Touching a tile edge is not covering it, so a train clamped to an edge stays off the tile.
    internal static bool Covers((double Rear, double Front) body, int i) => i + .5 > body.Rear + 1e-9 && i - .5 < body.Front - 1e-9;

    // The Position whose drawn body has the given front or rear: TrainBody inverted.
    private static double PositionWithFront(RailService line, double front) => PositionAt(line, front - TrainFront);
    private static double PositionWithRear(RailService line, double rear) => PositionAt(line, rear + TrainRear);
    private static double PositionAt(RailService line, double centre)
    {
        int last = line.Route.Length - 1;
        return (centre - TrainOverhang) * last / (last - 2 * TrainOverhang);
    }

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
