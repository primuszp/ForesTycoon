using System.Collections.Generic;

namespace ForesTycoon
{
    partial class Terrain
    {
        private readonly record struct VisibilityView(float Tilt, float Yaw, double MinX, double MinY, double MaxX, double MaxY);
        private sealed class VisibleRegion
        {
            internal VisibilityView View;
            internal bool Ready;
            internal ulong RiverVersion;
            internal bool RiversReady;
            internal readonly List<Tile> Rivers = new();
            internal ulong NetworkVersion;
            internal bool NetworkReady;
            internal readonly List<Tile> Roads = new(), Beds = new(), Trails = new(), Foundations = new();
            internal readonly List<Tile> Tiles = new();
            internal List<TerrainChunk> Chunks = new();
            internal readonly HashSet<TerrainChunk> ChunkSet = new();
        }

        // The main view and its expanded shadow footprint alternate in every lit frame.
        // Keep both selections; their tile references stay live through terrain edits.
        // Chunk bounds cover the map's full allowed height range and never change.
        private VisibleRegion visibleRegion = new(), previousRegion = new();
        private List<TerrainChunk> selectedChunks = new();
        private List<Tile> visibleTiles => visibleRegion.Tiles;
        private List<TerrainChunk> visibleChunks => visibleRegion.Chunks;
        private HashSet<TerrainChunk> visibleChunkSet => visibleRegion.ChunkSet;
        public int VisibleChunkCount => visibleChunks.Count;
        // The main view and the shadow view have independent selections. Only membership
        // is retained: paving, condition, track width and wheel wear are read at draw time.
        private VisibleRegion VisibleNetwork
        {
            get {
                var region = visibleRegion;
                if (region.NetworkReady && region.NetworkVersion == map.NavigationVersion) return region;
                region.Roads.Clear(); region.Beds.Clear(); region.Trails.Clear(); region.Foundations.Clear();
                foreach (var tile in region.Tiles) {
                    if (roads.Has(tile.Id)) region.Roads.Add(tile);
                    if (map.HasTransportSurface(tile.Id)) region.Beds.Add(tile);
                    else if (map.HasTransportSurfaces && IsBank(tile))
                        region.Foundations.Add(tile);
                    if (map.IsSkidTrail(tile.Id)) region.Trails.Add(tile);
                }
                region.NetworkVersion = map.NavigationVersion;
                region.NetworkReady = true;
                return region;
            }
        }

        internal long VisibilitySelectionsBuilt { get; private set; }

        internal void UpdateVisibleTiles(RenderContext context)
        {
            var key = new VisibilityView(context.CameraTilt, context.CameraYaw,
                context.ViewMinX, context.ViewMinY, context.ViewMaxX, context.ViewMaxY);
            if (visibleRegion.Ready && visibleRegion.View == key) return;
            (visibleRegion, previousRegion) = (previousRegion, visibleRegion);
            if (visibleRegion.Ready && visibleRegion.View == key) return;

            selectedChunks.Clear();
            bool sameChunks = visibleRegion.Ready;
            var view = new IsometricView(key.Tilt, key.Yaw);
            const double margin = 12;
            foreach (TerrainChunk chunk in chunkIndex.Chunks)
            {
                view.ProjectBounds(chunk.Min, chunk.Max, out var min, out var max);
                if (max.X < key.MinX - margin || min.X > key.MaxX + margin
                    || max.Y < key.MinY - margin || min.Y > key.MaxY + margin) continue;
                int index = selectedChunks.Count;
                sameChunks &= index < visibleChunks.Count && visibleChunks[index] == chunk;
                selectedChunks.Add(chunk);
            }
            if (!sameChunks || selectedChunks.Count != visibleChunks.Count)
            {
                (visibleRegion.Chunks, selectedChunks) = (selectedChunks, visibleRegion.Chunks);
                visibleRegion.RiversReady = visibleRegion.NetworkReady = false;
                visibleTiles.Clear();
                visibleChunkSet.Clear();
                foreach (var chunk in visibleChunks) {
                    visibleChunkSet.Add(chunk);
                    foreach (int id in chunk.TileIds) visibleTiles.Add(tiles[id]);
                }
            }
            visibleRegion.View = key; visibleRegion.Ready = true; VisibilitySelectionsBuilt++;
        }
    }
}
