using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon.Map
{
    /// <summary>
    /// The transport network every vehicle drives on: built roads (asphalt, macadam) and skid trails, the cheapest
    /// kind, which is only ruts on the natural ground. Paths prefer good roads; a trail costs several road tiles of
    /// travel, so a truck uses one only where nothing better leads.
    /// </summary>
    internal sealed partial class TerrainMap
    {
        public bool IsNetworkTile(int tileId) => IsRoadTile(tileId) || IsSkidTrail(tileId);

        /// <summary>The <c>route.surface</c> input of the route rules: 1 asphalt, 2 macadam, 4 dirt road, 3 skid trail, 0 bare ground.</summary>
        public double RouteSurface(int tileId) => IsRoadTile(tileId)
            ? roads.GetPaving(tileId).Surface() switch { RoadPaving.Asphalt => 1, RoadPaving.Macadam => 2, _ => 4 } : IsSkidTrail(tileId) ? 3 : 0;
        /// <summary>The <c>route.damage</c> input: road wear, or the rut depth of a trail.</summary>
        public double RouteDamage(int tileId) => IsRoadTile(tileId) ? 1 - GetRoadCondition(tileId) : GetSkidTrailWear(tileId);
        /// <summary>Route cost under the built-in rules; the game prices routes with the project's own graph.</summary>
        public float NetworkCost(int tileId) => ForesTycoon.Rules.LogisticsRules.NetworkCost(RouteSurface(tileId), RouteDamage(tileId));

        /// <summary>Visible arms, including the reciprocal road exits at trail junctions.</summary>
        public RoadEdge GetNetworkEdges(int tileId)
        {
            if (!TryNetworkEdges(tileId, out _, out var edges)) return RoadEdge.None;
            Span<int> neighbours = stackalloc int[4];
            int count = GetNetworkNeighbours(tileId, neighbours), size = nodeRows - 1;
            for (int i = 0; i < count; i++)
                edges |= EdgeToNeighbor(tileId / size, tileId % size, neighbours[i] / size, neighbours[i] % size);
            return edges;
        }

        /// <summary>
        /// The arms to draw: a road also runs up to the gate cells of a building beside it, but not towards a skid
        /// trail, which is no built road. A level crossing keeps its own two arms.
        /// </summary>
        internal RoadEdge GetVisibleArms(int tileId)
        {
            var edges = GetBuiltEdges(tileId);
            if (edges == RoadEdge.None || IsRail(tileId)) return edges;
            Span<int> neighbours = stackalloc int[4];
            int count = GetTileNeighbours(tileId, neighbours), size = nodeRows - 1;
            foreach (int next in neighbours[..count])
                if (IsGate(next, tileId)) edges |= EdgeToNeighbor(tileId / size, tileId % size, next / size, next % size);
            return edges;
        }

        /// <summary>The connections of a trail, or those of a road without the trails that reach it.</summary>
        internal RoadEdge GetBuiltEdges(int tileId)
        {
            var edges = GetNetworkEdges(tileId);
            if (!IsRoadTile(tileId)) return edges;
            Span<int> neighbours = stackalloc int[4];
            int count = GetNetworkNeighbours(tileId, neighbours), size = nodeRows - 1;
            foreach (int next in neighbours[..count])
                if (!IsRoadTile(next)) edges &= ~EdgeToNeighbor(tileId / size, tileId % size, next / size, next % size);
            return edges;
        }

        /// <summary>The network tiles a vehicle can drive to from <paramref name="tileId"/>.</summary>
        public int GetNetworkNeighbours(int tileId, Span<int> result)
        {
            if (!IsValidTileId(tileId) || !TryNetworkEdges(tileId, out bool road, out var edges)) return 0;
            int size = nodeRows - 1, u = tileId / size, v = tileId % size, count = 0;
            // Keep the WS, SE, EN, NW order for deterministic searches.
            if (v > 0 && Connects(road, edges, RoadEdge.WS, tileId - 1)) result[count++] = tileId - 1;
            if (u + 1 < nodeCols - 1 && Connects(road, edges, RoadEdge.SE, tileId + size)) result[count++] = tileId + size;
            if (v + 1 < size && Connects(road, edges, RoadEdge.EN, tileId + 1)) result[count++] = tileId + 1;
            if (u > 0 && Connects(road, edges, RoadEdge.NW, tileId - size)) result[count++] = tileId - size;
            return count;
        }

        private bool TryNetworkEdges(int id, out bool road, out RoadEdge edges)
        {
            edges = roads.GetEdges(id);
            road = edges != RoadEdge.None;
            if (road) return true;
            if (!skidTrails.TryGetValue(id, out var trail)) return false;
            edges = trail.Edges;
            return true;
        }

        internal bool JoinsNetwork(RoadPlanStep step, int exclude = -1)
        {
            int id = step.TileId, size = nodeRows - 1;
            if (IsNetworkTile(id)) return true;
            Span<int> neighbours = stackalloc int[4];
            int count = GetTileNeighbours(id, neighbours);
            for (int i = 0; i < count; i++) {
                int other = neighbours[i];
                if (other == exclude) continue;
                var edge = EdgeToNeighbor(id / size, id % size, other / size, other % size);
                if (Connects(true, step.Edges, edge, other)) return true;
            }
            return false;
        }

        private bool Connects(bool road, RoadEdge edges, RoadEdge exit, int other) =>
            TryNetworkEdges(other, out bool otherRoad, out var otherEdges)
            && Connects(road, edges, exit, otherRoad, otherEdges);

        private static bool Connects(bool aRoad, RoadEdge a, RoadEdge exit, bool bRoad, RoadEdge b)
        {
            RoadEdge entry = Opposite(exit);
            // A dead end joins the network straight ahead, even across separately drawn strokes.
            if (a == entry || b == exit) return true;
            if (aRoad == bRoad) return (a & exit) != 0 && (b & entry) != 0;
            // A trail's loose end beside a road joins it too.
            return aRoad ? (b & entry) != 0 || CountEdges(b) <= 1
                         : (a & exit) != 0 || CountEdges(a) <= 1;
        }

        public bool AreNetworkNeighbours(int a, int b)
        {
            if (!IsValidTileId(a) || !IsValidTileId(b)) return false;
            int size = nodeRows - 1;
            var edge = EdgeToNeighbor(a / size, a % size, b / size, b % size);
            return edge != RoadEdge.None && TryNetworkEdges(a, out bool road, out var edges)
                && Connects(road, edges, edge, b);
        }

        /// <summary>Cheapest path over the network (Dijkstra); empty when not connected.</summary>
        public int[] FindNetworkPath(int start, int end) => FindNetworkPath(start, end, out _);

        public int[] FindNetworkPath(int start, int end, out float totalCost, Func<int, int, float, float> edgeCost = null)
        {
            var result = new WorkResult<(int[] Path, float Cost)>();
            SimulationWork.Complete(FindNetworkPathWork(start, end, result, edgeCost));
            totalCost = result.Value.Cost;
            return result.Value.Path;
        }

        internal IEnumerable<int> FindNetworkPathWork(int start, int end, WorkResult<(int[] Path, float Cost)> result,
            Func<int, int, float, float> edgeCost = null)
        {
            if (!IsNetworkTile(start) || !IsNetworkTile(end)) {
                result.Value = (Array.Empty<int>(), float.PositiveInfinity);
                yield break;
            }
            if (start == end) { result.Value = (new[] { start }, 0); yield break; }
            foreach (int unit in SearchNetworkWork(start, null, end, null, result, edgeCost)) yield return unit;
        }

        internal IEnumerable<int> MaintenancePathWork(int start, int end, WorkResult<(int[] Path, float Cost)> result)
        {
            if (!IsRoadTile(start) || !IsRoadTile(end)) {
                result.Value = (Array.Empty<int>(), float.PositiveInfinity);
                yield break;
            }
            foreach (int unit in FindNetworkPathWork(start, end, result,
                (_, to, _) => IsRoadTile(to) ? 1 : float.PositiveInfinity)) yield return unit;
        }

        // One search from all dispatch docks to the nearest admissible receiving dock.
        internal IEnumerable<int> FindNetworkPathWork(HashSet<int> starts, HashSet<int> ends,
            WorkResult<(int[] Path, float Cost)> result, Func<int, int, float, float> edgeCost) =>
            SearchNetworkWork(-1, starts, -1, ends, result, edgeCost);

        private IEnumerable<int> SearchNetworkWork(int start, HashSet<int> starts, int end, HashSet<int> ends,
            WorkResult<(int[] Path, float Cost)> result, Func<int, int, float, float> edgeCost)
        {
            result.Value = (Array.Empty<int>(), float.PositiveInfinity);
            if (ends?.Count == 0) yield break;
            var best = new Dictionary<int, (float Cost, int Previous)>();
            // Tile id breaks equal-cost ties independently of heap implementation details.
            var open = new PriorityQueue<int, (float Cost, int Tile)>();
            void Seed(int tile) {
                best[tile] = (0, -1);
                open.Enqueue(tile, (0, tile));
            }
            if (starts == null) Seed(start);
            else foreach (int tile in starts) { if (IsNetworkTile(tile)) Seed(tile); yield return 1; }
            int[] next = new int[4];
            while (open.TryDequeue(out int tile, out var priority))
            {
                yield return 1;
                float c = priority.Cost;
                if (c > best[tile].Cost) continue;
                if (ends?.Contains(tile) ?? (tile == end))
                {
                    var path = new List<int>();
                    for (int t = tile; t >= 0; t = best[t].Previous) { path.Add(t); yield return 1; }
                    var ordered = new int[path.Count];
                    for (int i = 0; i < ordered.Length; i++) { yield return 1; ordered[i] = path[path.Count - 1 - i]; }
                    result.Value = (ordered, c); yield break;
                }
                int count = GetNetworkNeighbours(tile, next);
                for (int i = 0; i < count; i++)
                {
                    if (AgainstLane(tile, next[i])) continue;
                    float step = edgeCost == null ? NetworkCost(next[i]) : edgeCost(tile, next[i], 1);
                    if (float.IsPositiveInfinity(step)) continue;
                    if (!float.IsFinite(step) || step <= 0) throw new InvalidOperationException("Route costs must be finite and positive, or positive infinity to forbid an edge.");
                    float nc = c + step;
                    if (best.TryGetValue(next[i], out var known) && known.Cost <= nc) continue;
                    best[next[i]] = (nc, tile);
                    open.Enqueue(next[i], (nc, next[i]));
                }
            }
            yield break;
        }

        /// <summary>Centre and slope of the surface a vehicle drives on: the frozen road surface, or the natural ground of a trail.</summary>
        public bool TryGetNetworkSurface(int tileId, out Vector3 center, out Vector2 gradient)
        {
            if (TryGetRoadSurface(tileId, out center, out gradient)) return true;
            if (!IsSkidTrail(tileId)) return false;
            GetTrailSurfaceCorners(tileId, out Vector3 w, out Vector3 s, out Vector3 e, out Vector3 n);
            center = (w + s + e + n) * 0.25f;
            Vector3 normal = Vector3.Cross(s - w, n - w) + Vector3.Cross(n - e, s - e);
            gradient = new Vector2(-normal.X / normal.Z, -normal.Y / normal.Z);
            return true;
        }

        /// <summary>Trail ramps meet the locked road edge and taper back to natural ground.</summary>
        public void GetTrailSurfaceCorners(int tileId, out Vector3 w, out Vector3 s, out Vector3 e, out Vector3 n)
        {
            GetSurfaceCorners(tiles[tileId], out w, out s, out e, out n);
        }

        /// <summary>Height on the driving surface, with ordinary ground as the fallback inside work yards.</summary>
        public bool TryGetDrivingSurfaceZ(double x, double y, out float z)
        {
            if (!TryGetTileCoordinates(x, y, out int u, out int v, out double localX, out double localY))
            { z = 0; return false; }
            Tile tile = GetTile(u, v);
            if (!IsNetworkTile(tile.Id)) return TryGetSurfaceZ(x, y, out z);
            z = LockedSurfaceZ(tile, (float)localX, (float)localY);
            if (IsRoadTile(tile.Id) && HasRailBed(tile.Id)) {
                float distance = (RailEdges(tile.Id) & RoadEdge.WS) != 0
                    ? ((float)localX - .5f) * TileWidth : ((float)localY - .5f) * TileHeight;
                z += WorldScale.CrossingRise(distance);
            }
            return true;
        }

        internal float LockedSurfaceZ(Tile tile, float fx, float fy, Dictionary<int,int> planned = null)
        {
            float Height(Node n) => planned == null ? RoadSurfaceZ(n) : planned[n.Id] * tileSizeM;
            float w = Height(tile.W), s = Height(tile.S), e = Height(tile.E), n = Height(tile.N);
            return (w + (s - w) * fx) * (1 - fy) + (n + (e - n) * fx) * fy;
        }

        // A vehicle can work on a network tile or beside it. One footprint tile has at most five docks.
        private int NetworkDocks(int id, Span<int> docks)
        {
            int neighbours = GetTileNeighbours(id, docks), count = 0;
            for (int i = 0; i < neighbours; i++)
                if (IsNetworkTile(docks[i])) docks[count++] = docks[i];
            if (IsNetworkTile(id)) docks[count++] = id;
            return count;
        }

        internal bool HasNetworkDock(int id) => NetworkDocks(id, stackalloc int[5]) > 0;

        internal bool IsNetworkDock(int tile, ReadOnlySpan<int> footprint)
        {
            if (!IsNetworkTile(tile)) return false;
            Span<int> neighbours = stackalloc int[4];
            int count = GetTileNeighbours(tile, neighbours);
            foreach (int id in footprint)
                if (id == tile || neighbours[..count].Contains(id)) return true;
            return false;
        }

        /// <summary>Where vehicles work a building. A plant with a receiving lane has its last stand there, or its first one for <paramref name="timber"/>.</summary>
        public List<int> FindNetworkDocks(ReadOnlySpan<int> ids, bool timber = false)
        {
            var result = new List<int>();
            if (GatesOf(ids) is { Count: > 0 } gates) {
                foreach (var gate in gates) {
                    int dock = gate.Road;
                    if (laneTiles.TryGetValue(dock, out var place)) dock = place.Lane.Tiles[place.Lane.Stands[timber ? 0 : ^1]];
                    if (!result.Contains(dock)) result.Add(dock);
                }
                result.Sort();
                return result;
            }
            Span<int> docks = stackalloc int[5];
            foreach (int id in ids)
                foreach (int dock in docks[..NetworkDocks(id, docks)])
                    if (!result.Contains(dock)) result.Add(dock);
            result.Sort();
            return result;
        }
    }
}
