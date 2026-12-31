using System;
using System.IO;
using ImGuiNET;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    // The industrial plots exactly as the game draws them: a construction site waiting for materials, rising at 30, 70
    // and 95 % of its build time, and the finished paper mill and biomass power plant. Review shots for their models.
    internal static class IndustryGalleryPreview
    {
        // The rest of the game's own models, the small ones enlarged.
        private static void Model(int i, Matrix4 at)
        {
            switch (i)
            {
                case 6: ModelParts.Put(at, "forestry-office"); break;
                case 7: ModelParts.Put(at, "depot-shed"); break;
                case 8: ModelParts.Put(Matrix4.CreateScale(.35f) * at, "forester-car"); break;
                case 9: ModelParts.Put(Matrix4.CreateScale(.189f) * at, "fire-truck"); break;
                case 10:
                    for (int bay = 0; bay < 3; bay++)
                    {
                        var post = Matrix4.CreateScale(.2f) * Matrix4.CreateTranslation(-.9f + bay * .6f, 0, 0) * at;
                        ModelParts.Put(post, "fence-post");
                        ModelParts.Put(Matrix4.CreateScale(3, 1, 1) * post, bay == 2 ? "fence-fallen" : "fence-panel");
                    }
                    break;
                default:
                    foreach (string part in new[] { "post", "arm" })
                        ModelParts.Put((part == "arm" ? Matrix4.CreateTranslation(0, .045f, .11f) : Matrix4.Identity) * Matrix4.CreateScale(2.4f) * at, "rail-barrier", part);
                    break;
            }
        }

        internal static void Run(string name)
        {
            const int columns = 4, rows = 3, width = 2000, height = 1140, rowHeight = height / rows;
            using var window = new NativeWindow(new NativeWindowSettings { StartVisible = false,
                ClientSize = new(width, height), NumberOfSamples = 4, API = ContextAPI.OpenGL,
                APIVersion = new(3, 3), Profile = ContextProfile.Core });
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            try
            {
                GL.Enable(EnableCap.DepthTest);
                GL.ClearColor(0.86f, 0.82f, 0.74f, 1);
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                string[] labels = { "Anyagra vár", "Épül 30%", "Épül 70%", "Épül 95%", "Papírgyár", "Erőmű", "Erdészet", "Telephely", "Terepjáró", "Tűzoltóautó", "Vadkerítés", "Sorompó" };
                const float spacing = 2.4f;
                // The in-game isometric view: yaw 45 degrees, tilted down.
                var view = Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 3.2f);
                // Plots stand along world (1, 1), which this view maps to the screen's horizontal axis.
                Vector3 along = new Vector3(1, 1, 0).Normalized() * spacing;
                const float span = columns * spacing, tall = span / 2 * rowHeight / width;
                using var visuals = new SurfaceVisualRenderer(new GraphicsSettings {
                    Shadows = false, Weather = false, Fog = false, Textures = true }, new WeatherVisualState());
                RenderDevice.Visuals = visuals; foreach (int _ in visuals.PrepareWork()) { }
                visuals.BeginFrame();
                visuals.Kind = SurfaceKind.Structure;
                for (int i = 0; i < labels.Length; i++)
                {
                    Vector3 at = along * (i % columns);
                    GL.Viewport(0, height - rowHeight * (i / columns + 1), width, rowHeight);
                    RenderDevice.SetCamera(Matrix4.CreateTranslation(-along * (columns - 1) * 0.5f) * view
                        * Matrix4.CreateOrthographicOffCenter(-span / 2, span / 2, -tall * .8f, tall * 1.2f, -100, 100));
                    if (i < 4) ForestMachineRenderer.DrawWorks(Matrix4.CreateTranslation(at), 1, i > 0, i switch { 1 => .3f, 2 => .7f, 3 => .95f, _ => 0 });
                    else if (i > 5) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => Model(i, Matrix4.CreateTranslation(at)));
                    else ForestMachineRenderer.DrawIndustrialBuilding(new Sawmill { Position = at,
                        Kind = i == 4 ? ForestIndustry.PaperMill : ForestIndustry.PowerPlant }, Matrix4.CreateTranslation(at), 1);
                }
                GL.Viewport(0, 0, width, height);
                using var ui = GameIconAtlas.CreateUi();
                ui.Update(width, height, width, height, System.Numerics.Vector2.One, 1f / 60);
                var draw = ImGui.GetBackgroundDrawList();
                for (int i = 0; i < labels.Length; i++)
                    draw.AddText(new(i % columns * width / columns + 24, i / columns * rowHeight + 12), 0xff202020, labels[i]);
                ui.Render();
                if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException("Industry gallery GL error.");
                string output = Path.GetFullPath("artifacts/industry-gallery"); Directory.CreateDirectory(output);
                string file = Path.Combine(output, $"{name}.png");
                FramebufferCapture.SavePng(file, width, height);
                Console.WriteLine($"Industry gallery: {file}");
            }
            finally { RenderDevice.Visuals = null; RenderDevice.Dispose(); }
        }
    }
}
