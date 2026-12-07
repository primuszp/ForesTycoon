using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private sealed class StaticTerrainGeometry : IDisposable
        {
            internal readonly VertexBuffer Land = new VertexBuffer(PrimitiveTopology.Triangles);
            internal readonly VertexBuffer Grid = new VertexBuffer(PrimitiveTopology.Lines);
            internal readonly VertexBuffer Rocks = new VertexBuffer(PrimitiveTopology.Triangles);
            internal readonly VertexBuffer Herbs = new VertexBuffer(PrimitiveTopology.Triangles);
            internal long HerbRevision = -1;
            // A seasonal herb rebuild in progress: last month's herbs stay on screen until it completes.
            internal List<Vertex> PendingHerbs;
            internal int PendingHerbTile;
            internal long PendingHerbRevision = -1;
            internal bool HerbsMayLag;   // set by a relief refinement: old herbs may stay a few frames
            internal ulong DecorVersion = ulong.MaxValue;
            internal ulong Version;
            internal long LastUsed;
            internal long GpuBytes => Land.GpuPayloadBytes + Grid.GpuPayloadBytes + Rocks.GpuPayloadBytes + Herbs.GpuPayloadBytes;
            internal long CpuBytes => Land.CpuPayloadBytes + Grid.CpuPayloadBytes + Rocks.CpuPayloadBytes + Herbs.CpuPayloadBytes;
            public void Dispose() { Land.Dispose(); Grid.Dispose(); Rocks.Dispose(); Herbs.Dispose(); }
        }
        private readonly Dictionary<TerrainChunk, StaticTerrainGeometry> staticTerrain = new();
        private readonly List<Vertex> staticTerrainScratch = new();
        internal int StaticTerrainRebuilds { get; private set; }
        internal bool HerbRebuildPending => System.Linq.Enumerable.Any(staticTerrain.Values, g => g.HerbRevision != herbRevision);
        internal long StaticCacheBudgetBytes { get; set; } = 32L * 1024 * 1024;
        internal long StaticGpuPayloadBytes { get; private set; }
        internal long StaticCpuPayloadBytes { get; private set; }
        internal long StaticBudgetExcessBytes { get; private set; }
        internal int StaticResidentChunks => staticTerrain.Count;
        internal int StaticCacheEvictions { get; private set; }
        private long staticUseSequence;

        /// <summary>The tile corner a vertex of the shared shape mesh sits on (W at the origin, S along x, N along y).</summary>
        private Node ShapeCorner(Tile tile, Vector3 position)
        {
            bool east = position.X > tileSizeH * .5f, north = position.Y > tileSizeV * .5f;
            return east ? (north ? tile.E : tile.S) : (north ? tile.N : tile.W);
        }

        internal void WarmStaticGeometry() => DrawCachedTerrain(chunkIndex.Chunks, false);
        private void DrawCachedTerrain(IReadOnlyList<TerrainChunk> chunks = null, bool draw = true, bool decorOnly = false)
        {
            if (groundDecor && herbRules == null) SetHerbSeason(Rules.GameplayProgram.Default, 3);
            StaticTerrainRebuilds = 0;
            // A chunk of herbs is hundreds of thousands of vertices (20-40 ms): a new month gets ~2 ms per frame.
            long herbDeadline = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 500;
            foreach (TerrainChunk chunk in chunks ?? visibleChunks)
            {
                if (!staticTerrain.TryGetValue(chunk, out var geometry))
                {
                    geometry = new StaticTerrainGeometry();
                    staticTerrain.Add(chunk, geometry);
                }
                if (!decorOnly && geometry.Version != chunk.SurfaceVersion)
                {
                    staticTerrainScratch.Clear();
                    staticTerrainScratch.AddRange(DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                        foreach (int id in chunk.TileIds)
                        {
                            Tile tile = tiles[id];
                            if (!roads.Has(id) && tile.Shape.IsPlanar && GetTileSurfaceMaterial(tile) == TileSurfaceMaterial.Grass)
                                DrawTerrainTileQuad(tile);
                        }
                    }));
                    foreach (int id in chunk.TileIds)
                    {
                        Tile tile = tiles[id];
                        if (roads.Has(id) || tile.Shape.IsPlanar || GetTileSurfaceMaterial(tile) != TileSurfaceMaterial.Grass) continue;
                        bool flip = flippedDiagonalTiles.Contains(id);
                        var mesh = vbos[tile.Code + "_" + tile.Low + (flip ? "_f" : "")];
                        Vector3 offset = new Vector3(tile.W.xPos, tile.W.yPos, tile.LowPos);
                        // The shape mesh is shared by every tile of this shape: recolour its corners with this tile's ground,
                        // shading each triangle by its own face.
                        var shape = mesh.CpuVertices;
                        for (int v = 0; v + 2 < shape.Length; v += 3)
                        {
                            Vector3 a = shape[v].Position, b = shape[v + 1].Position, c = shape[v + 2].Position;
                            for (int k = 0; k < 3; k++)
                            {
                                var vertex = shape[v + k];
                                var colour = TileShading.Shade(CornerColor(ShapeCorner(tile, vertex.Position)), a, b, c);
                                staticTerrainScratch.Add(new Vertex(vertex.Position + offset, vertex.Normal, ColorToUInt(colour)));
                            }
                        }
                    }
                    geometry.Land.SetData(staticTerrainScratch.ToArray(), retainCpuCopy: false);
                    geometry.DecorVersion = ulong.MaxValue;
                    geometry.Grid.SetData(DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Lines, () => {
                        foreach (int id in chunk.TileIds)
                            if (!roads.Has(id) && !HasDynamicWater(tiles[id]) && !CanRenderFallbackRiver(tiles[id])) DrawTileGrid(tiles[id], GridLineColor);
                    }));
                    geometry.Version = chunk.SurfaceVersion;
                    StaticTerrainRebuilds++;
                }
                if (geometry.DecorVersion != map.NavigationVersion)
                {
                    staticTerrainScratch.Clear();
                    AppendChunkRocks(chunk, staticTerrainScratch);
                    geometry.Rocks.SetData(staticTerrainScratch.ToArray(), retainCpuCopy: false);
                    geometry.DecorVersion = map.NavigationVersion;
                    // After a relief refinement the old herbs stay for the few frames a sliced rebuild takes; edits show at once.
                    geometry.HerbRevision = geometry.HerbsMayLag && geometry.HerbRevision >= 0 ? -2 : -1;
                    geometry.HerbsMayLag = false;
                    geometry.PendingHerbRevision = -1;
                }
                if (geometry.HerbRevision != herbRevision)
                {
                    if (geometry.PendingHerbRevision != herbRevision) {
                        (geometry.PendingHerbs ??= new()).Clear();
                        geometry.PendingHerbTile = 0;
                        geometry.PendingHerbRevision = herbRevision;
                    }
                    // shortcut: a ground change during the few frames of a seasonal rebuild shows next month, not now.
                    geometry.PendingHerbTile = AppendChunkFlowers(chunk, geometry.PendingHerbs, geometry.PendingHerbTile,
                        geometry.HerbRevision == -1 ? long.MaxValue : herbDeadline);   // -1: never built, nothing to show
                    if (geometry.PendingHerbTile == chunk.TileIds.Length) {
                        geometry.Herbs.SetData(geometry.PendingHerbs.ToArray(), retainCpuCopy: false);
                        geometry.HerbRevision = herbRevision;
                        geometry.PendingHerbs = null; geometry.PendingHerbRevision = -1;
                    }
                }
                geometry.LastUsed = ++staticUseSequence;
                if (draw) geometry.Land.DrawArray();
            }
            if (draw) TrimStaticCache();
        }

        internal void DrawGroundDecor()
        {
            if (!groundDecor) return;
            var visuals = RenderDevice.Visuals;
            var previous = visuals?.Kind ?? SurfaceKind.Plain;
            try
            {
                if (visuals != null) visuals.Kind = SurfaceKind.Ground;
                foreach (var chunk in visibleChunks)
                {
                    var herbs = staticTerrain[chunk].Herbs;
                    herbs.DrawRange(0, herbs.VertexCount);
                }
                if (visuals != null) visuals.Kind = SurfaceKind.Rock;
                foreach (var chunk in visibleChunks)
                {
                    var rocks = staticTerrain[chunk].Rocks;
                    rocks.DrawRange(0, rocks.VertexCount);
                }
            }
            finally { if (visuals != null) visuals.Kind = previous; }
        }

        private void TrimStaticCache()
        {
            if (StaticCacheBudgetBytes <= 0) throw new InvalidOperationException("Static cache budget must be positive.");
            staticTerrainScratch.Clear();
            if ((long)staticTerrainScratch.Capacity * Vertex.Stride > 1024 * 1024) staticTerrainScratch.TrimExcess();
            Measure();
            if (!StreamGeometry || RetainPreparedGeometry)
            {
                StaticBudgetExcessBytes = Math.Max(0, StaticCpuPayloadBytes + StaticGpuPayloadBytes - StaticCacheBudgetBytes);
                return;
            }
            while (StaticCpuPayloadBytes + StaticGpuPayloadBytes > StaticCacheBudgetBytes)
            {
                TerrainChunk victim = null;
                long oldest = long.MaxValue;
                foreach (var pair in staticTerrain)
                    // The shadow and main passes alternate between two views each frame: evicting the other one's chunks rebuilds them every frame.
                    if (!visibleChunkSet.Contains(pair.Key) && !previousRegion.Chunks.Contains(pair.Key) && pair.Value.LastUsed < oldest)
                    { victim = pair.Key; oldest = pair.Value.LastUsed; }
                if (victim == null) break;
                staticTerrain[victim].Dispose(); staticTerrain.Remove(victim); StaticCacheEvictions++;
                Measure();
            }
            StaticBudgetExcessBytes = Math.Max(0, StaticCpuPayloadBytes + StaticGpuPayloadBytes - StaticCacheBudgetBytes);
            void Measure()
            {
                long gpu = 0, cpu = (long)staticTerrainScratch.Capacity * Vertex.Stride;
                foreach (var geometry in staticTerrain.Values) { gpu += geometry.GpuBytes; cpu += geometry.CpuBytes; }
                StaticGpuPayloadBytes = gpu; StaticCpuPayloadBytes = cpu;
            }
        }
        // Dark moss line at partial opacity: it reads on both flat colour and textured grass.
        private static readonly Color GridLineColor = Color.FromArgb(158, 26, 38, 12);

        /// <summary>
        /// Screen-space ribbons of one fixed pixel width at every zoom and camera angle.
        /// The shader supplies a soft coverage fringe and a depth bias.
        /// </summary>
        private void DrawCachedGrid(bool winter, bool inspect)
        {
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            // Recolour cached endpoints without rebuilding terrain on a season boundary.
            // One grid look in every mode (docs/ui-ux-design.md §8): calm while observing (the Inspect tool), a touch
            // stronger while an editing tool is active, so tile edges read without turning into a heavy net.
            var tint = winter ? new Vector4(.25f, .28f, .31f, .55f) : new Vector4(.10f, .15f, .05f, .55f);
            if (!inspect) tint.W += .12f;
            // The grid lies on the terrain it was traced from; a stronger lift than other strokes keeps it on the surface over
            // the game camera's deep depth range, while anything drawn later (roads, trees, machines) still covers it.
            RenderDevice.UseScreenLineShader(DioramaScale.TileGridPixels, tint, 0.0004f);
            foreach (TerrainChunk chunk in visibleChunks)
                (CurvedEstate ? reliefChunks[chunk].Grid : staticTerrain[chunk].Grid).DrawArray(useGeometryShader: false);
        }
        internal bool CachedGridHasAllTileBoundaries()
        {
            foreach (var pair in staticTerrain)
            {
                int expected = 0;
                foreach (int id in pair.Key.TileIds)
                    if (!roads.Has(id) && !HasDynamicWater(tiles[id]) && !CanRenderFallbackRiver(tiles[id])) expected += 8;
                if (pair.Value.Grid.CpuVertices.Length != expected) return false;
            }
            return true;
        }


        private IEnumerable<int> DisposeStaticTerrainWork()
        {
            foreach (var geometry in staticTerrain.Values) { geometry.Dispose(); yield return 1; }
            staticTerrain.Clear();
            StaticGpuPayloadBytes = StaticCpuPayloadBytes = StaticBudgetExcessBytes = 0;
        }
    }
}
