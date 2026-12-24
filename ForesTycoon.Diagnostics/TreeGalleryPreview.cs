using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImGuiNET;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    // Close-up, open-grown individuals of every main species and phase, each normalised to its
    // cell. Used for before/after comparison of crown meshing (docs/tree-realism-plan.md).
    // With one species it shows that species' adult life in one row: mature, three old individuals, senescent.
    internal static class TreeGalleryPreview
    {
        private static readonly ForestSpecies[] Species = { ForestSpecies.Oak, ForestSpecies.SessileOak,
            ForestSpecies.TurkeyOak, ForestSpecies.Beech, ForestSpecies.Birch, ForestSpecies.Maple, ForestSpecies.Ash,
            ForestSpecies.Pine, ForestSpecies.Spruce, ForestSpecies.Fir, ForestSpecies.Larch, ForestSpecies.Juniper,
            ForestSpecies.Hazel, ForestSpecies.Hawthorn, ForestSpecies.Blackthorn, ForestSpecies.Elder };
        private static readonly TreeLifePhase[] Phases = { TreeLifePhase.Young, TreeLifePhase.Mature, TreeLifePhase.Old };

        private readonly record struct Cell(ForestSpecies Species, TreeLifePhase Phase, int Seed, int Column, int Row);

        internal static void Run(string name, ForestLod lod = ForestLod.Near, ForestSpecies? only = null)
        {
            var cells = new List<Cell>();
            string[] columns, rows;
            if (only is { } single)
            {
                var life = new (TreeLifePhase Phase, int Seed)[] { (TreeLifePhase.Mature, 42), (TreeLifePhase.Old, 42),
                    (TreeLifePhase.Old, 7), (TreeLifePhase.Old, 113), (TreeLifePhase.Senescent, 42) };
                for (int i = 0; i < life.Length; i++) cells.Add(new(single, life[i].Phase, life[i].Seed, i, 0));
                columns = life.Select(l => $"{single} {l.Phase} #{l.Seed}").ToArray(); rows = Array.Empty<string>();
            }
            else
            {
                for (int row = 0; row < Phases.Length; row++)
                    for (int col = 0; col < Species.Length; col++) cells.Add(new(Species[col], Phases[row], 42 + col, col, row));
                columns = Species.Select(s => s.ToString()).ToArray(); rows = Phases.Select(p => p.ToString()).ToArray();
            }
            int columnCount = columns.Length, rowCount = Math.Max(1, rows.Length);
            int width = only.HasValue ? 2000 : 2400, height = only.HasValue ? 720 : 600;
            using var window = new NativeWindow(new NativeWindowSettings { StartVisible = false,
                ClientSize = new(width, height), NumberOfSamples = 4, API = ContextAPI.OpenGL,
                APIVersion = new(3, 3), Profile = ContextProfile.Core });
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            try
            {
                GL.Viewport(0, 0, width, height); GL.Enable(EnableCap.DepthTest); GL.Enable(EnableCap.CullFace);
                GL.ClearColor(0.19f, 0.23f, 0.27f, 1);
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                // Slightly raised view, close to the in-game isometric camera.
                RenderDevice.SetCamera(Matrix4.CreateRotationX(-MathF.PI / 2.5f)
                    * Matrix4.CreateOrthographicOffCenter(0, columnCount, -0.1f, columnCount * (float)height / width - 0.1f, -100, 100));
                using var visuals = new SurfaceVisualRenderer(new GraphicsSettings {
                    Shadows = false, Weather = false, Fog = false, Textures = true }, new WeatherVisualState());
                RenderDevice.Visuals = visuals; visuals.BeginFrame();
                using var material = new ForestMaterial();
                using var wood = new VertexBuffer(PrimitiveTopology.Triangles);
                using var crown = new VertexBuffer(PrimitiveTopology.Triangles);
                var woodVertices = new List<Vertex>(); var crownVertices = new List<Vertex>();
                int crownTriangles = 0;
                float rowSpacing = only.HasValue ? 0 : 1.45f;
                float fit = only.HasValue ? 0.92f : 0.8f;
                foreach (var cell in cells)
                {
                    var profile = ForestSpeciesProfile.For(cell.Species);
                    float age = cell.Phase switch {
                        TreeLifePhase.Young => profile.MatureAgeYears * 0.3f,
                        TreeLifePhase.Mature => profile.MatureAgeYears,
                        TreeLifePhase.Senescent => profile.MaximumAgeYears * 0.95f,
                        _ => profile.MaximumAgeYears * 0.75f };
                    var size = ForestTreeGrowth.Initial(cell.Species, age, 1);
                    var spec = new TreeShapeSpec(cell.Species, cell.Seed, cell.Phase, size, 1, new TreeSite(1), LeafState.Full, 0.6f);
                    var mesh = DendroTreeGenerator.Generate(spec, lod);
                    crownTriangles += mesh.Crown.Length / 3;
                    float scale = fit / Math.Max(size.Height * TreeScale.MetresToWorld, size.CrownRadius * 2 * TreeScale.MetresToWorld);
                    Vector3 offset = new(cell.Column + 0.5f, 0, (rowCount - 1 - cell.Row) * rowSpacing);
                    foreach (var v in mesh.Trunk) woodVertices.Add(new(v.Position * scale + offset, v.Normal, v.Color));
                    foreach (var v in mesh.Branches) woodVertices.Add(new(v.Position * scale + offset, v.Normal, v.Color));
                    foreach (var v in mesh.Crown) crownVertices.Add(new(v.Position * scale + offset, v.Normal, v.Color));
                }
                wood.SetData(woodVertices.ToArray()); crown.SetData(crownVertices.ToArray());
                visuals.Kind = SurfaceKind.Wood; RenderDevice.UseGeometryShader(); wood.DrawArray(false);
                material.Use(); crown.DrawArray(false);
                using var ui = GameIconAtlas.CreateUi();
                ui.Update(width, height, width, height, System.Numerics.Vector2.One, 1f / 60);
                var draw = ImGui.GetBackgroundDrawList();
                for (int col = 0; col < columnCount; col++)
                    draw.AddText(new(col * width / columnCount + 12, 8), 0xffffffff, columns[col]);
                for (int row = 0; row < rows.Length; row++)
                    draw.AddText(new(8, 28 + row * height / rows.Length), 0xffb0b0b0, rows[row]);
                ui.Render();
                if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException("Tree gallery GL error.");
                string output = Path.GetFullPath("artifacts/tree-gallery"); Directory.CreateDirectory(output);
                string file = Path.Combine(output, $"{name}{(only.HasValue ? "-" + only : "")}-{lod}.png".ToLowerInvariant());
                FramebufferCapture.SavePng(file, width, height);
                Console.WriteLine($"Tree gallery: {file} ({crownTriangles} crown triangles)");
            }
            finally { RenderDevice.Visuals = null; RenderDevice.Dispose(); }
        }
    }
}
