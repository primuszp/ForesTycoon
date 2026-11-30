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
            // Rocks also follow the map's occupancy (buildings, trails): rebuilt alone when it changes.
            internal ulong RockVersion = ulong.MaxValue;
            internal ulong Version;
            internal long LastUsed;
            internal long GpuBytes => Land.GpuPayloadBytes + Grid.GpuPayloadBytes + Rocks.GpuPayloadBytes;
            internal long CpuBytes => Land.CpuPayloadBytes + Grid.CpuPayloadBytes + Rocks.CpuPayloadBytes;
            public void Dispose() { Land.Dispose(); Grid.Dispose(); Rocks.Dispose(); }
        }
        private readonly Dictionary<TerrainChunk, StaticTerrainGeometry> staticTerrain = new();
        private readonly List<Vertex> staticTerrainScratch = new();
        internal int StaticTerrainRebuilds { get; private set; }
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
        private void DrawCachedTerrain(IReadOnlyList<TerrainChunk> chunks = null, bool draw = true)
        {
            StaticTerrainRebuilds = 0;
            foreach (TerrainChunk chunk in chunks ?? visibleChunks)
            {
                if (!staticTerrain.TryGetValue(chunk, out var geometry))
                {
                    geometry = new StaticTerrainGeometry();
                    staticTerrain.Add(chunk, geometry);
                }
                if (geometry.Version != chunk.SurfaceVersion)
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
                    AppendChunkFlowers(chunk, staticTerrainScratch);
                    geometry.Land.SetData(staticTerrainScratch.ToArray(), retainCpuCopy: false);
                    geometry.RockVersion = ulong.MaxValue;
                    geometry.Grid.SetData(DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Lines, () => {
                        foreach (int id in chunk.TileIds)
                            if (!roads.Has(id) && !ShouldDrawStandingWater(tiles[id]) && !CanRenderFallbackRiver(tiles[id])) DrawTileGrid(tiles[id], GridLineColor);
                    }));
                    geometry.Version = chunk.SurfaceVersion;
                    StaticTerrainRebuilds++;
                }
                if (geometry.RockVersion != map.NavigationVersion)
                {
                    staticTerrainScratch.Clear();
                    AppendChunkRocks(chunk, staticTerrainScratch);
                    geometry.Rocks.SetData(staticTerrainScratch.ToArray(), retainCpuCopy: false);
                    geometry.RockVersion = map.NavigationVersion;
                }
                geometry.LastUsed = ++staticUseSequence;
                if (draw) geometry.Land.DrawArray();
            }
            if (draw)
            {
                // Stones are bare rock, not ground: their own rock grain, no grass pattern or seasonal tint, but the same light, shadow and snow.
                var visuals = RenderDevice.Visuals;
                var kind = visuals?.Kind ?? SurfaceKind.Plain;
                if (visuals != null) visuals.Kind = SurfaceKind.Rock;
                foreach (TerrainChunk chunk in chunks ?? visibleChunks)
                    if (staticTerrain.TryGetValue(chunk, out var geometry) && geometry.Rocks.VertexCount > 0) geometry.Rocks.DrawArray();
                if (visuals != null) visuals.Kind = kind;
                TrimStaticCache();
            }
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
                    if (!visibleChunkSet.Contains(pair.Key) && pair.Value.LastUsed < oldest)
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
            RenderDevice.UseScreenLineShader(DioramaScale.TerrainGridPixels, tint, 0.0004f);
            foreach (TerrainChunk chunk in visibleChunks) staticTerrain[chunk].Grid.DrawArray(useGeometryShader: false);
        }
        internal bool CachedGridHasAllTileBoundaries()
        {
            foreach (var pair in staticTerrain)
            {
                int expected = 0;
                foreach (int id in pair.Key.TileIds)
                    if (!roads.Has(id) && !ShouldDrawStandingWater(tiles[id]) && !CanRenderFallbackRiver(tiles[id])) expected += 8;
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
