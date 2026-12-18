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

        /// <summary>Relative travel cost of entering a tile: asphalt 1, macadam a little more, a skid trail much more.</summary>
        /// <summary>The <c>route.surface</c> input of the route rules: 1 asphalt, 2 macadam, 4 dirt road, 3 skid trail, 0 bare ground.</summary>
        public double RouteSurface(int tileId) => IsRoadTile(tileId)
            ? roads.GetPaving(tileId) switch { RoadPaving.Asphalt => 1, RoadPaving.Macadam => 2, _ => 4 } : IsSkidTrail(tileId) ? 3 : 0;
        /// <summary>The <c>route.damage</c> input: road wear, or the rut depth of a trail.</summary>
        public double RouteDamage(int tileId) => IsRoadTile(tileId) ? 1 - GetRoadCondition(tileId) : GetSkidTrailWear(tileId);
        /// <summary>Route cost under the built-in rules; the game prices routes with the project's own graph.</summary>
        public float NetworkCost(int tileId) => ForesTycoon.Rules.LogisticsRules.NetworkCost(RouteSurface(tileId), RouteDamage(tileId));

        /// <summary>Visible arms, including the reciprocal road exits at trail junctions.</summary>
        public RoadEdge GetNetworkEdges(int tileId)
        {
            if (!IsNetworkTile(tileId)) return RoadEdge.None;
            RoadEdge edges = roads.Has(tileId) ? roads.GetEdges(tileId) : GetSkidTrailEdges(tileId);
            Span<int> neighbours = stackalloc int[4];
            int count = GetNetworkNeighbours(tileId, neighbours), size = nodeRows - 1;
            for (int i = 0; i < count; i++)
                edges |= EdgeToNeighbor(tileId / size, tileId % size, neighbours[i] / size, neighbours[i] % size);
            return edges;
        }

        /// <summary>The network tiles a vehicle can drive to from <paramref name="tileId"/>.</summary>
        public int GetNetworkNeighbours(int tileId, Span<int> result)
        {
            if (!IsValidTileId(tileId) || !IsNetworkTile(tileId)) return 0;
            int tpc = nodeRows - 1, u = tileId / tpc, v = tileId % tpc, count = 0;
            for (int k = 0; k < 4; k++)
            {
                var (du, dv, mine, theirs) = k switch
                {
                    0 => (0, -1, RoadEdge.WS, RoadEdge.EN),
                    1 => (1, 0, RoadEdge.SE, RoadEdge.NW),
                    2 => (0, 1, RoadEdge.EN, RoadEdge.WS),
                    _ => (-1, 0, RoadEdge.NW, RoadEdge.SE)
                };
                if (!checkTile(u + du, v + dv)) continue;
                int other = (u + du) * tpc + v + dv;
                if (Connects(tileId, mine, other, theirs)) result[count++] = other;
            }
            return count;
        }

        internal bool JoinsNetwork(RoadPlanStep step, int exclude = -1)
        {
            int id = step.TileId, size = nodeRows - 1;
            if (IsNetworkTile(id)) return true;
            Span<int> neighbours = stackalloc int[4];
            int count = GetTileNeighbours(id, neighbours);
            for (int i = 0; i < count; i++) {
                int other = neighbours[i];
                if (other == exclude || !IsNetworkTile(other)) continue;
                var edge = EdgeToNeighbor(id / size, id % size, other / size, other % size);
                bool road = roads.Has(other);
                if (Connects(true, false, step.Edges, edge, road, IsSkidTrail(other),
                    road ? roads.GetEdges(other) : GetSkidTrailEdges(other), Opposite(edge))) return true;
            }
            return false;
        }

        // Explicit arms join normally; a dead end also joins the network directly ahead of its open end.
        // This lets separately drawn surface types meet without requiring a repainted overlap tile.
        private bool Connects(int a, RoadEdge aEdge, int b, RoadEdge bEdge)
        {
            bool aRoad = roads.Has(a), bRoad = roads.Has(b), aTrail = IsSkidTrail(a), bTrail = IsSkidTrail(b);
            if (!(aRoad || aTrail) || !(bRoad || bTrail)) return false;
            RoadEdge aEdges = aRoad ? roads.GetEdges(a) : GetSkidTrailEdges(a);
            RoadEdge bEdges = bRoad ? roads.GetEdges(b) : GetSkidTrailEdges(b);
            return Connects(aRoad, aTrail, aEdges, aEdge, bRoad, bTrail, bEdges, bEdge);
        }

        private static bool Connects(bool aRoad, bool aTrail, RoadEdge aEdges, RoadEdge aEdge,
            bool bRoad, bool bTrail, RoadEdge bEdges, RoadEdge bEdge)
        {
            if (aEdges == Opposite(aEdge) || bEdges == Opposite(bEdge)) return true;
            if (aRoad && bRoad) return (aEdges & aEdge) != 0 && (bEdges & bEdge) != 0;
            bool aHas = (aRoad || aTrail) && (aEdges & aEdge) != 0;
            bool bHas = (bRoad || bTrail) && (bEdges & bEdge) != 0;
            // A trail's loose end beside a road joins it too: the machines drive off the road onto it.
            bool aLoose = aTrail && CountEdges(aEdges) <= 1 && bRoad;
            bool bLoose = bTrail && CountEdges(bEdges) <= 1 && aRoad;
            return aRoad ? bHas || bLoose : bRoad ? aHas || aLoose : aHas && bHas;
        }

        public bool AreNetworkNeighbours(int a, int b)
        {
            Span<int> next = stackalloc int[4];
            int count = IsNetworkTile(a) ? GetNetworkNeighbours(a, next) : 0;
            for (int i = 0; i < count; i++) if (next[i] == b) return true;
            return false;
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
            var cost = new Dictionary<int, float>();
            var previous = new Dictionary<int, int>();
            // Tile id breaks equal-cost ties independently of heap implementation details.
            var open = new PriorityQueue<int, (float Cost, int Tile)>();
            void Seed(int tile) {
                cost[tile] = 0;
                previous[tile] = -1;
                open.Enqueue(tile, (0, tile));
            }
            if (starts == null) Seed(start);
            else foreach (int tile in starts) { if (IsNetworkTile(tile)) Seed(tile); yield return 1; }
            int[] next = new int[4];
            while (open.TryDequeue(out int tile, out var priority))
            {
                yield return 1;
                float c = priority.Cost;
                if (c > cost[tile]) continue;
                if (ends?.Contains(tile) ?? (tile == end))
                {
                    var path = new List<int>();
                    for (int t = tile; t >= 0; t = previous[t]) { path.Add(t); yield return 1; }
                    var ordered = new int[path.Count];
                    for (int i = 0; i < ordered.Length; i++) { yield return 1; ordered[i] = path[path.Count - 1 - i]; }
                    result.Value = (ordered, c); yield break;
                }
                int count = GetNetworkNeighbours(tile, next);
                for (int i = 0; i < count; i++)
                {
                    float step = edgeCost == null ? NetworkCost(next[i]) : edgeCost(tile, next[i], 1);
                    if (float.IsPositiveInfinity(step)) continue;
                    if (!float.IsFinite(step) || step <= 0) throw new InvalidOperationException("Route costs must be finite and positive, or positive infinity to forbid an edge.");
                    float nc = c + step;
                    if (cost.TryGetValue(next[i], out float known) && known <= nc) continue;
                    cost[next[i]] = nc; previous[next[i]] = tile; open.Enqueue(next[i], (nc, next[i]));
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
            return true;
        }

        internal float LockedSurfaceZ(Tile tile, float fx, float fy, Dictionary<int,int> planned = null)
        {
            float Height(Node n) => planned == null ? RoadSurfaceZ(n) : planned[n.Id] * tileSizeM;
            float w = Height(tile.W), s = Height(tile.S), e = Height(tile.E), n = Height(tile.N);
            return (w + (s - w) * fx) * (1 - fy) + (n + (e - n) * fx) * fy;
        }

        /// <summary>Network tiles beside the given tiles (where a vehicle stops to work at them), sorted.</summary>
        public List<int> FindNetworkDocks(IEnumerable<int> ids)
        {
            var result = new List<int>();
            Span<int> next = stackalloc int[4];
            foreach (int id in ids)
            {
                if (IsNetworkTile(id) && !result.Contains(id)) result.Add(id);
                int count = GetTileNeighbours(id, next);
                for (int i = 0; i < count; i++) if (IsNetworkTile(next[i]) && !result.Contains(next[i])) result.Add(next[i]);
            }
            result.Sort();
            return result;
        }
    }
}
