using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    static class VehicleRenderer
    {
        private sealed class FrameState
        {
            internal int OutlineBudget;
            internal float OutlinePixelsPerUnit, TruckScale = 1;
            internal ITruckModel Model, Rigid;
            internal TruckParts Parts;
            internal readonly Dictionary<string, FreightRig> Freight = new();
            internal TruckCrane Crane;
            // One per kind; null, and tried once only, where the file is not installed.
            internal readonly Dictionary<TruckKind, OwnCrane> OwnCranes = new();
            internal readonly Dictionary<TruckKind, ITruckModel> RigidTrucks = new();
            internal readonly System.Collections.Generic.Dictionary<int, TruckCranePose> Served = new();
            internal readonly System.Collections.Generic.Dictionary<Vehicle, RigModelFrames> ShadowRigs = new();
        }
        /// <summary>The lifts of this pass that a loader on the ground does, by landing or plant tile.</summary>
        internal static System.Collections.Generic.IReadOnlyDictionary<int, TruckCranePose> Served => State.Served;
        private static FrameState State => RenderDevice.GetState(static () => new FrameState());
        private static int outlineBudget { get => State.OutlineBudget; set => State.OutlineBudget = value; }
        private static float outlinePixelsPerUnit { get => State.OutlinePixelsPerUnit; set => State.OutlinePixelsPerUnit = value; }
        internal static void BeginFrame(RenderContext context, GraphicsSettings settings)
        {
            State.ShadowRigs.Clear();
            outlinePixelsPerUnit = context.PixelsPerWorldUnit;
            TexturedTruckModel.Settings = settings;
            // Edge highlight on every vehicle once it is a few pixels big: trucks and forest machines share the budget.
            outlineBudget = settings.Enhanced && settings.VehicleOutlines && context.PixelsPerWorldUnit >= 3 ?
                settings.Quality == GraphicsQuality.High ? 24 : settings.Quality == GraphicsQuality.Medium ? 12 : 4 : 0;
        }

        /// <summary>World-space outline width for one more vehicle this frame, or 0 when the budget is spent.</summary>
        internal static float TakeOutline(float scale = 1)
        {
            if (RenderDevice.Visuals?.ShadowPass == true || outlineBudget <= 0 || outlinePixelsPerUnit <= 0) return 0;
            outlineBudget--;
            return 0.8f / outlinePixelsPerUnit / scale;
        }
        public static void Draw(VehicleSystem vehicles, Terrain terrain, float interpolationAlpha, ForesTycoon.Rules.PresentationProfile profile = null, WorldPresentationFrame frame = null)
        {
            profile ??= ForesTycoon.Rules.PresentationProfile.Default;
            double wheelScale = ActorAnimationEvents.Time(profile, "truck.wheels", 1);
            State.Served.Clear();
            if (vehicles.Count == 0) return;
            UseModel(profile);
            float roadAlpha = frame == null ? interpolationAlpha : RigPresentation.RoadAlpha(interpolationAlpha);
            var state = State;
            var shadowRigs = state.ShadowRigs;
            bool shadow = RenderDevice.Visuals?.ShadowPass == true;
            {
                foreach (Vehicle vehicle in vehicles.Vehicles)
                {
                    // A dispatch queue at a bay is represented by its count, not stacked truck meshes.
                    if (vehicle.AtDepotGate || vehicle.FleetOwner?.Parking == true || vehicles.Hidden(vehicle)) continue;
                    var mesh = vehicle.Freight != null && FreightModel(vehicle.Freight) is { } rig ? rig.Truck : ModelFor(state, vehicle.SavedBody, vehicle.FleetOwner?.Kind ?? TruckKind.Crane);
                    float scale = mesh.Geometry.DisplayScale(vehicle.SavedBody);
                    var cargo = frame == null ? TruckLoad.Capture(vehicle) :
                        frame.Timber.Trucks.GetValueOrDefault(vehicle.Id);
                    if (vehicle.Kinematics != null) {
                        // Both passes use this frame's same interpolation time and ground contacts.
                        // Consume once so standalone colour draws also work without a shadow pass.
                        if (shadow || !shadowRigs.Remove(vehicle, out var frames)) {
                            var pose = vehicle.Presentation.Sample(roadAlpha) ?? vehicle.Kinematics.Interpolated(vehicle.PreviousRigPose, interpolationAlpha);
                            frames = RigRenderer.TruckFrames(pose, mesh, terrain.Map, scale, vehicle.Spec.ModelBinding);
                            if (shadow) shadowRigs[vehicle] = frames;
                        }
                        DrawRig(mesh, scale, frames, vehicle, frame, cargo, wheelScale, terrain.Map);
                        continue;
                    }
                    double routePosition = vehicle.InterpolatedRoutePosition(interpolationAlpha);
                    if (vehicle.RoadRoute != null)
                    {
                        vehicle.RoadRoute.GetPose(routePosition, out Vector3 center, out Vector3 forward,
                            out Vector3 left, out Vector3 up, mesh.Wheelbase*scale, mesh.AxleMidpoint*scale);
                        frame?.Place(ActorPresentationEvents.TruckId(vehicle), center);
                        if (Culled(mesh, center, scale)) continue;
                        var (articulation, trailerPitch) = mesh.Articulated ? Articulation(vehicle.RoadRoute, routePosition, center, forward, left, up, scale) : (0f, 0f);
                        DrawTruck(mesh, new VehicleTransform(center, forward, left, up), cargo, scale, articulation, trailerPitch,
                            (float)(routePosition * vehicle.RoadRoute.TileLength / (0.23*scale) * wheelScale),
                            vehicle.RoadRoute.BodyCurvature(routePosition,mesh.Wheelbase*scale),
                            VehicleVisualMotion.Suspension(routePosition*vehicle.RoadRoute.TileLength,
                                (float)vehicle.CurrentSpeed,Math.Max(vehicle.RoadRoute.Roughness(routePosition,mesh.Wheelbase*scale),vehicle.RoadDamage),vehicle.CargoFill), terrain.Map);
                        continue;
                    }
                    vehicle.GetSegment(vehicle.InterpolatedRoutePosition(interpolationAlpha),
                        out int fromTile, out int toTile, out float amount);
                    if (!terrain.Map.TryGetRoadTileCenter(fromTile, out Vector3 from)
                        || !terrain.Map.TryGetRoadTileCenter(toTile, out Vector3 to)) continue;

                    Vector3 direction = to - from;
                    float yaw = MathF.Atan2(direction.Y, direction.X);
                    float horizontalLength = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
                    float pitch = MathF.Atan2(direction.Z, horizontalLength);
                    Vector3 position = Vector3.Lerp(from, to, amount);
                    position.Z += 0.025f;
                    frame?.Place(ActorPresentationEvents.TruckId(vehicle), position);
                    if (Culled(mesh, position, scale)) continue;
                    DrawTruck(mesh, new VehicleTransform(position, yaw, pitch), cargo, scale, map: terrain.Map);
                }
            }
        }

        private static bool Culled(ITruckModel mesh, Vector3 center, float scale) => !RenderDevice.ObjectVisible(center, mesh.Radius * scale + 0.5f);

        /// <summary>
        /// Semi-trailer yaw relative to the tractor: the trailer points from its own axle group, which rolls along
        /// the road behind, to the kingpin on the tractor. So in a bend the trailer cuts in and its wheels follow the arc,
        /// and over a crest or a dip it pitches so its wheels stay on the road. Both angles are in the tractor's frame.
        /// </summary>
        internal static (float Yaw, float Pitch) Articulation(VehicleRoadRoute route, double position, Vector3 center,
            Vector3 forward, Vector3 left, Vector3 up, float scale)
        {
            EnsureModel();
            if (!importedModel.Articulated) return (0, 0);
            // The kingpin projected to road level (the pose centre is at road level).
            Vector3 kingpin = center + forward * (importedModel.Kingpin * scale);
            // Find the road point exactly one trailer length from the kingpin (the arc and the tractor's chord differ).
            float length = (importedModel.Kingpin - importedModel.TrailerAxle) * scale;
            float behind = (importedModel.AxleMidpoint - importedModel.TrailerAxle) * scale;
            Vector3 d = kingpin - route.PointBehind(position, behind);
            for (int i = 0; i < 4; i++)
            {
                behind += length - d.Length;
                d = kingpin - route.PointBehind(position, behind);
            }
            float x = Vector3.Dot(d, forward), y = Vector3.Dot(d, left), z = Vector3.Dot(d, up);
            if (x * x + y * y < 1e-8f) return (0, 0);
            return (Math.Clamp(MathF.Atan2(y, x), -1.2f, 1.2f), Math.Clamp(MathF.Atan2(z, MathF.Sqrt(x * x + y * y)), -0.5f, 0.5f));
        }

        /// <summary>Height of the drawn trailer axle above the road under it (diagnostics), world units.</summary>
        internal static float TrailerAxleGap(VehicleRoadRoute route, double position)
        {
            EnsureModel();
            float scale = TruckScale;
            route.GetPose(position, out Vector3 center, out Vector3 forward, out Vector3 left, out Vector3 up,
                importedModel.Wheelbase * scale, importedModel.AxleMidpoint * scale);
            var (yaw, pitch) = Articulation(route, position, center, forward, left, up, scale);
            var hinge = Matrix4.CreateTranslation(-importedModel.Kingpin, 0, 0) * Matrix4.CreateRotationY(-pitch)
                * Matrix4.CreateRotationZ(yaw) * Matrix4.CreateTranslation(importedModel.Kingpin, 0, 0);
            Vector3 local = Vector3.TransformPosition(new Vector3(importedModel.TrailerAxle, 0, 0), hinge) * scale;
            Vector3 world = center + forward * local.X + left * local.Y + up * local.Z;
            // Road height under the drawn axle: search along the road for the nearest point in plan.
            float best = float.MaxValue, height = 0;
            for (float behind = 0; behind < importedModel.Radius * 2 * scale; behind += 0.01f * scale)
            {
                Vector3 road = route.PointBehind(position, behind);
                float plan = (road.Xy - world.Xy).LengthSquared;
                if (plan < best) { best = plan; height = road.Z; }
            }
            return world.Z - height;
        }

        internal static float TruckScale { get => State.TruckScale; set => State.TruckScale = value; }

        private static void DrawRig(ITruckModel mesh, float scale, RigModelFrames frames, Vehicle vehicle,
            WorldPresentationFrame frame, TruckLoad cargo, double wheelScale, TerrainMap map)
        {
            if (vehicle != null) frame?.Place(ActorPresentationEvents.TruckId(vehicle), frames.Tractor.Row3.Xyz);
            // The loader beside a truck may be in view when the truck is not, and it follows this truck's lift.
            bool served = cargo.Loader && cargo.State is VehicleTransportState.Loading or VehicleTransportState.Unloading;
            if (!served && Culled(mesh, frames.Tractor.Row3.Xyz, scale) && (!frames.HasTrailer || Culled(mesh, frames.Trailer.Row3.Xyz, scale))) return;
            frames.WheelAnimation = wheelScale;
            mesh.Draw(Matrix4.Identity, TrailerFill(mesh, cargo), 0, outlineWidth: TakeOutline(scale),
                rigFrames: frames, logRadius: cargo.Diameter * WorldScale.MetresToWorld * .5f / scale);
            if (!mesh.Articulated || frames.HasTrailer)
                DrawCargo(mesh, cargo, frames.HasTrailer ? frames.Trailer : frames.Tractor, map);
        }

        // Logs lie on every truck where the crane or the loader puts them, so nothing jumps when the work begins or ends.
        // Only a model without log meshes of its own to lay out keeps its built-in load.
        internal static float TrailerFill(ITruckModel mesh, TruckLoad load) =>
            mesh.Articulated && mesh is not TexturedTruckModel && load.Freight == null ? load.Fill : 0;

        private static void DrawCargo(ITruckModel mesh, TruckLoad load, Matrix4 bed, TerrainMap map)
        {
            if (load.Freight != null) {
                if (FreightModel(load.Freight) is { } rig && rig.Truck == mesh) { rig.DrawLoad(bed, load, TexturedTruckModel.Settings as GraphicsSettings ?? new GraphicsSettings()); return; }
                VehicleCargoGeometry.Draw(mesh, load.Freight.Cargo, load.Fill, bed);
                return;
            }
            if (mesh.Articulated && mesh is not TexturedTruckModel) return;
            var cargo = mesh.Geometry.Cargo;
            if (!float.IsFinite(cargo.Min.X) || cargo.Max.Y <= cargo.Min.Y) return;
            var state = State;
            var lift = TruckCranePose.Sample(cargo, bed, map, load);
            var timber = mesh.Articulated || RigidTruck.Of(load.Kind) != null ? mesh as TexturedTruckModel : null;
            if (timber != null && !load.Crane) {
                if (load.Loader && load.State is VehicleTransportState.Loading or VehicleTransportState.Unloading) state.Served[load.Site] = lift;
                timber.DrawTimber(lift);
                return;
            }
            if (!state.OwnCranes.TryGetValue(load.Kind, out var own))
                state.OwnCranes[load.Kind] = own = OwnCrane.Load(load.Kind == TruckKind.CraneRear ? "truck-crane-rear.glb" : "truck-crane.glb", "crane", whole: false);
            if (timber != null && own != null) {
                timber.DrawTimber(lift);
                own.Draw(Matrix4.CreateTranslation(-own.Foot) * lift.Frame, lift.Grip * lift.Frame, lift.Opening, TexturedTruckModel.Settings as GraphicsSettings ?? new GraphicsSettings());
                return;
            }
            var loader = state.Crane ??= new TruckCrane();
            loader.Draw(mesh, lift);
        }

        internal static void DrawParked(Terrain terrain, Vector3 position, float yaw, FleetTruck truck, float alpha,
            WorldPresentationFrame frame, TruckSpec spec, double wheelScale, ForesTycoon.Rules.PresentationProfile presentation)
        {
            UseModel(presentation);
            var vehicle = truck.Vehicle;
            var state = State;
            var mesh = ModelFor(state, truck.Rigid?.Body ?? vehicle?.SavedBody, truck.Kind);
            var standing = default(TruckLoad) with { Crane = !truck.Craneless, Kind = truck.Kind };
            var model = mesh.Geometry;
            float scale = model.DisplayScale(truck.Rigid?.Body ?? vehicle?.SavedBody);
            bool moving = truck.Manoeuvring && vehicle?.RoadRoute != null;
            if (!moving && Culled(mesh, position, scale * 2)) return;
            var path = Depot.TruckPath(moving ? vehicle : null, vehicle?.SavedBody ?? model, position, yaw, terrain.Map.TileWidth, truck.Parking);
            var profile = vehicle?.Kinematics?.Profile ?? spec.Geometry;
            if (model.Articulated && profile is { Steering: SteeringGeometry.Axle, Trailers.Length: 1 }) {
                var binding = spec.ModelBinding ?? GameTuning.Default.Truck.ModelBinding;
                var fit = model.Fit(binding, scale, mesh.WheelTrack, mesh.WheelRadius);
                float progress = moving ? truck.Home.Sample(alpha) : 0;
                var rig = RigRenderer.YardRig(profile, fit, path, progress);
                float ground = path(progress).Position.Z - TruckGroundAlignment.Lift;
                var frames = RigRenderer.TruckFrames(rig, mesh, scale, (_, _) => ground, binding);
                DrawRig(mesh, scale, frames, moving ? vehicle : null, frame, vehicle == null ? standing : TruckLoad.Capture(vehicle), wheelScale, terrain.Map);
                return;
            }
            if (!moving) {
                DrawTruck(mesh, new VehicleTransform(position, yaw, 0), standing, scale);
                return;
            }
            var pose = path(truck.Home.Sample(alpha));
            var centre = pose.Position - new Vector3(MathF.Cos(pose.Yaw), MathF.Sin(pose.Yaw), 0) * (model.Rear * scale);
            frame?.Place(ActorPresentationEvents.TruckId(vehicle), pose.Position);
            if (Culled(mesh, centre, scale)) return;
            DrawTruck(mesh, new VehicleTransform(centre, pose.Yaw, 0), standing, scale, pose.Articulation,
                wheelAngle: pose.Travel / (mesh.WheelRadius * scale), curvature: pose.Curvature);
        }

        private static void DrawTruck(ITruckModel mesh, VehicleTransform transform, TruckLoad cargo, float scale, float articulation = 0, float trailerPitch = 0, float wheelAngle = 0,float curvature=0,Matrix4? suspension=null, TerrainMap map = null)
        {
            Matrix4 matrix=new Matrix4(
                new Vector4(transform.Apply(1,0,0)-transform.Apply(0,0,0),0),
                new Vector4(transform.Apply(0,1,0)-transform.Apply(0,0,0),0),
                new Vector4(transform.Apply(0,0,1)-transform.Apply(0,0,0),0),
                new Vector4(transform.Apply(0,0,0),1));
            using(RenderDevice.CreateStateScope().Disable(RenderCapability.CullFace))
                {
                float outline = RenderDevice.Visuals?.ShadowPass != true && outlineBudget > 0 ? 0.7f / outlinePixelsPerUnit / scale : 0;
                if (outline > 0) outlineBudget--;
                var modelFrame = Matrix4.CreateScale(scale) * matrix;
                mesh.Draw(modelFrame, TrailerFill(mesh, cargo), wheelAngle, curvature, scale, suspension, outline,
                    articulation, trailerPitch, logRadius: cargo.Diameter * WorldScale.MetresToWorld * .5f / scale);
                float pin = mesh.Kingpin;
                var hinge = Matrix4.CreateTranslation(-pin, 0, 0) * Matrix4.CreateRotationY(-trailerPitch)
                    * Matrix4.CreateRotationZ(articulation) * Matrix4.CreateTranslation(pin, 0, 0);
                DrawCargo(mesh, cargo, hinge * (suspension ?? Matrix4.Identity) * modelFrame, map);
            }
        }

        private static ITruckModel importedModel { get => State.Model; set => State.Model = value; }
        internal static TruckGeometry Geometry { get { EnsureModel(); return importedModel.Geometry; } }
        internal static float ModelWidth { get { EnsureModel(); return importedModel.Width; } }
        internal static bool ModelArticulated { get { EnsureModel(); return importedModel.Articulated; } }
        // A save made without the optional library used the bundled rigid truck.
        // Keep its actual mesh instead of fitting a full semi-trailer behind its rear axle.
        private static ITruckModel ModelFor(FrameState state, TruckGeometry saved, TruckKind kind)
        {
            if (RigidTruck.Of(kind) is not { } rigid) return ModelFor(saved, state.Model, ref state.Rigid);
            if (!state.RigidTrucks.TryGetValue(kind, out var own))
                state.RigidTrucks[kind] = own = TruckParts.LoadRigid(kind == TruckKind.Old ? "truck-old.glb" : "truck-crane-rear.glb") is { } model ? new TexturedTruckModel(model, rigid.Body) : null;
            return own ?? (state.Rigid ??= GlbTruckModel.Load(ContentFiles.Find("Assets/Vehicles/log-truck.glb")));
        }

        internal static ITruckModel ModelFor(TruckGeometry saved, ITruckModel configured, ref ITruckModel rigid)
        {
            if (saved is not { Articulated: false } || !configured.Articulated) return configured;
            rigid ??= GlbTruckModel.Load(ContentFiles.Find("Assets/Vehicles/log-truck.glb"));
            return saved == rigid.Geometry ? rigid : configured;
        }


        internal static ITruckModel LoadModel(string path) => path.EndsWith("-textured.glb", StringComparison.Ordinal)
            ? new TexturedTruckModel(path) : GlbTruckModel.Load(path);

        internal static ITruckModel LoadModel(TruckParts parts) =>
            parts.Load(out _) is { } model ? new TexturedTruckModel(model) : LoadModel(ModelPath());

        internal static TruckGeometry UseModel(ForesTycoon.Rules.PresentationProfile profile)
        {
            var state = State;
            var parts = TruckParts.From(profile);
            if (state.Model == null || state.Parts != parts) {
                var next = LoadModel(parts);
                if (state.Model == null) RenderDevice.Disposing += DisposeImportedModel;
                else state.Model.Dispose();
                ForgetFreight(state);
                state.Parts = parts;
                state.Model = next;
            }
            return state.Model.Geometry;
        }

        // Null, and tried once only, where a part of the rig is not installed.
        private static FreightRig FreightModel(IndustryFreight order)
        {
            var state = State; string trailer = FreightRig.Trailer(order);
            if (!state.Freight.TryGetValue(trailer, out var rig)) state.Freight[trailer] = rig = FreightRig.Load(state.Parts, trailer);
            return rig;
        }
        private static void ForgetFreight(FrameState state) { foreach (var rig in state.Freight.Values) rig?.Dispose(); state.Freight.Clear(); }

        private static void EnsureModel()
        {
            if (importedModel == null) UseModel(null);
        }

        /// <summary>
        /// The purchased truck (tools/convert_licensed_truck.py, kept out of git: its licence forbids redistribution)
        /// when it is installed locally; otherwise the repository's own log truck.
        /// </summary>
        internal static string ModelPath()
        {
            string licensed = ContentFiles.Find("Assets/Licensed/log-truck-textured.glb");
            return System.IO.File.Exists(licensed) ? licensed : ContentFiles.Find("Assets/Vehicles/log-truck.glb");
        }
        internal static void DisposeImportedModel()
        {
            var state = State;
            state.Model?.Dispose();
            state.Rigid?.Dispose();
            ForgetFreight(state);
            state.Crane?.Dispose();
            state.Crane = null;
            foreach (var crane in state.OwnCranes.Values) crane?.Dispose();
            foreach (var truck in state.RigidTrucks.Values) truck?.Dispose();
            state.OwnCranes.Clear(); state.RigidTrucks.Clear();
            state.Model = state.Rigid = null;
        }

        internal static void DrawPreview(float cargoFill)
        {
            EnsureModel();
            using(RenderDevice.CreateStateScope().Disable(RenderCapability.CullFace))
                importedModel.Draw(Matrix4.Identity,cargoFill,0);
        }

        private readonly struct VehicleTransform
        {
            private readonly Vector3 position;
            private readonly Vector3 forward, left, up;

            public VehicleTransform(Vector3 position, Vector3 forward, Vector3 left, Vector3 up)
            {
                this.position = position;
                this.forward = forward;
                this.left = left;
                this.up = up;
            }

            public VehicleTransform(Vector3 position, float yawRadians, float pitchRadians)
            {
                this.position = position;
                forward = new Vector3(MathF.Cos(yawRadians) * MathF.Cos(pitchRadians), MathF.Sin(yawRadians) * MathF.Cos(pitchRadians), MathF.Sin(pitchRadians));
                left = new Vector3(-MathF.Sin(yawRadians), MathF.Cos(yawRadians), 0);
                up = Vector3.Cross(forward, left);
            }

            public Vector3 Apply(float x, float y, float z)
            {
                return position + forward * x + left * y + up * z;
            }
        }
    }
}
