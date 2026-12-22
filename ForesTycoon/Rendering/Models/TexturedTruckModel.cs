using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>What the vehicle renderer needs from a log truck model, whichever format it comes in.</summary>
    internal interface ITruckModel : IDisposable
    {
        float Radius { get; }
        float Width { get; }
        float Wheelbase { get; }
        float AxleMidpoint { get; }
        float WheelTrack => Width * .82f;
        float WheelRadius => .23f;
        float KingpinHeight => WheelRadius * 2;
        /// <summary>Model X of the kingpin and of the semi-trailer's axle group; equal when the model is rigid.</summary>
        float Kingpin => 0;
        float TrailerAxle => 0;
        bool Articulated => Kingpin > TrailerAxle;
        /// <param name="articulation">Trailer yaw relative to the tractor about the kingpin, radians (+ = to the left).</param>
        /// <param name="logRadius">Trunk radius of the load in model units; 0 keeps the model's own logs.</param>
        /// <param name="trailerPitch">Trailer pitch relative to the tractor, radians (+ = kingpin above the trailer axle).</param>
        void Draw(Matrix4 transform, float cargoFill, float wheelAngle, float curvature = 0, float scale = 1,
            Matrix4? suspension = null, float outlineWidth = 0, float articulation = 0, float trailerPitch = 0, RigModelFrames rigFrames = null, float logRadius = 0);
    }

    /// <summary>
    /// The textured log truck produced by tools/convert_licensed_truck.py (game frame, +X forward, +Z up).
    /// Drawn through the textured model renderer: "wheel_*" nodes sit at their centres and spin (front ones also
    /// steer), "cargo_*" nodes appear bottom-up with the load, and "body" follows the suspension. A "trailer" node
    /// (placed at the kingpin) makes the semi-trailer articulated: it, its "trailer_wheel_*" nodes and the logs
    /// turn about the kingpin.
    /// </summary>
    internal sealed class TexturedTruckModel : ITruckModel
    {
        private enum Kind : byte { Body, FrontWheel, RearWheel, Cargo, Trailer, TrailerWheel }

        private readonly AnimatedGlbModel model;
        private readonly AnimatedModelRenderer renderer;
        private readonly AnimatedGlbModel.Pose pose;
        private readonly Matrix4[] rest;
        private readonly Kind[] kinds;
        private readonly int cargoCount;
        private readonly int[] cargoOrder;
        private readonly Vector3[] cargoCentre;
        private readonly float cargoRadius;

        public float Radius { get; }
        public float Width { get; }
        public float Wheelbase { get; }
        public float AxleMidpoint { get; }
        public float WheelTrack { get; }
        public float WheelRadius { get; }
        public float KingpinHeight { get; }
        public float Kingpin { get; }
        public float TrailerAxle { get; }

        /// <summary>Shading settings of the current frame; set by the vehicle renderer.</summary>
        private sealed class SettingsState { internal IShadingSettings Settings; }
        internal static IShadingSettings Settings {
            get => RenderDevice.GetState(static () => new SettingsState()).Settings;
            set => RenderDevice.GetState(static () => new SettingsState()).Settings = value;
        }

        internal TexturedTruckModel(string path)
        {
            model = AnimatedGlbModel.Load(path);
            renderer = new AnimatedModelRenderer(model);
            pose = model.CreatePose();
            pose.Evaluate(null, 0);
            rest = (Matrix4[])pose.World.Clone();
            kinds = new Kind[model.Nodes.Length];
            var cargo = new System.Collections.Generic.List<int>();
            float front = 0, rear = 0, trailerAxle = 0, kingpin = 0, frontSide = 0, frontHeight = 0; int frontCount = 0, rearCount = 0, trailerCount = 0;
            bool trailer = false;
            for (int i = 0; i < kinds.Length; i++)
            {
                string name = model.Nodes[i].Name ?? "";
                kinds[i] = name.StartsWith("wheel_front", StringComparison.Ordinal) ? Kind.FrontWheel
                    : name.StartsWith("wheel_", StringComparison.Ordinal) ? Kind.RearWheel
                    : name.StartsWith("trailer_wheel_", StringComparison.Ordinal) ? Kind.TrailerWheel
                    : name == "trailer" ? Kind.Trailer
                    : name.StartsWith("cargo_", StringComparison.Ordinal) ? Kind.Cargo : Kind.Body;
                float x = rest[i].Row3.X;
                if (kinds[i] == Kind.FrontWheel) { front += x; frontSide += Math.Abs(rest[i].Row3.Y); frontHeight += rest[i].Row3.Z; frontCount++; }
                else if (kinds[i] == Kind.TrailerWheel) { trailerAxle += x; trailerCount++; }
                else if (kinds[i] == Kind.Trailer) { kingpin = x; trailer = true; }
                else if (kinds[i] == Kind.RearWheel) { rear += x; rearCount++; }
                else if (kinds[i] == Kind.Cargo) cargo.Add(i);
            }
            if (frontCount == 0 || rearCount == 0) throw new System.IO.InvalidDataException("Truck model has no axles.");
            cargoOrder = cargo.ToArray(); // the converter writes logs bottom-up
            cargoCount = cargoOrder.Length;
            front /= frontCount; rear /= rearCount;
            Wheelbase = front - rear; AxleMidpoint = (front + rear) * 0.5f;
            WheelTrack = frontSide * 2 / frontCount;
            WheelRadius = frontHeight > .001f ? frontHeight / frontCount : .23f;
            if (trailer && trailerCount > 0 && trailerAxle / trailerCount < kingpin) { Kingpin = kingpin; TrailerAxle = trailerAxle / trailerCount; }
            float minY = float.MaxValue, maxY = float.MinValue, radius = 0, couplingHeight = 0;
            var cargoMin = new Vector3[kinds.Length];
            var cargoMax = new Vector3[kinds.Length];
            Array.Fill(cargoMin, Vector3.PositiveInfinity);
            Array.Fill(cargoMax, Vector3.NegativeInfinity);
            foreach (var mesh in model.Meshes)
                for (int v = 0; v < mesh.Vertices.Length; v += 16)
                {
                    var p = Vector3.TransformPosition(new Vector3(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]), rest[mesh.Node]);
                    minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); radius = Math.Max(radius, p.Length);
                    if (kinds[mesh.Node] == Kind.Cargo) {
                        cargoMin[mesh.Node] = Vector3.ComponentMin(cargoMin[mesh.Node], p);
                        cargoMax[mesh.Node] = Vector3.ComponentMax(cargoMax[mesh.Node], p);
                    }
                    if (kinds[mesh.Node] == Kind.Body && Math.Abs(p.X - Kingpin) < Wheelbase * .12f && Math.Abs(p.Y) < WheelTrack * .4f)
                        couplingHeight = Math.Max(couplingHeight, p.Z);
                }
            Width = maxY - minY; Radius = radius;
            cargoCentre = new Vector3[cargoCount];
            for (int i = 0; i < cargoCount; i++) {
                int node = cargoOrder[i];
                bool drawn = float.IsFinite(cargoMin[node].X);
                cargoCentre[i] = drawn ? (cargoMin[node] + cargoMax[node]) * .5f : rest[node].Row3.Xyz;
                if (drawn) cargoRadius = Math.Max(cargoRadius, (cargoMax[node].Y - cargoMin[node].Y) * .5f);
            }
            KingpinHeight = couplingHeight > WheelRadius ? couplingHeight : WheelRadius * 2;
            if (!float.IsFinite(Width) || Width <= 0) throw new System.IO.InvalidDataException("Invalid truck width.");
        }

        public void Draw(Matrix4 transform, float cargoFill, float wheelAngle, float curvature = 0, float scale = 1,
            Matrix4? suspension = null, float outlineWidth = 0, float articulation = 0, float trailerPitch = 0, RigModelFrames rigFrames = null, float logRadius = 0)
        {
            float loaded = Math.Clamp(cargoFill, 0, 1) * cargoCount;
            int visible = (int)MathF.Ceiling(loaded);
            var body = suspension ?? Matrix4.Identity;
            // The semi-trailer, its wheels and its logs turn and pitch about the kingpin (rear down when it sits lower).
            var hinge = Kingpin > TrailerAxle
                ? Matrix4.CreateTranslation(-Kingpin, 0, 0) * Matrix4.CreateRotationY(-trailerPitch) * Matrix4.CreateRotationZ(articulation)
                    * Matrix4.CreateTranslation(Kingpin, 0, 0)
                : Matrix4.Identity;
            Matrix4 cargoSupport = rigFrames == null ? hinge * body : Kingpin <= TrailerAxle ? rigFrames.Tractor :
                rigFrames.HasTrailer ? rigFrames.Trailer : Matrix4.CreateScale(0);
            for (int i = 0; i < kinds.Length; i++)
            {
                switch (kinds[i])
                {
                    case Kind.FrontWheel:
                    case Kind.RearWheel:
                        float steer = kinds[i] == Kind.FrontWheel
                            ? VehicleVisualMotion.Steering(curvature, Wheelbase * scale, rest[i].Row3.Y * scale) : 0;
                        pose.World[i] = Matrix4.CreateRotationY(-wheelAngle) * Matrix4.CreateRotationZ(steer) * rest[i];
                        break;
                    case Kind.TrailerWheel:
                        pose.World[i] = Matrix4.CreateRotationY(-wheelAngle) * rest[i] * hinge;
                        break;
                    case Kind.Trailer:
                        pose.World[i] = rest[i] * hinge * body;
                        break;
                    case Kind.Cargo:
                        pose.World[i] = rest[i] * cargoSupport;
                        break;
                    default:
                        pose.World[i] = rest[i] * body;
                        break;
                }
            }
            if (rigFrames != null) {
                for (int i = 0; i < kinds.Length; i++) {
                    bool wheel = kinds[i] is Kind.FrontWheel or Kind.RearWheel or Kind.TrailerWheel;
                    if (kinds[i] == Kind.Cargo) continue;
                    bool trailer = kinds[i] == Kind.Trailer;
                    pose.World[i] = wheel || trailer && !rigFrames.HasTrailer ? Matrix4.CreateScale(0) :
                        rest[i] * (trailer ? rigFrames.Trailer : rigFrames.Tractor);
                }
            }
            // Logs pop into their places one by one, about their own centres and before the trailer articulates.
            float thickness = LogBundle.Size(cargoRadius > 0 ? logRadius / cargoRadius : 0, out int bundle);
            void Logs(int piece)
            {
                for (int k = 0; k < cargoCount; k++) {
                    // Logs beyond the current load collapse to a point instead of being drawn.
                    if (k >= visible) { pose.World[cargoOrder[k]] = Matrix4.CreateScale(0); continue; }
                    float pop = k == visible - 1 ? LogBundle.Pop(loaded - k) : 1;
                    var shape = Matrix4.CreateTranslation(-cargoCentre[k]) * Matrix4.CreateScale(1, thickness, thickness)
                        * Matrix4.CreateTranslation(LogBundle.Offset(bundle, piece) * cargoRadius) * Matrix4.CreateScale(pop) * Matrix4.CreateTranslation(cargoCentre[k]);
                    pose.World[cargoOrder[k]] = rest[cargoOrder[k]] * shape * cargoSupport;
                }
            }
            Logs(0);
            var settings = Settings ?? new GraphicsSettings();
            renderer.Draw(pose, transform, settings, outlineWidth * scale, sourceMaterial: true);
            if (bundle == 1 || visible == 0) return;
            for (int i = 0; i < kinds.Length; i++) if (kinds[i] != Kind.Cargo) pose.World[i] = Matrix4.CreateScale(0);
            for (int piece = 1; piece < bundle; piece++) {
                Logs(piece);
                renderer.Draw(pose, transform, settings, outlineWidth * scale, sourceMaterial: true);
            }
        }

        public void Dispose() => renderer.Dispose();
    }
}
