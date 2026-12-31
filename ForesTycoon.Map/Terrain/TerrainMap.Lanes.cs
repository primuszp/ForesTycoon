using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon.Map
{
    /// <summary>
    /// The plant's own road along its front, in driving order; a plant that does not face the public road has it round three sides.
    /// Lorries turn in at the first tile, stop at a stand and leave at the last one, so none stops on the public road or turns round. <see cref="Stands"/> are indices into the tiles, <see cref="Shifts"/> metres past their middle.
    /// </summary>
    internal sealed record ReceivingLane(int[] Tiles, int[] Stands, float[] Shifts);

    internal sealed partial class TerrainMap
    {
        private readonly Dictionary<int, (ReceivingLane Lane, int Index)> laneTiles = new();

        internal bool IsLaneTile(int tile) => laneTiles.ContainsKey(tile);

        internal ReceivingLane LaneOf(int tile) => laneTiles.TryGetValue(tile, out var place) ? place.Lane : null;

        // The public road along every lane, between and with its two junctions: as wide as a first class road, so lorries that wait or turn there can be met.
        private readonly Dictionary<int, int[]> laneFronts = new();
        private readonly HashSet<int> wideFront = new();

        /// <summary>Whether the step drives a receiving lane the wrong way, or joins or leaves it anywhere but at its ends.</summary>
        internal bool AgainstLane(int from, int to)
        {
            if (laneTiles.Count == 0) return false;
            bool leaves = laneTiles.TryGetValue(from, out var a), enters = laneTiles.TryGetValue(to, out var b);
            if (leaves && enters && a.Lane == b.Lane) return b.Index != a.Index + 1;
            return leaves && a.Index != a.Lane.Tiles.Length - 1 || enters && b.Index != 0;
        }

        /// <summary>The way lorries drive at a stand; stands are never at a corner.</summary>
        internal Vector2 LaneHeading(int tile)
        {
            var (lane, i) = laneTiles[tile];
            TryGetTileCenter(lane.Tiles[i - 1], out var before); TryGetTileCenter(lane.Tiles[i + 1], out var after);
            return (after - before).Xy.Normalized();
        }

        /// <summary>How far a lorry's stopping place lies from the middle of a lane tile, world units along the lane.</summary>
        internal Vector2 LaneShift(int tile)
        {
            if (laneTiles.Count == 0 || !laneTiles.TryGetValue(tile, out var place)) return default;
            int stand = Array.IndexOf(place.Lane.Stands, place.Index);
            return stand < 0 ? default : LaneHeading(tile) * (place.Lane.Shifts[stand] * Engine.WorldScale.MetresToWorld);
        }

        internal void SetLane(ReceivingLane lane)
        {
            for (int i = 0; i < lane.Tiles.Length; i++) laneTiles[lane.Tiles[i]] = (lane, i);
            // The one straight stretch of road that touches both ends; a road joined to the lane later is not in line with it.
            Span<int> starts = stackalloc int[4], ends = stackalloc int[4];
            int size = nodeRows - 1, exits = GetNetworkNeighbours(lane.Tiles[^1], ends);
            foreach (int from in starts[..GetNetworkNeighbours(lane.Tiles[0], starts)]) foreach (int to in ends[..exits]) {
                if (from == to || from / size != to / size && from % size != to % size) continue;
                int step = Math.Sign(to - from) * (from / size == to / size ? 1 : size);
                var front = Enumerable.Range(0, (to - from) / step + 1).Select(i => from + i * step).ToArray();
                if (Array.TrueForAll(front, id => IsRoadTile(id) && !IsLaneTile(id))) laneFronts[lane.Tiles[0]] = front;
            }
            WidenFronts();
        }

        internal void ClearLane(int[] tiles)
        {
            foreach (int id in tiles) laneTiles.Remove(id);
            laneFronts.Remove(tiles[0]);
            WidenFronts();
        }

        private void WidenFronts()
        {
            var before = wideFront.ToArray();
            wideFront.Clear();
            foreach (var front in laneFronts.Values) wideFront.UnionWith(front);
            foreach (int id in wideFront.Union(before)) chunkIndex.MarkTileAndNeighboursDirty(id, ChunkDirtyFlags.Roads);
            NavigationVersion++; // not the surface's own version, which is saved
        }

        /// <summary>
        /// The free row between a square plot and the road that runs along it, one tile longer than the plot at both ends: the lane in driving order,
        /// with the road tiles it leaves from and returns to, and the plot's side as in <see cref="FrontSide"/>. Null where no side has room for one.
        /// A <paramref name="front"/> (1 to 4) away from the road is reached round the plot, clockwise; without room for that the front is the road's side.
        /// </summary>
        internal (int[] Tiles, int From, int To, int Side)? FindLane(int[] plot, Func<int, bool> free, int front = 0)
        {
            int n = (int)Math.Round(Math.Sqrt(plot.Length)), size = nodeRows - 1, u0 = plot[0] / size, v0 = plot[0] % size;
            float level = tiles[plot[0]].W.zPos;
            (int[], int, int, int)? best = null;
            for (int side = 0; side < 4; side++) {
                var lane = new int[n + 2]; var road = new int[n + 2];
                bool fits = true;
                for (int i = 0; i < n + 2 && fits; i++) {
                    // Traffic keeps right, and the plant is on the lorry's right hand.
                    int along = side < 2 ? n - i : i - 1;
                    lane[i] = At(side, along, 1); road[i] = At(side, along, 2);
                    fits = road[i] >= 0 && IsRoadTile(road[i]) && !IsRail(road[i]) && !IsLaneTile(road[i]) && (i == 0 || AreNetworkNeighbours(road[i - 1], road[i])) && Free(lane[i]);
                }
                if (!fits || !Joins(road[0], lane[0]) || !Joins(road[^1], lane[^1])) continue;
                if (side == front - 1) return (lane, road[0], road[^1], side);
                // The better road wins, then the first side.
                if (best is { } other && GetRoadPaving(other.Item2) <= GetRoadPaving(road[0])) continue;
                best = (lane, road[0], road[^1], side);
            }
            if (front > 0 && best is var (_, exit, entrance, beside)) {
                var round = new List<int>();
                for (int turn = 1; turn < 4; turn++) { // the corners belong to two sides
                    int side = (beside + 4 - turn) % 4;
                    for (int i = turn == 1 ? 0 : 1; i < n + 2; i++) round.Add(At(side, side < 2 ? n - i : i - 1, 1));
                }
                if (round.TrueForAll(Free)) return (round.ToArray(), entrance, exit, front - 1);
            }
            return best;

            int At(int side, int along, int depth)
            {
                var (u, v) = side switch { 0 => (u0 + along, v0 - depth), 1 => (u0 + n - 1 + depth, v0 + along), 2 => (u0 + along, v0 + n - 1 + depth), _ => (u0 - depth, v0 + along) };
                return CheckTile(u, v) ? u * size + v : -1;
            }
            bool Free(int id)
            {
                if (id < 0 || HasTransportDeck(id) || HasGroundReservation(id) || HasMobileObject(id) || IsBuildingTile(id) || !free(id)) return false;
                var tile = tiles[id];
                if (ShouldDrawStandingWater(tile) || CountRiverCorners(tile) > 0) return false;
                foreach (var node in new[] { tile.W, tile.S, tile.E, tile.N }) if (Math.Abs(node.zPos - level) > .05f) return false;
                return true;
            }
            bool Joins(int road, int lane) =>
                AnalyzeRoadPlacement(tiles[road], EdgeToNeighbor(road / size, road % size, lane / size, lane % size) | GetNetworkEdges(road)).IsValid;
        }

        /// <summary>Where the stretch along a side of the plot begins in its lane.</summary>
        internal int LaneStart(int[] plot, int[] lane, int side)
        {
            int n = (int)Math.Round(Math.Sqrt(plot.Length)), size = nodeRows - 1;
            return Array.IndexOf(lane, side switch { 0 => plot[0] + n * size - 1, 1 => plot[^1] + size + 1, 2 => plot[0] - size + n, _ => plot[0] - size - 1 });
        }

        /// <summary>
        /// The siding of a landing: four tiles between the landing and the road, in driving order with the landing on the lorry's right, beside the third.
        /// That is where a rig stops, clear of both bends. <paramref name="beside"/> is that third tile. Unlike a plant's lane it follows the ground as roads do.
        /// </summary>
        internal (int[] Tiles, int From, int To)? FindSiding(int landing, int beside)
        {
            int size = nodeRows - 1, u = beside / size, v = beside % size, du = u - landing / size, dv = v - landing % size;
            var lane = new int[4]; var road = new int[4];
            for (int i = 0; i < 4; i++) {
                int x = u + dv * (i - 2), y = v - du * (i - 2);
                if (!CheckTile(x, y) || !CheckTile(x + du, y + dv)) return null;
                lane[i] = x * size + y; road[i] = lane[i] + du * size + dv;
                if (IsNetworkTile(lane[i]) || IsBuildingTile(lane[i]) || HasGroundReservation(lane[i]) || CountRiverCorners(tiles[lane[i]]) > 0 ||
                    !IsRoadTile(road[i]) || IsRail(road[i]) || IsLaneTile(road[i]) || i > 0 && !AreNetworkNeighbours(road[i - 1], road[i])) return null;
            }
            var route = LaneRoute(lane, road[0], road[^1]);
            return CanBuildRoadSequence(route.Skip(1).SelectMany((to, i) => RoadPlanSteps(tiles[route[i]], tiles[to]))) ? (lane, road[0], road[^1]) : null;
        }

        internal IEnumerable<int> BuildLaneWork(int[] lane, int from, int to, RoadPaving paving)
        {
            var changed = new WorkResult<int[]>();
            var route = LaneRoute(lane, from, to);
            for (int i = 1; i < route.Count; i++)
                foreach (int unit in BuildRoadTilePathWork(tiles[route[i - 1]], tiles[route[i]], paving, changed)) yield return unit;
        }

        // Its corners: every leg between them is one straight stroke.
        private static List<int> LaneRoute(int[] lane, int from, int to)
        {
            var route = new List<int> { from, lane[0] };
            for (int i = 1; i < lane.Length - 1; i++) if (lane[i + 1] - lane[i] != lane[i] - lane[i - 1]) route.Add(lane[i]);
            route.Add(lane[^1]); route.Add(to);
            return route;
        }
    }
}
