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
            internal readonly VertexBuffer Lines = new(PrimitiveTopology.Lines), Fences = new(PrimitiveTopology.Triangles);
            internal ulong DesignationVersion, TerrainVersion;
            internal int CompartmentCount, FenceRevision;
            internal double NextBreach;
            internal bool ShowMarkers;
            internal double NextRowChange = double.PositiveInfinity;
            internal bool Ready, Fenced;
            public void Dispose() { Lines.Dispose(); Fences.Dispose(); }
        }
        private readonly Dictionary<TerrainChunk, PlantationGeometry> plantationGeometry = new();
        private readonly List<Vertex> plantationLines = new();
        private readonly List<(Matrix4 Frame, string Model)> fenceParts = new();
        internal int PlantationMeshRebuilds { get; private set; }
        private const double StockYears = .25;
        private static string SeedlingModel(ForestSpecies species) => species switch {
            ForestSpecies.Oak or ForestSpecies.SessileOak or ForestSpecies.TurkeyOak => "seedling-oak",
            ForestSpecies.Beech => "seedling-beech", ForestSpecies.Ash => "seedling-ash", ForestSpecies.Maple => "seedling-maple", ForestSpecies.Birch => "seedling-birch",
            ForestSpecies.Spruce => "seedling-spruce", ForestSpecies.Fir => "seedling-fir", ForestSpecies.Pine => "seedling-pine", ForestSpecies.Larch => "seedling-larch", _ => null
        };

        internal void DrawPlantations(ForestSystem forest, GraphicsSettings graphics, ForestryLogistics logistics)
        {
            PlantationMeshRebuilds = 0;
            if (!graphics.ShowPlantations && (logistics?.FencedCompartments.Count ?? 0) == 0 && forest.PlantationTileCount == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).PolygonOffset(-2, -2).StrokeWidthPoints(DioramaScale.ParcelBoundaryPoints);
            foreach (var chunk in visibleChunks)
            {
                if (!plantationGeometry.TryGetValue(chunk, out var mesh))
                    plantationGeometry.Add(chunk, mesh = new());
                if (!mesh.Ready || mesh.ShowMarkers != graphics.ShowPlantations || mesh.FenceRevision != (logistics?.FenceRevision ?? 0) || logistics?.FenceWearClock >= mesh.NextBreach || forest.ForestYear >= mesh.NextRowChange || mesh.CompartmentCount != (logistics?.Compartments.Count ?? 0) || mesh.DesignationVersion != forest.PlantationRevision || mesh.TerrainVersion != chunk.PropVersion)
                {
                    plantationLines.Clear();
                    fenceParts.Clear();
                    mesh.NextBreach = double.PositiveInfinity;
                    mesh.NextRowChange = double.PositiveInfinity;
                    foreach (int id in chunk.TileIds)
                    {
                        var compartment = logistics?.CompartmentAt(id);
                        if (logistics?.OutlineAt(id) is { } outline)
                            foreach (var (number, span) in outline) {
                                if (logistics.FencedCompartments.Contains(number)) {
                                    double breach = logistics.BreachAt(number, id);
                                    bool intact = logistics.FenceWearClock < breach;
                                    if (intact) mesh.NextBreach = Math.Min(mesh.NextBreach, breach);
                                    Fence(tiles[id], span, intact);
                                }
                            }
                        if (!forest.TryGetPlantation(id, out var plot)) continue;
                        Tile tile = tiles[id];
                        double youngAt = plot.PlantedYear + TreeLifePhases.NextAge(plot.Species, TreeLifePhase.Sapling) - ForestSystem.PlantingAge;
                        PlantingGoods(tile, plot, youngAt, mesh, compartment != null && logistics.FencedCompartments.Contains(compartment.Number));
                        if (!graphics.ShowPlantations) continue;
                        if (compartment != null) {
                            if (forest.ForestYear >= youngAt) continue;
                            mesh.NextRowChange = Math.Min(mesh.NextRowChange, youngAt);
                        }
                        if (!roads.Has(id))
                        {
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
                    mesh.Lines.SetData(plantationLines.ToArray(), false);
                    mesh.Fenced = fenceParts.Count > 0;
                    mesh.Fences.SetData(DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                        foreach (var (frame, model) in fenceParts) ModelParts.Put(frame, model);
                    }), false);
                    mesh.ShowMarkers = graphics.ShowPlantations;
                    mesh.FenceRevision = logistics?.FenceRevision ?? 0;
                    mesh.CompartmentCount = logistics?.Compartments.Count ?? 0;
                    mesh.Ready = true; mesh.DesignationVersion = forest.PlantationRevision; mesh.TerrainVersion = chunk.PropVersion;
                    PlantationMeshRebuilds++;
                }
                mesh.Lines.DrawArray();
                if (!mesh.Fenced) continue;
                // Upright and solid, unlike the ground decals it is drawn among.
                using var solid = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).DepthWrite(true).PolygonOffset(0, 0);
                ForestMachineRenderer.SetKind(SurfaceKind.Structure);
                mesh.Fences.DrawArray();
                ForestMachineRenderer.SetKind(SurfaceKind.Plain);
            }
            bool SameArea(int u, int v, int area) => data.CheckTile(u, v)
                && forest.TryGetPlantation(data.GetTile(u, v).Id, out var plot) && plot.AreaId == area;
            void Line(Tile tile, float u1, float v1, float u2, float v2, Color color)
            { Point(plantationLines, tile, u1, v1, color); Point(plantationLines, tile, u2, v2, color); }
            // What the planting leaves about: the stock it was planted from in its first season, then tubes round every third broadleaf
            // of a tended plantation until the crowns are out of reach. A fence makes the tubes needless.
            void PlantingGoods(Tile tile, ForestPlantation plot, double youngAt, PlantationGeometry mesh, bool fenced)
            {
                int u = tile.Id / settings.TileRows, v = tile.Id % settings.TileRows;
                double stockGone = plot.PlantedYear + StockYears;
                if (forest.ForestYear < stockGone && !SameArea(u - 1, v, plot.AreaId) && !SameArea(u, v - 1, plot.AreaId)) {
                    // Between the middle rows, where no plant stands.
                    mesh.NextRowChange = Math.Min(mesh.NextRowChange, stockGone);
                    if (SeedlingModel(plot.Species) is { } crate) Put(tile, .5f, .5f, crate);
                    Put(tile, 2 / 3f, .5f, "seedling-bundle");
                }
                if (fenced || plot.LastCareYear == 0 || forest.ForestYear >= youngAt || ForestSpeciesTraits.For(plot.Species).Conifer
                    || !forest.IndividualTrees.TryGet(tile.Id, out var patch)) return;
                mesh.NextRowChange = Math.Min(mesh.NextRowChange, youngAt);
                for (int i = 0; i < patch.Count; i++)
                    if (patch.Trees[i].Id % 3 == 0 && plot.Contains(patch.Trees[i])) Put(tile, patch.Trees[i].U, patch.Trees[i].V, "tree-shelter");
            }
            void Put(Tile tile, float u, float v, string model)
            {
                ContactPoint(tile, u, v, out float x, out float y, out float z);
                fenceParts.Add((Matrix4.CreateScale(WorldScale.MetresToWorld) * Matrix4.CreateTranslation(x, y, z), model));
            }
            // Game fence: a post every four metres or so and a mesh panel from post to post, pushed over where game broke through.
            void Fence(Tile tile, ForestBoundary.Span span, bool intact)
            {
                const float metre = WorldScale.MetresToWorld;
                Vector3 Ground(float t) {
                    ContactPoint(tile, span.U0 + t * (span.U1 - span.U0), span.V0 + t * (span.V1 - span.V0), out float x, out float y, out float z);
                    return new(x, y, z);
                }
                int bays = Math.Max(1, (int)Math.Ceiling((Ground(1) - Ground(0)).Xy.Length / metre / 4 - .01f));
                for (int i = 0; i < bays; i++) {
                    Vector3 from = Ground((float)i / bays), along = Ground((i + 1f) / bays) - from;
                    var side = new Vector3(-along.Y, along.X, 0).Normalized() * metre;
                    fenceParts.Add((Matrix4.CreateScale(metre) * Matrix4.CreateTranslation(from), "fence-post"));
                    // Upright wires on a slope: the panel leans along the ground, never sideways.
                    fenceParts.Add((new(new Vector4(along, 0), new Vector4(side, 0), new Vector4(0, 0, metre, 0), new Vector4(from, 1)), intact ? "fence-panel" : "fence-fallen"));
                }
            }
            void Point(List<Vertex> target, Tile tile, float u, float v, Color color, float lift = 0)
            {
                ContactPoint(tile, u, v, out float x, out float y, out float z);
                uint packed = (uint)color.A << 24 | (uint)color.R | (uint)color.G << 8 | (uint)color.B << 16;
                target.Add(new(new(x, y, z + .025f + lift), Vector3.UnitZ, packed));
            }
        }



        private IEnumerable<int> DisposePlantationsWork()
        {
            foreach (var geometry in plantationGeometry.Values) { geometry.Dispose(); yield return 1; }
            plantationGeometry.Clear(); plantationLines.Clear(); fenceParts.Clear();
        }
    }
}
