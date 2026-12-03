using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using OpenTK.Graphics.OpenGL;
using Matrix4 = OpenTK.Mathematics.Matrix4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon;

internal static class TerrainStudyPreview
{
    internal static void Run()
    {
        MeasureGeometry();
        const int width = 1120, height = 760;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, ClientSize = new(width, height), API = ContextAPI.OpenGL,
            Profile = ContextProfile.Core, APIVersion = new(3, 3) });
        window.Context.MakeCurrent();
        RenderDevice.Initialize();
        try
        {
            using var ui = new ImGuiController();
            HudTheme.Apply();
            var view = new TerrainStudyView();
            RenderDevice.SetViewport(width, height);
            string output = Path.GetFullPath("artifacts/terrain-study");
            Directory.CreateDirectory(output);
            Frame();
            FramebufferCapture.SavePng(Path.Combine(output, "osszehasonlitas.png"), width, height);
            // Pick a slope in the refined panel. Both views must now highlight the same logical tile.
            byte[] before = ReadPanels();
            Click(835, 355);
            byte[] picked = ReadPanels();
            CheckBothChanged(before, picked);
            Click(260, 62);
            byte[] raised = ReadPanels();
            CheckBothChanged(picked, raised);
            FramebufferCapture.SavePng(Path.Combine(output, "elso-emeles.png"), width, height);
            Click(260, 62);
            byte[] cascade = ReadPanels();
            CheckBothChanged(raised, cascade);
            FramebufferCapture.SavePng(Path.Combine(output, "masodik-emeles.png"), width, height);
            Click(396, 96);
            Click(96, 330);
            Click(478, 326);
            if (!view.HasRailProfile) throw new InvalidOperationException("The two selected tiles did not produce a rail profile.");
            FramebufferCapture.SavePng(Path.Combine(output, "vasuti-hosszelveny.png"),width,height);
            Click(396, 96);
            Click(302, 97);
            CheckBothChanged(cascade, ReadPanels());
            FramebufferCapture.SavePng(Path.Combine(output, "haromszoghalo.png"), width, height);
            Click(115, 62);
            byte[] loweringPreview = ReadPanels();
            Click(260, 62);
            CheckBothChanged(loweringPreview, ReadPanels());
            FramebufferCapture.SavePng(Path.Combine(output, "sullyesztes.png"), width, height);
            CaptureLandscape(ui, output, width, height);
            CaptureBanks(ui, output, width, height);
            Console.WriteLine(output);

            void Click(int x, int y)
            {
                ui.MouseMove(x, y);
                Frame();
                ui.MouseButton(0, true);
                Frame();
                ui.MouseButton(0, false);
                Frame();
            }

            void Frame()
            {
                RenderDevice.Clear(new(.08f, .10f, .09f, 1));
                ui.Update(width, height, width, height, Vector2.One, 1f / 60);
                ImGui.SetNextWindowPos(Vector2.Zero);
                ImGui.SetNextWindowSize(new(width, height));
                ImGui.Begin("Terepmodell-próba", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings);
                view.Draw();
                ImGui.End();
                ui.Render();
            }
            byte[] ReadPanels()
            {
                var pixels = new byte[width * (height - 110) * 4];
                RenderDevice.ReadPixels(0, 0, width, height - 110, pixels);
                return pixels;
            }
            static void CheckBothChanged(byte[] a, byte[] b)
            {
                int left = 0, right = 0;
                for (int i = 0; i < a.Length; i += 4)
                    if (a[i] != b[i]) { if (i / 4 % width < width / 2) left++; else right++; }
                if (left < 10 || right < 10) throw new InvalidOperationException($"Terrain study input changed {left}/{right} pixels.");
            }
        }
        finally { RenderDevice.Dispose(); }
    }

    private static void CaptureLandscape(ImGuiController ui, string output, int width, int height)
    {
        var settings = TerrainSettings.Default.WithNodeSize(9, 42);
        using var terrain = new Terrain(settings, (_,_) => 3);
        var map = terrain.Map;
        var summit = map.GetNode(4,4);
        for (int i = 0; i < 2; i++)
            if (map.EditElevationAtNode(summit.Id, 1, 0, 1).Length == 0) throw new InvalidOperationException("Summit edit failed.");
        var graphics = new GraphicsSettings { Shadows = false, Diorama = false, Weather = false, TimeOfDay = false,
            SunAzimuth = 145, SunElevation = 28, ShowGrid = false };
        var stands = new ForestStand[map.Tiles.Count];
        stands[map.GetTile(5,5).Id] = new(ForestSpecies.Spruce, 26, .55f, 1);
        stands[map.GetTile(2,5).Id] = new(ForestSpecies.Birch, 18, .4f, 1);
        var forest = new ForestSystem(map, stands);
        var logistics = new ForestryLogistics(map, forest);
        terrain.SynchronousForestBuilds = true;
        using var scene = new TerrainRenderer(terrain, new VehicleSystem(), new WorldEffectSystem(), forest, graphics, logistics: logistics);
        foreach (float _ in scene.PrepareMapGeometry()) { }
        RenderDevice.InitializeFrameState();
        RenderPair("dombprofil-3d", 0, -82, 12, 2);
        // A real embankment with a fixed running grade, beside the same edited hill.
        for (int u = 0; u <= 8; u++)
        for (int v = 1; v <= 2; v++)
            map.EditElevationAtNode(map.GetNode(u,v).Id, 1, 0, 1);
        var built = map.BuildRoadTilePath(map.GetTile(0,1),map.GetTile(7,1));
        if (built.Length != 8 || map.GetTileSurfaceMaterial(map.GetTile(1,0)) == TileSurfaceMaterial.Grass)
            throw new InvalidOperationException("The road fixture needs a continuous carriageway and an embankment.");
        graphics.ShowGrid = true;
        RenderPair("domb-es-rezsu-3d", -18, -62, 18, 1.5f);
        if (!logistics.PlaceMill(map.GetTile(6,3).Id)) throw new InvalidOperationException(logistics.Status);
        RenderPair("birtok-ket-generacio", -18, -52, 23, 2, estate: true);

        void RenderPair(string file, float yaw, float tilt, float halfWidth, float verticalCenter, bool estate = false)
        {
            const int panelHeight = 340;
            int panel = width / 2;
            float halfHeight = halfWidth * panelHeight / panel;
            var camera = Matrix4.CreateTranslation(-summit.xPos,-summit.yPos,-6) *
                Matrix4.CreateRotationZ(yaw*MathF.PI/180) * Matrix4.CreateRotationX(tilt*MathF.PI/180) *
                Matrix4.CreateOrthographicOffCenter(-halfWidth,halfWidth,verticalCenter-halfHeight,verticalCenter+halfHeight,-500,500);
            RenderDevice.SetCamera(camera);
            RenderDevice.SetViewport(width,height);
            RenderDevice.Clear(new(.26f,.31f,.29f,1));
            float classicHit = 0;
            for (int side = 0; side < 2; side++)
            {
                GL.Viewport(side*panel,0,panel,panelHeight);
                graphics.TerrainReliefView = estate ? 0 : side+1;
                graphics.CurvedEstate = estate && side == 1;
                scene.Draw(new RenderContext(0,0,1,0,0,0,false,false,1,tilt,yaw,-100,-100,100,100,panel/(2*halfWidth)));
                if (estate && side == 1) {
                    var mill = logistics.Mills[0];
                    foreach (int id in mill.Footprint) {
                        var cell = map.Tiles[id];
                        if (!terrain.TryGetVisualGround((cell.W.xPos+cell.E.xPos)*.5f,(cell.W.yPos+cell.E.yPos)*.5f,out float z) ||
                            Math.Abs(z-mill.Position.Z) > 1e-4f) throw new InvalidOperationException("The mill lost contact with its pad.");
                    }
                    var xy = new OpenTK.Mathematics.Vector2(summit.xPos + .22f*map.TileWidth, summit.yPos + .08f*map.TileHeight);
                    if (!terrain.PickRelief(new(xy.X,xy.Y,100),new(xy.X,xy.Y,-100),out var picked) || !terrain.TryGetVisualGround(xy.X,xy.Y,out float ground) ||
                        Math.Abs(picked.Z-ground) > .001f) throw new InvalidOperationException("Picking and ground contact disagree in the estate.");
                }
                if (file == "dombprofil-3d")
                {
                    float x = summit.xPos + settings.TileWidth * .25f, y = summit.yPos + settings.TileHeight * .05f;
                    if (!terrain.PickRelief(new(x,y,100), new(x,y,-100), out var hit) || map.HoveredTile != map.GetTile(4,4))
                        throw new InvalidOperationException("The terrain picker missed the edited hill.");
                    if (side == 0) classicHit = hit.Z;
                    else if (hit.Z < classicHit + .08f) throw new InvalidOperationException("Terrain picking missed the curved surface.");
                }
            }
            if (file == "dombprofil-3d") CheckSkyline(width, panelHeight);
            RenderDevice.SetViewport(width,height);
            ui.Update(width,height,width,height,Vector2.One,1f/60);
            var draw = ImGui.GetForegroundDrawList();
            for (int i = 0; i < 2; i++)
            {
                var p = new Vector2(i*panel + 12, height-panelHeight + 10);
                string label = i == 0 ? "Klasszikus" : "Íves";
                draw.AddRectFilled(p,p+ImGui.CalcTextSize(label)+new Vector2(18,9),0xef273028,4);
                draw.AddText(p+new Vector2(9,4),0xffe6ece2,label);
            }
            ui.Render();
            FramebufferCapture.SavePng(Path.Combine(output,file+".png"),width,panelHeight);
            if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException("Relief comparison produced an OpenGL error.");
        }
    }

    // Both halves use the estate render pipeline and exactly the same camera and wave time.
    private static void CaptureBanks(ImGuiController ui, string output, int width, int height)
    {
        var settings = TerrainSettings.Default.WithNodeSize(11,42);
        Pair("to-part", (u,v) => Math.Min(3, 1 + Math.Max(0, Math.Max(Math.Abs(u-5)-1,Math.Abs(v-5)))),
            "Klasszikus part","Íves part");
        Pair("patak-part", (u,v) => Math.Min(5,2+Math.Min(Math.Abs(v-4)+Math.Max(0,u-4),
            Math.Min(Math.Abs(v-5)+Math.Max(0,Math.Max(4-u,u-6)),Math.Abs(v-6)+Math.Max(0,6-u)))),
            "Klasszikus meder","Íves meder", river: true);
        Pair("ut-melletti-domb", (u,v) => v is 3 or 4 ? 4 :
            3+Math.Max(0,2-Math.Max(Math.Abs(u-5),Math.Abs(v-6))),
            "Íves terep · útépítés előtt","Íves terep · útépítés után", road: true);
        Pair("ferde-dombhat", (u,v) => 3+Math.Max(0,2-Math.Abs(u-v)),
            "Dombhát csemperáccsal","Dombhát", ridge:true);
        Pair("egyenes-rezsu", (_,v) => v >= 5 ? 4 : 3,
            "Rézsű csemperáccsal","Rézsű", ridge:true);

        int[] profile = {1,2,3,4,3,2,2,2,3,4,5};
        Pair("to-kifolyo",(u,v) => Math.Min(5,profile[u]+Math.Abs(v-5)),
            "Eredeti kifolyó","Mélyített kifolyó",outlet:true);

        int[] basins = {6,5,4,3,4,5,4,3,2,3,4};
        Pair("ket-to-csatorna",(u,v) => Math.Min(6,basins[u]+Math.Abs(v-5)),
            "Nyitás előtt","Sekély csatorna",connected:true);

        void Pair(string file,Func<int,int,int> shape,string left,string right,bool road=false,bool river=false,bool outlet=false,bool ridge=false,bool connected=false) {
            using var terrain = new Terrain(settings,shape);
            var map = terrain.Map;
            if (river) {
                foreach (var n in map.Nodes) if (n.W == 2) map.Hydrology.RiverNodeIds.Add(n.Id);
                map.Hydrology.Rebuild();
            }
            else if (outlet) {
                map.Hydrology.RiverNodeIds.Add(map.GetNode(7,5).Id);
                map.Hydrology.Rebuild();
            }
            else if (connected) {
                var saved = map.Capture();
                map.Restore(saved with { WaterModelVersion=2,
                    WaterDepth=map.Nodes.Select(n => Math.Max(0,(n.U<5 ? 8.5f : 5f)-n.zPos)).ToArray() });
            }
            else if (!road && !ridge && !map.HasDynamicWater(map.GetTile(5,5))) throw new InvalidOperationException("The pond fixture is dry.");
            var graphics = new GraphicsSettings { Shadows=false, Weather=false, Diorama=false, TimeOfDay=false,
                Wildlife=false, GroundDecor=false, SunAzimuth=145, SunElevation=30, ShowGrid=true };
            using var scene = new TerrainRenderer(terrain,new VehicleSystem(),new WorldEffectSystem(),
                new ForestSystem(map,new ForestStand[map.Tiles.Count]),graphics);
            foreach (float _ in scene.PrepareMapGeometry()) { }
            string[] labels = connected ? new[] {left,right,"Mély csatorna"} : new[] {left,right};
            int panel=width/labels.Length, h=connected ? 228 : 340;
            float span=connected ? 22 : road ? 20 : 16, vertical=span*h/panel;
            var center=map.GetNode(5,5);
            float tilt=connected ? -32 : road ? -54 : -45, yaw=connected ? -5 : ridge ? -17 : road ? -24 : -38;
            var camera=Matrix4.CreateTranslation(-center.xPos,-center.yPos,connected ? -7 : ridge ? -8 : road ? -6 : -4) *
                Matrix4.CreateRotationZ(yaw*MathF.PI/180)*Matrix4.CreateRotationX(tilt*MathF.PI/180)*
                Matrix4.CreateOrthographicOffCenter(-span,span,-vertical,vertical,-500,500);
            RenderDevice.SetCamera(camera);
            RenderDevice.SetViewport(width,height);
            RenderDevice.Clear(new(.26f,.31f,.29f,1));
            for(int side=0;side<labels.Length;side++) {
                GL.Viewport(side*panel,0,panel,h);
                graphics.CurvedEstate = connected || road || outlet || ridge || side==1;
                graphics.ShowGrid = !ridge || side == 0;
                if (connected) {
                    if (side == 1) map.EditElevationAtNode(map.GetNode(5,5).Id,-1,0,1);
                    if (side == 2) map.ApplyHeightTargets(Enumerable.Range(4,4).ToDictionary(u => map.GetNode(u,5).Id,_ => 3));
                    float upper = map.Hydrology.RestWaterLevel(map.GetNode(3,5));
                    float lower = map.Hydrology.RestWaterLevel(map.GetNode(8,5));
                    if ((side==0 && (upper!=8.5f || lower!=5)) || (side==1 && (upper!=7.5f || lower<=5 || lower>upper)) ||
                        (side==2 && (upper!=lower || lower<=6)))
                        throw new InvalidOperationException($"Unexpected pool levels {upper}, {lower}.");
                    labels[side]+=FormattableString.Invariant($" · {upper:0.##} m / {lower:0.##} m").Replace('.',',');
                }
                if (outlet) {
                    if (side == 1) map.EditElevationAtNode(map.GetNode(3,5).Id,-1,0,1);
                    var bottom = map.GetNode(6,5);
                    float sill = side == 0 ? 8 : 6;
                    if (map.Hydrology.RestWaterLevel(bottom) != sill-TerrainSettings.ShoreFreeboard)
                        throw new InvalidOperationException("Water did not settle below the edited outlet.");
                    for (int step=0; step<128; step++)
                        if (terrain.NodeWaterZ(bottom,step*.25f) >= sill)
                            throw new InvalidOperationException("A wave overtopped the bank.");
                }
                if (road && side==1 && map.BuildRoadTilePath(map.GetTile(1,3),map.GetTile(8,3)).Length!=8)
                    throw new InvalidOperationException("The road fixture needs a continuous carriageway.");
                scene.Draw(new RenderContext(1.3,0,1,0,0,0,false,false,1,tilt,yaw,-100,-100,100,100,panel/(2*span)));
            }
            RenderDevice.SetViewport(width,height);
            ui.Update(width,height,width,height,Vector2.One,1f/60);
            var draw=ImGui.GetForegroundDrawList();
            for (int i=0;i<labels.Length;i++) {
                var p=new Vector2(i*panel+12,height-h+10);
                string label=labels[i];
                draw.AddRectFilled(p,p+ImGui.CalcTextSize(label)+new Vector2(18,9),0xef273028,4);
                draw.AddText(p+new Vector2(9,4),0xffe6ece2,label);
            }
            ui.Render();
            FramebufferCapture.SavePng(Path.Combine(output,file+".png"),width,h);
            if(GL.GetError()!=ErrorCode.NoError) throw new InvalidOperationException("Invalid shoreline render.");
        }
    }

    // Sample the rendered silhouette before drawing labels. A rounded crest keeps its height
    // while dropping more slowly than the classic pyramid at the same horizontal distance.
    private static void CheckSkyline(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        RenderDevice.ReadPixels(0, 0, width, height, pixels);
        int classic = width / 4, curved = 3 * width / 4, offset = width / 50;
        int classicDrop = Top(classic) - Top(classic + offset);
        int curvedDrop = Top(curved) - Top(curved + offset);
        if (Math.Abs(Top(classic) - Top(curved)) > 2 || classicDrop < 5 || curvedDrop > .7f * classicDrop)
            throw new InvalidOperationException($"Unexpected crest in framebuffer: drops {classicDrop}, {curvedDrop} px.");

        int Top(int x)
        {
            int sky = ((height - 1) * width + x) * 4;
            for (int y = height - 2; y >= 0; y--)
            {
                int p = (y * width + x) * 4;
                if (Math.Abs(pixels[p] - pixels[sky]) + Math.Abs(pixels[p+1] - pixels[sky+1]) +
                    Math.Abs(pixels[p+2] - pixels[sky+2]) > 24) return y;
            }
            throw new InvalidOperationException("No terrain in silhouette sample.");
        }
    }

    private static void MeasureGeometry()
    {
        var flat = new TerrainMap(TerrainSettings.Default.WithNodeSize(6, 42), (_, _) => 2);
        var center = flat.GetNode(3, 3);
        Compare("flat", flat);
        flat.EditElevationAtNode(center.Id, 1, 0, 1);
        Compare("one lift", flat);
        flat.EditElevationAtNode(center.Id, 1, 0, 1);
        Compare("two lifts", flat);
        Compare("generated, seed 42", new TerrainMap(TerrainSettings.Default.WithNodeSize(65, 42)));

        static void Compare(string name, TerrainMap map)
        {
            int size = map.Settings.TileRows;
            var classic = Timed(0);
            var adaptive = Timed(1);
            Console.WriteLine($"{name} ({size}x{size}): classic {classic.Faces} faces / {classic.Ms:F2} ms, " +
                $"adaptive {adaptive.Faces} / {adaptive.Ms:F2} ms, uniform {size * size * 32} faces.");

            (int Faces, double Ms) Timed(float rounding)
            {
                var elapsed = new double[7];
                int count = 0;
                for (int i = -2; i < elapsed.Length; i++)
                {
                    long t = Stopwatch.GetTimestamp();
                    var mesh = new TerrainStudyMesh(map, 0, 0, size, rounding, map.TileSizeM * .022f);
                    if (i >= 0) elapsed[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                    count = mesh.TriangleCount;
                }
                Array.Sort(elapsed);
                return (count, elapsed[elapsed.Length / 2]);
            }
        }
    }
}
