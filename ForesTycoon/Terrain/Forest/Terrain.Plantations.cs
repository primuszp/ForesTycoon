using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private sealed class PlantationGeometry : IDisposable
        {
            internal readonly VertexBuffer Fill = new(PrimitiveTopology.Triangles);
            internal readonly VertexBuffer Lines = new(PrimitiveTopology.Lines);
            internal ulong DesignationVersion, TerrainVersion;
            internal int CompartmentCount, FenceRevision;
            internal double NextBreach;
            internal bool ShowMarkers;
            internal double NextRowChange = double.PositiveInfinity;
            internal bool Ready;
            public void Dispose() { Fill.Dispose(); Lines.Dispose(); }
        }
        private readonly Dictionary<TerrainChunk, PlantationGeometry> plantationGeometry = new();
        private readonly List<Vertex> plantationFill = new(), plantationLines = new();
        internal int PlantationMeshRebuilds { get; private set; }

        internal void DrawPlantations(ForestSystem forest, GraphicsSettings graphics, ForestryLogistics logistics)
        {
            PlantationMeshRebuilds = 0;
            if (!graphics.ShowPlantations && (logistics?.FencedCompartments.Count ?? 0) == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).PolygonOffset(-2, -2).StrokeWidthPoints(DioramaScale.ParcelBoundaryPoints);
            foreach (var chunk in visibleChunks)
            {
                if (!plantationGeometry.TryGetValue(chunk, out var mesh))
                    plantationGeometry.Add(chunk, mesh = new());
                if (!mesh.Ready || mesh.ShowMarkers != graphics.ShowPlantations || mesh.FenceRevision != (logistics?.FenceRevision ?? 0) || logistics?.FenceWearClock >= mesh.NextBreach || forest.ForestYear >= mesh.NextRowChange || mesh.CompartmentCount != (logistics?.Compartments.Count ?? 0) || mesh.DesignationVersion != forest.PlantationRevision || mesh.TerrainVersion != chunk.PropVersion)
                {
                    plantationFill.Clear(); plantationLines.Clear();
                    mesh.NextBreach = double.PositiveInfinity;
                    mesh.NextRowChange = double.PositiveInfinity;
                    foreach (int id in chunk.TileIds)
                    {
                        var compartment = logistics?.CompartmentAt(id);
                        if (logistics?.OutlineAt(id) is { } outline)
                            foreach (var (number, span) in outline) {
                                if (graphics.ShowPlantations) Line(tiles[id], span.U0, span.V0, span.U1, span.V1, CompartmentPanel.Colour(number));
                                if (logistics.FencedCompartments.Contains(number)) {
                                    double breach = logistics.BreachAt(number, id);
                                    bool intact = logistics.FenceWearClock < breach;
                                    if (intact) mesh.NextBreach = Math.Min(mesh.NextBreach, breach);
                                    Fence(tiles[id], span, intact);
                                }
                            }
                        if (!graphics.ShowPlantations) continue;
                        if (!forest.TryGetPlantation(id, out var plot)) continue;
                        if (compartment != null) {
                            double youngAt = plot.PlantedYear + TreeLifePhases.NextAge(plot.Species, TreeLifePhase.Sapling) - ForestSystem.PlantingAge;
                            if (forest.ForestYear >= youngAt) continue;
                            mesh.NextRowChange = Math.Min(mesh.NextRowChange, youngAt);
                        }
                        Tile tile = tiles[id];
                        if (!roads.Has(id))
                        {
                            // Sample the actual terrain diagonal, including nonplanar slopes.
                            Point(plantationFill, tile, 0, 0, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 1, 0, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, .5f, .5f, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 1, 0, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 1, 1, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, .5f, .5f, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 1, 1, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 0, 1, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, .5f, .5f, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 0, 1, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, 0, 0, Color.FromArgb(35, 238, 199, 78));
                            Point(plantationFill, tile, .5f, .5f, Color.FromArgb(35, 238, 199, 78));
                            for (int row = 0; row < ForestTreeStore.PlantingRows; row++)
                            {
                                float v = (row + .5f) / ForestTreeStore.PlantingRows;
                                float a = Math.Min(v, 1 - v), b = Math.Max(v, 1 - v);
                                Line(tile, 0, v, a, v, Color.FromArgb(100, 115, 79, 37));
                                Line(tile, a, v, b, v, Color.FromArgb(100, 115, 79, 37));
                                Line(tile, b, v, 1, v, Color.FromArgb(100, 115, 79, 37));
                            }
                        }
                        int u = id / settings.TileRows, vTile = id % settings.TileRows;
                        if (compartment != null) continue;
                        Color edge = Color.FromArgb(240, 255, 211, 87);
                        if (!SameArea(u, vTile - 1, plot.AreaId)) Line(tile, 0, 0, 1, 0, edge);
                        if (!SameArea(u + 1, vTile, plot.AreaId)) Line(tile, 1, 0, 1, 1, edge);
                        if (!SameArea(u, vTile + 1, plot.AreaId)) Line(tile, 1, 1, 0, 1, edge);
                        if (!SameArea(u - 1, vTile, plot.AreaId)) Line(tile, 0, 1, 0, 0, edge);
                    }
                    mesh.Fill.SetData(plantationFill.ToArray(), false); mesh.Lines.SetData(plantationLines.ToArray(), false);
                    mesh.ShowMarkers = graphics.ShowPlantations;
                    mesh.FenceRevision = logistics?.FenceRevision ?? 0;
                    mesh.CompartmentCount = logistics?.Compartments.Count ?? 0;
                    mesh.Ready = true; mesh.DesignationVersion = forest.PlantationRevision; mesh.TerrainVersion = chunk.PropVersion;
                    PlantationMeshRebuilds++;
                }
                mesh.Fill.DrawArray(); mesh.Lines.DrawArray();
            }
            bool SameArea(int u, int v, int area) => data.CheckTile(u, v)
                && forest.TryGetPlantation(data.GetTile(u, v).Id, out var plot) && plot.AreaId == area;
            void Line(Tile tile, float u1, float v1, float u2, float v2, Color color)
            { Point(plantationLines, tile, u1, v1, color); Point(plantationLines, tile, u2, v2, color); }
            void Fence(Tile tile, ForestBoundary.Span span, bool intact)
            {
                const float height = 2f * WorldScale.MetresToWorld;
                float du = span.U1 - span.U0, dv = span.V1 - span.V0;
                var wire = Color.FromArgb(165, 86, 82, 71);
                for (int rail = 1; intact && rail <= 3; rail++) {
                    Point(plantationLines, tile, span.U0, span.V0, wire, height * rail / 3);
                    Point(plantationLines, tile, span.U1, span.V1, wire, height * rail / 3);
                }
                double length = Math.Sqrt(Math.Pow(du * map.TileWidth, 2) + Math.Pow(dv * map.TileHeight, 2)) / WorldScale.MetresToWorld;
                int posts = (int)Math.Ceiling(length / 4);
                for (int i = 0; i < posts; i++) {
                    float t = (float)i / posts, u = span.U0 + t * du, v = span.V0 + t * dv;
                    Point(plantationLines, tile, u, v, Color.SaddleBrown);
                    Point(plantationLines, tile, u, v, Color.SaddleBrown, height * 1.05f);
                }
            }
            static void Point(List<Vertex> target, Tile tile, float u, float v, Color color, float lift = 0)
            {
                SurfacePoint(tile, u, v, out float x, out float y, out float z);
                uint packed = (uint)color.A << 24 | (uint)color.R | (uint)color.G << 8 | (uint)color.B << 16;
                target.Add(new(new(x, y, z + .025f + lift), Vector3.UnitZ, packed));
            }
        }



        private IEnumerable<int> DisposePlantationsWork()
        {
            foreach (var geometry in plantationGeometry.Values) { geometry.Dispose(); yield return 1; }
            plantationGeometry.Clear(); plantationFill.Clear(); plantationLines.Clear();
        }
    }
}
