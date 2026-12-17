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
    /// <summary>Held at the edge of shared track another train holds. Not saved.</summary>
    internal bool Waiting;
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

    /// <summary>Routes every landing to its mill: the one it already serves (or <paramref name="mills"/> names) while
    /// that stays reachable, otherwise the nearest. A service keeps its train while its route stands; on a new route it
    /// keeps the cargo and restarts from the landing.</summary>
    internal void RebuildServices(IReadOnlyDictionary<int, int> mills = null)
    {
        var receiving = new Dictionary<int, int>();
        foreach (var piece in Tracks) if (piece.To >= 0) receiving[piece.Tiles[^1]] = piece.To;
        var services = new List<RailService>();
        foreach (var piece in Tracks) {
            if (piece.From < 0) continue;
            var service = Railways.Find(s => s.From == piece.From);
            int mill = service?.To ?? mills?.GetValueOrDefault(piece.From, -1) ?? -1;
            // Haul orders and the cargo on board name the mill, so a nearer one joining the network does not take the train.
            var route = mill < 0 ? null : TraceRail(piece.Tiles[0], t => receiving.GetValueOrDefault(t, -1) == mill);
            route ??= TraceRail(piece.Tiles[0], receiving.ContainsKey);
            // A legacy line whose bed could not be graded again has no rail edges; it still runs end to end.
            if (route == null && piece.Complete) route = piece.Tiles;
            if (route == null) continue;
            service ??= new RailService { From = piece.From };
            if (service.Route == null || !service.Route.AsSpan().SequenceEqual(route)) {
                if (service.Route != null) (service.Position, service.Returning) = (0, false);
                service.Route = route;
            }
            service.To = receiving[route[^1]];
            services.Add(service);
        }
        Railways.Clear();
        Railways.AddRange(services);
        RebuildReservations();
    }

    /// <summary>Whether the rail edges over <paramref name="tiles"/> hold no ring. A diamond is two separate tracks.</summary>
    private bool RailForest(IEnumerable<int> tiles)
    {
        var root = new Dictionary<int, int>();
        int Find(int node)
        {
            while (root.TryGetValue(node, out int up) && up != node) node = root[node] = root.GetValueOrDefault(up, up);
            return node;
        }
        // One node per tile, or one per axis on a diamond: east-west moves by 1, north-south by a row.
        int Node(int tile, int other) => 2 * tile + (IsRailDiamond(tile) && Math.Abs(other - tile) != 1 ? 1 : 0);
        Span<int> next = stackalloc int[4];
        foreach (int tile in tiles) {
            int n = terrain.GetRailNeighbours(tile, next);
            for (int i = 0; i < n; i++) {
                if (next[i] < tile) continue;
                int a = Find(Node(tile, next[i])), b = Find(Node(next[i], tile));
                if (a == b) return false;
                root[a] = b;
            }
        }
        return true;
    }

    // Shared tile → the train holding it. Rebuilt from positions on load and on a route change, never saved.
    private readonly Dictionary<int, RailService> railReservations = new();
    private readonly HashSet<int> railSeen = new(), railShared = new();

    // Rescanned each tick without allocating, like the crossings: tests and tools may add services directly.
    private void FindSharedRail()
    {
        railSeen.Clear();
        railShared.Clear();
        foreach (var service in Railways)
            foreach (int tile in service.Route)
                if (!railSeen.Add(tile)) railShared.Add(tile);
    }

    // Shared track, plus a lone own tile between two shared stretches: a train's body is longer than one tile, so
    // one waiting there would still hold the stretch behind it.
    private bool InRun(int[] route, int i) => railShared.Contains(route[i]) ||
        i > 0 && i < route.Length - 1 && railShared.Contains(route[i - 1]) && railShared.Contains(route[i + 1]);

    /// <summary>Gives each train the run tiles under its drawn body, then the whole of each such run that holds no other
    /// train; a train sharing a run keeps only its body and <see cref="ReserveAhead"/> sorts out the rest. First come where
    /// a save has trains overlapping.</summary>
    internal void RebuildReservations()
    {
        railReservations.Clear();
        FindSharedRail();
        foreach (var service in Railways) {
            var body = TrainBody(service, service.Position);
            for (int k = 0; k < service.Route.Length; k++)
                if (Covers(body, k) && InRun(service.Route, k)) railReservations.TryAdd(service.Route[k], service);
        }
        foreach (var service in Railways) {
            var route = service.Route;
            var body = TrainBody(service, service.Position);
            for (int k = 0; k < route.Length; k++) {
                if (!Covers(body, k) || !InRun(route, k)) continue;
                int lo = k, hi = k;
                while (lo > 0 && InRun(route, lo - 1)) lo--;
                while (hi < route.Length - 1 && InRun(route, hi + 1)) hi++;
                bool alone = true;
                for (int i = lo; i <= hi && alone; i++)
                    alone = !railReservations.TryGetValue(route[i], out var holder) || holder == service;
                if (alone) for (int i = lo; i <= hi; i++) railReservations.TryAdd(route[i], service);
                k = hi;
            }
        }
    }

    /// <summary>Clamps a move from <paramref name="old"/> to <paramref name="next"/> so the drawn train stays off a run
    /// another train holds. Entering a run takes all of it at once, or none, so a waiting train holds no shared track
    /// and the forest cannot deadlock.</summary>
    private double ReserveAhead(RailService line, double old, double next)
    {
        int sign = Math.Sign(next - old);
        if (sign == 0) return next;
        var route = line.Route;
        var (from, to) = (TrainBody(line, old), TrainBody(line, next));
        // Tiles the body newly covers, in travel order.
        for (int k = sign > 0 ? (int)Math.Ceiling(from.Front + .5 - 1e-9) : (int)Math.Floor(from.Rear - .5 + 1e-9);
             k >= 0 && k < route.Length && Covers(to, k); k += sign) {
            if (!InRun(route, k) || railReservations.GetValueOrDefault(route[k]) == line) continue;
            int end = k;
            while (end + sign >= 0 && end + sign < route.Length && InRun(route, end + sign)) end += sign;
            for (int i = k; i != end + sign; i += sign)
                if (railReservations.TryGetValue(route[i], out var holder) && holder != line) {
                    line.Waiting = true;
                    return sign > 0 ? Math.Max(old, PositionWithFront(line, k - .5)) : Math.Min(old, PositionWithRear(line, k + .5));
                }
            for (int i = k; i != end + sign; i += sign) railReservations[route[i]] = line;
        }
        return next;
    }

    /// <summary>Frees run tiles the drawn train has left, except a run ending at the mill: the train reverses there
    /// and keeps it until it is back on its own track.</summary>
    private void ReleaseBehind(RailService line)
    {
        var route = line.Route;
        var body = TrainBody(line, line.Position);
        bool ownAhead = false;
        for (int i = route.Length - 1; i >= 0; i--) {
            if (!InRun(route, i)) { ownAhead = true; continue; }
            bool behind = line.Returning ? i - .5 >= body.Front - 1e-9 : ownAhead && i + .5 <= body.Rear + 1e-9;
            if (behind && railReservations.GetValueOrDefault(route[i]) == line) railReservations.Remove(route[i]);
        }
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
