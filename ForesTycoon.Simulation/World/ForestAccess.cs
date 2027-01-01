using System;
using System.Collections.Generic;
using ForesTycoon.Map;

namespace ForesTycoon;

/// <summary>One command or survey. Road damage can change even when no new road has been built.</summary>
internal sealed class ForestAccess(TerrainMap map, ForestryLogistics logistics)
{
    internal ForestAccess(SimulationWorld world) : this(world.Map, world.Logistics) { }
    private readonly double reach = logistics.Tuning[Tune.ForestWorkReach];
    private readonly double minimum = logistics.Tuning[Tune.MinimumServiceCondition];
    private readonly HashSet<int> connected = new();

    internal static double Condition(TerrainMap map, int tile) =>
        map.IsRoadTile(tile) ? map.GetRoadCondition(tile) : 1 - map.GetSkidTrailWear(tile);

    internal IEnumerable<int> SurveyWork()
    {
        if (reach <= 0) yield break;
        var queue = new Queue<int>();
        void Visit(int tile)
        {
            if (Condition(map, tile) >= minimum && connected.Add(tile)) queue.Enqueue(tile);
        }
        var depots = logistics.Depots;
        for (int i = 0; i < depots.Count; i++) {
            var depot = depots[i];
            if (depot.Estate != logistics.Acting.Number) continue;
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
