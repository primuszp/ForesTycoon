using System;
using System.IO;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    internal static class GraphicsWeatherSmokeTest
    {
        internal static void Run()
        {
            using var window = new NativeWindow(new NativeWindowSettings
            {
                // Exact toggle comparisons use a single-sample target; the seasonal diorama
                // fixture separately verifies the actual four-sample presentation.
                StartVisible = false, ClientSize = new Vector2i(1100, 800), NumberOfSamples = 0,
                API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core
            });
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            Terrain terrain = null;
            try
            {
                WeatherEffectBudgetSmoke.Run();
                terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 20260913), ForestVisualFixture.Height);
                terrain.Map.BuildRoadTilePath(101, 165);
                var forest = new ForestSystem(terrain.Map, ForestVisualFixture.CreateStands());
                var vehicles = new VehicleSystem();
                int[] route = terrain.Map.FindDemoRoadRoute();
                Require(route.Length >= 2, "Graphics fixture has no road.");
                vehicles.Spawn(route);
                Require(new GraphicsSettings().ShowGrid, "The default tile grid is disabled.");
                // Toggle comparisons intentionally start with the grid disabled.
                var settings = new GraphicsSettings { Enhanced = false, Fog = false, Wildlife = false, ShowGrid = false };
                // This fixture compares display toggles at an exact LOD. Streaming publication
                // and eviction are covered separately by ForestRenderSmokeTest.
                terrain.WarmIndividualForest(forest, settings);
                Require(terrain.CheckForestLodConsistency(forest, settings) > 0, "Pixel fixture did not warm consistent LODs.");
                using var renderer = new TerrainRenderer(terrain, vehicles, new WorldEffectSystem(), forest, settings);
                // Interactive hosts finish this sliced resource preparation on their loading frames.
                // Pixel comparisons need the same complete shaders/textures/shadow target before the baseline.
                settings.Enhanced = true;
                foreach (float _ in renderer.PrepareMapGeometry(completeForestCache: true)) { }
                settings.Enhanced = false;
                terrain.StreamGeometry = false; // Retain the three explicitly warmed diagnostic LODs.
                string output = Path.GetFullPath("artifacts/graphics-weather"); Directory.CreateDirectory(output);
                GL.Enable(EnableCap.DepthTest); GL.Viewport(0, 0, 1100, 800);
                Matrix4 matrix = Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 4) *
                    Matrix4.CreateOrthographicOffCenter(-65, 65, -43, 51, -1000, 1000);
                double time = 0;
                byte[] original = Frame("original");
                settings.Enhanced = true;
                byte[] sunny = Frame("sunny-textured");
                settings.ShowGrid = true;
                byte[] texturedGrid = Frame("grid-textured-all-surfaces");
                Require(!sunny.AsSpan().SequenceEqual(texturedGrid), "Textured grid is missing.");
                Require(terrain.CachedGridHasAllTileBoundaries(), "Textured grid omits tile boundaries.");
                settings.Textures = false;
                byte[] plainGrid = Frame("grid-plain-all-surfaces");
                settings.ShowGrid = false;
                Require(!plainGrid.AsSpan().SequenceEqual(Frame("grid-plain-disabled")), "Plain grid is missing.");
                settings.Textures = true;
                Frame("lod-far", 1);
                byte[] mediumLod = Frame("lod-medium", 9);
                CheckRestored(mediumLod, Frame("lod-medium-paused", 9));
                Frame(null, 1); // Leave the near hysteresis band before comparing the initial medium-LOD baseline.
                Require(!original.AsSpan().SequenceEqual(sunny), "Enhanced graphics did not change the image.");
                settings.Shadows = false;
                Require(!sunny.AsSpan().SequenceEqual(Frame("sunny-no-shadows")), "Shadow toggle did not change the image.");
                settings.Shadows = true;
                settings.Lighting = false;
                Require(!sunny.AsSpan().SequenceEqual(Frame("sunny-no-lighting")), "Lighting toggle did not change the image.");
                settings.Lighting = true;
                // Drought browns the sward in patches (NDVI-anomaly style); green ground must visibly turn straw.
                renderer.DroughtOverride = 0.9f;
                byte[] drought = Frame("sunny-drought");
                renderer.DroughtOverride = -1;
                int browned = 0;
                for (int p = 0; p < drought.Length; p += 4)
                    if (drought[p] - sunny[p] > 12 && drought[p + 1] <= sunny[p + 1] + 4) browned++;
                Require(browned > drought.Length / 4 / 20, "Drought does not brown the grass.");
                settings.SunAzimuth = 225;
                Require(!sunny.AsSpan().SequenceEqual(Frame("sunny-other-direction")), "Sun direction did not change the image.");
                settings.SunAzimuth = 135;
                settings.Textures = false;
                byte[] untextured = Frame("sunny-no-textures");
                Require(!sunny.AsSpan().SequenceEqual(untextured), "Texture toggle did not change the image.");
                settings.Textures = true;
                settings.Preset = WeatherPreset.Rain;
                for(int i = 0; i < 25; i++) { time += 1; Frame(); }
                byte[] rainy = Frame("rain");
                Require(!sunny.AsSpan().SequenceEqual(rainy), "Rain did not change the image.");
                settings.Fog = true;
                settings.Preset = WeatherPreset.Storm;
                for(int i = 0; i < 12; i++) { time += 1; Frame(); }
                byte[] storm = Frame("storm");
                Require(!rainy.AsSpan().SequenceEqual(storm), "Storm did not change the image.");
                settings.Fog = false;
                byte[] noFog=Frame("storm-no-fog");
                int visibleFogPixels=0;
                for(int p=0;p<storm.Length;p+=4)
                    if(Math.Abs(storm[p]-noFog[p])+Math.Abs(storm[p+1]-noFog[p+1])+Math.Abs(storm[p+2]-noFog[p+2])>24) visibleFogPixels++;
                Require(visibleFogPixels>5000, "Fog is too faint or billboard orientation is incorrect.");
                settings.Fog = true;
                settings.Clouds = false;
                Require(!storm.AsSpan().SequenceEqual(Frame("storm-no-clouds")), "Cloud toggle did not change the image.");
                settings.Clouds = true;
                CheckRestored(storm, Frame("storm-paused"));
                time = WeatherVisualState.LightningOnset(3) + 0.005;
                byte[] lightning = Frame("storm-lightning");
                CheckRestored(lightning, Frame("storm-lightning-paused"));
                settings.Lightning = false;
                Require(!lightning.AsSpan().SequenceEqual(Frame("storm-no-lightning")), "Lightning toggle did not change the image.");
                settings.Lightning = true;
                // Blowing snow at blizzard strength (NWS: gusts of 35 mph); the whiteout must veil terrain, trees and models.
                bool experimentalSnow = settings.ExperimentalSnow;
                settings.ExperimentalSnow = true;
                byte[] beforeBlizzard = Frame("pre-blizzard");
                renderer.WeatherSampleOverride = new EnvironmentSample(time, 0.85, WeatherPreset.Snow, 1, 16, 0, 0, 10, 0, 0.6);
                for(int i=0;i<4;i++){time+=0.25;Frame();}
                byte[] blizzard = Frame("blizzard");
                renderer.WeatherSampleOverride = null;
                settings.ExperimentalSnow = experimentalSnow;
                int veiled=0;
                for(int p=0;p<blizzard.Length;p+=4)
                    if(Math.Abs(blizzard[p]-beforeBlizzard[p])+Math.Abs(blizzard[p+1]-beforeBlizzard[p+1])+Math.Abs(blizzard[p+2]-beforeBlizzard[p+2])>30) veiled++;
                Require(veiled>blizzard.Length/4/4, "Blizzard whiteout is too faint.");
                settings.Preset = WeatherPreset.Sunny;
                for(int i=0;i<8;i++){time+=1;Frame();}
                Frame("post-rain-fog");
                settings.Fog = false;
                settings.Preset = WeatherPreset.Sunny;
                for(int i = 0; i < 25; i++) { time += 1; Frame(); }
                Frame("drying");
                settings.LightningRequest++;
                Require(!sunny.AsSpan().SequenceEqual(Frame("manual-lightning-sunny")), "Manual lightning did not appear.");
                settings.Lightning = false;
                settings.Fog = true;
                byte[] fogFrame=Frame("fog-sunny");
                Require(!sunny.AsSpan().SequenceEqual(fogFrame), "Fog did not appear in sunny weather.");
                CheckRestored(fogFrame,Frame("fog-paused"));
                GL.Viewport(0,0,900,650); Frame();
                GL.Viewport(0,0,1100,800);
                CheckRestored(fogFrame,Frame("fog-resize-restored"));
                settings.Quality = GraphicsQuality.Low;
                Frame("quality-low");
                settings.Quality = GraphicsQuality.Medium;
                Frame("quality-medium");
                settings.Quality = GraphicsQuality.High;
                CheckRestored(fogFrame, Frame("quality-high-restored"));
                settings.Fog = false;
                settings.Weather = false;
                CheckRestored(sunny, Frame("weather-disabled"));
                settings.Enhanced = false;
                byte[] restored = Frame("original-restored");
                // Driver rounding can differ by one 8-bit channel value after shader switches.
                CheckRestored(original, restored);
                Require(terrain.StaticTerrainRebuilds == 0 && terrain.ForestChunkRebuilds == 0, "Graphics toggles rebuilt static geometry.");
                settings.Enhanced = true;
                terrain.SynchronousForestBuilds = true;
                settings.CurvedEstate = true;
                byte[] curved = Frame("estate-curved-with-shadows");
                Require(terrain.HasReliefGeometry && !curved.AsSpan().SequenceEqual(sunny), "Curved estate did not render.");
                settings.CurvedEstate = false;
                settings.Enhanced = false;
                CheckRestored(original, Frame("estate-classic-restored"));
                Require(!terrain.HasReliefGeometry, "Relief buffers survived the return to classic terrain.");
                terrain.SynchronousForestBuilds = false;
                Console.WriteLine("Graphics/weather smoke passed: texture toggle, sunlight/shadows, rain/storm/clouds, paused frame, drying, cache reuse, original mode restoration (1/255 channel tolerance).");
                Console.WriteLine($"Captures: {output}");
                CaptureLoading();
                CaptureWaterGrid();
                CheckGroundDecorHover(output);
                CaptureCurve();
                CaptureTruck(1,"imported-log-truck-loaded");
                CaptureTruck(0,"imported-log-truck-empty");
                CaptureLargeForest(ForestPattern.LargeMixed,"large-mixed-forest");
                CaptureLargeForest(ForestPattern.LargeSpruce,"large-spruce-forest");
                CaptureLargeForest(ForestPattern.LargeBroadleaf,"large-broadleaf-forest");
                CaptureCrownProjection();

                void CaptureCrownProjection()
                {
                    settings.Enhanced = true;
                    settings.ShowGrid = true;
                    settings.Shadows = false;
                    forest.Update(ForestSystem.DefaultSecondsPerYear * .35);
                    // Publish the new growth before comparing the same crowns with contours on and off.
                    terrain.WarmIndividualForest(forest, settings);
                    const int w = 1100, h = 800;
                    GL.Viewport(0, 0, w, h);
                    Require(terrain.Map.TryGetTileCenter(12 * 16 + 9, out var centre), "Missing crown map fixture.");
                    foreach (float tilt in new[] { -60f, -45f, -30f, 0f }) {
                        var rotation = Matrix4.CreateRotationZ(-.55f) * Matrix4.CreateRotationX(MathHelper.DegreesToRadians(tilt));
                        var focus = Vector3.TransformPosition(centre, rotation);
                        float left = focus.X - 14, bottom = focus.Y - 10;
                        var camera = rotation * Matrix4.CreateOrthographicOffCenter(left, left + 28, bottom, bottom + 20, -1000, 1000);
                        var context = new RenderContext(0, 0, 1, 0, 0, 0, false, false, 1, tilt, MathHelper.RadiansToDegrees(-.55f),
                            left, bottom, left + 28, bottom + 20, w / 28f);
                        byte[] trees = null, projectedTrees = null;
                        float[] treeDepth = null;
                        foreach (bool hidden in new[] { false, true }) {
                            settings.HideTrees = hidden;
                            byte[] Capture(bool projected) {
                                settings.ProjectCrownContours = projected;
                                RenderDevice.Clear(new(.17f, .21f, .25f, 1));
                                RenderDevice.SetCamera(camera);
                                renderer.Draw(context);
                                var pixels = new byte[w * h * 4];
                                RenderDevice.ReadPixels(0, 0, w, h, pixels);
                                RenderDevice.CheckErrors("crown projection");
                                return pixels;
                            }
                            // A new month rebuilds the herbs over several frames, starting with the first one drawn: compare settled pictures.
                            int frames = 0;
                            do Capture(false); while (terrain.HerbRebuildPending && ++frames < 1000);
                            Require(!terrain.HerbRebuildPending, "The seasonal herbs never finished building.");
                            var before = Capture(false);
                            var depth = new float[w * h];
                            GL.ReadPixels(0, 0, w, h, PixelFormat.DepthComponent, PixelType.Float, depth);
                            var mapped = Capture(true);
                            int edges = 0;
                            for (int i = 0; i < mapped.Length; i += 4)
                                if (mapped[i + 1] > 160 && mapped[i + 1] - mapped[i] > 25 &&
                                    mapped[i + 1] - before[i + 1] > 25) edges++;
                            Require(edges > 500, "Projected tree boundaries missing.");
                            if (!hidden) {
                                trees = before;
                                projectedTrees = mapped;
                                treeDepth = depth;
                            } else {
                                if (tilt == 0) {
                                    CheckCrownSilhouettes(trees, before, mapped, w, h);
                                    CheckStemOutlines(terrain, forest, mapped, camera, w, h, context.PixelsPerWorldUnit);
                                }
                                int covered = 0, painted = 0;
                                for (int i = 0; i < depth.Length; i++) {
                                    // The visible tree is distinctly in front of the ground here.
                                    if (depth[i] - treeDepth[i] < .0002f) continue;
                                    covered++;
                                    int p = i * 4;
                                    if (Math.Abs(trees[p] - projectedTrees[p]) + Math.Abs(trees[p + 1] - projectedTrees[p + 1]) +
                                        Math.Abs(trees[p + 2] - projectedTrees[p + 2]) > 6) painted++;
                                }
                                Require(covered > 1000, "No foreground trees in crown projection fixture.");
                                Require(tilt == 0 ? painted > 500 : painted == 0,
                                    $"Crown projection at {tilt} degrees painted {painted}/{covered} visible tree pixels.");
                            }
                            if (tilt is 0 or -45) {
                                string view = tilt == 0 ? "overhead" : "oblique";
                                FramebufferCapture.SavePng(Path.Combine(output, $"crown-{view}-{(hidden ? "ground" : "canopy")}.png"), w, h);
                            }
                            CheckRestored(before, Capture(false));
                        }
                    }
                }

                void CaptureWaterGrid()
                {
                    using var map = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42),
                        (u, v) => (u - 8) * (u - 8) + (v - 8) * (v - 8) < 20 ? 0 : 2);
                    var options = new GraphicsSettings { ShowGrid = true, Weather = false, Fog = false, Wildlife = false };
                    using var scene = new TerrainRenderer(map, new VehicleSystem(), new WorldEffectSystem(),
                        new ForestSystem(map.Map, new ForestStand[256]), options);
                    foreach (float _ in scene.PrepareMapGeometry()) { }
                    foreach (bool curved in new[] { false, true })
                    foreach (bool textured in new[] { false, true })
                    {
                        options.CurvedEstate = curved;
                        options.Textures = textured;
                        options.ShowGrid = false;
                        var openWater = LakeFrame(0);
                        options.ShowGrid = true;
                        var grid = LakeFrame(0);
                        Require(ChangedPixels(openWater, grid) > 100, "The lake grid is missing from open water.");
                        if (!curved) Require(map.CachedGridHasAllTileBoundaries(), "Shore grid is incomplete.");
                        string mode = (curved ? "curved-" : "") + (textured ? "textured" : "plain");
                        FramebufferCapture.SavePng(Path.Combine(output, $"grid-water-{mode}.png"), 1100, 800);
                        Require(ChangedPixels(grid, LakeFrame(1)) > 1000, "Open water stopped moving at a fixed simulation time.");
                        CheckRestored(grid, LakeFrame(0));
                    }

                    // Other geometry can leave arbitrary current values for attributes the primitive stream omits.
                    var cleanFrame = LakeFrame(0);
                    var previousProbe = RenderPipeline.PassProbe;
                    try
                    {
                        RenderPipeline.PassProbe = (pass, begin) => {
                            previousProbe?.Invoke(pass, begin);
                            if (begin && pass == "water-surface") GL.VertexAttrib3(3, 1e20f, 1e20f, 1e20f);
                        };
                        CheckRestored(cleanFrame, LakeFrame(0));
                    }
                    finally { RenderPipeline.PassProbe = previousProbe; GL.VertexAttrib3(3, 0f, 0f, 0f); }

                    // A paused edit must invalidate node samples even when time is unchanged.
                    foreach (var node in map.Map.Nodes) map.NodeWaterZ(node, 1.25f);
                    map.Map.EditElevationAtNode(8 * 17 + 8, 1, 1, 2);
                    using var fresh = new Terrain(map.Map);
                    foreach (float sampleTime in new[] { 1.25f, 2.5f, 1.25f })
                        foreach (var node in map.Map.Nodes)
                            Require(map.NodeWaterZ(node, sampleTime) == fresh.NodeWaterZ(node, sampleTime),
                                "Cached water height differs after a paused edit or time change.");

                    byte[] LakeFrame(float elapsed)
                    {
                        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                        RenderDevice.SetCamera(matrix);
                        scene.Draw(new RenderContext(elapsed, 0, 0, 0, 0, 1, false, false, 1, -45, -45, -1000, -1000, 1000, 1000, 8));
                        // The central 96 x 64 pixels lie wholly inside the lake.
                        byte[] water = new byte[96 * 64 * 4];
                        GL.ReadPixels(478, 360, 96, 64, PixelFormat.Rgba, PixelType.UnsignedByte, water);
                        Require(GL.GetError() == ErrorCode.NoError, "Water grid render error.");
                        return water;
                    }

                    static int ChangedPixels(byte[] a, byte[] b)
                    {
                        int changed = 0;
                        for (int i = 0; i < a.Length; i += 4)
                            if (Math.Abs(a[i + 1] - b[i + 1]) > 3) changed++;
                        return changed;
                    }
                }

                void CaptureLoading()
                {
                    var map = new Terrain(TerrainSettings.Default.WithNodeSize(17,42), (_,_)=>4);
                    try
                    {
                        map.Map.BuildRoadTilePath(53,133);
                        var cargo = new TimberCargoSystem();
                        var traffic = new VehicleSystem(cargo,route => VehicleRoadRoute.Create(map.Map, route));
                        var truck = traffic.Spawn(new[] {53,69,85,101,117,133});
                        using var scene = new TerrainRenderer(map,traffic,new WorldEffectSystem(),
                            new ForestSystem(map.Map,new ForestStand[256]),new GraphicsSettings {Fog=false,Weather=false});
                        truck.RoadRoute.GetPose(0,out var position,out _,out _,out _);
                        Matrix4 view = Matrix4.CreateTranslation(-position)*Matrix4.CreateRotationZ(-MathF.PI/4)*
                            Matrix4.CreateRotationX(-MathF.PI/4)*Matrix4.CreateOrthographicOffCenter(-13,13,-9,11,-1000,1000);
                        Capture("truck-waiting");
                        cargo.AddHarvested(25); traffic.Update(1.0/30); traffic.Update(1.5);
                        Require(truck.TransportState == VehicleTransportState.Loading, "Loading state not visible.");
                        Capture("truck-loading-half");
                        traffic.Update(1.51);
                        Capture("truck-loading-full");
                        Require(truck.VisualCargoFill > 0.99f, "Full load not visible.");
                        void Capture(string name)
                        {
                            GL.Clear(ClearBufferMask.ColorBufferBit|ClearBufferMask.DepthBufferBit);
                            RenderDevice.SetCamera(view);
                            scene.Draw(new RenderContext(0,0,0,0,0,1,false,false,1,-45,-45,-100,-100,100,100,40));
                            GL.Finish(); Require(GL.GetError()==ErrorCode.NoError,"Loading render error.");
                            FramebufferCapture.SavePng(Path.Combine(output,name+".png"),1100,800);
                        }
                    }
                    finally { map.Dispose(); }
                }

                void CaptureCurve()
                {
                    var map=new Terrain(TerrainSettings.Default.WithNodeSize(17,42),(_,_)=>4);
                    try{
                        map.Map.BuildRoadTilePath(53,133);map.Map.BuildRoadTilePath(133,138);
                        var cargo=new TimberCargoSystem();cargo.AddHarvested(25);
                        var traffic=new VehicleSystem(cargo,route => VehicleRoadRoute.Create(map.Map, route)) { UseCargoStops = false };
                        var truck=traffic.Spawn(new[]{53,69,85,101,117,133,134,135,136,137,138});
                        var graphics=new GraphicsSettings{Fog=false,Weather=false};
                        using var scene=new TerrainRenderer(map,traffic,new WorldEffectSystem(),new ForestSystem(map.Map,new ForestStand[256]),graphics);
                        int frame=0;
                        foreach(double point in new[]{4.3,5.0,5.7}){
                            while(truck.RoutePosition<point && frame++<2000)traffic.Update(1.0/60);
                            truck.RoadRoute.GetPose(truck.RoutePosition,out var p,out _,out _,out _);
                            GL.ClearColor(0.1725f,0.2078f,0.251f,1);
                            GL.Clear(ClearBufferMask.ColorBufferBit|ClearBufferMask.DepthBufferBit);
                            Matrix4 view=Matrix4.CreateTranslation(-p)*Matrix4.CreateRotationZ(-MathF.PI/4)*
                                Matrix4.CreateRotationX(-MathF.PI/4)*Matrix4.CreateOrthographicOffCenter(-13,13,-9,11,-1000,1000);
                            RenderDevice.SetCamera(view);
                            scene.Draw(new RenderContext(frame/60.0,1f/60,0,frame/60.0,0,1,false,false,1,-45,-45,-100,-100,100,100,40));
                            GL.Finish();Require(GL.GetError()==ErrorCode.NoError,"Steered truck graphics error.");
                            FramebufferCapture.SavePng(Path.Combine(output,"truck-curve-"+point.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+".png"),1100,800);
                        }
                    }finally{map.Dispose();}
                }

                void CaptureTruck(float fill,string name)
                {
                    var graphics=new GraphicsSettings{Weather=false,Shadows=false};
                    using var visual=new SurfaceVisualRenderer(graphics,new WeatherVisualState());
                    visual.BeginFrame(); visual.Kind=SurfaceKind.Vehicle;
                    var previous=RenderDevice.Visuals;
                    try{
                        RenderDevice.Visuals=visual;
                        GL.ClearColor(0.1725f,0.2078f,0.251f,1);
                        GL.Clear(ClearBufferMask.ColorBufferBit|ClearBufferMask.DepthBufferBit);
                        Matrix4 view=Matrix4.CreateRotationZ(-MathF.PI/4)*Matrix4.CreateRotationX(-MathF.PI/5)*
                            Matrix4.CreateOrthographicOffCenter(-2.7f,2.7f,-1.2f,2.7f,-100,100);
                        RenderDevice.SetCamera(view);
                        VehicleRenderer.DrawPreview(fill);
                        GL.Finish();Require(GL.GetError()==ErrorCode.NoError,"Imported truck graphics error.");
                        FramebufferCapture.SavePng(Path.Combine(output,name+".png"),1100,800);
                    }finally{RenderDevice.Visuals=previous;}
                }

                void CaptureLargeForest(ForestPattern pattern,string name)
                {
                    var landscape=new Terrain(TerrainSettings.Default.WithNodeSize(33,8127).WithForestPattern(pattern),
                        (_,_)=>4);
                    try
                    {
                    var landscapeForest=new ForestSystem(landscape.Map);
                    var graphics=new GraphicsSettings { Fog=true, FogDensity=0.8f };
                    using var landscapeRenderer=new TerrainRenderer(landscape,new VehicleSystem(),new WorldEffectSystem(),landscapeForest,graphics);
                    GL.ClearColor(0.1725f,0.2078f,0.251f,1);
                    GL.Clear(ClearBufferMask.ColorBufferBit|ClearBufferMask.DepthBufferBit);
                    Matrix4 wide=Matrix4.CreateRotationZ(-MathF.PI/4)*Matrix4.CreateRotationX(-MathF.PI/4)*
                        Matrix4.CreateOrthographicOffCenter(-130,130,-86,102,-1000,1000);
                    RenderDevice.SetCamera(wide);
                    landscapeRenderer.Draw(new RenderContext(30,1,0,30,900,0,false,false,1,-45,-45,-130,-86,130,102,4));
                    GL.Finish();Require(GL.GetError()==ErrorCode.NoError,"Large forest graphics error.");
                    FramebufferCapture.SavePng(Path.Combine(output,name+".png"),1100,800);
                    Console.WriteLine($"{name}: {landscapeForest.Count} stands.");
                    }
                    finally { landscape.Dispose(); }
                }

                void CheckRestored(byte[] expected, byte[] actual)
                {
                    for(int i = 0; i < expected.Length; i++)
                        Require(Math.Abs(expected[i] - actual[i]) <= (i%4==3?2:1),
                            $"Display toggle failed to restore its baseline image: channel {i % 4}, pixel {i / 4}, {expected[i]} -> {actual[i]}.");
                }

                byte[] Frame(string name = null,float pixelsPerWorldUnit=8)
                {
                    GL.ClearColor(0.1725f, 0.2078f, 0.251f, 1);
                    GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                    RenderDevice.SetCamera(matrix); RenderMetrics.BeginFrame();
                    renderer.Draw(new RenderContext(time, 0, 0, time, (ulong)(time * 30), 0, false, false, 1,
                          -45, -45, -65, -43, 65, 51, pixelsPerWorldUnit) { AnimationSeconds = time });
                    GL.Finish(); Require(GL.GetError() == ErrorCode.NoError, "Graphics/weather OpenGL error.");
                    if(name == null) return Array.Empty<byte>();
                    FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), 1100, 800);
                    byte[] pixels = new byte[1100 * 800 * 4];
                    GL.ReadPixels(0, 0, 1100, 800, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
                    return pixels;
                }
            }
            finally { terrain?.Dispose(); RenderDevice.Dispose(); }
        }

        private static void CheckStemOutlines(Terrain terrain, ForestSystem forest, byte[] image, Matrix4 camera,
            int width, int height, float pixelsPerUnit)
        {
            int visible = 0, outlined = 0;
            foreach (var tile in terrain.Map.Tiles) {
                if (!forest.TryGetPresentedPatch(tile.Id, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i];
                    Terrain.SurfacePoint(tile, tree.U, tree.V, out float x, out float y, out float z);
                    var clip = Vector3.TransformPosition(new(x, y, z), camera);
                    float cx = (clip.X + 1) * width / 2, cy = (clip.Y + 1) * height / 2;
                    float radius = Math.Max(2, tree.At(forest.ForestYear).Diameter * .5f * TreeScale.MetresToWorld * pixelsPerUnit);
                    if (cx < radius + 2 || cy < radius + 2 || cx >= width - radius - 2 || cy >= height - radius - 2) continue;
                    int centre = ((int)cy * width + (int)cx) * 4;
                    if (image[centre] < 180 || image[centre] - image[centre + 2] < 60) continue;
                    visible++;
                    int directions = 0;
                    for (int side = 0; side < 8; side++) {
                        var (dy, dx) = MathF.SinCos(side * MathF.Tau / 8);
                        for (float r = radius - .6f; r <= radius + .9f; r += .5f) {
                            int p = 4 * ((int)(cx + dx * r) + (int)(cy + dy * r) * width);
                            if (image[p] < 110 && image[p + 1] < 85 && image[p] - image[p + 1] > 5) {
                                directions++;
                                break;
                            }
                        }
                    }
                    if (directions >= 6) outlined++;
                }
            }
            Require(visible >= 10 && outlined >= visible * .8, $"Stem outlines at the projected diameter: {outlined}/{visible}.");
        }

        private static void CheckCrownSilhouettes(byte[] trees, byte[] ground, byte[] projected, int width, int height)
        {
            int Difference(int i) => Math.Abs(trees[i] - ground[i]) + Math.Abs(trees[i + 1] - ground[i + 1]) +
                Math.Abs(trees[i + 2] - ground[i + 2]);
            int edges = 0, matched = 0;
            for (int y = 3; y < height - 3; y++)
                for (int x = 3; x < width - 3; x++) {
                    int i = (x + y * width) * 4;
                    if (Difference(i) < 70 || (Difference(i - 4) > 3 && Difference(i + 4) > 3 &&
                        Difference(i - width * 4) > 3 && Difference(i + width * 4) > 3)) continue;
                    edges++;
                    bool ink = false;
                    for (int dy = -3; dy <= 3 && !ink; dy++)
                        for (int dx = -3; dx <= 3; dx++) {
                            int p = i + 4 * (dx + dy * width);
                            if (projected[p] > 115 && projected[p + 1] > 166 && projected[p + 2] > 103 &&
                                projected[p + 1] - projected[p] > 25) { ink = true; break; }
                        }
                    if (ink) matched++;
                }
            Require(edges > 1000 && matched > edges * .60, $"Overhead silhouettes missed the projected contours ({matched}/{edges}).");
            Console.WriteLine($"Crown contours: {matched}/{edges} overhead model boundary pixels aligned with ground ink.");
        }

        private static void CheckGroundDecorHover(string output)
        {
            // This spring meadow tile contains both a boulder and a patch of cowslips.
            using var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (u, _) => u < 7 ? 1 : 2);
            var options = new GraphicsSettings { Shadows = false, Weather = false, Wildlife = false, Fog = false };
            using var renderer = new TerrainRenderer(terrain, new VehicleSystem(), new WorldEffectSystem(),
                new ForestSystem(terrain.Map, new ForestStand[256]), options);
            foreach (float _ in renderer.PrepareMapGeometry()) { }
            const int tile = 151, width = 1100, height = 800;
            Require(terrain.Map.TryGetTileCenter(tile, out var center) &&
                terrain.Map.TryRaycast(center + Vector3.UnitZ * 20, center - Vector3.UnitZ * 20, out _) &&
                terrain.Map.HoveredTile?.Id == tile, "The meadow tile was not picked.");
            var orientation = Matrix4.CreateRotationZ(-MathF.PI / 4) * Matrix4.CreateRotationX(-MathF.PI / 3);
            var focus = Vector3.TransformPosition(center, orientation);
            float x = focus.X - 8.25f, y = focus.Y - 6;
            var camera = orientation * Matrix4.CreateOrthographicOffCenter(x, x + 16.5f, y, y + 12, -1000, 1000);
            byte[] Frame(bool decor, bool hover)
            {
                options.GroundDecor = decor;
                RenderDevice.Clear(Vector4.Zero);
                RenderDevice.SetCamera(camera);
                renderer.Draw(new RenderContext(0, 0, 1, 0, 0, 0, false, hover, 1, -60, -45,
                    x, y, x + 16.5f, y + 12, width / 16.5f));
                var rgba = new byte[width * height * 4];
                RenderDevice.ReadPixels(0, 0, width, height, rgba);
                return rgba;
            }
            var bare = Frame(false, false);
            var selected = Frame(false, true);
            var meadow = Frame(true, false);
            var hovered = Frame(true, true);
            int groundPixels = 0, decorPixels = 0;
            for (int i = 0; i < bare.Length; i += 4)
            {
                if (Difference(bare, selected, i) < 20) continue;
                if (Difference(bare, meadow, i) < 20) { groundPixels++; continue; }
                decorPixels++;
                Require(Difference(meadow, hovered, i) <= 3, "The tile highlight painted over meadow scenery.");
            }
            Require(groundPixels > 1000 && decorPixels > 300, "The hover fixture must cover both ground and scenery.");
            FramebufferCapture.SavePng(Path.Combine(output, "ground-decor-hover.png"), width, height);

            static int Difference(byte[] a, byte[] b, int i) =>
                Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
        }

        private static void Require(bool condition, string message)
        { if(!condition) throw new InvalidOperationException(message); }
    }
}
