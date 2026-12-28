using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon.Map
{
    /// <summary>Building footprints and the road docking/pathing the logistics layer asks of the ground.</summary>
    internal sealed partial class TerrainMap
    {
        internal void SetBuildingFootprint(int[] ids)
        {
            foreach (int id in ids) {
                buildingTiles.Add(id);
                chunkIndex.MarkTileAndNeighboursDirty(id, ChunkDirtyFlags.Props);
            }
            NavigationVersion++;
        }
        internal bool IsBuildingTile(int id) => buildingTiles.Contains(id);

        internal void ClearBuildingFootprint(int[] ids)
        {
            foreach (int id in ids)
                if (buildingTiles.Remove(id) | buildingGates.Remove(id)) chunkIndex.MarkTileAndNeighboursDirty(id, ChunkDirtyFlags.Props);
            NavigationVersion++;
        }

        internal bool TryGetSawmillFootprint(int id, out int[] footprint, out Vector3 position) =>
            TryGetBuildingFootprint(id, 2, out footprint, out position);

        internal bool TryGetBuildingFootprint(int id, int side, out int[] footprint, out Vector3 position, int[] existing = null)
        {
            footprint = Array.Empty<int>(); position = default;
            if (!IsValidTileId(id)) return false;
            int u = id / (nodeRows - 1), v = id % (nodeRows - 1);
            if (side < 1 || !CheckTile(u + side - 1, v + side - 1)) return false;
            footprint = new int[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                    footprint[y * side + x] = GetTile(u + x, v + y).Id;
            float low = float.MaxValue, high = float.MinValue;
            foreach (int tileId in footprint)
            {
                Tile tile = tiles[tileId];
                bool owned = existing != null && Array.IndexOf(existing, tileId) >= 0;
                if (HasTransportDeck(tileId) || HasEarthwork(tile) || HasGroundReservation(tileId) || (!owned && HasMobileObject(tileId))
                    || ShouldDrawStandingWater(tile) || CountRiverCorners(tile) > 0 || (!owned && buildingTiles.Contains(tileId))) return false;
                foreach (Node node in new[] { tile.W, tile.S, tile.E, tile.N }) { low = Math.Min(low, node.zPos); high = Math.Max(high, node.zPos); }
            }
            if (high - low > 0.05f) return false;
            TryGetTileCenter(id, out var first); TryGetTileCenter(footprint[^1], out var last); position = (first + last) * 0.5f; return true;
        }

        internal List<int> FindRoadDocks(int[] ids)
        {
            var result = new List<int>();
            if (GatesOf(ids) is { Count: > 0 } gates) {
                foreach (var gate in gates) if (roads.Has(gate.Road) && !result.Contains(gate.Road)) result.Add(gate.Road);
                result.Sort();
                return result;
            }
            foreach (int id in ids)
                foreach (Tile tile in data.GetAdjacentTiles(tiles[id]))
                    if (roads.Has(tile.Id) && !result.Contains(tile.Id)) result.Add(tile.Id);
            result.Sort();
            return result;
        }

    }
}
