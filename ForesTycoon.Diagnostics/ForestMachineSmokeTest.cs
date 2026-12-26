using System;
using System.IO;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    // Harvester → forwarder → landing → truck on a small map, rendered at a few moments.
    internal static class ForestMachineSmokeTest
    {
        private static NativeWindow OpenWindow() => new(WindowDisplay.Resolve(new NativeWindowSettings {
            StartVisible = false, ClientSize = new Vector2i(1100, 800),
            API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core }));

        internal static void Run(bool investment = false)
        {
            using var window = OpenWindow();
            window.Context.MakeCurrent(); RenderDevice.Initialize(); GL.Enable(EnableCap.DepthTest); GL.Viewport(0, 0, 1100, 800);
            string output = Path.GetFullPath(investment ? "artifacts/plant-construction" : "artifacts/forest-machines"); Directory.CreateDirectory(output);
            try
            {
                var capture = Environment.GetEnvironmentVariable("FORESTYCOON_CAPTURE_BOGIE");
                bool drive = capture == "1" || capture == "suspension";
                var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (u, v) => drive && v >= 7 ? 5 : 4);
                try
                {
                    int[] stand = { 136, 137, 138, 152, 153, 154 };
                    using var simulation = new SimulationWorld(terrain.Map);
                    var forest = simulation.Forest; forest.Clear();
                    var paint = new System.Collections.Generic.Dictionary<int, ForestSpecies>();
                    foreach (int id in stand) paint[id] = ForestSpecies.Spruce;
                    forest.PaintInitialForest(paint);
                    terrain.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
                    // A trail with a bend: up from the road, then across to the stand.
                    terrain.Map.MarkSkidTrailPath(115, 119); terrain.Map.MarkSkidTrailPath(119, 135);
                    terrain.Map.MarkSkidTrailPath(117, 101);   // a side branch: a T junction on the trail
                    var logistics = simulation.Logistics;
                    var vehicles = logistics.Vehicles;
                    double time = 0;
                    void Step(double seconds) { for (int i = 0; i < seconds * 30; i++) { logistics.Update(1.0 / 30); vehicles.Update(1.0 / 30); SimulationWork.Complete(simulation.TrafficWork()); time += 1.0 / 30; } }
                    void RecordDrive(TerrainRenderer view, ForestMachine m, string name, int image) {
                        SimulationWork.Complete(simulation.PublishPresentationWork());
                        var at = (m.Kinematics.Units[0].Axle + m.Kinematics.Units[1].Axle) * (.5 * WorldScale.MetresToWorld);
                        terrain.TryGetVisualDrivingSurface(at.X, at.Y, out var z);
                        Capture(view, terrain, $"{name}/{image:D4}", time,
                            target: new Vector3((float)at.X, (float)at.Y, z), zoom: 3.65f, yaw: -2.35f);
                    }
                    if (capture == "suspension") {
                        // Repeat the same climb with a fixed water table and undisturbed starting ruts.
                        var options = new GraphicsSettings { Fog = false, Weather = false, Wildlife = false, HideTrees = true };
                        using var preview = new TerrainRenderer(terrain, vehicles, simulation.PresentedEffects, forest, options, logistics: logistics);
                        foreach (var _ in preview.PrepareMapGeometry(completeForestCache: true)) { }
                        var path = new[] { 115, 116, 117, 118, 119, 135 };
                        foreach (bool wet in new[] { false, true })
                        foreach (bool full in new[] { false, true }) {
                            string name = (wet ? "mud" : "dry") + (full ? "-full" : "-empty");
                            Directory.CreateDirectory(Path.Combine(output, name));
                            using var csv = new StreamWriter(Path.Combine(output, name + ".csv"));
                            csv.WriteLine("time,path,slip,front_N,rear_N,front_mm,rear_mm,fuel_L");
                            foreach (var tile in terrain.Map.Tiles) {
                                simulation.Environment.SetWater(tile.Id, EnvironmentSystem.WaterStore.Soil, wet ? 1000 : 0);
                                simulation.Environment.SetWater(tile.Id, EnvironmentSystem.WaterStore.Surface, wet ? 80 : 0);
                            }
                            foreach (int id in path) terrain.Map.SetSkidTrailState(id, .25f, 0);
                            var m = new ForestMachine { Id = 1, Kind = ForestMachineKind.Forwarder, TuningSource = logistics,
                                Path = path, State = ForestMachineState.Driving, Goal = ForestMachineState.Parked };
                            if (full) m.Cargo = m.Capacity;
                            logistics.Machines.Add(m);
                            int frames = 0;
                            for (int tick = 0; tick < 1800 && !m.Arrived; tick++) {
                                Step(1d / 30);
                                if (m.Kinematics == null) continue;
                                var wheels = m.Kinematics.Suspension.ToArray();
                                var front = wheels.Take(4);
                                var rear = wheels.Skip(4);
                                csv.WriteLine(FormattableString.Invariant($"{time:F4},{m.PathPosition:F5},{m.Kinematics.DriveSlip:F5},{front.Sum(w => w.Newtons):F2},{rear.Sum(w => w.Newtons):F2},{front.Average(w => w.Offset)*1000:F2},{rear.Average(w => w.Offset)*1000:F2},{m.FuelUsed:F5}"));
                                if (wet && tick % 2 == 0) RecordDrive(preview, m, name, frames++);
                            }
                            Require(m.Arrived, name + " did not arrive.");
                            Console.WriteLine($"{name}: {time:F2} s, {m.FuelUsed:F2} L, {frames} frames.");
                            logistics.Machines.Remove(m);
                            time = 0;
                        }
                        return;
                    }
                    if (!investment) Require(logistics.PlaceMill(195), logistics.Status);
                    Require(logistics.PlaceDepot(51), logistics.Status);
                    logistics.Designate(stand);
                    var site = logistics.Sites[0];
                    // A stack beside the trail at the felling, another beside the road.
                    Require(logistics.PlaceStack(120), logistics.Status);
                    Require(logistics.PlaceStack(99), logistics.Status);
                    var graphics = new GraphicsSettings { Fog = false, Weather = false, Wildlife = false };
                    using var scene = new TerrainRenderer(terrain, vehicles, simulation.PresentedEffects, forest, graphics, logistics: logistics);
                    foreach (var _ in scene.PrepareMapGeometry(completeForestCache: true)) { }
                    if (investment) {
                        simulation.QueuePlantInvestment(195, ForestIndustry.Sawmill);
                        simulation.ExecutePendingCommands();
                        var works = logistics.MillAt(195)?.Works ?? throw new InvalidOperationException(logistics.Status);
                        Capture(scene, terrain, "01-alapozas", time);
                        while (logistics.InTransit(195, IndustrySupply.ConstructionMaterials) < works.MaterialNeeded) {
                            int before = logistics.InTransit(195, IndustrySupply.ConstructionMaterials);
                            simulation.QueueIndustrySupply(195, IndustrySupply.ConstructionMaterials);
                            simulation.ExecutePendingCommands();
                            Require(logistics.InTransit(195, IndustrySupply.ConstructionMaterials) > before, logistics.Status);
                        }
                        for (int i = 0; i < 12000 && works.MaterialNeeded > 0; i++) Step(1d / 30);
                        Require(works.MaterialNeeded == 0 && !works.Operational, "Material delivery failed.");
                        Capture(scene, terrain, "02-kivitelezes", time);
                        for (int i = 0; i < 12000 && !works.Operational; i++) Step(1d / 30);
                        Require(works.Operational, "Commissioning failed.");
                        Capture(scene, terrain, "03-fureszmalom", time);
                        Console.WriteLine($"Saját fűrészmalom, három építési állapot: {output}");
                        return;
                    }
                    Capture(scene, terrain, "depot", time);
                    // The order tool's ground marks: target stacks glowing, the cursor tile, a forwarder and a truck route.
                    var orders = terrain.Orders;
                    orders.Candidates.Add(120); orders.Candidates.Add(99); orders.Hover = 99; orders.HoverState = OrderTargetState.Valid;
                    orders.Routes.Add((logistics.PreviewMachinePath(120, 99), System.Drawing.Color.FromArgb(120, 200, 96), true));
                    orders.Routes.Add((logistics.PreviewTruckRoute(99, 195), System.Drawing.Color.FromArgb(110, 176, 236), false));
                    Require(orders.Routes.TrueForAll(r => r.Tiles != null), "Order route preview failed.");
                    Capture(scene, terrain, "orders", time);
                    orders.Routes.Clear();
                    orders.HoverState = OrderTargetState.Pending;
                    Capture(scene, terrain, "orders-checking", time);
                    orders.HoverState = OrderTargetState.Invalid;
                    Capture(scene, terrain, "orders-rejected", time);
                    orders.Clear();
                    foreach (var machine in logistics.Machines)
                        Require(machine.Kind == ForestMachineKind.Harvester ? logistics.AssignProcessor(machine, logistics.StackAt(120))
                            : logistics.AssignForwarder(machine, logistics.StackAt(120), 99), logistics.Status);
                    Require(logistics.AssignTruck(logistics.Trucks[0], logistics.StackAt(99), 195), logistics.Status);
                    Step(6); Capture(scene, terrain, "driving-in", time);
                    var processor = logistics.Machines.First(m => m.Kind == ForestMachineKind.Harvester);
                    ulong selected = 0;
                    int stage = 0, frame = 0;
                    bool record = Environment.GetEnvironmentVariable("FORESTYCOON_CAPTURE_STEM") == "1";
                    if (record) Directory.CreateDirectory(Path.Combine(output, "sequence"));
                    Vector3 root = default;
                    for (int i = 0; i < 1800 && (i < 900 || stage < 6 || record && processor.ProcessorStem?.Id == selected); i++) {
                        Step(1d / 30);
                        if (processor.ProcessorStem is not { } target) continue;
                        if (selected == 0 && target.Standing && target.GripTime > 0) {
                            selected = target.Id;
                            root = target.Point;
                        }
                        if (target.Id != selected) continue;
                        if (record && selected != 0) {
                            SimulationWork.Complete(simulation.PublishPresentationWork());
                            graphics.HideTrees = true;
                            float wide = TimberHandlingPose.Ease((frame - 58) / 45f);
                            Capture(scene, terrain, $"sequence/{frame++:D4}", time, target: root, zoom: 2.5f + 3.45f * wide, yaw: -2.04f);
                            graphics.HideTrees = false;
                        }
                        string picture = stage switch {
                            0 when target.GripTime >= 1.5 => "grip",
                            1 when target.GripTime >= 1.91 => "saw",
                            2 when !target.Standing && target.FallRemaining is > 0 and < 2 => "carry",
                            3 when target.FallRemaining is > 0 and < .49 => "tip",
                            4 when !target.Standing && target.FallRemaining <= 0 && processor.Cargo > .12f => "feed",
                            5 when !target.Standing && forest.TryGetPresentedPatch(processor.Tile, out var feeding) &&
                                feeding.Logs?.Any(log => log.Tree.Id == selected && log.RemainingMetres < log.LengthMetres * .34f) == true => "delimb",
                            _ => null
                        };
                        if (picture == null) continue;
                        SimulationWork.Complete(simulation.PublishPresentationWork());
                        Require(processor.WorkPresentation.Current?.ProcessorStem?.Id == selected, "The head lost its selected tree.");
                        Console.WriteLine($"Tree {selected} {picture} tile={processor.Tile} cargo={processor.Cargo:F4} t={time:F2}");
                        Capture(scene, terrain, "processor-" + picture, time, target: root, zoom: stage < 2 ? 2.8f : 6f);
                        // The visibility toggle must never hide the tree held by the head.
                        graphics.HideTrees = true;
                        Capture(scene, terrain, "isolated-" + picture, time, target: root, zoom: stage < 2 ? 1.65f : 5.8f, yaw: -2.04f);
                        graphics.HideTrees = false;
                        if (stage < 2) Require(terrain.HasSeizedSpan(selected), "Missing living tree span.");
                        stage++;
                    }
                    Require(stage == 6, "Incomplete stem sequence at stage " + stage);
                    SimulationWork.Complete(simulation.PublishPresentationWork());
                    Capture(scene, terrain, "felling", time);
                    var carrier = logistics.Machines.First(m => m.Kind == ForestMachineKind.Forwarder);
                    CutLog? lifted = null, lastDrop = null;
                    int dropFrame = 0, groundFrame = 0;
                    Vector3? groundFocus = null;
                    PlanPoint? previousAxle = null;
                    int liftFrame = 0;
                    if (record) {
                        Directory.CreateDirectory(Path.Combine(output, "lift"));
                        Directory.CreateDirectory(Path.Combine(output, "drop"));
                        Directory.CreateDirectory(Path.Combine(output, "ground"));
                    }
                    for (int tick = 0; tick < 30 * 600; tick++) {
                        Step(1d / 30);
                        if (record && groundFrame < 105 && processor.Bundle is { Lift: 0 } batch &&
                            processor.State == ForestMachineState.Felling && processor.Pieces.Length > 1) {
                            var axle = processor.Kinematics.Units[0].Axle;
                            if (previousAxle != null && previousAxle != axle) {
                                SimulationWork.Complete(simulation.PublishPresentationWork());
                                var rest = batch.Rest(terrain.Map).Row3.Xyz;
                                groundFocus ??= rest;
                                if (rest == groundFocus.Value) {
                                    graphics.HideTrees = true;
                                    Capture(scene, terrain, $"ground/{groundFrame++:D4}", time, target: rest, zoom: 4.65f, yaw: -2.04f);
                                    graphics.HideTrees = false;
                                }
                            }
                            previousAxle = axle;
                        }
                        if (processor.State == ForestMachineState.Unloading && processor.Pieces.Length == 1 && processor.LogCycleDuration > 0) {
                            if (lastDrop != processor.LastPiece) {
                                lastDrop = processor.LastPiece;
                                dropFrame = 0;
                            }
                            if (record) {
                                SimulationWork.Complete(simulation.PublishPresentationWork());
                                var drop = processor.WorkPresentation.Current.Value;
                                var poses = TimberFrames.For(terrain.Map, processor, drop);
                                graphics.HideTrees = true;
                                Capture(scene, terrain, $"drop/{dropFrame++:D4}", time,
                                    target: Vector3.Lerp(poses.Pile.Row3.Xyz, poses.Front.Row3.Xyz, .45f), zoom: 3.2f, yaw: -2.35f);
                                graphics.HideTrees = false;
                            }
                        }
                        if (carrier.State != ForestMachineState.Loading || carrier.LogCycleDuration <= 0) continue;
                        double phase = ForwarderLoading.Phase(carrier);
                        if (phase < .05) continue;
                        if (carrier.GrapplePiece is { } held && lifted == null) {
                            lifted = held;
                            Require(lastDrop == held, "The crane did not lift the processor's last crosscut.");
                            Require(!carrier.Source.Pieces.Contains(held), "Lift duplicated a stack log.");
                            Console.WriteLine($"Lift tree={held.TreeId} from={held.Start:F3} length={held.Length:F3} diameter={held.Diameter:F3}");
                        }
                        if (record || lifted != null && phase >= .5 && liftFrame == 0) {
                            SimulationWork.Complete(simulation.PublishPresentationWork());
                            var work = carrier.WorkPresentation.Current.Value;
                            var frames = TimberFrames.For(terrain.Map, carrier, work);
                            var focus = Vector3.Lerp(frames.Pile.Row3.Xyz, Vector3.TransformPosition(new Vector3(-5.9f,0,0) * WorldScale.MetresToWorld, frames.Trailer), .5f);
                            graphics.HideTrees = true;
                            Capture(scene, terrain, record ? $"lift/{liftFrame:D4}" : "forwarding", time, target: focus, zoom: 3.35f, yaw: -2.35f);
                            graphics.HideTrees = false;
                            liftFrame++;
                        }
                        if (lifted != null && phase > .93) break;
                    }
                    Require(lifted is { } piece && carrier.Pieces.Contains(piece),
                        $"Missing lift. Processor {processor.State} {processor.Cargo} t={processor.WorkTime} {processor.Bundle} {processor.ProcessorStem} carrier {carrier.State} t={carrier.WorkTime} stack={carrier.Source?.Volume} {logistics.Status}");
                    if (record) Console.WriteLine($"Recorded {frame} stem, {groundFrame} ground, {dropFrame} drop and {liftFrame} crane frames.");
                    if (drive) {
                        Directory.CreateDirectory(Path.Combine(output, "bogie"));
                        graphics.HideTrees = true;
                        int images = 0;
                        for (int tick = 0; tick < 18000; tick++) {
                            Step(1d / 30);
                            if (carrier.State == ForestMachineState.Unloading && carrier.LogCycleDuration > 0) break;
                            if (carrier.State == ForestMachineState.Loading || carrier.Kinematics == null) continue;
                            RecordDrive(scene, carrier, "bogie", images++);
                            if (images >= 960) break;
                        }
                        graphics.HideTrees = false;
                        Console.WriteLine($"Recorded {images} forwarder frames.");
                    }
                    // Discrete eight-second log cycles require a quantity-dependent completion budget.
                    double budget = logistics.Remaining / ForwarderLoading.LogVolume * 24 + 2600;
                    for (double waited = 0; waited < budget; waited += 10)
                    {
                        if (logistics.Machines.TrueForAll(m => !m.Working && m.AtHome) && logistics.Trucks[0].Phase == TruckPhase.Parked) break;
                        Step(10);
                    }
                    SimulationWork.Complete(simulation.PublishPresentationWork());
                    Capture(scene, terrain, "finished", time);
                    if (!logistics.Machines.TrueForAll(m => !m.Working && m.AtHome)) {
                        Console.WriteLine(logistics.Status);
                        foreach (var m in logistics.Machines)
                            Console.WriteLine($"{m.Kind}: {m.State}, cargo={m.Cargo}, path={string.Join(',', m.Path)}, position={m.PathPosition:R}, pose={m.Kinematics?.Units[0]}, steering={m.Kinematics?.Steer}, gear={m.SteeringDriver?.Capture().DriveGear}, blocked={m.SteeringDriver?.BlockedReason}");
                        foreach (var t in logistics.Trucks) Console.WriteLine($"Truck {t.Id}: {t.Phase}, cargo={t.Vehicle?.CargoAmount}, blocked={t.Vehicle?.SteeringBlockedReason}");
                    }
                    Require(logistics.Machines.TrueForAll(m => !m.Working && m.AtHome), "Machines did not return to the depot.");
                    Require(logistics.Trucks[0].Phase == TruckPhase.Parked, "The truck did not return to the depot.");
                    Require(logistics.Remaining < 0.01f, "Timber was left behind when the fleet went home.");
                    Require(logistics.Mills[0].Received > 1, "No timber reached the mill.");
                    Require(terrain.Map.GetSkidTrailWear(117) > 0.3f, "The trail shows no ruts.");
                    Console.WriteLine($"Forest machines: {logistics.Mills[0].Received:F1} m³ delivered for {logistics.Income:N0} eFt, " +
                        $"running costs {logistics.RunningCosts:N0} eFt, trail wear {terrain.Map.GetSkidTrailWear(117):P0}.");
                    // Join the macadam road, follow the depot frontage and turn into the forest.
                    simulation.QueueRoadPath(34, 73, false, RoadPaving.Asphalt, RoadBend.VFirst);
                    simulation.ExecutePendingCommands();
                    var effects = simulation.PresentedEffects;
                    var duration = effects.Active.Single(e => e.Road != null).LifetimeSeconds;
                    foreach (var (phase, delta) in new[] { ("first", .4), ("bend", .35), ("finished", .26) }) {
                        effects.Update(duration * delta);
                        effects.Update(0); // capture the current simulation tick without interpolation lag
                        Capture(scene, terrain, "roadworks-" + phase, time, 38);
                    }
                }
                finally { terrain.Dispose(); }
                Console.WriteLine($"Forest machine smoke passed. Captures: {output}");
            }
            finally { RenderDevice.Dispose(); }

            void Capture(TerrainRenderer scene, Terrain terrain, string name, double seconds, int focus = -1, Vector3? target = null, float zoom = 24, float yaw = -2.25f)
            {
                terrain.Map.TryGetTileCenter(focus >= 0 ? focus : investment ? 195 : 100, out Vector3 centre);
                if (target is { } tree) centre = tree + Vector3.UnitZ * (.32f + .88f * TimberHandlingPose.Ease((zoom - 2.5f) / 3.45f));
                RenderDevice.SetCamera(Matrix4.CreateTranslation(-centre) * Matrix4.CreateRotationZ(target.HasValue ? yaw : -MathF.PI / 4)
                    * Matrix4.CreateRotationX(target.HasValue ? -1.23f : -.95f) * Matrix4.CreateOrthographicOffCenter(-zoom, zoom, -zoom*.72f, zoom*.72f, -400, 400));
                GL.ClearColor(0.16f, 0.2f, 0.26f, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                scene.Draw(new RenderContext(seconds, 1f / 30, (ulong)(seconds * 30), seconds, (ulong)(seconds * 30), 0, false, false,
                    1, target.HasValue ? -70 : -54, target.HasValue ? MathHelper.RadiansToDegrees(yaw) : -45, -1000, -1000, 1000, 1000, 550 / zoom, 1));
                GL.Finish();
                Require(GL.GetError() == ErrorCode.NoError, "OpenGL error.");
                FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), 1100, 800);
            }
        }

        // Three physical logs, photographed at grasp/carry/release on both ends of the route.
        internal static void LoadingPreview(string output)
        {
            Directory.CreateDirectory(output);
            using var window = OpenWindow();
            window.Context.MakeCurrent(); RenderDevice.Initialize(); GL.Enable(EnableCap.DepthTest); GL.Viewport(0, 0, 1100, 800);
            try
            {
                var terrain = new Terrain(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
                try
                {
                    var forest = new ForestSystem(terrain.Map, new ForestStand[256]);
                    terrain.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
                    var logistics = new ForestryLogistics(terrain.Map, forest);
                    Require(logistics.PlaceDepot(51), logistics.Status);
                    Require(logistics.PlaceStack(99), logistics.Status); Require(logistics.PlaceStack(147), logistics.Status);
                    var source = logistics.StackAt(99); source.Volume = 3 * ForwarderLoading.LogVolume; source.Value = 300;
                    var machine = logistics.Machines.Find(m => m.Kind == ForestMachineKind.Forwarder);
                    Require(logistics.AssignForwarder(machine, source, 147), logistics.Status);
                    using var scene = new TerrainRenderer(terrain, new VehicleSystem(new TimberCargoSystem()), new WorldEffectSystem(), forest,
                        new GraphicsSettings { Fog = false, Weather = false, Wildlife = false }, logistics: logistics);
                    var captured = new System.Collections.Generic.HashSet<string>();
                    double seconds = 0;
                    for (int frame = 0; frame < 18000; frame++)
                    {
                        logistics.Update(1.0 / 30); seconds += 1.0 / 30;
                        if (machine.State is not (ForestMachineState.Loading or ForestMachineState.Unloading)) continue;
                        double phase = ForwarderLoading.Phase(machine);
                        string moment = phase >= .77 ? "release" : phase >= .55 ? "carry" : phase >= .32 ? "grasp" : null;
                        string name = machine.State + "-" + moment;
                        if (moment == null || !captured.Add(name)) continue;
                        Require(terrain.Map.IsNetworkTile(machine.Tile), "Forwarder left the road to load.");
                        terrain.Map.TryGetTileCenter(machine.Tile, out Vector3 center);
                        RenderDevice.SetCamera(Matrix4.CreateTranslation(-center) * Matrix4.CreateRotationZ(-MathF.PI / 4)
                            * Matrix4.CreateRotationX(-.95f) * Matrix4.CreateOrthographicOffCenter(-6, 6, -4.5f, 4.5f, -400, 400));
                        GL.ClearColor(.16f,.2f,.26f,1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                        scene.Draw(new RenderContext(seconds, 1f / 30, (ulong)frame, seconds, (ulong)frame, 0, false, false,
                            1, -45, -45, -1000, -1000, 1000, 1000, 20));
                        GL.Finish(); Require(GL.GetError() == ErrorCode.NoError, "OpenGL error during log loading.");
                        FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), 1100, 800);
                        if (captured.Count == 6) break;
                    }
                    Require(captured.Count == 6, "Missing loading or unloading preview phases.");
                    Console.WriteLine("Three-log roadside loading preview passed: " + Path.GetFullPath(output));
                }
                finally { terrain.Dispose(); }
            }
            finally { RenderDevice.Dispose(); }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
