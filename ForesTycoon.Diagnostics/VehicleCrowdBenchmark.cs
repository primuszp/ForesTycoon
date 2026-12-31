using System;
using System.Diagnostics;
using System.IO;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    /// <summary>
    /// What a crowd of one machine costs: every model named is drawn 25, 100 and 200 times, fully loaded, through the textured model
    /// renderer. Terrain, shadows, simulation and presentation are left out, so the figures compare models, not whole frames.
    /// </summary>
    internal static class VehicleCrowdBenchmark
    {
        internal static void Run(string output, string[] models)
        {
            output = Path.GetFullPath(output); Directory.CreateDirectory(output);
            using var window = new NativeWindow(new NativeWindowSettings {
                StartVisible = false, ClientSize = new(1920, 1080), NumberOfSamples = 4,
                API = ContextAPI.OpenGL, APIVersion = new(3, 3), Profile = ContextProfile.Core });
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            try
            {
                GL.Viewport(0, 0, 1920, 1080); GL.Enable(EnableCap.DepthTest);
                Console.WriteLine(GL.GetString(StringName.Renderer));
                var settings = new GraphicsSettings { Quality = GraphicsQuality.High, TimeOfDay = false };
                using var table = new StreamWriter(Path.Combine(output, "crowd.csv"));
                table.WriteLine("model;machines;draws;triangles;cpu_ms;frame_ms");
                foreach (string path in models)
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    var model = AnimatedGlbModel.Load(path);
                    using var renderer = new AnimatedModelRenderer(model) { Crafted = true };
                    var pose = model.CreatePose(); pose.Evaluate(null, 0);
                    int triangles = 0; float radius = 0;
                    foreach (var mesh in model.Meshes)
                    {
                        triangles += mesh.Indices.Length / 3;
                        for (int v = 0; v < mesh.Vertices.Length; v += 16)
                            radius = Math.Max(radius, Vector3.TransformPosition(new(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]), pose.World[mesh.Node]).Length);
                    }
                    var size = Matrix4.CreateScale(4 / radius) * Matrix4.CreateRotationX(MathF.PI / 2); // glTF is Y up
                    foreach (int count in new[] { 25, 100, 200 })
                    {
                        for (int warm = 0; warm < 30; warm++) Frame(count);
                        const int samples = 90;
                        var cpu = new double[samples]; var frame = new double[samples];
                        for (int i = 0; i < samples; i++)
                        {
                            long start = Stopwatch.GetTimestamp();
                            Frame(count);
                            cpu[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            GL.Finish();
                            frame[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        }
                        RenderDevice.CheckErrors(name);
                        Array.Sort(cpu); Array.Sort(frame);
                        string line = FormattableString.Invariant($"{name};{count};{RenderMetrics.DrawCalls};{triangles * count};{cpu[samples / 2]:0.00};{frame[samples / 2]:0.00}");
                        table.WriteLine(line); Console.WriteLine(line);
                    }
                    FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), 1920, 1080);

                    void Frame(int count)
                    {
                        RenderDevice.SetCamera(Matrix4.CreateRotationZ(-.7f) * Matrix4.CreateRotationX(-.95f) * Matrix4.CreateOrthographic(160, 90, -1000, 1000));
                        RenderDevice.Clear(new Vector4(.39f, .46f, .29f, 1));
                        RenderMetrics.BeginFrame();
                        using var batch = renderer.BeginBatch();
                        for (int i = 0; i < count; i++)
                            renderer.Draw(pose, size * Matrix4.CreateTranslation((i % 20 - 9.5f) * 7, (i / 20 - 4.5f) * 7, 0), settings, sourceMaterial: true, sharedState: batch);
                    }
                }
            }
            finally { RenderDevice.Dispose(); }
        }
    }
}
