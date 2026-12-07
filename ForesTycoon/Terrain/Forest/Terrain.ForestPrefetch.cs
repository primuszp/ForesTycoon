using System;
using System.Collections.Generic;

namespace ForesTycoon
{
    partial class Terrain
    {
        // Only plan a new belt when a camera settles, so continuous panning never
        // queues work for views the player has already passed.
        private VisibilityView? prefetchView;
        private ForestLod prefetchLod;
        private double prefetchViewSince;
        private List<TerrainChunk> idleNeighbours;
        private int nextNeighbour;

        private void PrefetchSettledView(ForestSystem forest, GraphicsSettings graphics, RenderContext view, ForestLod lod)
        {
            if (prefetchView != visibleRegion.View || prefetchLod != lod) {
                prefetchView = visibleRegion.View;
                prefetchLod = lod;
                prefetchViewSince = view.TotalTimeSeconds;
                idleNeighbours = null;
                nextNeighbour = 0;
                return;
            }
            if (pendingForestBuild != null || forestLodFades.Count != 0 || !residentForestCoverage || !StreamGeometry ||
                lod == ForestLod.Far || view.TotalTimeSeconds - prefetchViewSince < .5) return;
            idleNeighbours ??= PanNeighbours(view, lod);
            if (nextNeighbour >= idleNeighbours.Count) return;
            long room = ForestResidencyBudget(graphics, lod) - ForestCpuPayloadBytes - ForestGpuPayloadBytes;
            if (room <= 0) return;
            double bytesPerTree = VisibleBytesPerTree(lod);
            while (nextNeighbour < idleNeighbours.Count) {
                var chunk = idleNeighbours[nextNeighbour++];
                if (individualForestChunks.TryGetValue((chunk, lod), out var existing) && IsFresh(existing, chunk, forest, graphics)) continue;
                if (!FitsPanNeighbour(chunk, bytesPerTree, room)) continue;
                GetIndividualForestChunk(chunk, forest, graphics, lod, true, out _, preload: true);
                if (pendingForestBuild != null) return;
            }
        }

        private List<TerrainChunk> PanNeighbours(RenderContext view, ForestLod target)
        {
            var neighbours = new List<TerrainChunk>();
            if (!StreamGeometry || !residentForestCoverage || target == ForestLod.Far || visibleChunks.Count == 0) return neighbours;
            var projection = new IsometricView(view.CameraTilt, view.CameraYaw);
            double width = Math.Max(1, view.ViewMaxX - view.ViewMinX);
            double height = Math.Max(1, view.ViewMaxY - view.ViewMinY);
            var adjacent = new HashSet<TerrainChunk>();
            foreach (var chunk in visibleChunks) {
                Add(chunk.ChunkX + 1, chunk.ChunkY); Add(chunk.ChunkX - 1, chunk.ChunkY);
                Add(chunk.ChunkX, chunk.ChunkY + 1); Add(chunk.ChunkX, chunk.ChunkY - 1);
            }
            neighbours.Sort((a, b) => Gap(a).CompareTo(Gap(b)));
            return neighbours;

            void Add(int x, int y) {
                if ((uint)x >= (uint)chunkIndex.ChunkColumns || (uint)y >= (uint)chunkIndex.ChunkRows) return;
                var chunk = chunkIndex.Chunks[x * chunkIndex.ChunkRows + y];
                if (!visibleChunkSet.Contains(chunk) && adjacent.Add(chunk) && Gap(chunk) <= .25) neighbours.Add(chunk);
            }
            double Gap(TerrainChunk chunk) {
                projection.ProjectBounds(chunk.Min, chunk.Max, out var min, out var max);
                double dx = Math.Max(0, Math.Max(view.ViewMinX - max.X, min.X - view.ViewMaxX)) / width;
                double dy = Math.Max(0, Math.Max(view.ViewMinY - max.Y, min.Y - view.ViewMaxY)) / height;
                return dx * dx + dy * dy;
            }
        }

        private double VisibleBytesPerTree(ForestLod lod)
        {
            long bytes = 0, trees = 0;
            foreach (var chunk in visibleChunks)
                if (individualForestChunks.TryGetValue((chunk, lod), out var mesh) && mesh.Initialized) {
                    bytes += mesh.CpuBytes + mesh.GpuBytes;
                    trees += mesh.Trees.Count;
                }
            return trees == 0 ? double.PositiveInfinity : (double)bytes / trees;
        }

        private bool FitsPanNeighbour(TerrainChunk chunk, double bytesPerTree, long room) =>
            individualForestChunks.TryGetValue((chunk, ForestLod.Far), out var basis) && basis.Coverage is { Count: > 0 } coverage
                && bytesPerTree * coverage.Count <= room;
    }
}
