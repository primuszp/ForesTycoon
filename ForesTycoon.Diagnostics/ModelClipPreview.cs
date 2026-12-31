using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    /// <summary>
    /// Plays the clips of several models together and saves the frames, to see whether their hand-overs fit. The scene is a text file, metres and degrees:
    ///   camera x y z width yaw pitch seconds
    ///   ground x y length width r g b
    ///   model.glb x y turn clip [start=s] [speed=k] [go=metres per second] [cargo=shown,change per 8 s cycle] [hide=node,node]
    /// A clip of "-" is the rest pose; a clip that has not begun waits in its first frame, start=once:s plays it a single time.
    /// </summary>
    internal static class ModelClipPreview
    {
        private const int Width = 1280, Height = 720, Fps = 24;
        private sealed record Actor(AnimatedGlbModel Model, AnimatedModelRenderer Renderer, AnimatedGlbModel.Pose Pose, Vector2 At, float Turn, string Clip, Dictionary<string, string> Options);

        internal static void Run(string sceneFile, string models, string output)
        {
            output = Path.GetFullPath(output); Directory.CreateDirectory(output);
            using var window = new NativeWindow(new NativeWindowSettings {
                StartVisible = false, ClientSize = new(Width, Height), NumberOfSamples = 8, API = ContextAPI.OpenGL, APIVersion = new(3, 3), Profile = ContextProfile.Core });
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            var actors = new List<Actor>(); var ground = new List<float[]>(); float[] eye = null;
            try
            {
                static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
                foreach (string line in File.ReadLines(sceneFile))
                {
                    string[] w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (w.Length == 0 || w[0][0] == '#') continue;
                    if (w[0] == "camera") eye = w[1..].Select(Number).ToArray();
                    else if (w[0] == "ground") ground.Add(w[1..].Select(Number).ToArray());
                    else
                    {
                        string near = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sceneFile)), w[0]);
                        var model = AnimatedGlbModel.Load(File.Exists(near) ? near : Path.Combine(models, w[0]));
                        if (w[4] != "-" && !model.Clips.ContainsKey(w[4])) throw new InvalidDataException($"{w[0]} has no clip {w[4]}: {string.Join(", ", model.Clips.Keys)}");
                        actors.Add(new(model, new AnimatedModelRenderer(model) { Crafted = true }, model.CreatePose(), new(Number(w[1]), Number(w[2])), Number(w[3]), w[4],
                            w[5..].Select(o => o.Split('=', 2)).ToDictionary(o => o[0], o => o[1])));
                    }
                }
                GL.Viewport(0, 0, Width, Height); GL.Enable(EnableCap.DepthTest);
                var settings = new GraphicsSettings { Quality = GraphicsQuality.High, TimeOfDay = false };
                RenderDevice.SetCamera(Matrix4.CreateTranslation(-eye[0], -eye[1], -eye[2]) * Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(eye[4])) * Matrix4.CreateRotationX(MathHelper.DegreesToRadians(eye[5] - 90))
                    * Matrix4.CreateOrthographic(eye[3], eye[3] * Height / Width, -500, 500));
                for (int frame = 0; frame < eye[6] * Fps; frame++)
                {
                    float time = (float)frame / Fps;
                    RenderDevice.Clear(new Vector4(.45f, .56f, .33f, 1));
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                        for (int i = 0; i < ground.Count; i++)
                        {
                            var g = ground[i]; float z = -.2f + i * .03f;
                            DynamicPrimitiveBatch.Color3(System.Drawing.Color.FromArgb((int)g[4], (int)g[5], (int)g[6]));
                            foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) DynamicPrimitiveBatch.Vertex3(g[0] + x * g[2] / 2, g[1] + y * g[3] / 2, z);
                        }
                    });
                    foreach (var actor in actors)
                    {
                        string start = actor.Options.GetValueOrDefault("start", "0"); bool once = start.StartsWith("once:", StringComparison.Ordinal);
                        double at = Math.Max(0, time - Number(once ? start[5..] : start)) * Number(actor.Options.GetValueOrDefault("speed", "1"));
                        if (once) at = Math.Min(at, actor.Model.Clips[actor.Clip].Duration - 1e-3);
                        actor.Pose.Evaluate(actor.Clip == "-" ? null : actor.Clip, at);
                        var nodes = actor.Model.Nodes;
                        if (actor.Options.TryGetValue("cargo", out string cargo))
                        {
                            float[] load = cargo.Split(',').Select(Number).ToArray(); int shown = (int)(load[0] + load[1] * MathF.Floor(time / 8 + .23f));
                            foreach (int n in Enumerable.Range(0, nodes.Length).Where(n => nodes[n].Name.StartsWith("cargo_", StringComparison.Ordinal)).Skip(shown)) actor.Pose.World[n] = Matrix4.CreateScale(0);
                        }
                        foreach (string name in actor.Options.GetValueOrDefault("hide", "").Split(',')) for (int n = 0; n < nodes.Length; n++) if (nodes[n].Name == name) actor.Pose.World[n] = Matrix4.CreateScale(0);
                        float turn = MathHelper.DegreesToRadians(actor.Turn), gone = Number(actor.Options.GetValueOrDefault("go", "0")) * time;
                        actor.Renderer.Draw(actor.Pose, Matrix4.CreateRotationX(MathF.PI / 2) * Matrix4.CreateRotationZ(turn) * Matrix4.CreateTranslation(actor.At.X + MathF.Cos(turn) * gone, actor.At.Y + MathF.Sin(turn) * gone, 0), settings, sourceMaterial: true);
                    }
                    RenderDevice.CheckErrors("frame " + frame);
                    FramebufferCapture.SavePng(Path.Combine(output, $"f{frame:0000}.png"), Width, Height);
                }
                Console.WriteLine($"{actors.Count} models, {eye[6] * Fps:0} frames: {output}");
            }
            finally { foreach (var actor in actors) actor.Renderer.Dispose(); RenderDevice.Dispose(); }
        }
    }
}
