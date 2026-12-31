using System;
using static ForesTycoon.VehicleCargoGeometry;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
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
            internal Matrix4[] WheelBind;
            internal bool[] RearNodes;
            internal Vector3 SourceJoint, ParkedMin, ParkedMax;
            internal float FrontAxleX, RearAxleX, Track = 2.5f, WheelRadius = .7f;
            internal int Trailer = -1;
            internal void Dispose() => Renderer?.Dispose();
            void IDisposable.Dispose() => Dispose();
        }

        // One per machine kind, then the skidding tractor, which is a forwarder in everything but its looks.
        private readonly MachineModel[] models = new MachineModel[3];
        private const int SkidderModel = 2;
        private OwnSkidder ownSkidder;
        private string loadedModels;

        private static MachineModel Load(string kind, ForesTycoon.Rules.PresentationProfile profile)
        {
            var model = MachineModelFile.Load(kind, profile);
            if (model == null) return null;
            var wheels = new List<int>(); var left = new List<bool>();
            int trailer = -1;
            for (int i = 0; i < model.Nodes.Length; i++)
            {
                string name = model.Nodes[i].Name ?? "";
                if (name.StartsWith("wheel", StringComparison.Ordinal)) { wheels.Add(i); left.Add(name.EndsWith(".L", StringComparison.Ordinal)); }
                else if (name == "trailer") trailer = i;
            }
            var result = new MachineModel { Model = model, Renderer = new AnimatedModelRenderer(model) { Crafted = true }, Pose = model.CreatePose(),
                Rig = new ForwarderCraneRig(model), Processor = new ProcessorHeadRig(model), Wheels = wheels.ToArray(), LeftWheel = left.ToArray(), Trailer = trailer,
                RearNodes = new bool[model.Nodes.Length] };
            result.Pose.Evaluate(null, 0);
            (result.ParkedMin, result.ParkedMax) = ImportedSceneAsset.Bounds(model, result.Pose, Axis * Matrix4.CreateScale(MetreScale));
            if (trailer >= 0) result.SourceJoint = result.Pose.World[trailer].Row3.Xyz;
            for (int i = 0; i < model.Nodes.Length; i++)
                for (int p = i; p >= 0; p = model.Nodes[p].Parent)
                    if (p == trailer && trailer >= 0) { result.RearNodes[i] = true; break; }
            float front = 0, rear = 0, track = 0, height = 0; int fronts = 0, rears = 0;
            result.WheelBind = wheels.ConvertAll(i => result.Pose.World[i] * Axis * Matrix4.CreateScale(MetreScale)).ToArray();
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
            if (path.Length == 0) return false;
            int k = Math.Clamp((int)Math.Round(position), 0, path.Length - 1);
            if (!map.TryGetTileCenter(path[k], out Vector3 centre)) return false;
            for (int i = Math.Max(0, k - 1); i <= Math.Min(path.Length - 1, k + 1); i++)
                if (!map.IsValidTileId(path[i])) return false;
            PlanPoint Point(int i) => MachineGuide.Tile(map, path[i]);
            var sample = MachineGuide.Sample(Point, path.Length, position);
            point = position == k && !MachineGuide.Corner(path, k) ? centre.Xy :
                new((float)sample.Point.X * MetreScale, (float)sample.Point.Y * MetreScale);
            heading = new((float)Math.Cos(sample.Yaw), (float)Math.Sin(sample.Yaw));
            return true;
        }

        private readonly BoundSceneModels bound = new();
        private ImportedSceneAsset depotModel, cabinModel;
        private bool depotTried;

        // Centre the whole machine, including the rear bogie, instead of its steering joint.
        internal static Matrix4 ParkedFrame(Vector3 min, Vector3 max, Vector3 bay)
        {
            var centre = (min + max) * .5f;
            centre.Z = min.Z;
            return Matrix4.CreateTranslation(bay - centre);
        }

        private void DrawDepots(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, ForesTycoon.Rules.PresentationProfile profile, float alpha, WorldPresentationFrame frame)
        {
            if (logistics.Depots.Count == 0) return;
            double wheelScale = ActorAnimationEvents.Time(profile, "truck.wheels", 1);
            float tile = terrain.Map.TileWidth;
            if (!depotTried)
            {
                depotTried = true;
                if (File.Exists(ContentFiles.Find("Assets/Licensed/depot.glb")))
                    depotModel = new ImportedSceneAsset(ContentFiles.Find("Assets/Licensed/depot.glb"), DioramaScale.DepotHallWidth);
                cabinModel = WorldContentRenderer.LoadLocal("cabin_002.glb", DioramaScale.CabinWidth);
            }
            foreach (var depot in logistics.Depots)
            {
                float angle = depot.YardAngle(terrain.Map);
                if (RenderDevice.ObjectVisible(depot.Position, tile * 3))
                {
                    var rotation = Matrix4.CreateRotationZ(angle);
                    float back = depot.Compact ? .53f : 1.02f;
                    Vector3 hall = depot.Position + Vector3.TransformVector(new Vector3(depot.Compact ? 0 : tile * .02f, tile * back, .02f), rotation);
                    if (depot.Hall != null) { }
                    else if (bound.Draw(profile, ForesTycoon.Rules.SceneModels.Depot, hall, new Vector2(DioramaScale.DepotHallWidth, 7.5f * MetreScale), settings, angle) > 0) { }
                    else if (depotModel != null) { using var state = depotModel.BeginBatch(); depotModel.Draw(rotation * Matrix4.CreateTranslation(hall), settings, state); }
                    else
                    {
                        Matrix4 shed = Matrix4.CreateScale(DioramaScale.DepotHallWidth * .5f) * rotation * Matrix4.CreateTranslation(hall);
                        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => ModelParts.Put(shed, "depot-shed"));
                    }
                    // The crew's cabin in the yard's corner, clear of the parking bays.
                    if (cabinModel != null && depot.Hall == null && !depot.Compact) { using var state = cabinModel.BeginBatch(); cabinModel.Draw(Matrix4.CreateTranslation(-tile * 1.08f, tile * back, .02f) * rotation * Matrix4.CreateTranslation(depot.Position), settings, state); }
                }
                foreach (var truck in logistics.Trucks)
                {
                    if (truck.Home != depot || truck.Phase != TruckPhase.Parked && truck.Vehicle?.AtDepotGate != true && !truck.Parking) continue;
                    int bay = logistics.ParkingBay(truck);
                    if (bay < 0) break;
                    SetKind(SurfaceKind.Vehicle);
                    VehicleRenderer.DrawParked(terrain, depot.ParkingBay(terrain.Map, bay), angle - MathF.PI / 2, truck, alpha,
                        frame, logistics.Vehicles?.Spec ?? logistics.Tuning.Truck, wheelScale, profile);
                    SetKind(SurfaceKind.Structure);
                }
            }
        }

        private ImportedSceneAsset loaderModel, forkliftModel, cartModel, dozerModel, tipperModel;
        private bool yardTried;
        // Clear places of the sawmill yard, in tiles from its middle with -Y towards the road: the loader by the kilns, the others on the drive.
        internal static readonly Vector2 LoaderSpot = new(.32f, -.38f), ForkliftSpot = new(-.73f, -.48f), CartSpot = new(-.73f, -.75f);

        internal static bool TryRoadBuilder(TerrainMap map, Effects.RoadWork road, float at, out Matrix4 frame)
        {
            frame = default;
            var path = road.Tiles;
            float margin = path.Length == 1 ? .25f : 0;
            if (at < -margin || at > road.Last + margin) return false;
            int k = (int)Math.Round(at);
            // Keep the entire work vehicle off a missing surface, a rail crossing or an occupied tile.
            for (int i = Math.Max(0, k - 1); i <= Math.Min(path.Length - 1, k + 1); i++) {
                int id = path[i];
                if (!map.IsRoadTile(id)) return false;
                if (Math.Abs(i - at) <= .8f && (map.IsRail(id) || map.HasMobileObject(id))) return false;
            }
            if (!TrySample(map, path, at, out var point, out var direction)) return false;
            if (path.Length == 1) {
                direction = TimberFrames.NetworkHeading(map, path[0], direction);
                point += direction * (at * map.TileWidth);
            }
            frame = TimberFrames.Surface(map, point, direction, 2.5f * MetreScale);
            return true;
        }

        private sealed class LoaderState { internal Vector3 At, Rest, Grip, Lag; internal float Yaw, Driven, Opening; internal bool Busy; }
        private readonly Dictionary<int, LoaderState> loaders = new();
        private OwnCrane landingLoader, pedestalCrane;
        private readonly StandMachines standMachines = new();
        private AnimatedGlbModel.Pose weighbridge;
        private AnimatedModelRenderer weighbridgeRenderer;
        private bool landingLoaderTried, standsTried;
        private double loaderClock = double.NaN;

        /// <summary>The loaders of the landings, and those of the plants that unload trucks without a crane. They drive to the truck and follow its lift.</summary>
        private void DrawLoaders(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, double seconds)
        {
            var served = VehicleRenderer.Served;
            if (served.Count == 0 && loaders.Count == 0 && !logistics.Stacks.Exists(s => s.Loader) && !logistics.Mills.Exists(Unloads)) return;
            if (!landingLoaderTried) {
                landingLoaderTried = true;
                landingLoader = OwnCrane.Load("loader-landing.glb", "upper", whole: true); pedestalCrane = OwnCrane.Load("loader-pedestal.glb", "upper", whole: true);
            }
            if (landingLoader == null || pedestalCrane == null) return;
            float dt = double.IsNaN(loaderClock) ? 0 : (float)Math.Clamp(seconds - loaderClock, 0, .5);
            loaderClock = seconds;
            foreach (int gone in loaders.Keys.Where(tile => logistics.StackAt(tile)?.Loader != true && logistics.MillAt(tile) == null).ToArray()) loaders.Remove(gone);
            foreach (var stack in logistics.Stacks) if (stack.Loader) Draw(stack.Tile);
            // shortcut: without a receiving lane a plant's loader appears with the first truck it unloads; such plants are of older saves only.
            foreach (int tile in served.Keys.Concat(loaders.Keys).Concat(logistics.Mills.Where(Unloads).Select(m => m.TileId)).Distinct().ToArray()) if (logistics.StackAt(tile) == null) Draw(tile);

            static bool Unloads(Sawmill mill) => mill.Lane != null && mill.TakesWood && mill.Works is not { Operational: false };

            void Draw(int tile)
            {
                var plant = logistics.MillAt(tile) is { Lane: not null } mill ? mill : null;
                var pedestal = plant != null ? logistics.Pedestal(plant) : null;
                bool column = pedestal != null, siding = logistics.StackAt(tile)?.Siding != null;
                bool busy = served.TryGetValue(tile, out var lift);
                bool fresh = !loaders.TryGetValue(tile, out var state);
                Vector3 to; float yaw;
                if (busy) {
                    to = Vector3.TransformPosition(lift.Post, lift.Frame);
                    yaw = MathF.Atan2(lift.Frame.Row0.Y, lift.Frame.Row0.X);
                } else if (!fresh) {
                    (to, yaw) = (state.Rest, state.Yaw);
                } else if (plant != null) {
                    var stand = TimberFrames.Stand(terrain.Map, plant);
                    to = pedestal is { } foot ? new(foot.X, foot.Y, stand.Row3.Z) : Vector3.TransformPosition(new(9, -5.6f, 0), stand);
                    yaw = MathF.Atan2(stand.Row0.Y, stand.Row0.X);
                } else {
                    // Between the road and the pile, beside its middle.
                    var pile = TimberFrames.Stack(terrain.Map, tile);
                    to = Vector3.TransformPosition(new Vector3(siding ? -4.3f : 2.7f, -6.6f, 0) * MetreScale, pile);
                    yaw = MathF.Atan2(pile.Row0.Y, pile.Row0.X);
                }
                if (fresh) loaders[tile] = state = new() { At = to, Yaw = yaw, Rest = to };
                // A truck that turns round at the landing swings over the place beside its cab, so the loader backs off behind it.
                // On a receiving lane or siding it waits ahead, clear of the trucks that use their own crane.
                if (busy && (plant != null || siding)) state.Rest = column ? to : to + Vector3.Normalize(lift.Frame.Row0.Xyz) * 7 * MetreScale;
                else if (busy) state.Rest = logistics.StackAt(tile) == null ? to : to - Vector3.Normalize(lift.Frame.Row0.Xyz) * 7 * MetreScale;
                var way = to.Xy - state.At.Xy;
                float step = Math.Min(way.Length, 3 * MetreScale * dt);
                bool moving = way.Length > .1f * MetreScale;
                if (way.Length > 0) state.At.Xy += way * (step / way.Length);
                state.Driven += step / MetreScale;
                float turn = MathF.IEEERemainder(yaw - state.Yaw, MathF.PI);
                state.Yaw += Math.Clamp(turn, -dt, dt);
                if (terrain.TryGetVisualDrivingSurface(state.At.X, state.At.Y, out float z)) state.At.Z = z + .02f;
                var place = Matrix4.CreateScale(MetreScale) * Matrix4.CreateRotationZ(state.Yaw) * Matrix4.CreateTranslation(state.At);
                var rest = Matrix4.CreateTranslation(TruckCranePose.LoaderRest, 0, 1.4f) * place;
                var grip = busy ? lift.Grip * lift.Frame : rest;
                if (busy != state.Busy && !fresh) state.Lag = state.Grip - grip.Row3.Xyz;
                state.Busy = busy;
                state.Lag *= MathF.Exp(-3 * dt);
                grip.Row3.Xyz += state.Lag;
                state.Grip = grip.Row3.Xyz;
                state.Opening = busy ? lift.Opening : 0;
                if (RenderDevice.ObjectVisible(state.At, 12 * MetreScale)) (column ? pedestalCrane : landingLoader).Draw(place, grip, state.Opening, settings, moving ? state.Driven : float.NaN);
            }
        }

        /// <summary>The weighbridges set flush in the receiving lanes. The light is red while a lorry stands on the deck.</summary>
        private void DrawWeighbridges(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings)
        {
            foreach (var mill in logistics.Mills) {
                if (mill.Lane == null || mill.Works is { Operational: false } || mill.Kind is ForestIndustry.EstateSawmill or ForestIndustry.TimberMerchant or ForestIndustry.PrintWorks) continue;
                var place = Matrix4.CreateTranslation(1.2f, 0, -.31f) * TimberFrames.Stand(terrain.Map, mill);
                if (!RenderDevice.ObjectVisible(place.Row3.Xyz, 14 * MetreScale)) continue;
                if (!standsTried) {
                    standsTried = true;
                    string path = ContentFiles.Find("Assets/Models/weighbridge.glb");
                    if (File.Exists(path)) { var model = AnimatedGlbModel.Load(path); weighbridge = model.CreatePose(); weighbridgeRenderer = new AnimatedModelRenderer(model) { Crafted = true }; }
                }
                if (weighbridge == null) return;
                int stand = TimberFrames.StandTile(terrain.Map, mill);
                bool taken = logistics.Vehicles?.Vehicles.Any(v => {
                    if (v.TransportState is not (VehicleTransportState.Loading or VehicleTransportState.Unloading)) return false;
                    v.GetSegment(v.RoutePosition, out int from, out int to, out float fraction);
                    return (fraction < .5f ? from : to) == stand;
                }) == true;
                weighbridge.Evaluate("weigh", taken ? 0 : 7.9);
                weighbridgeRenderer.Draw(weighbridge, Matrix4.CreateRotationX(MathF.PI / 2) * place, settings, sourceMaterial: true);
            }
        }

        private void DrawYardMachines(Terrain terrain, ForestryLogistics logistics, ForesTycoon.Effects.WorldEffectSystem effects, GraphicsSettings settings, float alpha)
        {
            if (!yardTried) {
                yardTried = true;
                loaderModel = WorldContentRenderer.LoadLocal("wheeldozer_002.glb", 7 * MetreScale);
                cartModel = WorldContentRenderer.LoadLocal("cart_001.glb", 1.65f * MetreScale);
                forkliftModel = WorldContentRenderer.LoadLocal("forklift_001.glb", 3.5f * MetreScale);
                dozerModel = WorldContentRenderer.LoadLocal("bulldozer_001.glb", 6 * MetreScale);
                tipperModel = WorldContentRenderer.LoadLocal("dump_truck_001.glb", 8 * MetreScale);
            }
            float tile = terrain.Map.TileWidth;
            foreach (var mill in logistics.Mills) {
                if (mill.Kind != ForestIndustry.Sawmill || mill.Works is { Operational: false }) continue;
                var site = TimberFrames.Site(terrain.Map, mill.Position);
                Matrix4 At(Vector2 spot) => Matrix4.CreateRotationZ(MathF.PI / 2) * Matrix4.CreateTranslation(spot.X * tile, spot.Y * tile, .02f) * site;
                Put(loaderModel, At(LoaderSpot));
                Put(cartModel, At(CartSpot));
                Put(forkliftModel, At(ForkliftSpot));
            }
            if (effects == null) return;
            foreach (var effect in effects.Active) {
                if (effect.Road is not { } road) continue;
                float progress = effect.Timeline.SampleProgress(alpha);
                var (dozer, tipper) = road.Positions(progress);
                if (TryRoadBuilder(terrain.Map, road, dozer, out var first)) Builder(dozerModel, first, true, road.Rig(true, progress));
                if (TryRoadBuilder(terrain.Map, road, tipper, out var second)) Builder(tipperModel, second, false, road.Rig(false, progress));
            }
            void Put(ImportedSceneAsset model, Matrix4 frame)
            {
                if (model == null || !RenderDevice.ObjectVisible(frame.Row3.Xyz, model.Size.Length)) return;
                using var state = model.BeginBatch();
                model.Draw(frame, settings, state);
            }
            void Builder(ImportedSceneAsset model, Matrix4 frame, bool blade, VehicleKinematics rig)
            {
                if (rig != null) {
                    float baseZ = frame.Row3.Z;
                    var (body, pose) = RigVisualPose.ChassisFrames(rig,
                        (x, y) => terrain.TryGetVisualDrivingSurface(x, y, out float z) ? z : baseZ);
                    frame = body;
                    if (!blade && model != null) RigRenderer.ImportedWheels(model, pose, Matrix4.Identity, body);
                } else model?.Pose.Evaluate(null, 0);
                if (model != null) { Put(model, frame); return; }
                // The unlicensed set has no construction models. Keep the same pass in classic graphics.
                var m = Matrix4.CreateScale(MetreScale) * frame;
                var steel = Color.FromArgb(65, 69, 73);
                var paint = blade ? Color.Goldenrod : Color.IndianRed;
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    Box(m, new(blade ? -2.7f : -4, -1.2f, .4f), new(blade ? 2 : 4, 1.2f, 1.3f), paint);
                    float cab = blade ? -.8f : 2.8f;
                    Box(m, new(cab - 1, -1, 1.3f), new(cab + 1, 1, 2.9f), steel);
                    Box(m, new(cab - 1, -1, 2.9f), new(cab + 1, 1, 3.1f), paint);
                    if (blade) Box(m, new(2.4f, -1.65f, .02f), new(3, 1.65f, 1.35f), paint);
                    else Box(m, new(-4, -1.25f, 1.3f), new(1.65f, 1.25f, 2.6f), Color.Peru);
                    for (int side = -1; side <= 1; side += 2)
                        for (int axle = 0; axle < (blade ? 1 : 3); axle++) {
                            float x = blade ? -2.55f : axle == 2 ? 2.5f : -3.4f + axle * 1.4f;
                            Box(m, new(x, side - .27f, 0), new(x + (blade ? 4.65f : 1), side + .27f, 1), steel);
                        }
                });
            }
        }

        internal static void SetKind(SurfaceKind kind) { if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = kind; }

        // The forestry office: a timber lodge with a green roof and the foresters' cars.
        private void DrawOffices(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, ForesTycoon.Rules.PresentationProfile profile, float alpha, double seconds)
        {
            if (logistics.Offices.Count == 0) return;
            float tile = terrain.Map.TileWidth;
            foreach (var office in logistics.Offices)
            {
                var site = TimberFrames.Site(terrain.Map, office.Position);
                bool ownLodge = false;
                if (RenderDevice.ObjectVisible(office.Position, tile * 2.5f))
                {
                    Matrix4 lodge = Matrix4.CreateScale(tile) * Matrix4.CreateTranslation(0, tile * 0.4f, 0) * site;
                    // The game's own lodge is a whole plot with its parking bays; a bound house stands at the back of the yard.
                    ownLodge = profile?.SceneModels.ContainsKey(Rules.SceneModels.Office) != true
                        && bound.Draw(profile, Rules.SceneModels.Office, office.Position, new Vector2(DioramaScale.SawmillWidth(tile, terrain.Map.TileHeight)), settings, placement: site, own: "forestry-lodge", work: seconds) > 0;
                    if (!ownLodge && bound.Draw(profile, Rules.SceneModels.Office, office.Position, new Vector2(DioramaScale.HallWidth, 7.5f * MetreScale), settings, placement: Matrix4.CreateTranslation(0, tile * .45f, 0) * site) <= 0)
                        // Its own slab stays out: the ground of every yard follows the road (EstateYards).
                        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => ModelParts.Put(lodge, "forestry-office", above: .0215f));
                }
                int bay = -1;
                foreach (var forester in office.Foresters)
                {
                    Vector3 at; Vector3 heading = Vector3.UnitX;
                    bay++;
                    if (forester.Phase == ForesterPhase.Working && forester.Job == null &&
                        logistics.Offices.Find(o => o.Id == forester.ShuttleOffice) is { } destination) {
                        var there = TimberFrames.Site(terrain.Map, destination.Position);
                        heading = -there.Row1.Xyz;
                        at = Vector3.TransformPosition(new((bay - 2) * tile * .4f, tile * .8f, 0), there);
                    }
                    else if (forester.Phase == ForesterPhase.Parked) {
                        bool side = ownLodge && bay < 3; // three bays beside the drive, the rest on the path to the porch
                        heading = side ? -site.Row0.Xyz : site.Row1.Xyz;
                        at = Vector3.TransformPosition(side ? new Vector3(-10.1f, -9.1f + 3.2f * bay, 0) * MetreScale
                            : ownLodge ? new Vector3(-3.2f, -8.4f + 5 * (bay - 3), 0) * MetreScale
                            : new((bay - (office.Foresters.Count - 1) * .5f) * tile * 0.44f, -tile * 0.55f, 0), site);
                    }
                    else {
                        if (!ForestryLogistics.CarPose(terrain.Map, forester, alpha, out at, out heading)) continue;
                        heading.Z = 0;
                    }
                    if (terrain.TryGetVisualDrivingSurface(at.X, at.Y, out float z)) at.Z = z + 0.02f;
                    SetKind(SurfaceKind.Vehicle);
                    DrawOffRoadCar(terrain, forester, at, heading, alpha, settings, profile);
                }
                SetKind(SurfaceKind.Structure);
            }
        }

        // The beacon is on only while the forester works on site; the wheels turn with the way covered.
        private void DrawOffRoadCar(Terrain terrain, Forester car, Vector3 at, Vector3 heading, float alpha,
            GraphicsSettings settings, ForesTycoon.Rules.PresentationProfile profile)
        {
            bool working = car.WorkingOnSite;
            float s = WorldScale.MetresToWorld;
            if (!RenderDevice.ObjectVisible(at, 3 * s)) return;
            var (body, pose) = RigVisualPose.ServiceFrames(car, at, heading,
                (x, y) => terrain.TryGetVisualDrivingSurface(x, y, out float z) ? z : at.Z, alpha);
            var frame = Matrix4.CreateScale(s) * body;
            string role = car.ShuttleOffice == 0 && car.Id % 2 == 0 && profile?.SceneModels.ContainsKey(Rules.SceneModels.ForesterVan) == true
                ? Rules.SceneModels.ForesterVan : Rules.SceneModels.ForesterCar;
            float height = bound.Draw(profile, role, at, new Vector2(4.74f, 2.28f) * s, settings, placement: body, wheels: pose);
            if (height > 0)
            {
                // The beacon sits 2 m up on the game's own car.
                if (working) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => ModelParts.Put(Matrix4.CreateTranslation(0, 0, height / s - 2) * frame, "forester-car", "beacon"));
                return;
            }
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                ModelParts.Put(frame, "forester-car", "body");
                if (working) ModelParts.Put(frame, "forester-car", "beacon");
                RigRenderer.ServiceWheels("forester-car", Matrix4.CreateScale(s), car, pose, 0);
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

        internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, float alpha, ForesTycoon.Rules.PresentationProfile profile = null, WorldPresentationFrame frame = null, ForesTycoon.Effects.WorldEffectSystem effects = null, double seconds = 0)
        {
            profile ??= ForesTycoon.Rules.PresentationProfile.Default;
            if (logistics == null) return;
            frameSettings = settings; CraneOutOfReach = false;
            var probe = RenderPipeline.PassProbe;
            probe?.Invoke("forest-machines.depots", true);
            SetKind(SurfaceKind.Structure);
            DrawDepots(terrain, logistics, settings, profile, alpha, frame);
            DrawYardMachines(terrain, logistics, effects, settings, alpha);
            DrawWeighbridges(terrain, logistics, settings);
            standMachines.Draw(terrain, logistics, settings);
            DrawOffices(terrain, logistics, settings, profile, frame == null ? alpha : RigPresentation.RoadAlpha(alpha), seconds);
            SetKind(SurfaceKind.Vehicle);
            DrawLoaders(terrain, logistics, settings, seconds);
            probe?.Invoke("forest-machines.depots", false);
            foreach (var truck in logistics.Trucks)
                if (truck.Upkeep.Broken && truck.Vehicle != null)
                {
                    truck.Vehicle.GetSegment(truck.Vehicle.RoutePosition, out int from, out _, out _);
                    if (terrain.Map.TryGetTileCenter(from, out Vector3 at)) BreakdownSign(at, truck.Upkeep.RepairLeft);
                }
            probe?.Invoke("forest-machines.timber", true);
            slash.Begin(seconds);
            ReadCrews(terrain, logistics, alpha, seconds);
            DrawLanded(terrain, logistics);
            pileClock = seconds;
            DrawPiles(terrain, logistics, frame?.Timber);
            slash.Draw(terrain);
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
                ownSkidder?.Dispose(); ownSkidder = OwnSkidder.For(models[SkidderModel]?.Model);
            }
            float tile = terrain.Map.TileWidth;
            float workAlpha = alpha; alpha = Math.Clamp(alpha, 0, 1);
            foreach (var machine in logistics.Machines)
            {
                var work = machine.WorkPresentation.Current ?? WorkAnimationSample.Capture(machine, logistics);
                double position = machine.PreviousPathPosition + (machine.PathPosition - machine.PreviousPathPosition) * alpha;
                var home = machine.Home;
                bool driving = home != null && machine.State == ForestMachineState.Driving && machine.Path.Length > 1;
                bool outbound = driving && machine.Path[0] == home.TileId;
                bool inbound = driving && machine.Goal == ForestMachineState.Parked && machine.Path[^1] == home.TileId;
                double gate = outbound || inbound ? home.MachineGate(machine.Path, inbound) : 0;
                bool leaving = outbound && position < gate;
                bool returning = inbound && position >= gate;
                int bay = machine.InYard || leaving || returning ? logistics.ParkingBay(machine) : -1;
                if (machine.InYard && bay < 0) continue;
                bool inBay = bay >= 0;
                var visualRig = inBay || machine.Kinematics == null ? null :
                    machine.Presentation.Sample(workAlpha) ?? machine.Kinematics.Interpolated(machine.PreviousRigPose, alpha);
                var model = models[machine.Skidder ? SkidderModel : (int)machine.Kind];
                var displayPose = visualRig == null ? null : new RigVisualPose(visualRig, machine.Skidder
                    ? RigVisualPose.MetreScale : Appearance(visualRig, VehicleGeometryProfiles.MachineBinding(machine.Tuning, machine.Kind), model));
                if (!TrySample(terrain.Map, machine.Path, position, out Vector2 point, out Vector2 heading)) continue;
                if (visualRig != null) {
                    var unit = displayPose.Units[0];
                    point = new Vector2((float)unit.Axle.X, (float)unit.Axle.Y);
                    heading = new Vector2((float)Math.Cos(unit.Yaw), (float)Math.Sin(unit.Yaw));
                    if (visualRig.Profile.Steering == SteeringGeometry.Axle)
                        point += heading * (float)(visualRig.Profile.FrontLength * .5) * MetreScale;
                }
                if (visualRig == null && machine.Kind == ForestMachineKind.Forwarder && work.State is ForestMachineState.Loading or ForestMachineState.Unloading)
                {
                    int stackTile = work.StackTile;
                    if (work.MillPosition == null) (point, heading) = TimberFrames.Dock(terrain.Map, stackTile, TimberHandlingPose.StackIndex(work), Vector2.UnitX, machine.Skidder);
                    else {
                        StackPlace(terrain.Map, stackTile, out Vector2 stackAt, out heading);
                        terrain.Map.TryGetTileCenter(machine.Tile, out Vector3 dock);
                        Vector2 across = stackAt - dock.Xy;
                        if (across.LengthSquared > .01f) across.Normalize();
                        float pileOffset = ForwarderLoading.Slot(TimberHandlingPose.StackIndex(work), false, true).X * MetreScale;
                        point = dock.Xy + heading * (1.2f + pileOffset) + across * .35f;
                    }
                }
                Matrix4 placement;
                float articulation = 0;
                if (inBay) {
                    var centre = home.ParkingBay(terrain.Map, bay);
                    float yaw = home.YardAngle(terrain.Map) - MathF.PI / 2;
                    if (leaving || returning) {
                        // The end segment already leads into the yard. Join it to the low-speed turn at the gate.
                        TrySample(terrain.Map, machine.Path, gate, out var entry, out var tangent);
                        float clock = home.Move.Machine == machine.Id ? home.Sample(workAlpha) : 0;
                        float leg = (float)(returning ? (position - gate) / (machine.Path.Length - 1 - gate) : position / gate);
                        float progress = returning ? (float)DepotMove.Stop * leg + (1 - (float)DepotMove.Stop) * clock
                            : position > 0 ? .55f + .45f * leg : .55f * clock;
                        var road = new Vector3(entry.X, entry.Y, centre.Z);
                        float angle = MathF.Atan2(tangent.Y, tangent.X);
                        var move = Depot.Yard(centre, yaw, road, angle, tile, progress, returning, truck: false);
                        centre = move.Position;
                        yaw = move.Yaw;
                        articulation = Math.Clamp(move.Articulation, -.65f, .65f);
                        position = move.Travel;
                    }
                    var min = model?.ParkedMin ?? new Vector3(machine.Kind == ForestMachineKind.Forwarder ? -8.4f : -3.6f, -1.5f, 0) * MetreScale;
                    var max = model?.ParkedMax ?? new Vector3(2.6f, 1.5f, 3.9f) * MetreScale;
                    placement = ParkedFrame(min, max, Vector3.Zero) * Matrix4.CreateRotationZ(yaw) * Matrix4.CreateTranslation(centre);
                    frame?.Place(machine.Id, centre);
                } else placement = default;
                if (visualRig?.Units.Count > 1) articulation = (float)VehicleKinematics.Wrap(visualRig.Units[1].Yaw - visualRig.Units[0].Yaw);
                else if (!inBay && machine.Kind == ForestMachineKind.Forwarder && work.State is not (ForestMachineState.Loading or ForestMachineState.Unloading))
                    articulation = Articulation(terrain.Map, machine.Path, position, point, heading, tile);
                Matrix4 trailer;
                if (displayPose != null) {
                    var joint = model?.Trailer >= 0 ? new Vector3(model.SourceJoint.X, -model.SourceJoint.Z, model.SourceJoint.Y)
                        : new Vector3(-ForwarderJoint, 0, 0);
                    terrain.TryGetVisualDrivingSurface(point.X, point.Y, out var ground);
                    (placement, trailer) = displayPose.MachineFrames(visualRig.Profile, joint * MetreScale,
                        (x, y) => terrain.TryGetVisualDrivingSurface(x, y, out float z) ? z : ground);
                    if (machine.Skidder) {
                        var body = Placement(terrain, point, heading, 2.2f);
                        placement = visualRig.SprungBody().Apply(body, body, Vector3.Zero, MetreScale).Front;
                    }
                } else {
                    if (!inBay) placement = Placement(terrain, point, heading, machine.Kind == ForestMachineKind.Forwarder ? 2.2f : 1.4f);
                    trailer = TrailerFrame(placement, articulation);
                }
                if (!inBay) frame?.Place(machine.Id, placement.Row3.Xyz);
                // Its ropes and people reach far beyond the machine.
                Vector3? hand = machine.Crew != null && !inBay ? people.Draw(terrain, machine, settings, workAlpha, seconds) : null;
                bool longLoad = machine.Skidder && (machine.Cargo > 0 || hand != null || machine.Crew.Hooked > 0);
                if (!RenderDevice.ObjectVisible(placement.Row3.Xyz, longLoad ? 60 * MetreScale : RenderDevice.Visuals?.ShadowPass == true ? 14f : 4f)) continue;
                // The skidder has no bunk: its stems lie where the bunk would be, on the ground, butts lifted towards the tractor.
                if (machine.Skidder) trailer = TimberFrames.Dragged(terrain.Map, placement,
                    displayPose?.Units[1].Yaw ?? Math.Atan2(trailer.Row0.Y, trailer.Row0.X),
                    (float)(visualRig?.Profile.FrontLength ?? ForwarderJoint), work.DragLift);
                if (!inBay && displayPose?.WheelFrames == null && work.State == ForestMachineState.Driving && !machine.Standing && machine.YieldsTo < 0) {
                    double travelled = position * tile;
                    float shake = logistics.RoadShake(machine.Tile), pace = machine.Kind == ForestMachineKind.Harvester ? .2f : .25f;
                    placement = VehicleVisualMotion.Suspension(travelled, pace, shake, machine.CargoFill) * placement;
                    trailer = VehicleVisualMotion.Suspension(travelled - .5 * tile, pace, shake, machine.CargoFill) * trailer;
                }
                bool useModel = model != null;
                if (machine.Skidder && ownSkidder != null)
                    DrawOwnSkidder(machine, position, placement, articulation, settings, terrain, logistics, work, displayPose, workAlpha, seconds, inBay, hand);
                else if (useModel)
                    DrawModel(model, machine, position, placement, trailer, articulation, settings, terrain, work, displayPose,
                        machine.WorkPresentation.Sample(machine.WorkTime, workAlpha), profile);
                else {
                    DrawStandIn(machine, placement, trailer);
                    if (work.State == ForestMachineState.Felling && work.ProcessorStem is { } stem)
                        DrawProcessorHead(terrain, placement, stem);
                    string cue = ActorAnimationEvents.Work(machine.Kind, work.State);
                    if ((work.ProcessorDrop || work.WorkingCrane)
                        && (profile.ActorAnimations[cue].Enabled || work.Held))
                        DrawCraneTransfer(null, machine, placement, trailer, terrain, work,
                            ActorAnimationEvents.Time(profile, cue, machine.WorkPresentation.Sample(machine.WorkTime, workAlpha)));
                }
                if (visualRig != null && (!useModel || model.Wheels.Length == 0)) RigRenderer.Wheels(visualRig, terrain.Map, displayPose, machine.Skidder ? 1 : int.MaxValue, animationScale: ActorAnimationEvents.Time(profile, ActorAnimationEvents.Wheels(machine.Kind), 1));
                if (machine.Upkeep.Broken) BreakdownSign(placement.Row3.Xyz, (float)machine.Upkeep.RepairLeft);
                if (machine.Skidder && ownSkidder != null) continue; // its stems hang on their ropes
                var pieces = machine.WorkPresentation.Current.HasValue ? machine.WorkPresentation.Pieces : machine.Pieces;
                bool processor = machine.Kind == ForestMachineKind.Harvester;
                int held = work.ProcessorDrop && work.Held && work.Piece.HasValue ? 1 : 0;
                DrawLoad(work, processor ? TimberHandlingPose.ProcessorLoadFrame(placement, work) : trailer,
                    processor, pieces.AsSpan(0, pieces.Length - held), machine.LegacyDiameters);
            }
            ownSkidder?.Keep(logistics.Machines); people.Keep(logistics.Machines);
            probe?.Invoke("forest-machines.vehicles", false);
        }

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

        private readonly List<WinchLoad.Piece> winched = new();

        // The simulation says which stems are hooked and how far they have come in; ropes, weight and friction bring them there.
        private void DrawOwnSkidder(ForestMachine machine, double position, Matrix4 placement, float articulation, GraphicsSettings settings,
            Terrain terrain, ForestryLogistics logistics, WorkAnimationSample work, RigVisualPose rig, float alpha, double seconds, bool parked, Vector3? hand)
        {
            // The kinematic tractor is rigid; the bend towards its load is shared between the joint and the bundle.
            float fold = Math.Clamp(articulation * .6f, -.7f, .7f);
            (float, float) rolled = rig == null ? ((float)(position / MetreScale), (float)(position / MetreScale))
                : ((float)(rig.Wheels[2].Roll * rig.Profile.Axles[1].Radius), (float)(rig.Wheels[0].Roll * rig.Profile.Axles[0].Radius));
            var (fairlead, plate, ahead) = ownSkidder.Pose(Matrix4.CreateScale(MetreScale) * placement, fold, rolled);
            if (parked) { ownSkidder.Draw(null, settings); return; }

            winched.Clear();
            if (!machine.Crew.Presentation.Published) machine.Crew.Presentation.Publish(logistics.CaptureCrew(machine));
            var (before, view, amount) = machine.Crew.Presentation.At(alpha);
            var pieces = machine.WorkPresentation.Current.HasValue ? machine.WorkPresentation.Pieces : machine.Pieces;
            Vector3 On(PlanPoint p, float radius) {
                float x = (float)p.X * MetreScale, y = (float)p.Y * MetreScale;
                return new((float)p.X, (float)p.Y, (terrain.TryGetVisualDrivingSurface(x, y, out float z) ? z / MetreScale : plate.Z) + radius);
            }
            // Hooked stems lie where they fell until the drum turns; then all come in together.
            foreach (var stem in view.OnRopes)
                winched.Add(new(stem.Id, 0, stem.Diameter, On(stem.Butt, stem.Diameter / 2), On(stem.Tip, stem.Diameter / 2 * StemTaper), WinchLoad.Carry, 0) { Taper = StemTaper });
            float reel = view.Phase == SkidderPhase.Winch ? (float)(before.Phase == SkidderPhase.Winch ? before.Winched + (view.Winched - before.Winched) * amount : view.Winched) : 1;
            float down = 0;
            if (view.Phase == SkidderPhase.Unhook) {
                unhooking.TryAdd(machine.Id, seconds);
                down = TimberHandlingPose.Ease((float)((seconds - unhooking[machine.Id]) * machine.Tuning[Tune.VehicleTimeScale] / 4.5));
            } else unhooking.Remove(machine.Id);
            int index = 0;
            foreach (var stem in ForestryLogistics.Stems(pieces)) {
                float length = 0, thick = StemDiameter(stem);
                foreach (var part in stem) length += part.Length;
                Vector3 butt, tip;
                if (Array.Find(view.Roped, r => r.Id == stem[0].TreeId) is { Id: > 0 } from && reel < 1) (butt, tip) = (On(from.Butt, thick / 2), On(from.Tip, thick / 2 * StemTaper));
                else {
                    // Out of sight until now: it hangs behind the machine.
                    bool turned = Array.Find(view.Roped, r => r.Id == stem[0].TreeId).TipFirst;
                    var side = new Vector3(-ahead.Y, ahead.X, 0) * ((index % 2 == 0 ? 1 : -1) * (index + 1) / 2 * .45f);
                    var near = plate - ahead * .4f + side; var far = near - ahead * length;
                    (butt, tip) = turned ? (On(new(far.X, far.Y), thick / 2), near) : (near, On(new(far.X, far.Y), thick / 2 * StemTaper));
                }
                var piece = new WinchLoad.Piece(stem[0].TreeId, 0, thick, butt, tip, MathHelper.Lerp(WinchLoad.Carry, WinchLoad.Slack, down), reel) { Taper = StemTaper };
                if (down > 0 && index < view.Laying.Length) {
                    var rest = view.Laying[index];
                    winched.Add(piece with { Butt = On(rest.Butt, thick / 2), Tail = On(rest.Tip, thick / 2 * StemTaper), Settled = down });
                } else winched.Add(piece);
                index++;
            }
            float loose = CutLog.Legacy(work.Cargo, pieces);
            for (int i = 0; i < ForwarderLoading.Count(loose); i++) {
                var at = plate - ahead * .4f + new Vector3(-ahead.Y, ahead.X, 0) * ((i - 2) * .42f);
                float part = CutLog.Metres * ForwarderLoading.LogFraction(loose, i);
                winched.Add(new(0, i, .4f, at, at - ahead * part, WinchLoad.Carry));
            }
            // The free end is in the choker's hand, or hangs from the arch.
            float free = hand is { } held ? (held - fairlead).Length * 1.04f + .15f : winched.Count == 0 ? .75f : 0;
            trunks.Clear();
            if (winched.Count > 0 && view.Phase is SkidderPhase.Winch or SkidderPhase.ToLanding) NearTrunks(terrain.Map, logistics.Forest, machine, fairlead.Xy);
            var ropes = ownSkidder.Load(machine.Id);
            ropes.Advance(seconds * machine.Tuning[Tune.VehicleTimeScale], fairlead, plate, ahead, winched, hand, free, (x, y) =>
                terrain.TryGetVisualDrivingSurface(x * MetreScale, y * MetreScale, out float z) ? z / MetreScale : plate.Z, null, Matrix4.Identity, trunks.Count > 0 ? trunks : null);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                foreach (var stem in ropes.Stems) {
                    bool butt = stem.Radius >= stem.RadiusB;
                    var (a, b, thick) = butt ? (stem.A, stem.B, stem.Radius) : (stem.B, stem.A, stem.RadiusB);
                    RoundLog(Matrix4.Identity, a * MetreScale, b * MetreScale, thick * MetreScale, StemSeed(stem.Tree), Math.Min(stem.Radius, stem.RadiusB) / thick);
                }
            });
            ownSkidder.Draw(ropes, settings);
        }

        /// <summary>A whole stem at its thin end, as a part of its butt.</summary>
        private const float StemTaper = .4f;
        private readonly List<(Vector2 At, float Radius)> trunks = new();
        private readonly Dictionary<int, double> unhooking = new();
        private readonly CrewRenderer people = new();
        /// <summary>Stems the skidders' ropes hold: they are drawn with the machine, not with the ground.</summary>
        private readonly HashSet<ulong> onRopes = new();
        /// <summary>Trees a faller has in hand: how far they have come down and how many metres are clear of limbs.</summary>
        private readonly Dictionary<ulong, (float Fall, PlanPoint Man, float Last)> byHand = new();
        /// <summary>Logs on their way from the cut to the pile.</summary>
        private readonly List<(ulong Tree, float Start, Vector3 Centre, Vector3 Axis, double Since)> rolling = new();
        private readonly Dictionary<int, LandedStem> sawn = new();

        private static int StemSeed(ulong tree) => unchecked((int)(tree * 2654435761u >> 8) & 0xffff);

        // A crosscut knows the volume it holds; the whole stem is as thick as the tree was measured.
        private static float StemDiameter(ArraySegment<CutLog> stem) => (float)Math.Clamp(stem[0].Grades.Total.Girth / Math.Max(1e-6, stem[0].Grades.Total.Volume), .05, 1.5);

        // The standing trees nearest to the ropes, a dozen at most.
        private void NearTrunks(TerrainMap map, ForestSystem forest, ForestMachine machine, Vector2 from)
        {
            int n = map.TilesPerSide, reach = 3, row = machine.Tile / n, column = machine.Tile % n;
            for (int u = Math.Max(0, row - reach); u <= Math.Min(row + reach, n - 1); u++)
                for (int v = Math.Max(0, column - reach); v <= Math.Min(column + reach, n - 1); v++) {
                    if (!forest.TryGetPresentedPatch(u * n + v, out var patch)) continue;
                    for (int i = 0; i < patch.Count; i++) {
                        TerrainMap.SurfacePoint(map.Tiles[u * n + v], patch.Trees[i].U, patch.Trees[i].V, out float x, out float y, out _);
                        var at = new Vector2(x, y) / MetreScale;
                        float radius = patch.Trees[i].At(forest.ForestYear).Diameter * .5f, room = radius + 1.5f;
                        foreach (var piece in winched)
                            if (OffLine(at, from, piece.Butt.Xy) < room || OffLine(at, piece.Butt.Xy, piece.Tail.Xy) < room) { trunks.Add((at, radius)); break; }
                    }
                }
            trunks.Sort((a, b) => (a.At - from).LengthSquared.CompareTo((b.At - from).LengthSquared));
            if (trunks.Count > 12) trunks.RemoveRange(12, trunks.Count - 12);

            static float OffLine(Vector2 p, Vector2 a, Vector2 b)
            {
                var line = b - a; float length = line.LengthSquared;
                return (p - (a + line * (length < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, line) / length, 0, 1)))).Length;
            }
        }

        // Before the ground is drawn: whose stems lie where now.
        private void ReadCrews(Terrain terrain, ForestryLogistics logistics, float alpha, double seconds)
        {
            onRopes.Clear(); byHand.Clear();
            foreach (var m in logistics.Machines) {
                if (m.Crew?.Presentation.Published != true) continue;
                var (before, now, amount) = m.Crew.Presentation.At(alpha);
                if (ownSkidder != null) foreach (var stem in now.OnRopes) onRopes.Add(stem.Id);
                var man = now.People[(int)CrewRole.Faller]; var was = before.People[(int)CrewRole.Faller];
                double time = was.Task == man.Task && was.Time <= man.Time ? was.Time + (man.Time - was.Time) * amount : man.Time;
                if (man.Stem == 0 || man.Task is CrewTask.Fell) continue;
                float fall = man.Task == CrewTask.StandClear ? (float)(time / ProcessorStem.FallSeconds) : 1;
                float last = man.Task == CrewTask.Limb && man.Round == ForestryLogistics.LimbPlaces - 1 ? (float)(time / ForestryLogistics.LimbSeconds) : 0;
                byHand[man.Stem] = (fall, was.At + (man.At - was.At) * amount, last);
            }
            // The log just cut leaves the stem and rolls to the pile.
            foreach (var m in logistics.Machines) if (m.Crew?.Presentation.Published == true) Track(m, m.Crew.Presentation.At(alpha).To);
            rolling.RemoveAll(r => seconds < r.Since || seconds - r.Since > 6);

            void Track(ForestMachine m, SkidderView now)
            {
                bool had = sawn.TryGetValue(m.Id, out var last);
                if (now.Landed.Length > 0) sawn[m.Id] = now.Landed[0]; else sawn.Remove(m.Id);
                if (!had || now.Landed.Length > 0 && now.Landed[0].Pieces[0] == last.Pieces[0]) return;
                foreach (var piece in last.Pieces) {
                    if (now.Landed.Length > 0 && now.Landed[0].Pieces[0].TreeId == piece.TreeId && now.Landed[0].Pieces[0].Start <= piece.Start) break;
                    var along = last.Tip - last.Butt; along *= 1 / along.Length;
                    var middle = last.Butt + along * (piece.Start - last.Pieces[0].Start + piece.Length / 2);
                    float x = (float)middle.X * MetreScale, y = (float)middle.Y * MetreScale;
                    terrain.TryGetVisualDrivingSurface(x, y, out float z);
                    rolling.Add((piece.TreeId, piece.Start, new(x, y, z + piece.Diameter / 2 * MetreScale), new((float)along.X, (float)along.Y, 0), seconds));
                }
            }
        }

        private void DrawLanded(Terrain terrain, ForestryLogistics logistics)
        {
            foreach (var m in logistics.Machines) {
                if (m.Crew?.Presentation.Published != true) continue;
                var landed = m.Crew.Presentation.At(1).To.Landed;
                if (landed.Length > 0) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    foreach (var stem in landed) {
                        var parts = new ArraySegment<CutLog>(stem.Pieces);
                        float left = 0, whole = stem.Pieces[0].Start; foreach (var p in stem.Pieces) left += p.Length;
                        whole += left;
                        // What is left of a sawn stem is as thin at its new end as it was there before.
                        float thick = StemDiameter(parts) / 2;
                        float Radius(float at) => thick * (1 - (1 - StemTaper) * at / whole);
                        float a = Radius(stem.Pieces[0].Start), b = Radius(whole);
                        Vector3 At(PlanPoint p, float radius) { float x = (float)p.X * MetreScale, y = (float)p.Y * MetreScale; terrain.TryGetVisualDrivingSurface(x, y, out float z); return new(x, y, z + radius * MetreScale); }
                        RoundLog(Matrix4.Identity, At(stem.Butt, a), At(stem.Tip, b), a * MetreScale, StemSeed(stem.Pieces[0].TreeId), b / a);
                    }
                });
            }
        }

        private static Matrix4 StackFrame(Terrain terrain, int tile)
        {
            StackPlace(terrain.Map, tile, out var at, out var heading);
            return Placement(terrain, at, heading, .8f);
        }

        private void DrawModel(MachineModel m, ForestMachine machine, double position, Matrix4 placement, Matrix4 trailer, float articulation, GraphicsSettings settings, Terrain terrain, WorkAnimationSample work, RigVisualPose displayPose, double workTime, ForesTycoon.Rules.PresentationProfile profile)
        {
            string workEvent = ActorAnimationEvents.Work(machine.Kind, work.State);
            bool workEnabled = workEvent == null || profile.ActorAnimations[workEvent].Enabled;
            workTime = ActorAnimationEvents.Time(profile, workEvent, workTime);
            var model = m.Model;
            // Rest pose, then extra local rotations: wheels roll with the distance driven, the crane works while felling or loading.
            float roll = (float)ActorAnimationEvents.Time(profile, ActorAnimationEvents.Wheels(machine.Kind), position / (0.7 * MetreScale));
            foreach (int i in model.Order)
            {
                var node = model.Nodes[i];
                Matrix4 local = node.Matrix ?? Matrix4.CreateScale(node.Scale) * Matrix4.CreateFromQuaternion(node.Rotation) * Matrix4.CreateTranslation(node.Translation);
                int wheel = Array.IndexOf(m.Wheels, i);
                if (wheel >= 0 && displayPose == null) local = Matrix4.CreateRotationY(m.LeftWheel[wheel] ? -roll : roll) * local;
                else if (i == m.Trailer)
                    // Turn the rear unit about the up axis of its parent (the front frame) at the joint.
                    local = Matrix4.CreateScale(node.Scale) * Matrix4.CreateFromQuaternion(node.Rotation)
                        * Matrix4.CreateRotationY(displayPose == null ? articulation : 0) * Matrix4.CreateTranslation(node.Translation);
                m.Pose.World[i] = node.Parent < 0 ? local : local * m.Pose.World[node.Parent];
            }
            if (work.State == ForestMachineState.Felling && work.ProcessorStem is { } stem)
                DrawProcessorHead(terrain, placement, stem, m);
            else if (m.Processor.Available && work.HandlingBundle) {
                var load = TimberHandlingPose.ProcessorLoadFrame(placement, work);
                float close = work.Rest == null ? 1 : TimberHandlingPose.Ease(work.Lift / .28f);
                var bundle = Vector3.TransformPosition(new Vector3(TimberHandlingPose.CarryCentre, 0, .36f + (1 - close) * .8f) * MetreScale, load);
                m.Processor.Grip(m.Pose, placement, new(bundle, load.Row0.Xyz, .62f * (1 - close)), .49f, 0);
            }
            if ((workEnabled || work.Held) && (work.ProcessorDrop || work.WorkingCrane))
                DrawCraneTransfer(m, machine, placement, trailer, terrain, work, workTime);
            else if (machine.Skidder && work.BunkVolume > 0) {
                var bundle = machine.WorkPresentation.Current.HasValue ? machine.WorkPresentation.Pieces : machine.Pieces;
                var grip = TimberHandlingPose.DragGrip(trailer, work.BunkVolume, bundle);
                PoseGrapple(m, placement, grip, default);
            }
            Matrix4 root = Axis * Matrix4.CreateScale(MetreScale) * placement;
            if (displayPose != null && m.Trailer >= 0 && machine.Kinematics.Profile.Steering == SteeringGeometry.Articulated) {
                Matrix4 rear = Axis * Matrix4.CreateScale(MetreScale) * trailer;
                for (int i = 0; i < m.Pose.World.Length; i++) m.Pose.World[i] *= m.RearNodes[i] ? rear : root;
                root = Matrix4.Identity;
            }
            // The crane solver evaluates the whole skeleton. Apply the imported wheel bones last.
            if (displayPose != null && m.Wheels.Length > 0) {
                var inverse = root.Inverted();
                double animation = ActorAnimationEvents.Time(profile, ActorAnimationEvents.Wheels(machine.Kind), 1);
                for (int j = 0; j < m.Wheels.Length; j++) {
                    int node = m.Wheels[j];
                    bool rear = m.RearNodes[node] && displayPose.Units.Length > 1;
                    var bind = m.WheelBind[j];
                    var hub = Vector3.TransformPosition(bind.Row3.Xyz, rear ? trailer : placement);
                    var frame = displayPose.ModelWheel(hub, rear ? 1 : 0, bind.Row3.Z, animation);
                    bind.Row3 = Vector4.UnitW;
                    m.Pose.World[node] = bind * frame * inverse;
                }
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
                if (machine.Kinematics == null || machine.InYard) foreach (float x in new[] { 1.6f, -0.8f })
                    foreach (float y in new[] { -1.3f, 1.3f }) Wheel(placement, new Vector3(x, y, 0.65f) * s, 0.65f * s, 0.35f * s, tyre);
                if (harvester)
                {
                    Box(placement, new Vector3(-3.6f, -1.1f, 0.6f) * s, new Vector3(-2.0f, 1.1f, 1.5f) * s, body);
                    return;
                }
                if (machine.Skidder) {
                    // Drawbar between the tractor and the raised end of the bundle.
                    Box(placement, new(-2.75f * s, -.75f * s, .92f * s), new(-1.9f * s, .75f * s, 1.22f * s), Steel);
                    return;
                }
                // Rear unit (articulated): load bed with stakes over a bogie.
                Box(trailer, new Vector3(-8.4f, -1.2f, 0.9f) * s, new Vector3(-2.4f, 1.2f, 1.4f) * s, body);
                foreach (float x in new[] { -8.1f, -5.9f, -3.7f }) {
                    Box(trailer, new Vector3(x - .1f, -1.15f, 1.4f) * s, new Vector3(x + .1f, 1.15f, 2f) * s, Steel);
                    foreach (float y in new[] { -1.15f, 1.15f })
                        Box(trailer, new Vector3(x - 0.08f, y - 0.08f, 1.4f) * s, new Vector3(x + 0.08f, y + 0.08f, 3.9f) * s, Color.FromArgb(52, 54, 58));
                }
                if (machine.Kinematics == null || machine.InYard) foreach (float x in new[] { -6.2f, -4.8f })
                    foreach (float y in new[] { -1.3f, 1.3f }) Wheel(trailer, new Vector3(x, y, 0.65f) * s, 0.65f * s, 0.35f * s, tyre);
            });
        }

        private AnimatedGlbModel logModel;
        private AnimatedModelRenderer logRenderer;
        private AnimatedGlbModel.Pose logPose;
        private bool logTried;
        private GraphicsSettings frameSettings;
        /// <param name="diameter">Trunk diameter in metres; 0 draws the nominal 5 m log. Thin wood is drawn as a bundle in the same place.</param>
        private void DrawLog(Matrix4 frame, Vector3 slot, float fraction, float diameter = 0, bool single = false)
        {
            float size = LogBundle.Size(diameter * WorldScale.MetresToWorld * .5f / (.2f * MetreScale), out int count);
            if (single) { size = diameter / .4f; count = 1; }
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
        private Vector3 PoseGrapple(MachineModel model, Matrix4 front, TimberHandlingPose grip, Vector2 lean)
        {
            var correction = model.Rig.Grip(model.Pose, front, grip, lean);
            CraneOutOfReach |= model.Rig.Error > .025f;
            return correction;
        }

        private void DrawCraneTransfer(MachineModel model, ForestMachine machine, Matrix4 front, Matrix4 trailer,
            Terrain terrain, WorkAnimationSample work, double workTime)
        {
            Matrix4 pile;
            if (work.MillPosition is { } yard) pile = MillPile(terrain, yard);
            else pile = StackFrame(terrain, work.StackTile);
            var grip = TimberHandlingPose.Transfer(work, workTime, front, trailer, pile);
            if (work.Skidder)
                grip = grip.Gather(work, workTime, trailer, machine.WorkPresentation.Current.HasValue ? machine.WorkPresentation.Pieces : machine.Pieces);
            var lean = work.Held ? TimberSway.Lean(phase => TimberHandlingPose.Transfer(work, workTime, front, trailer, pile, phase).Contact / MetreScale,
                work.TransferPhase(workTime), machine.Tuning.F(Tune.TimberSway), machine.Tuning.F(Tune.TimberSwayDamping)) : default;
            var hung = TimberSway.Hang(grip, lean);
            float radius = (work.Piece?.Diameter ?? .4f) / 2;
            if (model == null) DrawWorkHead(front, hung with { Contact = hung.Grasp }, radius, work.ProcessorDrop);
            else if (work.ProcessorDrop) {
                if (model.Processor.Available) model.Processor.Grip(model.Pose, front, hung, radius, 0);
            } else {
                var correction = PoseGrapple(model, front, hung, lean);
                hung = hung with { Contact = hung.Contact + correction };
            }
            if (!work.Held) return;
            Vector3 side = Vector3.Cross(Vector3.UnitZ, hung.Axis).Normalized();
            Matrix4 logFrame = new(new Vector4(hung.Axis, 0), new Vector4(side, 0),
                new Vector4(Vector3.Cross(hung.Axis, side), 0), new Vector4(hung.Contact, 1));
            if (work.Piece is { } piece) DrawPiece(logFrame, Vector3.Zero, piece);
            else DrawLog(logFrame, Vector3.Zero, ForwarderLoading.LogFraction(work.HeldVolume, 0), work.LogDiameter);
        }

        private readonly Dictionary<ulong, ProcessorStem> movingStems = new();
        private readonly HarvestedTree.Slash slash = new();
        private readonly Dictionary<ulong, HarvestedTree> heldTrees = new();
        private readonly List<ulong> releasedTrees = new();
        private readonly Dictionary<ulong, TimberHandlingPose> groundGrips = new();
        /// <summary>The piece just cut off, on its way from the saw to the pile beside the machine.</summary>
        private readonly Dictionary<ulong, (Vector3 Centre, Vector3 Axis, GroundTimber Log)> cutPieces = new();

        private void DrawProcessorHead(Terrain terrain, Matrix4 front, ProcessorStem stem, MachineModel model = null)
        {
            float radius = Math.Max(.09f, stem.Diameter * WorldScale.MetresToWorld / (2 * MetreScale));
            heldTrees.TryGetValue(stem.Id, out var tree);
            if (tree?.Radius > 0) radius = tree.Radius / MetreScale;
            if (!stem.Standing && groundGrips.TryGetValue(stem.Id, out var pickup)) {
                if (tree?.SawStroke > 0) DrawSaw(front, pickup, tree.SawStroke);
                if (model == null) DrawWorkHead(front, pickup, radius, true);
                else if (model.Processor.Available) model.Processor.Grip(model.Pose, front, pickup, radius, (tree?.Travel ?? 0) / (.18f * MetreScale));
                return;
            }
            Vector3 contact = stem.Point;
            if (terrain.CurvedEstate && terrain.TryGetVisualGround(contact.X, contact.Y, out float z))
                contact.Z = z + (stem.Standing ? ProcessorStem.GripHeight : radius * MetreScale);
            float reach = TimberHandlingPose.Ease((float)(stem.GripTime / ProcessorStem.ReachSeconds));
            float close = TimberHandlingPose.Ease((float)((stem.GripTime - ProcessorStem.ReachSeconds) / ProcessorStem.CloseSeconds));
            if (stem.Standing) {
                if (tree != null) contact += new Vector3(tree.Centre.X, tree.Centre.Y, 0);
                var folded = Vector3.TransformPosition(new Vector3(3.6f, 0, 1.2f) * MetreScale, front);
                contact = Vector3.Lerp(folded, contact, reach);
            }
            var axis = stem.Standing ? Vector3.UnitZ : new Vector3(stem.DirectionX, stem.DirectionY, 0);
            const double cuttingStart = ProcessorStem.ReachSeconds + ProcessorStem.CloseSeconds;
            float cut = TimberHandlingPose.Ease((float)((stem.GripTime - cuttingStart) / (ProcessorStem.CutSeconds - cuttingStart)));
            var grip = new TimberHandlingPose(contact, axis, stem.Standing ? (1 - close) * .65f : 0);
            if (stem.Standing && close >= 1 && cut < 1) DrawSaw(front, grip, cut);
            if (model == null) DrawWorkHead(front, grip, radius, true);
            else if (model.Processor.Available) model.Processor.Grip(model.Pose, front, grip, radius, 0);
        }

        private static void DrawSaw(Matrix4 front, TimberHandlingPose grip, float stroke)
        {
            var axis = grip.Axis;
            var toward = grip.Contact - front.Row3.Xyz;
            var side = Vector3.Cross(axis, toward);
            if (side.LengthSquared < 1e-8f) return;
            side.Normalize();
            var reach = Vector3.Cross(side, axis);
            var pivot = grip.Contact - axis * HarvestedTree.GripOffset - (reach + side) * (.32f * MetreScale);
            Matrix4 mount = new(new Vector4(reach, 0), new Vector4(side, 0), new Vector4(axis, 0), new Vector4(pivot, 1));
            var swing = Matrix4.CreateRotationZ(1.70f - 1.83f * stroke);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                ModelParts.Put(Matrix4.CreateScale(MetreScale) * swing * mount, "processor-saw"));
        }

        private static void DrawWorkHead(Matrix4 placement, TimberHandlingPose grip, float radius, bool processor)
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
                float open = Math.Max(0, grip.Jaw) * .64f * MetreScale;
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

        internal static void Link(Vector3 a, Vector3 b, float width, Color color)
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

        private void DrawPiece(Matrix4 frame, Vector3 slot, CutLog log) =>
            DrawLog(frame, slot, log.Fraction, log.Diameter, single: true);

        private void DrawLoad(WorkAnimationSample work, Matrix4 chassis, bool processor, ReadOnlySpan<CutLog> pieces, float[] diameters)
        {
            float volume = CutLog.Legacy(work.BunkVolume, pieces);
            for (int i = 0; i < ForwarderLoading.Count(volume); i++) {
                float fraction = ForwarderLoading.LogFraction(volume, i);
                var slot = processor ? TimberHandlingPose.ProcessorSlot(i) : ForwarderLoading.Slot(i, true);
                if (work.Skidder) slot = TimberHandlingPose.DragSeat(slot, CutLog.Metres * fraction);
                DrawLog(chassis, slot, fraction, i < diameters.Length ? diameters[i] : work.LogDiameter);
            }
            var rack = new LogRack(true, processor, volume);
            foreach (var log in pieces) {
                var slot = rack.Place(log);
                if (work.Skidder) slot = TimberHandlingPose.DragSeat(slot, log.Length);
                if (processor && work.State == ForestMachineState.Felling && work.ProcessorStem?.Id == log.TreeId &&
                    cutPieces.TryGetValue(log.TreeId, out var cut)) {
                    float fed = cut.Log.LengthMetres - cut.Log.RemainingMetres;
                    // Until crosscut, this section is still part of the continuous bole behind the rollers.
                    if (log.Length < CutLog.Metres - .001f && fed <= log.Start + log.Length + .001f) continue;
                    float t = TimberHandlingPose.Ease((fed - log.Start - log.Length) / 2.25f);
                    var rest = chassis.Row0.Xyz;
                    if (Vector3.Dot(rest, cut.Axis) < 0) rest = -rest;
                    var axis = Vector3.Lerp(cut.Axis, rest, t).Normalized();
                    var side = Vector3.Cross(Vector3.UnitZ, axis).Normalized();
                    var centre = Vector3.Lerp(cut.Centre, Vector3.TransformPosition(slot * MetreScale, chassis), t)
                        + Vector3.UnitZ * (.35f * MetreScale * MathF.Sin(MathF.PI * t));
                    DrawPiece(new(new Vector4(axis, 0), new Vector4(side, 0), new Vector4(Vector3.Cross(axis, side), 0),
                        new Vector4(centre, 1)), Vector3.Zero, log);
                } else DrawPiece(chassis, slot, log);
            }
        }

        // Stack sites (sarangok): an empty one shows its marking stakes, a filled one its round logs.
        private void DrawPiles(Terrain terrain, ForestryLogistics logistics, TimberInventory inventory)
        {
            movingStems.Clear();
            groundGrips.Clear();
            cutPieces.Clear();
            var forest = logistics.Forest;
            foreach (var m in logistics.Machines) {
                if (m.Kind != ForestMachineKind.Harvester) continue;
                var sample = m.WorkPresentation.Current ?? WorkAnimationSample.Capture(m, logistics);
                if (sample is not { State: ForestMachineState.Felling, ProcessorStem: { Id: > 0 } stem }) continue;
                movingStems[stem.Id] = stem;
                if (!stem.Standing ||
                    !forest.TryGetPresentedPatch(m.Tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) {
                    if (patch.Trees[i].Id != stem.Id) continue;
                    var original = patch.Trees[i];
                    if (!heldTrees.TryGetValue(stem.Id, out var tree)) {
                        heldTrees.Add(stem.Id, tree = terrain.HarvestTree(terrain.Map.Tiles[m.Tile], original, forest.ForestYear));
                    }
                    var root = stem.Point - Vector3.UnitZ * ProcessorStem.GripHeight;
                    if (terrain.CurvedEstate && terrain.TryGetVisualGround(root.X, root.Y, out var z)) root.Z = z;
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => tree.Standing(original, root, forest.ForestYear));
                    break;
                }
            }
            releasedTrees.Clear();
            foreach (ulong id in heldTrees.Keys)
                if (!movingStems.ContainsKey(id) && !byHand.ContainsKey(id)) releasedTrees.Add(id);
            foreach (ulong id in releasedTrees) heldTrees.Remove(id);
            terrain.VisitGroundTimber(logistics.Forest, (tile, patch) => DrawGroundTimber(terrain, tile, patch, logistics.Forest.ForestYear));
            if (inventory == null) {
                foreach (var stack in logistics.Stacks) DrawStack(stack.Tile, stack.Volume, stack.Pieces);
            } else {
                foreach (var stack in inventory.Stacks) DrawStack(stack.Key, stack.Value, inventory.Pieces.GetValueOrDefault(stack.Key) ?? []);
            }
            foreach (var mill in logistics.Mills) {
                double stock = inventory == null ? mill.Stock : inventory.Mills.GetValueOrDefault(mill.TileId).Stock;
                // Until departure the truck draws its delivery on the mill apron.
                if (inventory != null)
                    foreach (var load in inventory.Trucks.Values)
                        if (load.Yard && load.Site == mill.TileId && load.State == VehicleTransportState.Unloading)
                            stock -= Math.Max(0, load.BatchFill * load.Capacity - load.Amount);
                if (stock <= .0001) continue;
                DrawPile(MillPile(terrain, mill.Position), (float)stock, mill.LogDiameter, mill.TileId, yard: true);
            }
            void DrawStack(int tile, float volume, CutLog[] pieces)
            {
                if (pieces.Length > 0 || ForwarderLoading.Count(volume) > 0) Stack(terrain, tile, pieces, volume, logistics.StackAt(tile)?.Grades.Total.MeanDiameter ?? 0);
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
                        if (movingStems.TryGetValue(log.Tree.Id, out var stem) && tip != butt) {
                            if (stem.HeldAfterCut || stem.FallRemaining > 0) {
                                if (terrain.CurvedEstate && terrain.TryGetVisualGround(stem.X, stem.Y, out float z))
                                    stem = stem with { Z = z + ProcessorStem.GripHeight };
                                (butt, tip) = TimberHandlingPose.Falling(stem, butt, tip, radius);
                            }
                            var along = (tip - butt).Normalized();
                            if (!heldTrees.TryGetValue(stem.Id, out var tree)) {
                                heldTrees.Add(stem.Id, tree = terrain.HarvestTree(tile, log.Tree, log.Tree.AnchorYear));
                            }
                            groundGrips[stem.Id] = tree.Draw(log, butt, along, year, slash);
                            if (stem.HeldAfterCut && stem.FallRemaining <= 0)
                                cutPieces[stem.Id] = (butt - along * (.5f * HarvestedTree.PieceLength * MetreScale), along, log);
                            continue;
                        }
                        if (tip == butt || onRopes.Contains(log.Tree.Id)) continue;
                        tip.Z -= radius * (1 - StemTaper);   // the thin end lies on the ground as well
                        if (byHand.TryGetValue(log.Tree.Id, out var work)) {
                            if (work.Fall < 1) {
                                TerrainMap.SurfacePoint(tile, log.Tree.U, log.Tree.V, out float x, out float y, out float z);
                                (butt, tip) = TimberHandlingPose.Toppling(new(x, y, z + WorldScale.SawHeight), butt, tip, work.Fall);
                            }
                            if (!heldTrees.TryGetValue(log.Tree.Id, out var tree) || tree.Detail < terrain.CurrentForestLod)
                                heldTrees[log.Tree.Id] = tree = terrain.HarvestTree(tile, log.Tree, log.Tree.AnchorYear);
                            tree.Draw(log, butt, (tip - butt).Normalized(), year, slash, work.Fall < 1 ? 0 : Limbed(log, butt.Xy, tip.Xy, work.Man, work.Last), Math.Min(1, work.Fall));
                            if (tree.Cleared is > 0 and var clean) RoundLog(Matrix4.Identity, butt, Vector3.Lerp(butt, tip, clean), radius, StemSeed(log.Tree.Id), 1 - (1 - StemTaper) * clean);
                            continue;
                        }
                        RoundLog(Matrix4.Identity, butt, tip, radius, StemSeed(log.Tree.Id), StemTaper);
                    }
                });
            if (patch.UnattributedTimber > 0) {
                map.TryGetTileCenter(tile.Id, out var centre);
                if (terrain.CurvedEstate && terrain.TryGetVisualGround(centre.X,centre.Y,out float z)) centre.Z = z;
                DrawPile(Matrix4.CreateTranslation(centre), patch.UnattributedTimber, 0, tile.Id);
            }
        }

        // He clears the stem as he goes along it, a step ahead of himself, and the top with the last cuts.
        private static float Limbed(in GroundTimber log, Vector2 butt, Vector2 tip, PlanPoint man, float last)
        {
            var along = tip - butt;
            float way = Vector2.Dot(new Vector2((float)man.X, (float)man.Y) * MetreScale - butt, along) / along.LengthSquared * log.LengthMetres + .8f;
            return Math.Max(.01f, MathHelper.Lerp(Math.Clamp(way, 0, log.LengthMetres), log.LengthMetres, last));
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

        private void Stack(Terrain terrain, int tile, CutLog[] pieces, float volume, float diameter)
        {
            StackPlace(terrain.Map, tile, out Vector2 at, out Vector2 heading);
            Matrix4 placement = Placement(terrain, at, heading, 0.8f);
            float legacy = CutLog.Legacy(volume, pieces);
            DrawPile(placement, legacy, diameter, tile);
            var rack = new LogRack(false, legacy: legacy);
            foreach (var log in pieces) {
                var slot = rack.Place(log);
                int i = rolling.FindIndex(r => r.Tree == log.TreeId && r.Start == log.Start);
                if (i < 0) { DrawPiece(placement, slot, log); continue; }
                // It rolls up from where it was cut: over the ground first, then onto the others.
                var from = rolling[i]; var seat = Vector3.TransformPosition(slot * MetreScale, placement);
                float way = (seat - from.Centre).Length, t = TimberHandlingPose.Ease((float)(pileClock - from.Since) / Math.Clamp(way / (5 * MetreScale), 1.5f, 4));
                var axis = Vector3.Dot(from.Axis, placement.Row0.Xyz) < 0 ? -from.Axis : from.Axis;
                axis = Vector3.Lerp(axis, placement.Row0.Xyz, t).Normalized();
                var side = Vector3.Cross(Vector3.UnitZ, axis).Normalized();
                var now = Vector3.Lerp(from.Centre, seat, t); now.Z = MathHelper.Lerp(from.Centre.Z, seat.Z, TimberHandlingPose.Ease((t - .5f) * 2));
                float turn = Vector3.Dot(now - from.Centre, side) / (log.Diameter / 2 * MetreScale);
                DrawPiece(Matrix4.CreateRotationX(turn) * new Matrix4(new Vector4(axis, 0), new Vector4(side, 0), new Vector4(Vector3.Cross(axis, side), 0), new Vector4(now, 1)), Vector3.Zero, log);
            }
        }
        private double pileClock;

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
            // At most six 5.4 m bays, including the last log and a margin for the model.
            if (!RenderDevice.ObjectVisible(placement.Row3.Xyz, 34 * MetreScale)) return;
            int count = Math.Min(yard ? ForwarderLoading.YardLogs : 126, ForwarderLoading.Count(volume)), first = 0;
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
        internal static void DrawWorks(Matrix4 site, float tile, bool supplied, float progress = 0)
        {
            var frame = Matrix4.CreateScale(tile) * site;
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
        internal static void DrawIndustrialBuilding(Sawmill plant, Matrix4 site, float tile)
        {
            var frame = Matrix4.CreateScale(tile) * site;
            if (!RenderDevice.ObjectVisible(plant.Position, tile * 2)) return;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                ModelParts.Put(frame, plant.Kind is ForestIndustry.PowerPlant or ForestIndustry.CoalMine ? "power-plant" : "paper-mill"));
        }

        public void Dispose()
        {
            foreach (var m in models) m?.Dispose();
            foreach (var pile in pileModels) pile?.Renderer.Dispose();
            logRenderer?.Dispose(); logRenderer=null;logModel=null;logPose=null;logTried=false;
            ownSkidder?.Dispose(); ownSkidder = null; people.Dispose();
            landingLoader?.Dispose(); landingLoader = null; landingLoaderTried = false; loaders.Clear();
            standMachines.Dispose(); pedestalCrane?.Dispose(); pedestalCrane = null; weighbridgeRenderer?.Dispose(); weighbridgeRenderer = null; weighbridge = null; standsTried = false;
            bound.Dispose(); depotModel?.Dispose(); depotModel = null; cabinModel?.Dispose(); cabinModel = null; depotTried = false;
            foreach (var model in new[] { loaderModel, forkliftModel, cartModel, dozerModel, tipperModel }) model?.Dispose();
            loaderModel = forkliftModel = cartModel = dozerModel = tipperModel = null; yardTried = false;
            Array.Clear(models); Array.Clear(pileModels); Array.Clear(pilesTried);
            loadedModels = null;
        }
    }
}
