using System;
using System.Collections.Generic;
using ForesTycoon.Map;

namespace ForesTycoon;

/// <summary>One command or survey. Road damage can change even when no new road has been built.</summary>
internal sealed class ForestAccess(SimulationWorld world)
{
    private readonly TerrainMap map = world.Map;
    private readonly double reach = world.Tuning[Tune.ForestWorkReach];
    private readonly double minimum = world.Tuning[Tune.MinimumServiceCondition];
    private readonly HashSet<int> connected = new();

    internal static double Condition(TerrainMap map, int tile) =>
        map.IsRoadTile(tile) ? map.GetRoadCondition(tile) : 1 - map.GetSkidTrailWear(tile);

    internal IEnumerable<int> SurveyWork()
    {
        var queue = new Queue<int>();
        void Visit(int tile)
        {
            if (Condition(map, tile) >= minimum && connected.Add(tile)) queue.Enqueue(tile);
        }
        var depots = world.Logistics.Depots;
        for (int i = 0; i < depots.Count; i++) {
            var depot = depots[i];
            foreach (int dock in map.FindNetworkDocks(depot.Footprint)) Visit(dock);
            yield return 1;
        }
        var next = new int[4];
        while (queue.TryDequeue(out int tile)) {
            int n = map.GetNetworkNeighbours(tile, next);
            for (int i = 0; i < n; i++) Visit(next[i]);
            yield return 1;
        }
    }

    internal bool Serves(int tile)
    {
        if (reach <= 0) return true;
        if (connected.Count == 0 || !map.IsValidTileId(tile)) return false;
        int rows = map.Settings.TileRows, x = tile / rows, y = tile % rows, radius = (int)reach;
        for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++) {
                if ((uint)(y + dy) >= rows || dx * dx + dy * dy > reach * reach) continue;
                if (connected.Contains((x + dx) * rows + y + dy)) return true;
            }
        return false;
    }
}
