using System;
using System.Collections.Generic;
using ForesTycoon.Map;

namespace ForesTycoon;

/// <summary>One shuttle from a landing to the nearest receiving station, over the shared rail network.</summary>
internal sealed class RailService
{
    internal const float Capacity = 12;
    internal int From, To;
    internal int[] Route;
    internal bool Running, Returning;
    internal double Position, Value, Delivered, Dwell;
    internal float Cargo;
    internal TimberGrades Grades;
}

internal sealed partial class ForestryLogistics
{
    /// <summary>Derived from <see cref="Tracks"/> by <see cref="RebuildServices"/>.</summary>
    internal readonly List<RailService> Railways = new();

    /// <summary>The piece whose free end is <paramref name="tile"/>. A switch is never a free end.</summary>
    internal RailLine FreeEnd(int tile) => terrain.IsRailJunction(tile) ? null : Tracks.Find(p => p.OpenEnd(tile));
    internal bool IsRailJunction(int tile) => terrain.IsRailJunction(tile);
    internal bool IsRailDiamond(int tile) => TerrainMap.CountEdges(terrain.GetRailEdges(tile)) == 4;

    /// <summary>Whether more than one service runs over <paramref name="tile"/>.</summary>
    internal bool SharedRailTile(int tile)
    {
        int count = 0;
        foreach (var service in Railways)
            if (Array.IndexOf(service.Route, tile) >= 0 && ++count > 1) return true;
        return false;
    }

    /// <summary>Routes every landing to its nearest receiving station. A service keeps its train while its route
    /// stands; on a new route it keeps the cargo and restarts from the landing.</summary>
    internal void RebuildServices()
    {
        var receiving = new Dictionary<int, int>();
        foreach (var piece in Tracks) if (piece.To >= 0) receiving[piece.Tiles[^1]] = piece.To;
        var services = new List<RailService>();
        foreach (var piece in Tracks) {
            if (piece.From < 0) continue;
            var route = TraceRail(piece.Tiles[0], receiving.ContainsKey);
            if (route == null) continue;
            var service = Railways.Find(s => s.From == piece.From) ?? new RailService { From = piece.From };
            if (service.Route == null || !service.Route.AsSpan().SequenceEqual(route)) {
                if (service.Route != null) (service.Position, service.Returning) = (0, false);
                service.Route = route;
            }
            service.To = receiving[route[^1]];
            services.Add(service);
        }
        Railways.Clear();
        Railways.AddRange(services);
    }

    private bool RailConnected(int a, int b) => TraceRail(a, t => t == b) != null;

    /// <summary>Shortest rail path from <paramref name="start"/> to the first tile meeting <paramref name="goal"/>.
    /// Trains turn at switches but run straight over diamonds.</summary>
    private int[] TraceRail(int start, Func<int, bool> goal)
    {
        var parent = new Dictionary<(int Tile, int Back), (int Tile, int Back)>();
        var open = new Queue<(int Tile, int Back)>();
        open.Enqueue((start, -1));
        Span<int> next = stackalloc int[4];
        while (open.TryDequeue(out var here)) {
            if (here.Tile != start && goal(here.Tile)) {
                var path = new List<int>();
                for (var at = here; at.Tile != start; at = parent[at]) path.Add(at.Tile);
                path.Add(start);
                path.Reverse();
                return path.ToArray();
            }
            bool diamond = here.Back >= 0 && IsRailDiamond(here.Tile);
            int n = terrain.GetRailNeighbours(here.Tile, next);
            for (int i = 0; i < n; i++) {
                int tile = next[i];
                if (tile == here.Back || diamond && tile != 2 * here.Tile - here.Back) continue;
                // Keyed by the way in, so a diamond is passed once along each track.
                if (parent.TryAdd((tile, here.Tile), here)) open.Enqueue((tile, here.Tile));
            }
        }
        return null;
    }
}
