using System;
using System.IO;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon;

internal static class TrafficFilm
{
    internal static void Run(string output)
    {
        RenderBackendSelection.UseOpenGl();
        const int width = 1280, height = 720;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            ClientSize = new(width, height),
            API = ContextAPI.OpenGL,
            APIVersion = new(3, 3),
            Profile = ContextProfile.Core
        });
        window.Context.MakeCurrent();
        RenderDevice.Initialize();
        int copy = GL.GenFramebuffer();
        try
        {
            using var world = new SimulationWorld(TerrainSettings.Default.WithNodeSize(17, 42));
            using (var stream = File.OpenRead(Path.Combine(output, "fenyves.json"))) world.Load(stream);
            using var renderer = new Editor.MotionTrialRenderer();
            var pixels = new byte[width * height * 3];
            using var video = Console.OpenStandardOutput();
            world.Map.TryGetTileCenter(32 * 64 + 32, out var centre);
            var l = world.Logistics;
            // Real-time replay for the bend and pass, double speed for work cycles.
            int frame = 0;
            var crossing = centre;
            for (int i = 0; i < 470; i++)
            {
                world.Update(1d / 30);
                if (i == 320)
                {
                    // Hold a fixed view of a busy intersection so that the stop line
                    // and the path of a turning trailer can be judged against the road.
                    var traffic = l.ServiceCars().Where(c => c.Car.Ride != null)
                        .Select(c => c.Car.Ride.Units[0].Axle * WorldScale.MetresToWorld).ToArray();
                    var trucks = world.Vehicles.Where(v => v.Kinematics != null && !v.DockQueued)
                        .Select(v => v.Kinematics.Units[0].Axle * WorldScale.MetresToWorld).ToArray();
                    double score = -1;
                    foreach (var tile in world.Map.Tiles)
                    {
                        if (!world.VehicleState.IsJunction(tile.Id) || !world.Map.TryGetTileCenter(tile.Id, out var p)) continue;
                        var at = new PlanPoint(p.X, p.Y);
                        int cars = traffic.Count(t => (t - at).Length < 19);
                        int rigs = trucks.Count(t => (t - at).Length < 19);
                        double weight = Math.Min(cars, rigs) * 3 + cars + rigs;
                        if (weight <= score) continue;
                        score = weight;
                        crossing = p;
                    }
                    Console.Error.WriteLine($"intersection={crossing}");
                }
                int samples = i < 120 ? 4 : 2;
                for (int step = 1; step <= samples; step++)
                {
                    float alpha = (float)step / samples;
                    var focus = centre;
                    float zoom, tilt = .75f, yaw;
                    if (i < 120)
                    {
                        var car = l.Foresters.First(f => f.Id == (i < 30 ? 6 : 10));
                        ForestryLogistics.CarPose(world.Map, car, alpha, out focus, out _);
                        zoom = i < 30 ? 3f : 3.8f;
                        yaw = i < 30 ? .62f : -.22f;
                    }
                    else if (i < 175)
                    {
                        var truck = world.VehicleState.Find(15);
                        var p = truck.Presentation.Sample(alpha).Units[0].Axle * WorldScale.MetresToWorld;
                        focus = new((float)p.X, (float)p.Y, centre.Z + .6f);
                        zoom = 5; yaw = -.74f;
                    }
                    else if (i < 320)
                    {
                        var machine = l.Machines.First(m => m.Id == (i < 220 ? 4 : i < 265 ? 3 : 11));
                        var p = machine.Presentation.Sample(alpha).Units[0].Axle * WorldScale.MetresToWorld;
                        focus = new((float)p.X, (float)p.Y, centre.Z + .6f);
                        zoom = i < 220 ? 3 : 4.5f; yaw = -.48f; tilt = .88f;
                    }
                    else if (i < 440)
                    {
                        focus = crossing;
                        zoom = 12; yaw = -.18f; tilt = 1.12f;
                    }
                    else
                    {
                        zoom = 158; yaw = -.22f + .002f * (i - 440 + alpha);
                    }
                    if (frame % 60 == 0) Console.Error.WriteLine($"frame={frame} tick={world.SimulationTick}");
                    // Give asynchronous terrain textures a chance to settle before the first shot.
                    if (frame == 0)
                        for (int warmup = 0; warmup < 64; warmup++)
                            renderer.Render(world, 0, new(width, height), focus, yaw, tilt, zoom, alpha);
                    renderer.Render(world, frame / 30d, new(width, height), focus, yaw, tilt, zoom, alpha);
                    GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, copy);
                    GL.FramebufferTexture2D(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, renderer.Texture, 0);
                    GL.ReadPixels(0, 0, width, height, PixelFormat.Rgb, PixelType.UnsignedByte, pixels);
                    GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
                    if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException($"OpenGL {i}");
                    video.Write(pixels);
                    frame++;
                }
            }
        }
        finally { GL.DeleteFramebuffer(copy); RenderDevice.Dispose(); }
    }
}
