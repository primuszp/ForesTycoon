using System;
using System.IO;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon;

/// <summary>Render identical world samples into the previous and current native drawable formats.</summary>
internal static class PanSurfaceCapture
{
    internal static void Run(string project, string directory, int drawableSamples)
    {
        if (drawableSamples is not (0 or 4)) throw new ArgumentOutOfRangeException(nameof(drawableSamples));
        Directory.CreateDirectory(directory);
        using var window = new NativeWindow(RenderBackendSelection.Window.CreateSettings("Dioráma", new(1280, 720), false, drawableSamples));
        window.Context.MakeCurrent();
        if (GL.GetInteger(GetPName.Samples) != drawableSamples) throw new InvalidOperationException("Unexpected drawable format.");
        RenderDevice.Initialize();
        try {
            using var world = WorldLoader.CreateStart(project);
            using var post = new DioramaPostProcess(multisampleScene: drawableSamples == 0);
            var size = window.FramebufferSize;
            float dpi = size.X / 1280f;
            world.Graphics.ForestQuality.Mode = ForestDetailMode.FixedMedium;
            var angle = Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 3);
            foreach (int frame in new[] { 1, 23, 46 }) {
                double x = ViewportFrameProfile.PanOffset((ulong)frame - 1);
                var view = new RenderContext(1, 0, (ulong)frame, 0, 0, 0, false, false, 1,
                    -60, -45, x, 0, x + 128, 72, 10 * dpi);
                if (frame == 1) foreach (float _ in world.PrepareMapGeometry(view)) { }
                foreach (bool diorama in new[] { true, false }) {
                    world.Graphics.Diorama = diorama;
                    RenderDevice.InitializeFrameState();
                    RenderDevice.SetViewport(size.X, size.Y);
                    RenderDevice.SetCamera(angle * Matrix4.CreateOrthographicOffCenter((float)x - .05f,
                        (float)x + 127.95f, -.05f, 71.95f, -1000, 1000));
                    world.Draw(view, new(post, size.X, size.Y, dpi, new(.17f, .21f, .25f, 1)));
                    FramebufferCapture.SavePng(Path.Combine(directory, $"{(diorama ? "diorama" : "plain")}-{frame}.png"), size.X, size.Y);
                    RenderDevice.CheckErrors("Pan surface capture");
                }
            }
        } finally { RenderDevice.Dispose(); }
    }
}
