using System;
using System.Collections.Generic;
using System.Linq;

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
            if (!line.Running) continue;
            int i = Array.IndexOf(line.Tiles, tile);
            if (i >= 0 && Math.Abs(i - line.Position) <= BarrierReach) return true;
        }
        return false;
    }

    /// <summary>0 open … 1 closed.</summary>
    internal float BarrierClosure(int tile) =>
        barriers.TryGetValue(tile, out float closure) ? closure : BarrierDown(tile) ? 1 : 0;

    private void AdvanceBarriers(double seconds)
    {
        foreach (int tile in Railways.SelectMany(l => l.Tiles).Where(terrain.IsLevelCrossing).Distinct()) {
            float now = BarrierClosure(tile), target = BarrierDown(tile) ? 1 : 0;
            barriers[tile] = now + Math.Clamp(target - now, -(float)seconds, (float)seconds);
        }
    }

    /// <summary>Clamps a move from <paramref name="old"/> to <paramref name="next"/> short of a crossing a vehicle still stands on.</summary>
    private double HoldBeforeBlockedCrossing(RailLine line, double old, double next)
    {
        int sign = Math.Sign(next - old);
        if (sign == 0) return next;
        int first = (int)Math.Ceiling(Math.Min(old, next) + CrossingHold * sign - 1e-9);
        int last = (int)Math.Floor(Math.Max(old, next) + CrossingHold * sign + 1e-9);
        for (int k = 0; k <= last - first; k++) {
            int i = sign > 0 ? first + k : last - k;
            if (i < 0 || i >= line.Tiles.Length) continue;
            int tile = line.Tiles[i];
            if (terrain.IsLevelCrossing(tile) && terrain.HasMobileObject(tile))
                return Math.Clamp(i - CrossingHold * sign, Math.Min(old, next), Math.Max(old, next));
        }
        return next;
    }
}
