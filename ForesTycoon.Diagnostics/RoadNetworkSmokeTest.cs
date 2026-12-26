using System.Linq;
using System;
using System.IO;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    internal static class RoadNetworkSmokeTest
    {
        internal static void Run()
        {
            using var window = new NativeWindow(new NativeWindowSettings
            {
                StartVisible = false, ClientSize = new Vector2i(1100, 800), NumberOfSamples = 4,
                API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core
            });
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            try
            {
                using var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
                var map = terrain.Map;
                map.BuildRoadTilePath(34, 82, RoadPaving.Asphalt);
                map.BuildRoadTilePath(98, 130, RoadPaving.Macadam);
                map.BuildRoadTilePath(146, 210, RoadPaving.Dirt);
                map.BuildRoadTilePath(130, 135, RoadPaving.Macadam);
                map.MarkSkidTrailPath(135, 199);
                map.MarkSkidTrailPath(66, 71);
                map.MarkSkidTrailPath(163, 167); // Loose end beside the road: a visible reciprocal exit.
                // Both unused and worn tracks: the unused ones must remain simple ruts without painted markers.
                foreach (int id in map.SkidTrailTiles) if (id > 80) map.SetSkidTrailState(id, 0.6f, 0);
                int[] path = map.FindNetworkPath(34, 199);
                Require(path.Length > 2 && map.FindNetworkPath(199, 34).Length == path.Length, "Mixed network is not bidirectional.");
                var cargo = new TimberCargoSystem(); cargo.AddHarvested(25);
                var traffic = new VehicleSystem(cargo, route => VehicleRoadRoute.Create(map, route)) { UseCargoStops = false };
                traffic.Spawn(path); traffic.Update(6);
                var stands = new ForestStand[256];
                foreach (int id in new[] { 89, 90, 105, 106, 121, 122, 137, 138, 153, 154, 169, 170 })
                    stands[id] = new ForestStand(ForestSpecies.Spruce, 40, 0.45f, 1);
                var graphics = new GraphicsSettings { Fog = false, Wildlife = false, ShowGrid = false, ExperimentalSnow = true };
                using var renderer = new TerrainRenderer(terrain, traffic, new WorldEffectSystem(), new ForestSystem(map, stands), graphics);
                GL.Enable(EnableCap.DepthTest); GL.Viewport(0, 0, 1100, 800);
                Matrix4 view = Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 4) *
                    Matrix4.CreateOrthographicOffCenter(-48, 48, -28, 42, -1000, 1000);
                string output = Path.GetFullPath("artifacts/road-network"); Directory.CreateDirectory(output);
                double time = 0;
                byte[] dry = Frame("dry");
                // Wear stages: every road tile steps from new to failed along its network, for every paving.
                var roadTiles = map.Tiles.Select(t => t.Id).Where(map.IsRoadTile).ToArray();
                for (int i = 0; i < roadTiles.Length; i++) map.SetRoadCondition(roadTiles[i], 1 - (i % 6) / 5f);
                byte[] worn = Frame("worn");
                Require(!dry.AsSpan().SequenceEqual(worn), "Road wear is not visible.");
                foreach (int id in roadTiles) map.SetRoadCondition(id, 1);
                graphics.Preset = WeatherPreset.Rain;
                for (int i = 0; i < 30; i++) { time++; Frame(); }
                byte[] rain = Frame("rain");
                Require(!dry.AsSpan().SequenceEqual(rain), "Rain does not affect roads.");
                graphics.Preset = WeatherPreset.Snow;
                for (int i = 0; i < 35; i++) { time++; Frame(); }
                byte[] snow = Frame("snow");
                Require(!rain.AsSpan().SequenceEqual(snow), "Snow does not affect roads.");
                byte[] paused = Frame();
                for (int i = 0; i < snow.Length; i++)
                    Require(Math.Abs(snow[i] - paused[i]) <= (i % 4 == 3 ? 2 : 1), "Paused weather changed the image beyond framebuffer rounding tolerance.");
                graphics.Preset = WeatherPreset.Sunny;
                for (int i = 0; i < 90; i++) { time++; Frame(); }
                Frame("thaw");
                // Actual service, both signal states and a train traversing the solid crossing.
                using var railTerrain = new Terrain(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4);
                using var world = new SimulationWorld(railTerrain.Map);
                world.Forest.Clear();
                var logistics = world.Logistics;
                const int from = 5 * 32 + 8, mill = 25 * 32 + 8;
                world.Map.BuildRoadTilePath(3 * 32 + 7, 6 * 32 + 7);
                world.Map.BuildRoadTilePath(24 * 32 + 7, 28 * 32 + 7);
                Require(logistics.PlaceStack(from) && logistics.PlaceMill(mill), logistics.Status);
                world.QueueRailBuild(logistics.PlanRailway(from, mill)); world.ExecutePendingCommands();
                world.QueueRoadPath(15 * 32 + 5, 15 * 32 + 12, false, RoadPaving.Asphalt); world.ExecutePendingCommands();
                var train = logistics.Railways.Single();
                int crossing = train.Tiles.Single(world.Map.IsRoadTile);
                world.Map.TryGetTileCenter(crossing, out var centre);
                using var railScene = new TerrainRenderer(railTerrain, logistics.Vehicles, new WorldEffectSystem(), world.Forest,
                    new GraphicsSettings { Fog = false, Wildlife = false, ShowGrid = false }, logistics: logistics);
                view = Matrix4.CreateTranslation(-centre) * Matrix4.CreateRotationZ(-.64f) * Matrix4.CreateRotationX(-.98f)
                    * Matrix4.CreateOrthographicOffCenter(-4, 4, -2.55f, 3.27f, -100, 100);
                time = .2;
                Frame("crossing-open", railScene);
                logistics.StackAt(from).Add(60, 900);
                world.QueueRailService(from, true); world.ExecutePendingCommands();
                bool closed = false, passed = false;
                for (int tick = 0; tick < 2000; tick++) {
                    logistics.Update(1d / 15);
                    time += 1d / 15;
                    if (!closed && logistics.BarrierClosure(crossing) >= 1) {
                        closed = true; Frame("crossing-closed", railScene);
                    }
                    if (Math.Abs(train.Position - Array.IndexOf(train.Tiles, crossing)) < .1) {
                        Require(closed && logistics.CrossingClosed(crossing), "Train on an unprotected crossing");
                        Frame("crossing-train", railScene); passed = true; break;
                    }
                }
                Require(passed, "Train missed the crossing.");
                // The articulated body follows a width change on the bend itself.
                const int start = 4 * 32 + 20, bend = 9 * 32 + 20;
                world.Map.BuildRoadTilePath(start, bend - 32, RoadPaving.Asphalt);
                world.Map.BuildRoadTilePath(bend, bend + 5, RoadPaving.Dirt);
                var truck = logistics.Vehicles.SpawnTransit(world.Map.FindNetworkPath(start, bend + 5));
                world.Map.TryGetTileCenter(bend, out var turn);
                view = Matrix4.CreateTranslation(-turn) * Matrix4.CreateRotationZ(-.64f) * Matrix4.CreateRotationX(-.76f)
                    * Matrix4.CreateOrthographicOffCenter(-7, 7, -5, 5, -100, 100);
                for (int tick = 0; tick < 1200 && truck.RoutePosition < 5.21; tick++)
                    logistics.Vehicles.Update(1d / 30);
                Require(truck.RoutePosition >= 5.21, "Truck stopped before the narrow turn.");
                Frame("narrow-turn", railScene);
                Console.WriteLine($"Road network smoke passed: reciprocal exits, mixed routes, rain, snow, pause and thaw. Captures: {output}");

                byte[] Frame(string name = null, TerrainRenderer scene = null)
                {
                    GL.ClearColor(0.1725f, 0.2078f, 0.251f, 1);
                    GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                    RenderDevice.SetCamera(view);
                    (scene ?? renderer).Draw(new RenderContext(time, 1, 0, time, (ulong)(time * 30), 1, false, false, 1,
                        -45, -45, -100, -100, 100, 100, 11) { AnimationSeconds = time });
                    GL.Finish(); Require(GL.GetError() == ErrorCode.NoError, "Road material OpenGL error.");
                    byte[] pixels = new byte[1100 * 800 * 4];
                    GL.ReadPixels(0, 0, 1100, 800, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
                    if (name != null) FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), 1100, 800);
                    return pixels;
                }
            }
            finally { RenderDevice.Dispose(); }
        }

        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
    }
}
