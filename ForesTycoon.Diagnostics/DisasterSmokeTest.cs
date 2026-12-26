using System;
using System.IO;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    /// <summary>
    /// Natural disturbances end to end: a storm throws spruce, a fire spreads and a bought fire truck drives the
    /// roads to it, a gypsy moth outbreak strips the oak crowns. <c>--disaster-scenario</c> runs it headless and
    /// prints the course as CSV; <c>--disaster-render-smoke-test</c> also renders each stage to artifacts/disasters.
    /// </summary>
    internal static class DisasterSmokeTest
    {
        private const int TickRate = 30, RoadStart = 34, RoadEnd = 210, Depot = 67, FireTile = 165, OakFrom = 128;

        internal static void RunScenario(TextWriter output) => Play(render: false, output);

        internal static void RunRender()
        {
            using var window = new NativeWindow(new NativeWindowSettings { StartVisible = false, ClientSize = new Vector2i(1100, 800), API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core });
            window.Context.MakeCurrent(); RenderDevice.Initialize(); GL.Enable(EnableCap.DepthTest); GL.Viewport(0, 0, 1100, 800);
            try { Play(render: true, Console.Out); }
            finally { RenderDevice.Dispose(); }
        }

        private static void Play(bool render, TextWriter output)
        {
            string captures = Path.GetFullPath("artifacts/disasters");
            if (render) Directory.CreateDirectory(captures);
            using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: render);
            var scene = GameWorld.DefaultScenario(42, 16);
            // Leave all four rows of nodes supporting the 3×3 yard on the first terrace.
            for (int id = 0; id < 17 * 17; id++) scene.HeightPaint[id] = 4 + id % 17 / 7;
            world.StartScenario(scene);
            world.Forest.UseEnvironmentTempo(120);
            world.Graphics.Fog = false; world.Graphics.Weather = false; world.Graphics.Wildlife = false;
            world.Forest.Clear();
            world.Map.BuildRoadTilePath(RoadStart, RoadEnd, RoadPaving.Macadam);
            Require(world.Logistics.PlaceDepot(Depot), world.Logistics.Status);
            var plantable = Enumerable.Range(0, world.Map.Tiles.Count).Where(t => world.Forest.Habitat.CanPlantForest(t)).ToArray();
            world.Forest.PaintInitialForest(plantable.ToDictionary(t => t, t => t >= OakFrom ? ForestSpecies.Oak : ForestSpecies.Spruce));
            double seconds = 0;
            output.WriteLine("stage,simulation_seconds,forest_year,wind_m_s,windthrown_trees,burning_tiles,burned_tiles,trucks_fighting,defoliated_tiles,insect_killed_trees");
            Capture("before");

            world.QueueWeather(WeatherPreset.Storm, 100, 120); world.ExecutePendingCommands();
            Advance("storm", 120);
            Require(world.Disasters.WindthrownTrees > 0, "The storm threw no tree.");
            Capture("windthrow");

            world.QueueWeather(WeatherPreset.Sunny, 0, 600);
            world.QueuePurchase(Depot, FleetVehicleType.FireTruck);
            world.ExecutePendingCommands();
            Require(world.Disasters.Trucks.Count == 1, world.Logistics.Status);
            Require(world.Disasters.Ignite(FireTile, 1), "The fire did not start.");
            Advance("fire", 15);
            world.QueueDispatchFireTruck(world.Disasters.Trucks[0].Id); world.ExecutePendingCommands();
            output.WriteLine("# " + world.Logistics.Status);
            bool fought = false;
            for (int i = 0; i < 3; i++) { Advance("fire", .2); Capture("truck-" + i, world.Disasters.Trucks[0].Tile, 5); }
            for (int i = 0; i < 20 && !fought; i++) { Advance("fire", 1); fought = world.Disasters.Trucks[0].Phase == FireTruckPhase.Fighting; }
            Require(fought, "The fire truck did not reach the fire.");
            Require(world.Disasters.Fires.Count + world.Disasters.BurnedTiles > 1, "The fire did not spread.");
            Capture("wildfire");
            Capture("wildfire-close", FireTile);
            Advance("fire", 40);

            foreach (int tile in plantable.Where(t => t >= OakFrom + 32 && t < OakFrom + 64)) world.Disasters.SeedOutbreak(tile, 1.2f);
            double summer = Math.Floor(world.Forest.ForestYear) + 1.45;
            while (world.Forest.ForestYear < summer) Advance("outbreak", 5);
            int defoliated = plantable.Count(t => world.Disasters.Defoliation(t) > 0);
            Require(defoliated > 0, "The outbreak defoliated nothing.");
            Capture("outbreak");
            int burned = world.Disasters.BurnedTiles, thrown = world.Disasters.WindthrownTrees;
            // A fence half worn, on cleared ground: whole and trampled panels side by side.
            world.Forest.Clear();
            Require(world.Logistics.DefineCompartment([164, 180, 181, 165]), world.Logistics.Status);
            world.Logistics.RestoreFence(1); world.Logistics.AdvanceFenceWear(.5 / world.Logistics.Gameplay.Evaluate("forest.fenceWear"));
            Capture("fence", 164, 5);
            output.WriteLine($"# Disaster smoke passed: {thrown} windthrown trees, {burned} burned tiles, {defoliated} defoliated tiles.");
            if (render) output.WriteLine("# Captures: " + captures);

            void Advance(string stage, double span)
            {
                for (int tick = 0; tick < span * TickRate; tick++) world.Update(1.0 / TickRate);
                seconds += span;
                var d = world.Disasters;
                output.WriteLine(FormattableString.Invariant(
                    $"{stage},{seconds:F0},{world.Forest.ForestYear:F3},{world.Environment.WindSpeed:F1},{d.WindthrownTrees},{d.Fires.Count},{d.BurnedTiles},{d.Trucks.Count(t => t.Phase == FireTruckPhase.Fighting)},{plantable.Count(t => d.Defoliation(t) > 0)},{d.InsectKilledTrees}"));
            }

            void Capture(string name, int focus = -1, float half = 22)
            {
                if (!render) return;
                Matrix4 camera = Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 4) * Matrix4.CreateOrthographicOffCenter(-62, 62, -42, 48, -1000, 1000);
                if (focus >= 0 && world.TryGetTileCenter(focus, out var centre))
                    camera = Matrix4.CreateTranslation(-centre) * Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 4) * Matrix4.CreateOrthographicOffCenter(-half, half, -half * 7 / 11, half * 9 / 11, -1000, 1000);
                var view = new RenderContext(seconds, 0, 0, seconds, (ulong)(seconds * TickRate), 1, false, false, 1, -45, -45, -1000, -1000, 1000, 1000, 8);
                RenderDevice.SetCamera(camera);
                // Tree chunks rebuild in the background after the disturbance edits; draw until the visible ones are ready.
                for (int frame = 0; frame < (focus < 0 ? 2000 : 300); frame++) {
                    GL.ClearColor(0.17f, 0.21f, 0.25f, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                    world.Draw(view); GL.Finish();
                    if (frame > 2 && world.ReadyVisibleForestChunks(ForestLod.Near) == world.VisibleChunkCount) break;
                    System.Threading.Thread.Sleep(1);
                }
                Require(GL.GetError() == ErrorCode.NoError, "Disaster render OpenGL error.");
                if (name is "wildfire" or "outbreak") Require(world.DisasterElementsDrawn > 0, $"Nothing of the {name} was drawn.");
                FramebufferCapture.SavePng(Path.Combine(captures, name + ".png"), 1100, 800);
            }
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
