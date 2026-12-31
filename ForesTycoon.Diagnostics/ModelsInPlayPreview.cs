using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    /// <summary>
    /// Library models on a real estate, drawn by the game's own scene renderer with its light, shadows, trees and post-processing: does a new
    /// model fit in? The scene is a text file; tiles are column,row, model places are metres from the middle of tile 0,0:
    ///   estate tiles   or   track trucks          (an empty plain, or the traffic test estate at work)
    ///   road column row column row paving
    ///   forest column row column row species
    ///   bind role model.glb [scale] [turn]        (as a project would bind it)
    ///   mill kind column row [stock] [front]      (m3 of wood and as much coal and labour, so that it works; the side it is turned to, 1 to 4; 0 the road's)
    ///   office column row
    ///   stack column row m3                       (a landing with timber and a loader)
    ///   siding column row                         (the landing at that roadside tile gets a siding; it moves one tile back)
    ///   haul depot-column depot-row stack-column stack-row mill-column mill-row truck|semi   (a new lorry on that order for good)
    ///   depot column row
    ///   fixture column row kind front             (HighSeatOpen, HighSeatClosed, HighSeatMobile, DeerFeeder, SaltLick)
    ///   plant column row column row species [tended]
    ///   trail column row column row               (a skid trail)
    ///   skid depot-column depot-row stack-column stack-row to-column to-row   (a skidder on that order)
    ///   skidder name state metres-wide [yaw] [tilt] [-] [seconds]   (runs until the skidder is Loading, Unloading or Driving, then so much longer)
    ///   order column row cargo                    (a contract lorry for the plant there: Coal, Kaolin, Chemicals, Export…; its partners are stocked for it)
    ///   loader                                    (a loader on every landing; every second truck comes without a crane)
    ///   model.glb x y turn clip seconds [scale=k] [cargo=shown] [hide=node,node]   ("-" is the rest pose)
    ///             [play=metres-a-second]   (the clip runs and the model goes ahead)   [rope=x,y,z]   (a winch rope from there to its right hand, metres)
    ///   shot name x y z metres-wide [yaw] [tilt]  (metres; the game looks from -45, -60)
    ///   plan kind column row [front]              (the player's plan of a plant, or a "siding", there, before the click; "plan fixture column row kind" for the game; "plan" alone ends it)
    ///   run seconds                               (between shots, on the track)
    ///   watch name state metres-wide [yaw] [tilt] [ticks] (runs until a truck is Loading, Unloading… and so many ticks more, 90; then looks at it)
    ///   time frames metres-wide                  (milliseconds a frame there)
    ///   film name seconds metres-wide [yaw] [tilt] [ticks]  (15 pictures a second, 2 ticks apart, from where the last watch or shot looked)
    /// </summary>
    internal static class ModelsInPlayPreview
    {
        private const int Width = 1920, Height = 1080;
        private const float Metre = WorldScale.MetresToWorld;
        private sealed record Guest(AnimatedModelRenderer Renderer, AnimatedGlbModel.Pose Pose, Matrix4 Place) { internal Action<double> Move; internal Action Rope; internal Matrix4 Now = Place; }

        internal static void Run(string sceneFile, string output)
        {
            Directory.CreateDirectory(output);
            static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
            var lines = File.ReadLines(sceneFile).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length > 0 && w[0][0] != '#').ToArray();
            using var window = new NativeWindow(RenderBackendSelection.Window.CreateSettings("Modellek", new(Width, Height), false, 0));
            window.Context.MakeCurrent(); RenderDevice.Initialize();
            var guests = new List<Guest>(); var models = new Dictionary<string, (AnimatedGlbModel Model, AnimatedModelRenderer Renderer)>();
            try
            {
                int traffic = lines.FirstOrDefault(w => w[0] == "track") is { } track ? int.Parse(track[1]) : 0;
                int side = traffic > 0 ? 16 : int.Parse(lines.First(w => w[0] == "estate")[1]);
                int Tile(string column, string row) => int.Parse(column) * side + int.Parse(row);
                using var world = traffic > 0 ? RoadTrafficTrack.Create() : new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(side + 1, 42), (_, _) => 4), lines.FirstOrDefault(w => w[0] == "year") is { } year ? Number(year[1]) : ForesTycoon.Ecology.EcologyTime.DefaultGameSecondsPerYear);
                if (traffic == 0) world.Forest.Clear();
                var project = world.RuleProjectDocument;
                foreach (var w in lines.Where(w => w[0] == "bind"))
                    project.Presentation.SceneModels[w[1]] = new() { File = "Assets/Models/" + w[2], Scale = w.Length > 3 ? Number(w[3]) : 1, Turn = w.Length > 4 ? Number(w[4]) : 0 };
                world.QueueRuleProject(project); world.ExecutePendingCommands();
                var tuned = lines.Where(w => w[0] == "tune").ToDictionary(w => w[1], w => (double)Number(w[2]));
                if (tuned.Count > 0) { world.QueueTuning(tuned); world.ExecutePendingCommands(); }
                if (traffic > 0) {
                    using (var truck = VehicleRenderer.LoadModel(TruckParts.From(world.Presentation))) world.VehicleState.TruckModel = truck.Geometry;
                    foreach (var stack in world.Logistics.Stacks) stack.Add(1000, 100000);
                    RoadTrafficTrack.Expand(world); RoadTrafficTrack.AddTraffic(world, traffic);
                    if (lines.Any(w => w[0] == "loader")) {
                        foreach (var stack in world.Logistics.Stacks) stack.Loader = true;
                        foreach (var t in world.Logistics.Trucks) t.Craneless = t.Id % 2 == 1;
                    }
                }
                foreach (var w in lines.Where(w => w[0] == "road")) world.Map.BuildRoadTilePath(Tile(w[1], w[2]), Tile(w[3], w[4]), Enum.Parse<RoadPaving>(w[5]));
                foreach (var w in lines.Where(w => w[0] == "mill"))
                {
                    var placed = new WorkResult<bool>(); SimulationWork.Complete(world.Logistics.PlaceMillWork(Tile(w[2], w[3]), placed, Enum.Parse<ForestIndustry>(w[1]), front: w.Length > 5 ? int.Parse(w[5]) : 0));
                    if (!placed.Value) throw new InvalidDataException($"{string.Join(' ', w)}: {world.Logistics.Status}");
                    if (w.Length > 4) { var mill = world.Logistics.Mills[^1]; mill.Coal = mill.Labour = (int)Number(w[4]); if (mill.TakesWood) { mill.Received += Number(w[4]); mill.Stock += Number(w[4]); } }
                }
                foreach (var w in lines.Where(w => w[0] == "stack"))
                {
                    int site = Tile(w[1], w[2]); var stack = new TimberStack { Id = site, Tile = site }; world.Logistics.Stacks.Add(stack);
                    stack.Add(Number(w[3]), Number(w[3]) * 100); stack.Loader = true;
                }
                foreach (var w in lines.Where(w => w[0] == "siding"))
                {
                    int site = Tile(w[1], w[2]);
                    SimulationWork.Complete(world.Logistics.BuildSidingWork(site, world.Logistics.FindSiding(site) ?? throw new InvalidDataException(SimulationWorld.NoSiding)));
                }
                foreach (var w in lines.Where(w => w[0] == "haul"))
                {
                    var l = world.Logistics; int yard = Tile(w[1], w[2]);
                    l.MillAt(Tile(w[5], w[6])).Works ??= new(); // A power station burns wood only when it is the player's own.
                    if (l.DepotAt(yard) == null) { var depot = new WorkResult<bool>(); SimulationWork.Complete(l.PlaceDepotWork(yard, depot)); }
                    if (l.DepotAt(yard) is not { } home) throw new InvalidDataException(l.Status);
                    l.AddFleetVehicle(home, w[7] == "semi" ? FleetVehicleType.Semi : FleetVehicleType.Truck);
                    if (!l.AssignTruck(l.Trucks[^1], l.StackAt(Tile(w[3], w[4])), l.MillAt(Tile(w[5], w[6])).TileId)) throw new InvalidDataException($"{string.Join(' ', w)}: {l.Status}");
                    l.Trucks[^1].RepeatHaul = true;
                }
                foreach (var w in lines.Where(w => w[0] == "fixture")) world.Logistics.PlaceGameFixture(Tile(w[1], w[2]), new(Enum.Parse<GameFixture>(w[3]), int.Parse(w[4])));
                foreach (var w in lines.Where(w => w[0] == "trail")) world.Map.MarkSkidTrailPath(Tile(w[1], w[2]), Tile(w[3], w[4]));
                foreach (var w in lines.Where(w => w[0] == "skid"))
                {
                    var l = world.Logistics; int yard = Tile(w[1], w[2]);
                    if (l.DepotAt(yard) == null) { var depot = new WorkResult<bool>(); SimulationWork.Complete(l.PlaceDepotWork(yard, depot)); }
                    l.AddFleetVehicle(l.DepotAt(yard) ?? throw new InvalidDataException(l.Status), FleetVehicleType.Skidder);
                    if (!l.AssignForwarder(l.Machines[^1], l.StackAt(Tile(w[3], w[4])), Tile(w[5], w[6]))) throw new InvalidDataException($"{string.Join(' ', w)}: {l.Status}");
                }
                foreach (var w in lines.Where(w => w[0] == "depot"))
                {
                    var placed = new WorkResult<bool>(); SimulationWork.Complete(world.Logistics.PlaceDepotWork(Tile(w[1], w[2]), placed));
                    if (!placed.Value) throw new InvalidDataException($"{string.Join(' ', w)}: {world.Logistics.Status}");
                }
                foreach (var w in lines.Where(w => w[0] == "office"))
                {
                    var placed = new WorkResult<bool>(); SimulationWork.Complete(world.Logistics.PlaceOfficeWork(Tile(w[1], w[2]), placed));
                    if (!placed.Value) throw new InvalidDataException($"{string.Join(' ', w)}: {world.Logistics.Status}");
                }
                foreach (var w in lines.Where(w => w[0] == "forest"))
                {
                    var stand = new Dictionary<int, ForestSpecies>();
                    for (int u = int.Parse(w[1]); u <= int.Parse(w[3]); u++) for (int v = int.Parse(w[2]); v <= int.Parse(w[4]); v++) stand[u * side + v] = Enum.Parse<ForestSpecies>(w[5]);
                    world.Forest.PaintInitialForest(stand);
                }
                foreach (var w in lines.Where(w => w[0] == "plant").OrderBy(w => w.Length < 7))
                {
                    int from = Tile(w[1], w[2]), to = Tile(w[3], w[4]);
                    void Until(int month) { while (new ForestWorkCalendar(world.Forest.ForestYear).Month != month) world.Forest.Update(ForestSystem.DefaultSecondsPerYear / 48); }
                    Until(4);
                    world.QueuePlantForestArea(from, to, Enum.Parse<ForestSpecies>(w[5])); world.ExecutePendingCommands();
                    Console.WriteLine($"{string.Join(' ', w)}: {world.LastForestryAction}, {world.LastForestryArea}, {world.Forest.PlantationTileCount} tiles");
                    if (w.Length < 7) continue;
                    Until(6);
                    world.QueueTendPlantation(from, to); world.ExecutePendingCommands();
                    Console.WriteLine($"{string.Join(' ', w)}: {world.LastForestryAction}");
                }
                foreach (var w in lines.Where(w => w[0] == "fell")) { world.QueueHarvestForestArea(Tile(w[1], w[2]), Tile(w[3], w[4])); world.ExecutePendingCommands(); Console.WriteLine($"{string.Join(' ', w)}: {world.Logistics.Status}"); }
                foreach (var w in lines.Where(w => w[0] == "send"))
                {
                    var l = world.Logistics; int yard = Tile(w[1], w[2]);
                    if (l.DepotAt(yard) == null) { var depot = new WorkResult<bool>(); SimulationWork.Complete(l.PlaceDepotWork(yard, depot)); }
                    l.AddFleetVehicle(l.DepotAt(yard) ?? throw new InvalidDataException(l.Status), FleetVehicleType.Skidder);
                    world.QueueSendVehicle(l.Machines[^1].Id, Tile(w[3], w[4]), -1, false); world.ExecutePendingCommands();
                    if (!l.Machines[^1].Working) throw new InvalidDataException($"{string.Join(' ', w)}: {l.Status}");
                    Console.WriteLine($"{string.Join(' ', w)}: {l.Status}");
                }
                world.Map.TryGetTileCenter(0, out Vector3 origin);
                foreach (var w in lines.Where(w => w[0].EndsWith(".glb", StringComparison.Ordinal)))
                {
                    if (!models.TryGetValue(w[0], out var shared)) {
                        string file = ContentFiles.Find("Assets/Models/" + w[0]); if (!File.Exists(file)) file = ContentFiles.Find("Assets/Licensed/" + w[0]);
                        var model = AnimatedGlbModel.Load(file); models[w[0]] = shared = (model, new AnimatedModelRenderer(model) { Crafted = true });
                    }
                    var options = w[6..].Select(o => o.Split('=', 2)).ToDictionary(o => o[0], o => o[1]);
                    var pose = shared.Model.CreatePose(); pose.Evaluate(w[4] == "-" ? null : w[4], Number(w[5])); var nodes = shared.Model.Nodes;
                    void Hide(int n) => pose.World[n] = Matrix4.CreateScale(0);
                    if (options.TryGetValue("cargo", out string shown)) foreach (int n in Enumerable.Range(0, nodes.Length).Where(n => nodes[n].Name.StartsWith("cargo_", StringComparison.Ordinal)).Skip(int.Parse(shown))) Hide(n);
                    foreach (string name in options.GetValueOrDefault("hide", "").Split(',')) for (int n = 0; n < nodes.Length; n++) if (nodes[n].Name == name) Hide(n);
                    var at = origin + new Vector3(Number(w[1]), Number(w[2]), 0) * Metre;
                    guests.Add(new(shared.Renderer, pose, Matrix4.CreateRotationX(MathF.PI / 2) * Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(Number(w[3])))
                        * Matrix4.CreateScale(Metre * Number(options.GetValueOrDefault("scale", "1"))) * Matrix4.CreateTranslation(at)));
                    var guest = guests[^1];
                    if (options.TryGetValue("play", out string pace)) {
                        string clip = w[4]; float start = Number(w[5]), length = (float)shared.Model.Clips[clip].Duration;
                        guest.Move = t => { pose.Evaluate(clip, (start + (float)t) % length); guest.Now = Matrix4.CreateTranslation(Number(pace) * (float)t, 0, 0) * guest.Place; };
                    }
                    if (!options.TryGetValue("rope", out string from)) continue;
                    var drum = from.Split(',').Select(Number).ToArray(); var rope = new WinchLoad(); int hand = Array.FindIndex(nodes, n => n.Name == "handR"); double before = 0;
                    var anchor = origin / Metre + new Vector3(drum[0], drum[1], drum[2]);
                    var move = guest.Move;
                    guest.Move = t => {
                        for (double s = before; s <= t; s += 1d / 60) { // however seldom a picture is taken, the rope moves on
                            move?.Invoke(s);
                            var held = (pose.World[hand] * guest.Now).Row3.Xyz / Metre + new Vector3(0, 0, .02f);
                            rope.Advance(s, anchor, anchor, Vector3.UnitX, [], held, (held - anchor).Length * 1.04f + .15f, (x, y) => world.Map.TryGetDrivingSurfaceZ(x * Metre, y * Metre, out float z) ? z / Metre : 0, null, Matrix4.Identity);
                        }
                        before = t;
                    };
                    guest.Rope = () => { if (rope.Free is { } line) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => { for (int i = 1; i < line.At.Length; i++) ForestMachineRenderer.Link(line.At[i - 1] * Metre, line.At[i] * Metre, .014f, System.Drawing.Color.FromArgb(66, 68, 72)); }); };
                }
                using var terrain = new Terrain(world.Map) { SynchronousForestBuilds = true };
                var graphics = new GraphicsSettings { ShowGrid = false, Weather = false, Fog = false, Wildlife = false, TimeOfDay = false, TiltShift = false };
                using var scene = new TerrainRenderer(terrain, world.VehicleState, world.EffectState, world.Forest, graphics, logistics: world.Logistics) {
                    Presentation = () => world.Presentation, Disasters = world.Disasters,
                    Guests = () => { foreach (var g in guests) { g.Renderer.Draw(g.Pose, g.Now, graphics, sourceMaterial: true); g.Rope?.Invoke(); } } };
                using var post = new DioramaPostProcess(multisampleScene: true);
                foreach (var _ in scene.PrepareMapGeometry(completeForestCache: true)) { }
                Console.WriteLine($"Tile: {terrain.TileWidth / Metre:0.0} m");
                ulong frame = 0;
                double time = 0;
                void Step() { world.Update(1d / 30); time += 1d / 30; foreach (var g in guests) g.Move?.Invoke(time); }
                void Shoot(string name, Vector3 focus, float wide, float yaw, float tilt, bool single = false)
                {
                    for (int pass = 0; pass < (single ? 1 : 3); pass++)
                    {
                        RenderDevice.InitializeFrameState(); RenderDevice.SetViewport(Width, Height);
                        RenderDevice.SetCamera(Matrix4.CreateTranslation(-focus) * Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(yaw)) * Matrix4.CreateRotationX(MathHelper.DegreesToRadians(tilt))
                            * Matrix4.CreateOrthographic(wide, wide * Height / Width, -400, 400));
                        scene.Draw(new RenderContext(time, 1f / 30, ++frame, time, (ulong)(time * 30), 1, false, false, 1, tilt, yaw, -1000, -1000, 1000, 1000, Width / wide, 1) { AnimationSeconds = time },
                            new(post, Width, Height, 1, new(.17f, .21f, .25f, 1)), new() { Timber = world.Logistics.Inventory });
                    }
                    if (name == null) return;
                    FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), Width, Height);
                    RenderDevice.CheckErrors(name);
                }
                Vector3 seen = origin;
                foreach (var w in lines.Where(w => w[0] is "shot" or "time" or "plan" or "run" or "watch" or "stops" or "film" or "order" or "skidder" or "until" or "follow"))
                {
                    float Angle(int i, float usual) => w.Length > i ? Number(w[i]) : usual;
                    if (w[0] == "film") for (int i = 0; i < Number(w[2]) * 15; i++) { for (int s = 0; s < Angle(6, 2); s++) Step(); Shoot($"{w[1]}_{i:0000}", seen, Number(w[3]) * Metre, Angle(4, -45), Angle(5, -60), single: true); }
                    else if (w[0] == "stops") {
                        var stops = new HashSet<string>(); var g = VehicleRenderer.Geometry;
                        for (int i = 0; i < Number(w[1]) * 30; i++) { Step();
                            foreach (var t in world.Logistics.Trucks) if (t.Vehicle is { Kinematics: not null, CurrentSpeed: < .001 } v && v.TransportState is VehicleTransportState.Loading or VehicleTransportState.Unloading) {
                                var u = v.Kinematics.Units[^1]; bool load = v.TransportState == VehicleTransportState.Loading;
                                int site = load ? t.Source.Tile : t.Destination; var mill = world.Logistics.MillAt(site);
                                var place = mill != null ? TimberFrames.Site(world.Map, mill.Position) : TimberFrames.Stack(world.Map, site);
                                var deck = new Vector3((float)(u.Axle.X + Math.Cos(u.Yaw) * ((g.Cargo.Min.X + g.Cargo.Max.X) / 2 - g.TrailerAxle) * g.RoadScale / Metre), (float)(u.Axle.Y + Math.Sin(u.Yaw) * ((g.Cargo.Min.X + g.Cargo.Max.X) / 2 - g.TrailerAxle) * g.RoadScale / Metre), 0) * Metre;
                                deck.Z = place.Row3.Z; var local = Vector3.TransformPosition(deck, place.Inverted()) / Metre;
                                var dir = Vector3.TransformVector(new((float)Math.Cos(u.Yaw), (float)Math.Sin(u.Yaw), 0), place.Inverted());
                                string line = $"{v.TransportState} {(mill?.Kind.ToString() ?? "rakodó")} #{site} deck {local.X:0.0}, {local.Y:0.0} m, heading {MathHelper.RadiansToDegrees(MathF.Atan2(dir.Y, dir.X)):0}";
                                if (stops.Add(line)) Console.WriteLine(line);
                            } }
                    }
                    else if (w[0] == "plan") {
                        graphics.BuildingPreview = w.Length > 1 ? TerrainEditTool.PlaceSawmill : TerrainEditTool.Inspect;
                        graphics.SidingPreview = w.Length > 1 && w[1] == "siding";
                        if (graphics.SidingPreview) { graphics.BuildingPreview = TerrainEditTool.PlaceStack; world.Map.SetRenderedHover(world.Map.Tiles[Tile(w[2], w[3])]); }
                        if (w.Length > 1 && w[1] == "fixture") {
                            graphics.BuildingPreview = TerrainEditTool.PlaceGameFixture; graphics.GameFixture = Enum.Parse<GameFixture>(w[4]); world.Map.SetRenderedHover(world.Map.Tiles[Tile(w[2], w[3])]);
                            continue;
                        }
                        if (w.Length < 2 || graphics.SidingPreview) continue;
                        graphics.PlantSide = Enum.Parse<ForestIndustry>(w[1]).PlotSide(); graphics.BuildingFront = w.Length > 4 ? int.Parse(w[4]) : 0;
                        world.Map.SetRenderedHover(world.Map.Tiles[Tile(w[2], w[3])]);
                    }
                    else if (w[0] == "order") {
                        var l = world.Logistics; var plant = l.MillAt(Tile(w[1], w[2]));
                        foreach (var mill in l.Mills) if (mill.Trades || mill == plant) mill.Output = mill.Shipped + 100;
                        plant.Coal = plant.Kaolin = plant.Chemicals = 0;
                        world.QueueIndustrySupply(plant.TileId, Enum.Parse<IndustrySupply>(w[3])); world.ExecutePendingCommands();
                        Console.WriteLine($"{string.Join(' ', w)}: {l.Status}");
                    }
                    else if (w[0] is "until" or "follow") {
                        var machine = world.Logistics.Machines.First(m => m.Skidder); var crew = machine.Crew;
                        void Look(string who) {
                            var at = who switch { "faller" => crew.Faller.At, "choker" => crew.Choker.At, "bucker" => crew.Bucker.At, _ => machine.Kinematics?.Units[^1].Axle ?? default };
                            if (at != default) seen = new Vector3((float)at.X * Metre, (float)at.Y * Metre, origin.Z);
                        }
                        if (w[0] == "until") {
                            // A phase of the round, or what somebody does: Fell, Limb, Choke, Buck
                            bool Now() => Enum.TryParse<SkidderPhase>(w[1], out var phase) && crew.Phase == phase && w.Length < 4 || w.Length > 3 && Array.Exists(crew.Members, m => m.Task == Enum.Parse<CrewTask>(w[3]));
                            int waited = 0; while (!Now() && waited++ < 40000) Step();
                            for (int i = 0; i < Angle(2, 0) * 30; i++) Step();
                            Console.WriteLine($"{string.Join(' ', w)}: {time:0} s, {crew.Phase}, {string.Join(", ", crew.Members.Select(m => $"{m.Role} {m.Task} {m.Time:0.0}"))}, {machine.Cargo:0.0} m3; {world.Logistics.Status}");
                        } else for (int i = 0; i < Number(w[3]) * 15; i++) {
                            for (int s = 0; s < Angle(7, 2); s++) Step();
                            var before = seen; Look(w[2]); if (i > 0) seen = Vector3.Lerp(before, seen, .06f);
                            Shoot($"{w[1]}_{i:0000}", seen, Number(w[4]) * Metre, Angle(5, -45), Angle(6, -60), single: true);
                        }
                    }
                    else if (w[0] == "skidder") {
                        var machine = world.Logistics.Machines.First(m => m.Skidder); var state = Enum.Parse<ForestMachineState>(w[2]);
                        bool Busy() => machine.State == state && (state != ForestMachineState.Driving || machine.Cargo > 0 && !machine.Standing) && (state == ForestMachineState.Driving || machine.LogCycleDuration > 0);
                        int waited = 0; while (!Busy() && waited++ < 20000) Step();
                        for (int i = 0; i < Angle(7, 0) * 30; i++) { Step(); if (i % 3 == 0) Shoot(null, seen, 10, -45, -60, single: true); }
                        world.Map.TryGetTileCenter(machine.Tile, out seen);
                        if (machine.Kinematics is { } rig) seen.Xy = new Vector2((float)rig.Units[0].Axle.X, (float)rig.Units[0].Axle.Y) * Metre;
                        Console.WriteLine($"{w[1]}: {machine.State}, {machine.Cargo:0.0} m3, tile {machine.Tile}, {time:0} s; {machine.Source?.Volume:0.0} m3 left; {world.Logistics.Status}");
                        Shoot(w[1], seen, Number(w[3]) * Metre, Angle(4, -45), Angle(5, -60));
                    }
                    else if (w[0] == "run") for (int i = 0; i < Number(w[1]) * 30; i++) Step();
                    else if (w[0] == "time") {
                        for (int i = 0; i < 30; i++) Shoot(null, seen, Number(w[2]) * Metre, -45, -60, single: true);
                        GL.Finish(); var clock = System.Diagnostics.Stopwatch.StartNew();
                        for (int i = 0; i < int.Parse(w[1]); i++) Shoot(null, seen, Number(w[2]) * Metre, -45, -60, single: true);
                        GL.Finish(); Console.WriteLine($"{clock.Elapsed.TotalMilliseconds / int.Parse(w[1]):0.00} ms a frame, {Number(w[2]):0} m wide");
                    }
                    else if (w[0] == "shot") Shoot(w[1], seen = origin + new Vector3(Number(w[2]), Number(w[3]), Number(w[4])) * Metre, Number(w[5]) * Metre, Angle(6, -45), Angle(7, -60));
                    else
                    {
                        var state = Enum.Parse<VehicleTransportState>(w[2]); Vehicle found = null;
                        for (int i = 0; i < 9000 && found == null; i++) { Step(); found = world.VehicleState.Vehicles.FirstOrDefault(v => v?.Kinematics != null && v.TransportState == state && v.CurrentSpeed < .001 && v.CargoAmount > 0); }
                        if (found == null) throw new InvalidDataException($"No truck is {state}.");
                        // The loader drives over and swings in between the pictures as it does between the frames of play.
                        for (int i = 0; i < Angle(6, 90); i++) { Step(); if (i % 3 == 0) Shoot(null, origin, 10, -45, -60, single: true); }
                        var at = found.Kinematics.Units[^1].Axle;
                        Console.WriteLine($"{w[1]}: truck {found.Id} at {at.X:0.0}, {at.Y:0.0} m, tile {found.TrafficTile}, {time:0} s");
                        seen = new Vector3((float)at.X * Metre, (float)at.Y * Metre, origin.Z);
                        Shoot(w[1], seen, Number(w[3]) * Metre, Angle(4, -45), Angle(5, -60));
                    }
                }
                Console.WriteLine($"{guests.Count} models in play: {Path.GetFullPath(output)}");
            }
            finally { foreach (var (_, renderer) in models.Values) renderer.Dispose(); RenderDevice.Dispose(); }
        }
    }
}
