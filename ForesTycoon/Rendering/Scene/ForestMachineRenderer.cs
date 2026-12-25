using System;
using static ForesTycoon.VehicleCargoGeometry;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>
    /// Draws the harvesters and forwarders and the log piles they leave. The machines follow their tile path through
    /// edge midpoints with a curve inside each tile, so in a bend they swing round like the skid-trail ruts. With the
    /// licensed models installed (Assets/Licensed) their wheels turn and the crane works; without them a simple
    /// stand-in model is drawn.
    /// </summary>
    internal sealed class ForestMachineRenderer : IDisposable
    {
        /// <summary>World units per metre of machine: the 7 m harvester spans about half a tile.</summary>
        internal const float MetreScale = TimberHandlingPose.Scale;
        private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);   // glTF (x fwd, y up) → game (+X fwd, +Z up)

        private sealed class MachineModel : IDisposable
        {
            internal AnimatedGlbModel Model;
            internal AnimatedModelRenderer Renderer;
            internal AnimatedGlbModel.Pose Pose;
            internal ForwarderCraneRig Rig;
            internal ProcessorHeadRig Processor;
            internal int[] Wheels;
            internal bool[] LeftWheel;
            internal bool[] RearNodes;
            internal Vector3 SourceJoint;
            internal float FrontAxleX, RearAxleX, Track = 2.5f, WheelRadius = .7f;
            internal int Crane = -1, Boom = -1, Trailer = -1;
            internal void Dispose() => Renderer?.Dispose();
            void IDisposable.Dispose() => Dispose();
        }

        // One per machine kind, then the skidding tractor, which is a forwarder in everything but its looks.
        private readonly MachineModel[] models = new MachineModel[3];
        private const int SkidderModel = 2;
        private string loadedModels;

        private static MachineModel Load(string kind, ForesTycoon.Rules.PresentationProfile profile)
        {
            var model = MachineModelFile.Load(kind, profile);
            if (model == null) return null;
            var wheels = new List<int>(); var left = new List<bool>();
            int crane = -1, boom = -1, trailer = -1;
            for (int i = 0; i < model.Nodes.Length; i++)
            {
                string name = model.Nodes[i].Name ?? "";
                if (name.StartsWith("wheel", StringComparison.Ordinal)) { wheels.Add(i); left.Add(name.EndsWith(".L", StringComparison.Ordinal)); }
                else if (name == "knee_1") crane = i;
                else if (name == "knee_2") boom = i;
                else if (name == "trailer") trailer = i;
            }
            var result = new MachineModel { Model = model, Renderer = new AnimatedModelRenderer(model) { Crafted = true }, Pose = model.CreatePose(),
                Rig = new ForwarderCraneRig(model), Processor = new ProcessorHeadRig(model), Wheels = wheels.ToArray(), LeftWheel = left.ToArray(), Crane = crane, Boom = boom, Trailer = trailer,
                RearNodes = new bool[model.Nodes.Length] };
            result.Pose.Evaluate(null, 0);
            if (trailer >= 0) result.SourceJoint = result.Pose.World[trailer].Row3.Xyz;
            for (int i = 0; i < model.Nodes.Length; i++)
                for (int p = i; p >= 0; p = model.Nodes[p].Parent)
                    if (p == trailer && trailer >= 0) { result.RearNodes[i] = true; break; }
            float front = 0, rear = 0, track = 0, height = 0; int fronts = 0, rears = 0;
            foreach (int wheel in wheels) {
                Vector3 at = result.Pose.World[wheel].Row3.Xyz;
                track = Math.Max(track, Math.Abs(at.Z) * 2); height += at.Y;
                if (result.RearNodes[wheel]) { rear += at.X; rears++; } else { front += at.X; fronts++; }
            }
            if (fronts > 0) result.FrontAxleX = front / fronts;
            if (rears > 0) result.RearAxleX = rear / rears;
            if (track > .1f) result.Track = track;
            if (wheels.Count > 0 && height > 0) result.WheelRadius = height / wheels.Count;
            return result;
        }

        private static RigAppearance Appearance(VehicleKinematics rig, RigModelBinding binding, MachineModel model)
        {
            float frontBias = 0, rearBias = 0;
            if (model?.Trailer >= 0 && rig.Profile.Steering == SteeringGeometry.Articulated) {
                frontBias = (model.FrontAxleX - model.SourceJoint.X - (float)binding.FrontLength) * MetreScale;
                rearBias = (model.SourceJoint.X - model.RearAxleX - (float)binding.RearLength) * MetreScale;
            }
            return new(MetreScale, MetreScale, (model?.Track ?? 2.5f) * MetreScale / (float)binding.Track,
                (model?.WheelRadius ?? .7f) * MetreScale / (float)binding.WheelRadius, FrontLengthBias: frontBias, RearLengthBias: rearBias);
        }

        internal float ForwarderTrackWidthWorld(ForestryLogistics logistics)
        {
            var machine = logistics?.Machines.Find(m => m.Kind == ForestMachineKind.Forwarder);
            double track = machine?.Kinematics?.Profile.Axles[0].Track ?? logistics?.Tuning[Tune.ForwarderTrack] ?? 2.5;
            var binding = VehicleGeometryProfiles.MachineBinding(logistics?.Tuning ?? GameTuning.Default, ForestMachineKind.Forwarder);
            return (float)track * (models[(int)ForestMachineKind.Forwarder]?.Track ?? 2.5f) * MetreScale / (float)binding.Track;
        }

        /// <summary>Forwarder geometry, metres: the frame joint behind the front unit and the trailer bogie behind the joint.</summary>
        internal const float ForwarderJoint = 2.2f, ForwarderBogie = 4.8f;

        /// <summary>Position on the ground plane and heading at a fractional path position.</summary>
        internal static bool TrySample(TerrainMap map, int[] path, double position, out Vector2 point, out Vector2 heading)
        {
            point = default; heading = Vector2.UnitX;
            int k = Math.Clamp((int)Math.Round(position), 0, path.Length - 1);
            if (!map.TryGetTileCenter(path[k], out Vector3 c3)) return false;
            Vector2 c = c3.Xy;
            Vector2 Neighbour(int i) => map.TryGetTileCenter(path[i], out Vector3 n) ? n.Xy : c;
            // Through the edge midpoints, bending at the tile centre: a straight run stays straight, a turn becomes an arc.
            Vector2 entry = k > 0 ? (Neighbour(k - 1) + c) * 0.5f : k + 1 < path.Length ? c - (Neighbour(k + 1) - c) * 0.5f : c;
            Vector2 exit = k + 1 < path.Length ? (Neighbour(k + 1) + c) * 0.5f : k > 0 ? c + (c - Neighbour(k - 1)) * 0.5f : c;
            float t = (float)Math.Clamp(position - k + 0.5, 0, 1);
            point = (1 - t) * (1 - t) * entry + 2 * t * (1 - t) * c + t * t * exit;
            Vector2 d = 2 * (1 - t) * (c - entry) + 2 * t * (exit - c);
            if (d.LengthSquared > 1e-8f) heading = d.Normalized();
            else if ((exit - entry).LengthSquared > 1e-8f) heading = (exit - entry).Normalized();
            return true;
        }

        private readonly BoundSceneModels bound = new();
        private ImportedSceneAsset depotModel, cabinModel;
        private bool depotTried;

        /// <summary>Where a parked vehicle of a depot stands in the yard in front of the hangar: two machines and one truck.</summary>
        internal static Vector3 ParkingBay(Terrain terrain, Depot depot, int bay)
        {
            float tile = terrain.Map.TileWidth;
            // Machines side by side next to the hall; the truck lengthwise along the front of the yard.
            var p = depot.Position + (bay < 2 ? new Vector3((bay - 0.5f) * tile * 0.9f, -tile * 0.28f, 0)
                : new Vector3(0, -tile * 0.74f, 0));
            if (terrain.TryGetVisualGround(p.X, p.Y, out float z)) p.Z = z + 0.02f;
            return p;
        }

        // The hangar on the back half of the 2×2 yard; parked vehicles on the front half.
        private void DrawDepots(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, ForesTycoon.Rules.PresentationProfile profile)
        {
            if (logistics.Depots.Count == 0) return;
            float tile = terrain.Map.TileWidth;
            if (!depotTried)
            {
                depotTried = true;
                if (File.Exists(ContentFiles.Find("Assets/Licensed/depot.glb")))
                    depotModel = new ImportedSceneAsset(ContentFiles.Find("Assets/Licensed/depot.glb"), tile * 1.9f);
                cabinModel = WorldContentRenderer.LoadLocal("cabin_002.glb", tile * .32f);
            }
            foreach (var depot in logistics.Depots)
            {
                Vector3 hall = depot.Position + new Vector3(0, tile * 0.45f, 0);
                if (bound.Draw(profile, ForesTycoon.Rules.SceneModels.Depot, hall, new Vector2(1.9f, .95f) * tile, settings) > 0) { }
                else if (depotModel != null) { using var state = depotModel.BeginBatch(); depotModel.DrawStatic(hall, settings, state); }
                else
                {
                    Matrix4 frame = Matrix4.CreateScale(tile) * Matrix4.CreateTranslation(hall);
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => ModelParts.Put(frame, "depot-shed"));
                }
                // The yard: a gravel apron in front of the hall.
                Yard(depot.Position, tile);
                // The crew's cabin in the yard's corner, clear of the parking bays.
                if (cabinModel != null) { using var state = cabinModel.BeginBatch(); cabinModel.DrawStatic(depot.Position + new Vector3(-tile * .85f, -tile * .3f, .02f), settings, state); }
                // One truck fills the front of the yard; the others are in the hall.
                if (logistics.Trucks.Exists(truck => truck.Home == depot && truck.Phase == TruckPhase.Parked))
                {
                    SetKind(SurfaceKind.Vehicle);
                    VehicleRenderer.DrawParked(terrain, ParkingBay(terrain, depot, 2), 0);
                    SetKind(SurfaceKind.Structure);
                }
            }
        }

        // Scenery only: the yard loaders stand by every sawmill and the road builders by a fresh road; none of them is a game piece.
        // shortcut: they stand still (the dozer only creeps) and the yard pair stands level, give them rigs and work cycles once they do a job in the rules.
        private ImportedSceneAsset loaderModel, forkliftModel, dozerModel, tipperModel, coneModel;
        private bool yardTried;
        private void DrawYardMachines(Terrain terrain, ForestryLogistics logistics, ForesTycoon.Effects.WorldEffectSystem effects, GraphicsSettings settings, float alpha)
        {
            if (!yardTried) {
                yardTried = true;
                loaderModel = WorldContentRenderer.LoadLocal("wheeldozer_002.glb", 7 * MetreScale);
                forkliftModel = WorldContentRenderer.LoadLocal("forklift_001.glb", 3.5f * MetreScale);
                dozerModel = WorldContentRenderer.LoadLocal("bulldozer_001.glb", 6 * MetreScale);
                tipperModel = WorldContentRenderer.LoadLocal("dump_truck_001.glb", 8 * MetreScale);
                coneModel = WorldContentRenderer.LoadLocal("road_cone_001.glb", .6f * MetreScale);
            }
            float tile = terrain.Map.TileWidth;
            foreach (var mill in logistics.Mills) {
                // The log loader by the log yard, the forklift on the far side where the sawn timber leaves.
                Put(loaderModel, mill.Position + new Vector3(1.2f * tile, -.6f * tile, .02f), 0, 1);
                Put(forkliftModel, mill.Position + new Vector3(-1.2f * tile, -.6f * tile, .02f), 0, 1);
            }
            if (effects == null) return;
            foreach (var effect in effects.Active) {
                if (effect.Kind != ForesTycoon.Effects.WorldEffectKind.RoadWorks) continue;
                // They pop in and out over a third of a second; the dozer creeps up to the road's end meanwhile.
                float size = (float)Math.Clamp(Math.Min(effect.AgeSeconds, effect.LifetimeSeconds - effect.AgeSeconds) / .3, 0, 1);
                // The heading carries the road's rise, so the machines climb with it.
                var ahead = effect.Heading * tile; var side = new Vector3(-ahead.Y, ahead.X, 0);
                float angle = MathF.Atan2(ahead.Y, ahead.X), climb = MathF.Atan(effect.Heading.Z);
                var end = effect.Position + new Vector3(0, 0, .02f);
                Put(dozerModel, end - ahead * (.5f * (1 - effect.Timeline.SampleProgress(alpha))), angle, size, climb);
                Put(tipperModel, end - ahead * 1.9f, angle, size, climb);
                Put(coneModel, end + ahead * .45f + side * .3f, angle, size);
                Put(coneModel, end + ahead * .45f - side * .3f, angle, size);
            }
            void Put(ImportedSceneAsset model, Vector3 at, float angle, float size, float climb = 0)
            {
                if (model == null || size <= 0) return;
                using var state = model.BeginBatch();
                model.Draw(Matrix4.CreateScale(size) * Matrix4.CreateRotationY(-climb) * Matrix4.CreateRotationZ(angle) * Matrix4.CreateTranslation(at), settings, state);
            }
        }

        internal static void SetKind(SurfaceKind kind) { if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = kind; }

        private static void Yard(Vector3 position, float tile)
        {
            Matrix4 yard = Matrix4.CreateTranslation(position + new Vector3(0, -tile * 0.5f, 0.01f));
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                Box(yard, new Vector3(-tile * 0.95f, -tile * 0.45f, 0), new Vector3(tile * 0.95f, tile * 0.45f, 0.01f), Color.FromArgb(150, 141, 122)));
        }

        // The forestry office: a timber lodge with a green roof, a gravel yard and the foresters' cars.
        private void DrawOffices(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, ForesTycoon.Rules.PresentationProfile profile, float alpha)
        {
            if (logistics.Offices.Count == 0) return;
            float tile = terrain.Map.TileWidth;
            foreach (var office in logistics.Offices)
            {
                Matrix4 lodge = Matrix4.CreateScale(tile) * Matrix4.CreateTranslation(office.Position + new Vector3(0, tile * 0.4f, 0));
                // The game's own lodge brings its yard with it.
                if (bound.Draw(profile, ForesTycoon.Rules.SceneModels.Office, office.Position + new Vector3(0, tile * .45f, 0), new Vector2(1.9f, .95f) * tile, settings) > 0)
                    Yard(office.Position, tile);
                else if (RenderDevice.Visuals?.ShadowPass == true || RenderDevice.Visibility.SphereVisible(lodge.Row3.Xyz, tile * 1.6f))
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => ModelParts.Put(lodge, "forestry-office"));
                int bay = 0;
                foreach (var forester in office.Foresters)
                {
                    Vector3 at; Vector3 heading = Vector3.UnitX;
                    if (forester.Phase == ForesterPhase.Parked) {
                        heading = Vector3.UnitY;
                        at = office.Position + new Vector3((bay++ - (office.Foresters.Count - 1) * .5f) * tile * 0.44f, -tile * 0.55f, 0);
                    }
                    else {
                        if (!ForestryLogistics.CarPose(terrain.Map, forester, alpha, out at, out heading)) continue;
                        heading.Z = 0;
                    }
                    if (terrain.TryGetVisualGround(at.X, at.Y, out float z)) at.Z = z + 0.02f;
                    SetKind(SurfaceKind.Vehicle);
                    DrawOffRoadCar(at, heading, forester.Phase == ForesterPhase.Working, settings, profile);
                }
                SetKind(SurfaceKind.Structure);
            }
        }

        private static readonly string[] CarParts = ["body", "wheel_fl", "wheel_fr", "wheel_rl", "wheel_rr", "beacon"];

        // The beacon is on only while the forester works on site; the wheels turn with the way covered.
        private void DrawOffRoadCar(Vector3 at, Vector3 heading, bool working, GraphicsSettings settings, ForesTycoon.Rules.PresentationProfile profile)
        {
            float s = WorldScale.RoadMetre, angle = MathF.Atan2(heading.Y, heading.X);
            if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(at, 3 * s)) return;
            Matrix4 frame = Matrix4.CreateScale(s) * Matrix4.CreateRotationZ(angle) * Matrix4.CreateTranslation(at);
            float height = bound.Draw(profile, ForesTycoon.Rules.SceneModels.ForesterCar, at, new Vector2(4.74f, 2.28f) * s, settings, angle);
            if (height > 0)
            {
                // The beacon sits 2 m up on the game's own car.
                if (working) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => ModelParts.Put(Matrix4.CreateTranslation(0, 0, height / s - 2) * frame, "forester-car", "beacon"));
                return;
            }
            float roll = Vector3.Dot(at, heading) / (.42f * s) % MathF.Tau;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (string part in CarParts)
                    if (working || part != "beacon") ModelParts.Put(frame, "forester-car", part, roll: part[0] == 'w' ? roll : 0);
            });
        }

        /// <summary>A blinking warning triangle over a broken-down vehicle.</summary>
        private static void BreakdownSign(Vector3 at, float phase)
        {
            if (RenderDevice.Visuals?.ShadowPass == true || (int)(phase * 2) % 2 == 1) return;
            float s = MetreScale;
            Vector3 c = at + new Vector3(0, 0, 5.5f * s);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () =>
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(240, 186, 40));
                DynamicPrimitiveBatch.Vertex3(c + new Vector3(-0.9f, 0, 0) * s);
                DynamicPrimitiveBatch.Vertex3(c + new Vector3(0.9f, 0, 0) * s);
                DynamicPrimitiveBatch.Vertex3(c + new Vector3(0, 0, 1.6f) * s);
                DynamicPrimitiveBatch.Vertex3(c + new Vector3(0, -0.9f, 0) * s);
                DynamicPrimitiveBatch.Vertex3(c + new Vector3(0, 0.9f, 0) * s);
                DynamicPrimitiveBatch.Vertex3(c + new Vector3(0, 0, 1.6f) * s);
            });
        }

        /// <summary>Whether the last frame had a log the model's own crane could not reach; the stand-in arm drew it.</summary>
        internal bool CraneOutOfReach { get; private set; }

        internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, float alpha, ForesTycoon.Rules.PresentationProfile profile = null, WorldPresentationFrame frame = null, ForesTycoon.Effects.WorldEffectSystem effects = null)
        {
            profile ??= ForesTycoon.Rules.PresentationProfile.Default;
            if (logistics == null) return;
            frameSettings = settings; CraneOutOfReach = false;
            var probe = RenderPipeline.PassProbe;
            probe?.Invoke("forest-machines.depots", true);
            SetKind(SurfaceKind.Structure);
            DrawDepots(terrain, logistics, settings, profile);
            DrawYardMachines(terrain, logistics, effects, settings, alpha);
            DrawOffices(terrain, logistics, settings, profile, alpha);
            SetKind(SurfaceKind.Vehicle);
            probe?.Invoke("forest-machines.depots", false);
            foreach (var truck in logistics.Trucks)
                if (truck.Upkeep.Broken && truck.Vehicle != null)
                {
                    truck.Vehicle.GetSegment(truck.Vehicle.RoutePosition, out int from, out _, out _);
                    if (terrain.Map.TryGetTileCenter(from, out Vector3 at)) BreakdownSign(at, truck.Upkeep.RepairLeft);
                }
            probe?.Invoke("forest-machines.timber", true);
            DrawPiles(terrain, logistics, frame?.Timber);
            probe?.Invoke("forest-machines.timber", false);
            if (logistics.Machines.Count == 0) return;
            probe?.Invoke("forest-machines.vehicles", true);
            if (loadedModels != profile.ModelRevision)
            {
                loadedModels = profile.ModelRevision;
                string[] keys = { MachineModelFile.Key(ForestMachineKind.Harvester), MachineModelFile.Key(ForestMachineKind.Forwarder), MachineModelFile.Skidder };
                for (int i = 0; i < models.Length; i++) {
                    models[i]?.Dispose(); models[i] = null;
                    models[i] = Load(keys[i], profile);
                }
            }
            float tile = terrain.Map.TileWidth;
            float poseAlpha = alpha; alpha = Math.Clamp(alpha, 0, 1);
            foreach (var machine in logistics.Machines)
            {
                var work = machine.WorkPresentation.Current ?? WorkAnimationSample.Capture(machine, logistics);
                var visualRig = machine.Kinematics == null ? null :
                    machine.Presentation.Sample(poseAlpha) ?? machine.Kinematics.Interpolated(machine.PreviousRigPose, alpha);
                var model = models[machine.Skidder ? SkidderModel : (int)machine.Kind];
                var displayPose = visualRig == null ? null : new RigVisualPose(visualRig, Appearance(visualRig, VehicleGeometryProfiles.MachineBinding(machine.Tuning, machine.Kind), model));
                double position = machine.PreviousPathPosition + (machine.PathPosition - machine.PreviousPathPosition) * alpha;
                if (!TrySample(terrain.Map, machine.Path, position, out Vector2 point, out Vector2 heading)) continue;
                if (visualRig != null) {
                    var unit = displayPose.Units[0];
                    point = new Vector2((float)unit.Axle.X, (float)unit.Axle.Y);
                    heading = new Vector2((float)Math.Cos(unit.Yaw), (float)Math.Sin(unit.Yaw));
                    if (visualRig.Profile.Steering == SteeringGeometry.Axle)
                        point += heading * (float)(visualRig.Profile.FrontLength * .5) * MetreScale;
                }
                if (visualRig == null && machine.Site == null && machine.Home != null && work.State == ForestMachineState.Parked && machine.Tile == machine.Home.TileId)
                {
                    // At home: in its bay in the yard, facing the hall.
                    point = ParkingBay(terrain, machine.Home, machine.Skidder ? -1 : machine.Kind == ForestMachineKind.Harvester ? 0 : 1).Xy;
                    heading = Vector2.UnitY;
                }
                if (visualRig == null && machine.Kind == ForestMachineKind.Forwarder && work.State is ForestMachineState.Loading or ForestMachineState.Unloading)
                {
                    int stackTile = work.StackTile;
                    if (work.MillPosition == null) (point, heading) = TimberFrames.Dock(terrain.Map, stackTile, TimberHandlingPose.StackIndex(work), Vector2.UnitX);
                    else {
                        StackPlace(terrain.Map, stackTile, out Vector2 stackAt, out heading);
                        terrain.Map.TryGetTileCenter(machine.Tile, out Vector3 dock);
                        Vector2 across = stackAt - dock.Xy;
                        if (across.LengthSquared > .01f) across.Normalize();
                        float pileOffset = ForwarderLoading.Slot(TimberHandlingPose.StackIndex(work), false, true).X * MetreScale;
                        point = dock.Xy + heading * (1.2f + pileOffset) + across * .35f;
                    }
                }
                Matrix4 placement = Placement(terrain, point, heading, machine.Kind == ForestMachineKind.Forwarder ? 2.2f : 1.4f);
                frame?.Place(machine.Id, placement.Row3.Xyz);
                if (RenderDevice.Visuals?.ShadowPass != true &&
                    !RenderDevice.Visibility.SphereVisible(placement.Row3.Xyz, 4f)) continue;
                float articulation = machine.Kind == ForestMachineKind.Forwarder && work.State is not (ForestMachineState.Loading or ForestMachineState.Unloading)
                    ? Articulation(terrain.Map, machine.Path, position, point, heading, tile) : 0;
                if (visualRig?.Units.Count > 1) articulation = (float)VehicleKinematics.Wrap(visualRig.Units[1].Yaw - visualRig.Units[0].Yaw);
                Matrix4 trailer = visualRig == null || visualRig.Units.Count < 2 ? TrailerFrame(placement, articulation) :
                    Matrix4.CreateTranslation((ForwarderJoint + ForwarderBogie) * MetreScale, 0, 0) * RigRenderer.Frame(displayPose.Units[1], terrain.Map, 1);
                // The crane socket and the log stakes must use exactly the two frames used to draw the model.
                if (model?.Trailer >= 0 && visualRig?.Profile.Steering == SteeringGeometry.Articulated) {
                    Matrix4 AtJoint(double yaw) => Matrix4.CreateTranslation(-model.SourceJoint.X * MetreScale, model.SourceJoint.Z * MetreScale, 0) *
                        RigRenderer.Frame(new(displayPose.Hitches[0], yaw), terrain.Map, 1);
                    placement = AtJoint(displayPose.Units[0].Yaw);
                    trailer = AtJoint(displayPose.Units[1].Yaw);
                }
                // The skidder has no bunk: its stems lie where the bunk would be, on the ground, butts lifted towards the tractor.
                if (machine.Skidder) trailer = SkidFrame * trailer;
                if (work.State == ForestMachineState.Driving && !machine.Standing && machine.YieldsTo < 0) {
                    double travelled = position * tile;
                    float shake = logistics.RoadShake(machine.Tile), pace = machine.Kind == ForestMachineKind.Harvester ? .2f : .25f;
                    placement = VehicleVisualMotion.Suspension(travelled, pace, shake, machine.CargoFill) * placement;
                    trailer = VehicleVisualMotion.Suspension(travelled - .5 * tile, pace, shake, machine.CargoFill) * trailer;
                }
                if (model != null && !(machine.Kind == ForestMachineKind.Harvester && visualRig?.Profile.Steering == SteeringGeometry.Articulated))
                    DrawModel(model, machine, position, placement, trailer, articulation, settings, terrain, work, displayPose,
                        machine.WorkPresentation.Sample(machine.WorkTime, alpha), profile);
                else {
                    DrawStandIn(machine, placement, trailer);
                    if (work.State == ForestMachineState.Felling && work.ProcessorStem is { } stem)
                        DrawProcessorHead(terrain, placement, stem);
                    string cue = ActorAnimationEvents.Work(machine.Kind, work.State);
                    if (work.CycleDuration > 0
                        && (profile.ActorAnimations[cue].Enabled || work.Held))
                        DrawCraneTransfer(null, machine, placement, trailer, terrain, work,
                            ActorAnimationEvents.Time(profile, cue, machine.WorkPresentation.Sample(machine.WorkTime, alpha)));
                }
                if (visualRig != null) RigRenderer.Wheels(visualRig, terrain.Map, displayPose, machine.Skidder ? 1 : int.MaxValue, animationScale: ActorAnimationEvents.Time(profile, ActorAnimationEvents.Wheels(machine.Kind), 1));
                if (machine.Upkeep.Broken) BreakdownSign(placement.Row3.Xyz, (float)machine.Upkeep.RepairLeft);
                if (machine.Kind == ForestMachineKind.Harvester) DrawProcessorLoad(work.BunkVolume, TimberHandlingPose.ProcessorLoadFrame(placement, work.State),
                    work.State == ForestMachineState.Felling && work.ProcessorStem is { Standing: false, FallRemaining: <= 0 } fed ? fed.Id : null,
                    piece => machine.PieceDiameters is var sizes && piece < sizes.Length && sizes[piece] > 0 ? sizes[piece] : work.LogDiameter);
                else DrawLoad(work.BunkVolume, trailer, work.LogDiameter);
            }
            probe?.Invoke("forest-machines.vehicles", false);
        }

        /// <summary>Lowers the forwarder's bunk frame to the ground for the skidder's dragged stems. shortcut: a fixed drop and tilt, read the bunk height from the load layout when the stakes move.</summary>
        private static readonly Matrix4 SkidFrame = Matrix4.CreateTranslation(0, 0, -1.05f * MetreScale) * Matrix4.CreateRotationY(-.06f);

        // Ground-following frame: heading along the path, pitch and roll from the terrain under the machine.
        private static Matrix4 Placement(Terrain terrain, Vector2 point, Vector2 heading, float halfLength)
        {
            if (!terrain.CurvedEstate) return TimberFrames.Surface(terrain.Map, point, heading, halfLength);
            terrain.TryGetVisualDrivingSurface(point.X, point.Y, out float z);
            Vector3 forward = new(heading.X, heading.Y, 0), left = new(-heading.Y, heading.X, 0);
            if (terrain.TryGetVisualDrivingSurface(point.X + heading.X * halfLength, point.Y + heading.Y * halfLength, out float front) &&
                terrain.TryGetVisualDrivingSurface(point.X - heading.X * halfLength, point.Y - heading.Y * halfLength, out float back))
                forward.Z = (front - back) / (2 * halfLength);
            if (terrain.TryGetVisualDrivingSurface(point.X + left.X, point.Y + left.Y, out float side) && terrain.TryGetVisualDrivingSurface(point.X - left.X, point.Y - left.Y, out float other))
                left.Z = (side - other) / 2;
            forward.Normalize(); Vector3 up = Vector3.Cross(forward, left).Normalized(); left = Vector3.Cross(up, forward).Normalized();
            return new Matrix4(new Vector4(forward, 0), new Vector4(left, 0), new Vector4(up, 0), new Vector4(point.X, point.Y, z + 0.02f, 1));
        }

        /// <summary>
        /// Forwarder frame steering: the rear unit points from its bogie, which rolls along the path behind, to the frame
        /// joint, so in a bend the two halves fold like a real articulated forwarder. Radians, + = rear unit to the left.
        /// </summary>
        internal static float Articulation(TerrainMap map, int[] path, double position, Vector2 point, Vector2 heading, float tileSize)
        {
            float behind = (ForwarderJoint + ForwarderBogie) * MetreScale / tileSize;
            if (!TrySample(map, path, position - behind, out Vector2 bogie, out _)) return 0;
            Vector2 joint = point - heading * ForwarderJoint * MetreScale;
            Vector2 rear = joint - bogie;
            if (rear.LengthSquared < 1e-8f) return 0;
            float angle = MathF.Atan2(heading.X * rear.Y - heading.Y * rear.X, Vector2.Dot(heading, rear));
            return Math.Clamp(angle, -0.8f, 0.8f);
        }

        // The rear unit's frame: turned by the articulation about the frame joint.
        private static Matrix4 TrailerFrame(Matrix4 placement, float articulation)
        {
            float joint = -ForwarderJoint * MetreScale;
            return Matrix4.CreateTranslation(-joint, 0, 0) * Matrix4.CreateRotationZ(articulation) * Matrix4.CreateTranslation(joint, 0, 0) * placement;
        }

        private void DrawModel(MachineModel m, ForestMachine machine, double position, Matrix4 placement, Matrix4 trailer, float articulation, GraphicsSettings settings, Terrain terrain, WorkAnimationSample work, RigVisualPose displayPose, double workTime, ForesTycoon.Rules.PresentationProfile profile)
        {
            string workEvent = ActorAnimationEvents.Work(machine.Kind, work.State);
            bool workEnabled = workEvent == null || profile.ActorAnimations[workEvent].Enabled;
            workTime = ActorAnimationEvents.Time(profile, workEvent, workTime);
            var model = m.Model;
            // Rest pose, then extra local rotations: wheels roll with the distance driven, the crane works while felling or loading.
            float roll = (float)ActorAnimationEvents.Time(profile, ActorAnimationEvents.Wheels(machine.Kind), position / (0.7 * MetreScale));
            bool working = machine.Kind == ForestMachineKind.Forwarder && work.State is ForestMachineState.Loading or ForestMachineState.Unloading;
            float swing = working ? 0.6f * MathF.Sin((float)workTime * 1.3f) : 0;
            float lift = working ? 0.25f * MathF.Sin((float)workTime * 2.1f) : 0;
            foreach (int i in model.Order)
            {
                var node = model.Nodes[i];
                Matrix4 local = node.Matrix ?? Matrix4.CreateScale(node.Scale) * Matrix4.CreateFromQuaternion(node.Rotation) * Matrix4.CreateTranslation(node.Translation);
                int wheel = Array.IndexOf(m.Wheels, i);
                if (wheel >= 0) local = machine.Kinematics != null ? Matrix4.CreateScale(0) : Matrix4.CreateRotationY(m.LeftWheel[wheel] ? -roll : roll) * local;
                else if (i == m.Crane) local = Matrix4.CreateRotationY(swing) * local;
                else if (i == m.Boom) local = Matrix4.CreateRotationZ(lift) * local;
                else if (i == m.Trailer)
                    // Turn the rear unit about the up axis of its parent (the front frame) at the joint.
                    local = Matrix4.CreateScale(node.Scale) * Matrix4.CreateFromQuaternion(node.Rotation)
                        * Matrix4.CreateRotationY(displayPose == null ? articulation : 0) * Matrix4.CreateTranslation(node.Translation);
                m.Pose.World[i] = node.Parent < 0 ? local : local * m.Pose.World[node.Parent];
            }
            if (work.State == ForestMachineState.Felling && work.ProcessorStem is { } stem)
                DrawProcessorHead(terrain, placement, stem, m, (float)workTime);
            else if (m.Processor.Available && work.State == ForestMachineState.Driving && work.Cargo > 0) {
                var bundle = Vector3.TransformPosition(new Vector3(TimberHandlingPose.CarryCentre, 0, TimberHandlingPose.CarryLift + .36f) * MetreScale, placement);
                m.Processor.Grip(m.Pose, placement, new(bundle, placement.Row0.Xyz, 0), .49f, 0);
            }
            if ((workEnabled || work.Held) && work.CycleDuration > 0)
                DrawCraneTransfer(m, machine, placement, trailer, terrain, work, workTime);
            Matrix4 root = Axis * Matrix4.CreateScale(MetreScale) * placement;
            if (displayPose != null && m.Trailer >= 0 && machine.Kinematics.Profile.Steering == SteeringGeometry.Articulated) {
                Matrix4 rear = Axis * Matrix4.CreateScale(MetreScale) * trailer;
                for (int i = 0; i < m.Pose.World.Length; i++) m.Pose.World[i] *= m.RearNodes[i] ? rear : root;
                root = Matrix4.Identity;
            }
            m.Renderer.Draw(m.Pose, root, settings,
                VehicleRenderer.TakeOutline(), sourceMaterial: true);
        }

        // Stand-in when the licensed models are missing: chassis, cab, crane post and wheels in the machine colours.
        private static void DrawStandIn(ForestMachine machine, Matrix4 placement, Matrix4 trailer)
        {
            bool harvester = machine.Kind == ForestMachineKind.Harvester;
            float s = MetreScale;
            Color body = harvester ? Color.FromArgb(222, 150, 40) : Color.FromArgb(70, 128, 72), tyre = Color.FromArgb(38, 38, 40);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                // Front unit: engine, cab and crane post over two wheels a side.
                Box(placement, new Vector3(-2.0f, -1.2f, 0.6f) * s, new Vector3(2.6f, 1.2f, 1.5f) * s, body);
                Box(placement, new Vector3(0.2f, -1.0f, 1.5f) * s, new Vector3(2.2f, 1.0f, 3.3f) * s, Color.FromArgb(60, 64, 70));
                if (!harvester) Box(placement, new Vector3(-1.2f, -0.3f, 1.5f) * s, new Vector3(-0.6f, 0.3f, 3.6f) * s, Color.FromArgb(200, 200, 196));
                if (machine.Kinematics == null) foreach (float x in new[] { 1.6f, -0.8f })
                    foreach (float y in new[] { -1.3f, 1.3f }) Wheel(placement, new Vector3(x, y, 0.65f) * s, 0.65f * s, 0.35f * s, tyre);
                if (harvester)
                {
                    Box(placement, new Vector3(-3.6f, -1.1f, 0.6f) * s, new Vector3(-2.0f, 1.1f, 1.5f) * s, body);
                    return;
                }
                // Rear unit (articulated): load bed with stakes over a bogie.
                Box(trailer, new Vector3(-8.4f, -1.2f, 0.9f) * s, new Vector3(-2.4f, 1.2f, 1.4f) * s, body);
                foreach (float x in new[] { -8.1f, -5.9f, -3.7f }) {
                    Box(trailer, new Vector3(x - .1f, -1.15f, 1.4f) * s, new Vector3(x + .1f, 1.15f, 2f) * s, Steel);
                    foreach (float y in new[] { -1.15f, 1.15f })
                        Box(trailer, new Vector3(x - 0.08f, y - 0.08f, 1.4f) * s, new Vector3(x + 0.08f, y + 0.08f, 3.9f) * s, Color.FromArgb(52, 54, 58));
                }
                if (machine.Kinematics == null) foreach (float x in new[] { -6.2f, -4.8f })
                    foreach (float y in new[] { -1.3f, 1.3f }) Wheel(trailer, new Vector3(x, y, 0.65f) * s, 0.65f * s, 0.35f * s, tyre);
            });
        }

        private AnimatedGlbModel logModel;
        private AnimatedModelRenderer logRenderer;
        private AnimatedGlbModel.Pose logPose;
        private bool logTried;
        private GraphicsSettings frameSettings;
        /// <param name="diameter">Trunk diameter in metres; 0 draws the nominal 5 m log. Thin wood is drawn as a bundle in the same place.</param>
        private void DrawLog(Matrix4 frame, Vector3 slot, float fraction, float diameter = 0)
        {
            float size = LogBundle.Size(diameter * WorldScale.MetresToWorld * .5f / (.2f * MetreScale), out int count);
            if(!logTried) {
                logTried=true;string path=ContentFiles.Find("Assets/Licensed/log-001.glb");
                if(File.Exists(path)) {logModel=AnimatedGlbModel.Load(path);logRenderer=new AnimatedModelRenderer(logModel);logPose=logModel.CreatePose();logPose.Evaluate(null,0);}
            }
            for (int i = 0; i < count; i++) {
                var at = slot + LogBundle.Offset(count, i) * .2f;
                if(logRenderer!=null) logRenderer.Draw(logPose,Axis*Matrix4.CreateScale(MetreScale * fraction, MetreScale * size, MetreScale * size)*Matrix4.CreateTranslation(at*MetreScale)*frame,frameSettings,sourceMaterial:true);
                else DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads,()=>RoundLog(frame,(at-new Vector3(2.5f*fraction,0,0))*MetreScale,(at+new Vector3(2.5f*fraction,0,0))*MetreScale,.2f*size*MetreScale,0));
            }
        }
        private void DrawCraneTransfer(MachineModel model, ForestMachine machine, Matrix4 front, Matrix4 trailer,
            Terrain terrain, WorkAnimationSample work, double workTime)
        {
            Matrix4 pile;
            if (work.MillPosition is { } yard) pile = MillPile(terrain, yard);
            else {
                StackPlace(terrain.Map, work.StackTile, out var at, out var heading);
                pile = Placement(terrain, at, heading, .8f);
            }
            var grip = TimberHandlingPose.Transfer(work, workTime, front, trailer, pile);
            var lean = work.Held ? TimberSway.Lean(phase => TimberHandlingPose.Transfer(work, workTime, front, trailer, pile, phase).Contact / MetreScale,
                work.TransferPhase(workTime), machine.Tuning.F(Tune.TimberSway), machine.Tuning.F(Tune.TimberSwayDamping)) : default;
            var hung = TimberSway.Hang(grip, lean);
            bool solved = false;
            if (model?.Rig.Available == true) {
                var inverse = front.Inverted();
                Vector3 target = Vector3.TransformPosition(grip.Contact, inverse) / MetreScale;
                float twist = MathF.Atan2(Vector3.Dot(grip.Axis, front.Row1.Xyz), Vector3.Dot(grip.Axis, front.Row0.Xyz));
                model.Rig.Solve(model.Pose, new(target.X, target.Z, -target.Y), grip.Jaw, twist,
                    Vector3.TransformVector(Vector3.TransformVector(new Vector3(lean.Y, -lean.X, 0), inverse), Matrix4.CreateRotationX(-MathF.PI / 2)));
                solved = model.Rig.Error <= .025f;
                if (!solved) {
                    // A long pile may extend past the imported boom. Keep a single continuous telescopic arm.
                    model.Rig.Hide(model.Pose); CraneOutOfReach = true;
                }
                if (machine.Kinematics != null)
                    foreach (int wheel in model.Wheels) model.Pose.World[wheel] = Matrix4.CreateScale(0);
            }
            if (work.ProcessorDrop && model != null) {
                if (model.Processor.Available) model.Processor.Grip(model.Pose, front, hung, .2f, 0);
            } else if (!solved) DrawWorkHead(front, hung, .2f, work.ProcessorDrop);
            if (!work.Held) return;
            Vector3 side = Vector3.Cross(Vector3.UnitZ, hung.Axis).Normalized();
            Matrix4 logFrame = new(new Vector4(hung.Axis, 0), new Vector4(side, 0),
                new Vector4(Vector3.Cross(hung.Axis, side), 0), new Vector4(hung.Contact, 1));
            DrawLog(logFrame, Vector3.Zero, ForwarderLoading.LogFraction(work.HeldVolume, 0), work.LogDiameter);
        }

        private readonly Dictionary<ulong, (ProcessorStem Stem, float Bunk)> movingStems = new();
        private readonly Dictionary<ulong, TimberHandlingPose> groundGrips = new();
        /// <summary>The piece just cut off, on its way from the saw to the pile beside the machine.</summary>
        private readonly Dictionary<ulong, (Vector3 Centre, Vector3 Axis, float Progress)> cutPieces = new();

        private void DrawProcessorHead(Terrain terrain, Matrix4 front, ProcessorStem stem, MachineModel model = null, float time = 0)
        {
            float radius = Math.Max(.09f, stem.Diameter * WorldScale.MetresToWorld / (2 * MetreScale));
            if (!stem.Standing && groundGrips.TryGetValue(stem.Id, out var pickup)) {
                if (model == null) DrawWorkHead(front, pickup, radius, true);
                else if (model.Processor.Available) model.Processor.Grip(model.Pose, front, pickup, radius, stem.FallRemaining > 0 ? 0 : time * 6);
                return;
            }
            Vector3 contact = stem.Point;
            if (terrain.CurvedEstate && terrain.TryGetVisualGround(contact.X, contact.Y, out float z))
                contact.Z = z + (stem.Standing ? ProcessorStem.GripHeight : radius * MetreScale);
            float reach = TimberHandlingPose.Ease((float)(stem.GripTime / ProcessorStem.ReachSeconds));
            float close = TimberHandlingPose.Ease((float)((stem.GripTime - ProcessorStem.ReachSeconds) / ProcessorStem.CloseSeconds));
            if (stem.Standing) {
                var folded = Vector3.TransformPosition(new Vector3(3.6f, 0, 1.2f) * MetreScale, front);
                contact = Vector3.Lerp(folded, contact, reach);
            }
            var axis = stem.Standing ? Vector3.UnitZ : new Vector3(stem.DirectionX, stem.DirectionY, 0);
            const double cuttingStart = ProcessorStem.ReachSeconds + ProcessorStem.CloseSeconds;
            float cut = TimberHandlingPose.Ease((float)((stem.GripTime - cuttingStart) / (ProcessorStem.CutSeconds - cuttingStart)));
            var grip = new TimberHandlingPose(contact, axis, stem.Standing ? (1 - close) * .65f : 0);
            if (model == null) DrawWorkHead(front, grip, radius, true, cut);
            else if (model.Processor.Available) model.Processor.Grip(model.Pose, front, grip, radius, cut * MathF.Tau);
        }

        private static void DrawWorkHead(Matrix4 placement, TimberHandlingPose grip, float radius, bool processor, float cut = 0)
        {
            Vector3 pivot = Vector3.TransformPosition(new Vector3(processor ? 1.85f : -1.3f, 0, 2.5f) * MetreScale, placement);
            Vector3 target = grip.Contact;
            Vector3 axis = grip.Axis;
            // Keep the jaws normal to the wood, including while a vertical stem rotates down.
            Vector3 radial = axis.Xy.LengthSquared < .00001f ? pivot - target : Vector3.UnitZ;
            radial -= axis * Vector3.Dot(radial, axis);
            if (radial.LengthSquared < .00001f) radial = Vector3.Cross(axis, Vector3.UnitY);
            radial.Normalize();
            Vector3 side = Vector3.Cross(axis, radial).Normalized();
            float r = radius * MetreScale;
            Vector3 wrist = target + radial * (r + .32f * MetreScale);
            var shoulder = pivot + placement.Row2.Xyz * ((processor ? 1.55f : .45f) * MetreScale);
            Vector3 elbow = Vector3.Lerp(shoulder, wrist, .48f) + Vector3.UnitZ * (2.4f * MetreScale);
            var steel = Color.FromArgb(52, 63, 65);
            var yellow = Color.FromArgb(214, 144, 40);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                Link(pivot - placement.Row2.Xyz * (.7f * MetreScale), pivot, .22f, steel);
                Link(pivot, shoulder, .21f, yellow);
                Link(shoulder, elbow, .18f, yellow);
                Link(elbow, wrist, .13f, steel);
                Link(Vector3.Lerp(shoulder, elbow, .55f), Vector3.Lerp(elbow, wrist, .33f), .055f, yellow);
                Link(wrist - axis * .13f, wrist + axis * .13f, .14f, yellow);
                if (processor) {
                    var mount = wrist - axis * .13f;
                    var blade = mount - radial * (.32f * MetreScale + 2 * r * cut);
                    Link(mount, blade, .048f, steel);
                    Link(blade - side * (r + .035f), blade + side * (r + .035f), .031f, Color.Silver);
                }
                float open = grip.Jaw * .64f * MetreScale;
                for (int sign = -1; sign <= 1; sign += 2) {
                    Vector3 middle = target + side * (sign * (r + .055f * MetreScale + open));
                    Vector3 tip = target - radial * (r * .96f) + side * (sign * (.45f * r + 1.45f * open));
                    Link(wrist, middle, .075f, steel);
                    Link(middle, tip, .06f, steel);
                    if (processor) {
                        var roller = new Matrix4(new Vector4(side, 0), new Vector4(axis, 0), new Vector4(radial, 0), new Vector4(middle, 1));
                        RoundLogLike(roller, -Vector3.UnitY * .09f, Vector3.UnitY * .09f, .10f * MetreScale, yellow);
                    }
                }
            });
        }

        private static void Link(Vector3 a, Vector3 b, float width, Color color)
        {
            var d = b - a;
            float length = d.Length;
            if (length < .001f) return;
            var x = d / length;
            var y = Vector3.Cross(Math.Abs(x.Z) < .9f ? Vector3.UnitZ : Vector3.UnitY, x).Normalized();
            var frame = new Matrix4(new Vector4(x, 0), new Vector4(y, 0), new Vector4(Vector3.Cross(x, y), 0), new Vector4(a, 1));
            width *= MetreScale;
            Box(frame, new(0, -width, -width), new(length, width, width), color);
        }

        // Round logs between the forwarder's stakes, filling the bunk as the cargo grows.
        private void DrawLoad(float volume, Matrix4 trailer, float diameter)
        {
            for (int i = 0; i < ForwarderLoading.Count(volume); i++) DrawLog(trailer, ForwarderLoading.Slot(i, true), ForwarderLoading.LogFraction(volume, i), diameter);
        }

        /// <summary>The share of the next piece's feeding time in which the last one reaches the pile.</summary>
        private const float PieceRoll = .45f;

        /// <summary>How much of the log now passing through the head has come out, 0-1.</summary>
        internal static float FedPiece(float bunk) => ForwarderLoading.Count(bunk) is var count && count == 0 ? 0
            : ForwarderLoading.LogFraction(bunk, count - 1) is var part && part < 1 ? part : 0;

        // The felled crown is the tree that was cut: a conifer keeps its dark tiers, a broadleaf shows its branches,
        // bare in winter and carrying the season's leaves otherwise.
        private static void StemCrown(in ForestTree tree, Vector3 butt, Vector3 tip, double year)
        {
            var size = tree.Dimensions; var axis = tip - butt; float remaining = axis.Length; axis /= remaining;
            float length = Math.Min(remaining * .92f, size.Height * .55f * WorldScale.MetresToWorld), whole = size.Height * .55f * WorldScale.MetresToWorld;
            tip += axis * (whole * .1f);   // the leader stands out beyond the topmost usable wood
            float radius = Math.Min(size.CrownRadius * .8f * WorldScale.MetresToWorld, .5f * whole);
            bool conifer = tree.Species is ForestSpecies.Spruce or ForestSpecies.Pine or ForestSpecies.Larch;
            var leaf = TreePhenology.At(tree.Species, tree.Seed, year);
            bool bare = leaf == LeafState.Bare;
            var colour = conifer ? Color.FromArgb(38, 70, 40) : leaf switch {
                LeafState.Budding => Color.FromArgb(150, 175, 80), LeafState.Autumn => Color.FromArgb(196, 150, 48),
                LeafState.Falling => Color.FromArgb(170, 105, 45), _ => Color.FromArgb(112, 146, 52) };
            float thick = Math.Max(.03f * WorldScale.MetresToWorld, radius * .035f);
            var u = Vector3.Cross(axis, Math.Abs(axis.Z) < .9f ? Vector3.UnitZ : Vector3.UnitY).Normalized(); var v = Vector3.Cross(u, axis);
            const int tiers = 5, sides = 8;
            for (int t = 0; t < tiers; t++) {
                // Tiers are fixed to the stem and counted from the tip, so they disappear one by one into the head.
                float near = (t + 1.3f) / (tiers + .3f) * whole, far = t / (tiers + .3f) * whole;
                if (near > length) break;
                float w = conifer ? radius * (t + 1) / tiers : radius * MathF.Sin(MathF.PI * (t + 1f) / (tiers + 1));
                Vector3 low = tip - axis * near, high = tip - axis * far;
                if (!conifer || bare) {
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(92, 68, 46));
                    for (int k = 0; k < 4; k++) {
                        float a = (k + t * .37f) * MathF.Tau / 4;
                        Vector3 end = low + (u * MathF.Cos(a) + v * MathF.Sin(a)) * (w * 1.15f) + axis * (w * .6f);
                        Vector3 side = Vector3.Cross(end - low, axis).Normalized() * thick;
                        DynamicPrimitiveBatch.Vertex3(low - side); DynamicPrimitiveBatch.Vertex3(low + side);
                        DynamicPrimitiveBatch.Vertex3(end + side * .4f); DynamicPrimitiveBatch.Vertex3(end - side * .4f);
                    }
                    if (bare) continue;
                }
                for (int i = 0; i < sides; i++) {
                    Vector3 Rim(int k) { float a = (k + t * .5f) * MathF.Tau / sides; return low + (u * MathF.Cos(a) + v * MathF.Sin(a)) * (w * (k % 2 == 0 ? 1 : .8f)); }
                    Vector3 a0 = Rim(i), a1 = Rim((i + 1) % sides == 0 ? 0 : i + 1);
                    float light = .85f + .3f * Math.Max(-.8f, Vector3.Dot(((a0 + a1) * .5f - low).Normalized(), Vector3.UnitZ));
                    DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(colour.R * light), (int)(colour.G * light), (int)(colour.B * light)));
                    DynamicPrimitiveBatch.Vertex3(a0); DynamicPrimitiveBatch.Vertex3(a1); DynamicPrimitiveBatch.Vertex3(high); DynamicPrimitiveBatch.Vertex3(high);
                    DynamicPrimitiveBatch.Vertex3(a1); DynamicPrimitiveBatch.Vertex3(a0); DynamicPrimitiveBatch.Vertex3(low); DynamicPrimitiveBatch.Vertex3(low);
                }
            }
        }

        private void DrawProcessorLoad(float volume, Matrix4 chassis, ulong? feeding, Func<int, float> diameter)
        {
            int count = ForwarderLoading.Count(volume);
            if (feeding != null && count > 0 && ForwarderLoading.LogFraction(volume, count - 1) < 1) count--;
            for (int i = 0; i < count; i++) {
                var slot = TimberHandlingPose.ProcessorSlot(i);
                if (i == count - 1 && feeding is { } stem && cutPieces.TryGetValue(stem, out var piece)) {
                    // It drops from the head, turns and rolls up to the others.
                    float t = TimberHandlingPose.Ease(piece.Progress);
                    var rest = chassis.Row0.Xyz;
                    if (Vector3.Dot(rest, piece.Axis) < 0) rest = -rest;
                    var axis = Vector3.Lerp(piece.Axis, rest, t).Normalized();
                    var side = Vector3.Cross(Vector3.UnitZ, axis).Normalized();
                    var centre = Vector3.Lerp(piece.Centre, Vector3.TransformPosition(slot * MetreScale, chassis), t)
                        + Vector3.UnitZ * (.35f * MetreScale * MathF.Sin(MathF.PI * t));
                    DrawLog(new(new Vector4(axis, 0), new Vector4(side, 0), new Vector4(Vector3.Cross(axis, side), 0), new Vector4(centre, 1)), Vector3.Zero, 1, diameter(i));
                    continue;
                }
                DrawLog(chassis, slot, ForwarderLoading.LogFraction(volume, i), diameter(i));
            }
        }

        // Stack sites (sarangok): an empty one shows its marking stakes, a filled one its round logs.
        private void DrawPiles(Terrain terrain, ForestryLogistics logistics, TimberInventory inventory)
        {
            movingStems.Clear();
            groundGrips.Clear();
            cutPieces.Clear();
            foreach (var m in logistics.Machines)
                if (m.WorkPresentation.Current is { State: ForestMachineState.Felling, ProcessorStem: { Standing: false } stem })
                    movingStems[stem.Id] = (stem, m.WorkPresentation.Current.Value.BunkVolume);
            terrain.VisitGroundTimber(logistics.Forest, (tile, patch) => DrawGroundTimber(terrain, tile, patch, logistics.Forest.ForestYear));
            if (inventory == null) {
                foreach (var stack in logistics.Stacks) DrawStack(stack.Tile, stack.Volume);
            } else {
                foreach (var stack in inventory.Stacks) DrawStack(stack.Key, stack.Value);
            }
            foreach (var mill in logistics.Mills) {
                double stock = inventory == null ? mill.Stock : inventory.Mills.GetValueOrDefault(mill.TileId).Stock;
                if (stock <= .0001) continue;
                DrawPile(MillPile(terrain, mill.Position), (float)stock, mill.LogDiameter, mill.TileId, yard: true);
            }
            void DrawStack(int tile, float volume)
            {
                if (ForwarderLoading.Count(volume) > 0) Stack(terrain, tile, volume, logistics.StackAt(tile)?.Grades.Total.MeanDiameter ?? 0);
                else StackStakes(terrain, tile);
            }
        }

        private static Matrix4 MillPile(Terrain terrain, Vector3 position) =>
            TimberFrames.Yard(terrain.Map, position);

        private void DrawGroundTimber(Terrain terrain, Tile tile, ForestTreeStore.Patch patch, double year)
        {
            var map = terrain.Map;
            if (patch.Logs?.Count > 0)
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    foreach (var log in patch.Logs) {
                        var (butt, tip, radius) = map.GroundLogPlacement(tile, log);
                        if (terrain.CurvedEstate) {
                            if (terrain.TryGetVisualGround(butt.X,butt.Y,out float baseZ)) butt.Z = baseZ+radius;
                            if (terrain.TryGetVisualGround(tip.X,tip.Y,out float endZ)) tip.Z = endZ+radius;
                        }
                        if (movingStems.TryGetValue(log.Tree.Id, out var moving) && tip != butt) {
                            var stem = moving.Stem;
                            if (stem.FallRemaining > 0) {
                                if (terrain.CurvedEstate && terrain.TryGetVisualGround(stem.X, stem.Y, out float z))
                                    stem = stem with { Z = z + ProcessorStem.GripHeight };
                                (butt, tip) = TimberHandlingPose.Falling(stem, butt, tip, radius);
                            }
                            var along = (tip - butt).Normalized();
                            float offset = Math.Min((tip - butt).Length * .5f, Math.Max(.05f, ProcessorStem.GripHeight - radius));
                            groundGrips[stem.Id] = new(butt + along * offset, along, 0);
                            // The head strips the branches: they stay only on the part it has not reached.
                            StemCrown(log.Tree, butt, tip, year);
                            // The piece being measured off comes out behind the head, until it is cut and laid on the pile.
                            if (stem.FallRemaining <= 0) {
                                float fed = FedPiece(moving.Bunk);
                                // Only a piece this stem has finished rolls away; one carried over from the last tree already lies there.
                                if (fed < PieceRoll && ForestTree.Volume(log.Tree.Dimensions) - log.Volume > fed * ForwarderLoading.LogVolume + .001f)
                                    cutPieces[stem.Id] = (butt - along * (2.5f * MetreScale), along, fed / PieceRoll);
                                butt -= along * (fed * 5 * MetreScale);
                            }
                        }
                        if (tip != butt) RoundLog(Matrix4.Identity, butt, tip, radius, unchecked((int)log.Tree.Seed), .4f);
                    }
                });
            if (patch.UnattributedTimber > 0) {
                map.TryGetTileCenter(tile.Id, out var centre);
                if (terrain.CurvedEstate && terrain.TryGetVisualGround(centre.X,centre.Y,out float z)) centre.Z = z;
                DrawPile(Matrix4.CreateTranslation(centre), patch.UnattributedTimber, 0, tile.Id);
            }
        }

        // Four orange-topped stakes mark where the stack will rise.
        private static void StackStakes(Terrain terrain, int tile)
        {
            StackPlace(terrain.Map, tile, out Vector2 at, out Vector2 heading);
            Matrix4 placement = Placement(terrain, at, heading, 0.8f);
            float s = MetreScale;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (float x in new[] { -2.7f, 8.1f })
                    foreach (float y in new[] { -1.45f, 1.45f })
                        ModelParts.Put(Matrix4.CreateScale(s) * Matrix4.CreateTranslation(x * s, y * s, 0) * placement, "stack-stake");
            });
        }

        /// <summary>Where a stack stands on its tile: along the trail through it (set off to one side), or along the
        /// network beside it.</summary>
        internal static Vector2 NetworkHeading(TerrainMap map, int tile, Vector2 preferred) =>
            TimberFrames.NetworkHeading(map, tile, preferred);

        internal static void StackPlace(TerrainMap map, int tile, out Vector2 at, out Vector2 heading) =>
            TimberFrames.StackPlace(map, tile, out at, out heading);

        private void Stack(Terrain terrain, int tile, float volume, float diameter)
        {
            StackPlace(terrain.Map, tile, out Vector2 at, out Vector2 heading);
            Matrix4 placement = Placement(terrain, at, heading, 0.8f);
            DrawPile(placement, volume, diameter, tile);
        }

        // Whole piles of the model library: size in metres (length, width, height), trunk diameter and the middle of the base.
        internal static readonly (string File, float Length, float Width, float Height, float Diameter)[] PileShapes = {
            ("logs_006.glb", 5.4f, 5.35f, 3.84f, .78f), ("logs_007.glb", 5.4f, 4.32f, 2.46f, .87f), ("logs_008.glb", 10.09f, 6.68f, 3.28f, .775f),
            ("logs_011.glb", 8.76f, 3.75f, 2.5f, .435f), ("logs_013.glb", 8.31f, 4.01f, 2.9f, .465f), ("logs_014.glb", 8.44f, 7.14f, 2.54f, .45f),
            ("logs_015.glb", 8.79f, 12.76f, 3.89f, .46f) };
        private sealed record PileModel(AnimatedModelRenderer Renderer, AnimatedGlbModel.Pose Pose, Vector3 Base);
        private readonly PileModel[] pileModels = new PileModel[PileShapes.Length];
        private readonly bool[] pilesTried = new bool[PileShapes.Length];
        internal static string PilePath(int shape) => ContentFiles.Find("Assets/Licensed/" + PileShapes[shape].File);
        private const int BayLogs = 21;

        /// <summary>The pile shape for a finished bay: its trunks as thick as the felled trees, about as wide as a bay; the seed varies equals.</summary>
        internal static int PileShape(float diameter, int seed, out float across)
        {
            float trunk = (diameter > 0 ? diameter * WorldScale.MetresToWorld / MetreScale : .4f), best = float.MaxValue;
            float Misfit(int i) { float k = trunk / PileShapes[i].Diameter; return Math.Abs(MathF.Log(PileShapes[i].Width * k / 2.5f)) + .5f * Math.Abs(MathF.Log(PileShapes[i].Height * k / 1.9f)); }
            for (int i = 0; i < PileShapes.Length; i++) best = Math.Min(best, Misfit(i));
            int chosen = -1; uint pick = uint.MaxValue;
            for (int i = 0; i < PileShapes.Length; i++) {
                uint draw = unchecked((uint)(seed * 73856093 ^ (i + 1) * 19349663)) * 2654435761u;
                if (Misfit(i) <= best + .25f && (chosen < 0 || draw < pick)) { chosen = i; pick = draw; }
            }
            // Never wider than the bay's own ground, so neighbours and the road stay clear.
            across = Math.Min(trunk / PileShapes[chosen].Diameter, 2.55f / PileShapes[chosen].Width);
            return chosen;
        }

        /// <summary>The model of one pile shape, uploaded when a finished bay first needs it; null when it is not installed.</summary>
        private PileModel Pile(int shape)
        {
            if (pilesTried[shape]) return pileModels[shape];
            pilesTried[shape] = true;
            if (!File.Exists(PilePath(shape))) return null;
            var model = AnimatedGlbModel.Load(PilePath(shape)); var pose = model.CreatePose(); pose.Evaluate(null, 0);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var mesh in model.Meshes)
                for (int v = 0; v < mesh.Vertices.Length; v += 16) {
                    var p = Vector3.TransformPosition(new Vector3(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]), pose.World[mesh.Node]);
                    lo = Vector3.ComponentMin(lo, p); hi = Vector3.ComponentMax(hi, p);
                }
            return pileModels[shape] = new(new AnimatedModelRenderer(model), pose, new((lo.X + hi.X) * .5f, lo.Y, (lo.Z + hi.Z) * .5f));
        }

        private void DrawPile(Matrix4 placement, float volume, float diameter, int seed, bool yard = false)
        {
            int count = Math.Min(126, ForwarderLoading.Count(volume)), first = 0;
            // Finished bays are whole models; the bay the cranes work on keeps its separate logs.
            for (int bay = 0; bay < (count - 1) / BayLogs; bay++, first += BayLogs) {
                int shape = PileShape(diameter, seed + bay, out float across);
                if (Pile(shape) is not { } pile) break;
                pile.Renderer.Draw(pile.Pose, Matrix4.CreateTranslation(-pile.Base) * Axis * Matrix4.CreateScale(5 / PileShapes[shape].Length * MetreScale, across * MetreScale, across * MetreScale)
                    * Matrix4.CreateTranslation((ForwarderLoading.Slot(first, false, yard) - ForwarderLoading.Slot(0, false)) * MetreScale) * placement, frameSettings, sourceMaterial: true);
            }
            for(int i=first;i<count;i++) DrawLog(placement, ForwarderLoading.Slot(i, false, yard), ForwarderLoading.LogFraction(volume, i), diameter);
        }

        /// <summary>A round log: an eight-sided bark mantle with light cut ends, from <paramref name="a"/> to <paramref name="b"/>.</summary>
        internal static void RoundLog(Matrix4 frame, Vector3 a, Vector3 b, float radius, int seed, float taper = 1)
        {
            Vector3 axis = (b - a).Normalized();
            Vector3 u = Vector3.Cross(axis, Vector3.UnitZ).LengthSquared > 1e-6f ? Vector3.Cross(axis, Vector3.UnitZ).Normalized() : Vector3.UnitY;
            Vector3 v = Vector3.Cross(u, axis);
            Vector3 P(Vector3 p) => Vector3.TransformPosition(p, frame);
            Color bark = (seed % 3) switch { 0 => Color.FromArgb(112, 70, 46), 1 => Color.FromArgb(102, 64, 42), _ => Color.FromArgb(122, 78, 52) };
            Color wood = (seed % 2) == 0 ? Color.FromArgb(230, 158, 120) : Color.FromArgb(218, 146, 108);
            const int Sides = 8;
            for (int i = 0; i < Sides; i++)
            {
                float a0 = i * MathF.Tau / Sides, a1 = (i + 1) * MathF.Tau / Sides;
                Vector3 o0 = (u * MathF.Cos(a0) + v * MathF.Sin(a0)) * radius, o1 = (u * MathF.Cos(a1) + v * MathF.Sin(a1)) * radius;
                // Faces toward the sky are lighter: simple shading without normals.
                float light = 0.75f + 0.3f * Vector3.Dot(((o0 + o1) * 0.5f).Normalized(), Vector3.UnitZ);
                DynamicPrimitiveBatch.Color4(Color.FromArgb((int)Math.Min(255, bark.R * light), (int)Math.Min(255, bark.G * light), (int)Math.Min(255, bark.B * light)));
                DynamicPrimitiveBatch.Vertex3(P(a + o0)); DynamicPrimitiveBatch.Vertex3(P(b + o0 * taper));
                DynamicPrimitiveBatch.Vertex3(P(b + o1 * taper)); DynamicPrimitiveBatch.Vertex3(P(a + o1));
            }
            DynamicPrimitiveBatch.Color4(wood);
            float rim = radius;
            foreach (var end in new[] { a, b }) {
                for (int i = 0; i < Sides; i += 2)
                {
                    float a0 = i * MathF.Tau / Sides, a1 = (i + 1) * MathF.Tau / Sides, a2 = (i + 2) * MathF.Tau / Sides;
                    // The cut face meets the bark ring exactly: an offset cap leaves a seam to look into.
                    Vector3 c = end;
                    DynamicPrimitiveBatch.Vertex3(P(c));
                    DynamicPrimitiveBatch.Vertex3(P(c + (u * MathF.Cos(a0) + v * MathF.Sin(a0)) * rim));
                    DynamicPrimitiveBatch.Vertex3(P(c + (u * MathF.Cos(a1) + v * MathF.Sin(a1)) * rim));
                    DynamicPrimitiveBatch.Vertex3(P(c + (u * MathF.Cos(a2) + v * MathF.Sin(a2)) * rim));
                }
                rim = radius * taper;
            }
        }

        private static void Wheel(Matrix4 frame, Vector3 centre, float radius, float halfWidth, Color colour) =>
            RoundLogLike(frame, centre - Vector3.UnitY * halfWidth, centre + Vector3.UnitY * halfWidth, radius, colour);

        internal static void RoundLogLike(Matrix4 frame, Vector3 a, Vector3 b, float radius, Color colour)
        {
            Vector3 P(Vector3 p) => Vector3.TransformPosition(p, frame);
            const int Sides = 8;
            DynamicPrimitiveBatch.Color4(colour);
            for (int i = 0; i < Sides; i++)
            {
                float a0 = i * MathF.Tau / Sides, a1 = (i + 1) * MathF.Tau / Sides;
                Vector3 o0 = new(MathF.Cos(a0) * radius, 0, MathF.Sin(a0) * radius), o1 = new(MathF.Cos(a1) * radius, 0, MathF.Sin(a1) * radius);
                DynamicPrimitiveBatch.Vertex3(P(a + o0)); DynamicPrimitiveBatch.Vertex3(P(b + o0));
                DynamicPrimitiveBatch.Vertex3(P(b + o1)); DynamicPrimitiveBatch.Vertex3(P(a + o1));
            }
            // Both sides closed with a darker hub, so a wheel is a disc and not a tube.
            DynamicPrimitiveBatch.Color4(Color.FromArgb(colour.A, colour.R * 3 / 4, colour.G * 3 / 4, colour.B * 3 / 4));
            foreach (var end in new[] { a, b })
                for (int i = 0; i < Sides; i += 2)
                {
                    float a0 = i * MathF.Tau / Sides, a1 = (i + 1) * MathF.Tau / Sides, a2 = (i + 2) * MathF.Tau / Sides;
                    DynamicPrimitiveBatch.Vertex3(P(end));
                    DynamicPrimitiveBatch.Vertex3(P(end + new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0)) * radius));
                    DynamicPrimitiveBatch.Vertex3(P(end + new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1)) * radius));
                    DynamicPrimitiveBatch.Vertex3(P(end + new Vector3(MathF.Cos(a2), 0, MathF.Sin(a2)) * radius));
                }
        }

        // Shared, muted diorama palette for the industrial buildings and their construction sites.
        private static readonly Color Apron = Color.FromArgb(150, 141, 120), Concrete = Color.FromArgb(176, 170, 156),
            Plaster = Color.FromArgb(212, 200, 168), Brick = Color.FromArgb(150, 92, 72), Slate = Color.FromArgb(78, 88, 86),
            Lumber = Color.FromArgb(166, 120, 76), Steel = Color.FromArgb(132, 138, 136), SafetyOrange = Color.FromArgb(222, 132, 52);

        /// <summary>
        /// A construction site on the 2x2 plot: fenced apron and foundation; without materials an empty, marked delivery bay;
        /// once supplied the walls rise inside scaffolding with <paramref name="progress"/> (0-1) and the roof trusses close last.
        /// </summary>
        internal static void DrawWorks(Vector3 position, float tile, bool supplied, float progress = 0)
        {
            var frame = Matrix4.CreateScale(tile) * Matrix4.CreateTranslation(position);
            progress = supplied ? Math.Clamp(progress, 0, 1) : 0;
            const float Wall = .48f;
            Vector3 lo = new(-.8f, -.42f, .045f), hi = new(.68f, .58f, .045f);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                Box(frame, new(-.9f, -.86f, .01f), new(.9f, .86f, .045f), Apron);
                Box(frame, new(lo.X - .03f, lo.Y - .03f, .045f), new(hi.X + .03f, hi.Y + .03f, .07f), Concrete);
                // Site fence: posts with an orange rail, open toward the access side (-Y).
                for (float x = -.86f; x <= .87f; x += .215f) {
                    Box(frame, new(x, .82f, .04f), new(x + .02f, .84f, .16f), Lumber);
                    if (x < -.4f || x > .3f) Box(frame, new(x, -.84f, .04f), new(x + .02f, -.82f, .16f), Lumber);
                }
                for (float y = -.84f; y <= .83f; y += .21f)
                    foreach (float x in new[] { -.88f, .86f }) Box(frame, new(x, y, .04f), new(x + .02f, y + .02f, .16f), Lumber);
                Box(frame, new(-.88f, .82f, .12f), new(.88f, .835f, .135f), SafetyOrange);
                foreach (float x in new[] { -.88f, .86f }) Box(frame, new(x, -.84f, .12f), new(x + .015f, .84f, .135f), SafetyOrange);
                if (!supplied) {
                    Box(frame, new(-.3f, -.78f, .045f), new(.2f, -.52f, .05f), Color.FromArgb(196, 182, 140));
                    foreach (float x in new[] { -.3f, .18f }) foreach (float y in new[] { -.78f, -.54f })
                        Box(frame, new(x, y, .05f), new(x + .02f, y + .02f, .14f), SafetyOrange);
                    return;
                }
                // Remaining material: a lumber stack and a brick pallet that shrink as the walls rise.
                float left = 1 - progress;
                if (left > .02f) {
                    Box(frame, new(-.82f, -.8f, .045f), new(-.42f, -.58f, .045f + .14f * left), Lumber);
                    Box(frame, new(.32f, -.8f, .045f), new(.5f, -.62f, .07f), Color.FromArgb(120, 100, 76));
                    Box(frame, new(.33f, -.79f, .07f), new(.49f, -.63f, .07f + .1f * left), Brick);
                }
                float h = .07f + Wall * Math.Min(1, progress / .8f);
                Box(frame, new(lo.X, lo.Y, .07f), new(hi.X, lo.Y + .04f, h), Plaster);
                Box(frame, new(lo.X, hi.Y - .04f, .07f), new(hi.X, hi.Y, h), Plaster);
                Box(frame, new(lo.X, lo.Y, .07f), new(lo.X + .04f, hi.Y, h), Plaster);
                Box(frame, new(hi.X - .04f, lo.Y, .07f), new(hi.X, hi.Y, h), Plaster);
                // Scaffolding one lift above the wall crown.
                float sh = Math.Min(.62f, h + .08f);
                for (float x = lo.X - .06f; x <= hi.X + .07f; x += .245f)
                    foreach (float y in new[] { lo.Y - .07f, hi.Y + .05f }) Box(frame, new(x, y, .07f), new(x + .015f, y + .015f, sh), Steel);
                for (float z = .2f; z < sh; z += .16f)
                    foreach (float y in new[] { lo.Y - .07f, hi.Y + .05f }) {
                        Box(frame, new(lo.X - .06f, y, z), new(hi.X + .08f, y + .015f, z + .012f), Steel);
                        Box(frame, new(lo.X - .06f, y - .04f, z), new(hi.X + .08f, y + .055f, z + .008f), Lumber);
                    }
                // Roof trusses over the last fifth of the work.
                if (progress > .8f) {
                    float roof = (progress - .8f) / .2f;
                    for (float x = lo.X; x <= lo.X + (hi.X - lo.X) * roof; x += .185f)
                        ModelParts.Put(Matrix4.CreateTranslation(x + .0125f, (lo.Y + hi.Y) / 2, h) * frame, "roof-truss");
                }
            });
        }

        /// <summary>Paper mill (plaster halls, pulp silos) or biomass power plant (brick boiler house, stack, chip heap). A source plant without its library model borrows one of the two.</summary>
        internal static void DrawIndustrialBuilding(Sawmill plant, float tile)
        {
            var frame = Matrix4.CreateScale(tile) * Matrix4.CreateTranslation(plant.Position);
            if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(plant.Position, tile * 2)) return;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                ModelParts.Put(frame, plant.Kind is ForestIndustry.PowerPlant or ForestIndustry.CoalMine ? "power-plant" : "paper-mill"));
        }

        public void Dispose()
        {
            foreach (var m in models) m?.Dispose();
            foreach (var pile in pileModels) pile?.Renderer.Dispose();
            logRenderer?.Dispose(); logRenderer=null;logModel=null;logPose=null;logTried=false;
            bound.Dispose(); depotModel?.Dispose(); depotModel = null; cabinModel?.Dispose(); cabinModel = null; depotTried = false;
            foreach (var model in new[] { loaderModel, forkliftModel, dozerModel, tipperModel, coneModel }) model?.Dispose();
            loaderModel = forkliftModel = dozerModel = tipperModel = coneModel = null; yardTried = false;
            Array.Clear(models); Array.Clear(pileModels); Array.Clear(pilesTried);
            loadedModels = null;
        }
    }
}
