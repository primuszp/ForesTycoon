using System;
using System.Drawing;
using System.Linq;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon;

internal static class SkirtRenderSmokeTest
{
    private static void CompareForestRanges(Terrain terrain)
    {
        var stands = Enumerable.Repeat(new ForestStand(ForestSpecies.Oak, 45, .7f, 1), 256).ToArray();
        var forest = new ForestSystem(terrain.Map, stands);
        var graphics = new GraphicsSettings { Enhanced = false };
        var context = new RenderContext(0, 0, 1, 0, 0, 0, false, false, 1, -60, -45, -12, -9, 12, 15, 20);
        RenderDevice.SetViewport(256, 256);
        RenderDevice.SetCamera(Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 3)
            * Matrix4.CreateOrthographicOffCenter(-12, 12, -9, 15, -500, 500));
        terrain.UpdateVisibleTiles(context);
        terrain.SynchronousForestBuilds = true;
        terrain.WarmIndividualForest(forest, graphics);
        (int submitted, byte[] image) Frame(bool cull) {
            terrain.CullForestRanges = cull;
            RenderMetrics.BeginFrame(); RenderDevice.Clear(Vector4.Zero);
            terrain.DrawTrees(forest, context, graphics);
            var image = new byte[256 * 256 * 4];
            RenderDevice.ReadPixels(0, 0, 256, 256, image);
            return (RenderMetrics.SubmittedVertices, image);
        }
        Frame(false); Frame(false);
        var full = Frame(false); var clipped = Frame(true);
        if (clipped.submitted >= full.submitted || !clipped.image.SequenceEqual(full.image) || !full.image.Any(v => v != 0))
            throw new InvalidOperationException($"Forest range culling changed the image or failed to cull ({full.submitted}/{clipped.submitted}).");
        Console.WriteLine($"Forest range culling: identical pixels, {full.submitted} -> {clipped.submitted} submitted vertices.");
    }

    internal static void Run()
    {
        const int size = 512;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, ClientSize = new(size, size), API = ContextAPI.OpenGL,
            Profile = ContextProfile.Core, APIVersion = new Version(3, 3), Flags = ContextFlags.ForwardCompatible });
        window.Context.MakeCurrent();
        RenderDevice.Initialize();
        try
        {
            using var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
            var camera = Matrix4.CreateRotationZ(.65f) * Matrix4.CreateRotationX(-1.05f)
                * Matrix4.CreateOrthographic(240, 240, -400, 400);
            RenderDevice.SetCamera(camera);
            RenderDevice.SetViewport(size, size);
            RenderDevice.InitializeFrameState();
            var original = Compare(1);
            Compare(1);
            var layers = new[] { new SideLayer(3, Color.Sienna), new SideLayer(4, Color.SandyBrown) };
            terrain.SideProfile = _ => layers;
            terrain.InvalidateGround();
            var painted = Compare(2);
            if (original.SequenceEqual(painted)) throw new InvalidOperationException("Soil paint did not change the visible sides.");
            terrain.Map.EditElevationAtNode(0, 1, 0, 1);
            var edited = Compare(3);
            if (painted.SequenceEqual(edited)) throw new InvalidOperationException("Edge edit did not change the sides.");
            Compare(3);
            Console.WriteLine("Skirt comparison passed: five 512x512 RGBA readbacks, zero differing bytes, three uploads.");
            // A region update must reproduce a complete re-encode, including row/column order.
            int rows = terrain.Settings.TileRows;
            terrain.GroundOf = id => new(0, 0, 0, 0, 2, terrain.Map.Tiles[id].Low / 8f);
            var ground = new byte[rows * terrain.Settings.TileColumns * 4];
            terrain.FillGroundMap(ground);
            terrain.GroundUploaded();
            ulong revision = terrain.GroundRevision;
            terrain.Map.EditElevationAtNode(8 * (rows + 1) + 8, -1, 0, 1);
            var region = terrain.ChangedGround(revision);
            if (region.IsEmpty || region.Width * region.Height >= ground.Length / 4)
                throw new InvalidOperationException("An interior edit must invalidate a local material region.");
            var changes = new byte[region.Width * region.Height * 4];
            terrain.FillGroundMap(changes, region);
            for (int y = 0; y < region.Height; y++)
                Array.Copy(changes, y * region.Width * 4, ground, ((region.Y + y) * terrain.Settings.TileColumns + region.X) * 4, region.Width * 4);
            var full = new byte[ground.Length];
            terrain.FillGroundMap(full);
            if (!full.SequenceEqual(ground)) throw new InvalidOperationException("Local ground differs from full encoding.");
            ForestRenderSmokeTest.CheckPagedForestUpload();
            CompareForestRanges(terrain);

            byte[] Compare(int expectedBuilds)
            {
                byte[] current = Capture(terrain.DrawSkirts);
                byte[] reference = Capture(() => DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, terrain.EmitSkirts));
                if (terrain.SkirtBuilds != expectedBuilds || !current.SequenceEqual(reference))
                    throw new InvalidOperationException($"Skirt cache or framebuffer mismatch at upload {expectedBuilds}.");
                return current;
            }
            byte[] Capture(Action draw)
            {
                RenderDevice.Clear(Vector4.Zero);
                draw();
                byte[] pixels = new byte[size * size * 4];
                RenderDevice.ReadPixels(0, 0, size, size, pixels);
                return pixels;
            }
        }
        finally { RenderDevice.Dispose(); }
    }
}
