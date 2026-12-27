using System;
using System.Drawing;
using ForesTycoon.Models;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal sealed record RigModelFrames(Matrix4 Tractor, Matrix4 Trailer, bool HasTrailer, RigVisualPose Visual)
{
    internal double WheelAnimation = 1;

    internal Matrix4 Wheel(Vector3 pivot, bool trailer)
    {
        if (trailer && !HasTrailer) return Matrix4.CreateScale(0);
        var hub = Vector3.TransformPosition(pivot, trailer ? Trailer : Tractor);
        float scale = Visual.Appearance.BodyScale;
        return Matrix4.CreateScale(scale) * Visual.ModelWheel(hub, trailer ? Visual.Units.Length - 1 : 0,
            pivot.Z * scale, WheelAnimation);
    }
}

/// <summary>Presentation of the simulation's configured axles. Wheels never infer steering from a road polyline.</summary>
internal static class RigRenderer
{
    // Both the skinned tipper and the rigid library cars name their hubs in axle order.
    // Keep the model's wheel arches and the editor's fit. Suspension, roll and steering
    // are read from the same contacts as the built-in vehicles, including in the shadow pass.
    private static readonly string[] Hubs = ["Wheel_front.L", "Wheel_front.R", "Wheel_back_001.L",
        "Wheel_back_001.R", "Wheel_back_002.L", "Wheel_back_002.R"];

    internal static void ImportedWheels(ImportedSceneAsset asset, RigVisualPose pose, Matrix4 fit, Matrix4 body)
    {
        asset.Pose.Evaluate(null, 0);
        var local = asset.Normalization * fit;
        var inverse = (local * body).Inverted();
        for (int node = 0; node < asset.Model.Nodes.Length; node++) {
            int i = Array.IndexOf(Hubs, asset.Model.Nodes[node].Name);
            if (i < 0 || i >= pose.Wheels.Length) continue;
            var rest = asset.Pose.World[node] * local;
            var hub = Vector3.TransformPosition(rest.Row3.Xyz, body);
            var wheel = pose.WheelFrames[i];
            // The authored tyre can be smaller than the standard physics tyre.
            float radius = rest.Row3.Z;
            hub.Z = wheel.Row3.Z + (radius - (float)pose.Profile.Axles[i / 2].Radius * pose.Appearance.RadiusScale);
            wheel.Row3 = new(hub, 1);
            rest.Row3 = Vector4.UnitW;
            asset.Pose.World[node] = rest * Matrix4.CreateRotationY((float)pose.Wheels[i].Roll) * wheel * inverse;
        }
    }

    internal static void ServiceWheels(string model, Matrix4 scale, ServiceCar car, RigVisualPose pose, double remainingMetres)
    {
        // Old content packs have the fire engine tyres welded into the body.
        if (!ModelParts.HasPart(model, "wheel_fl")) return;
        for (int i = 0; i < pose.Wheels.Length; i++) {
            var wheel = pose.Wheels[i];
            var axle = car.Profile.Axles[i / 2];
            string part = wheel.AxleId + (wheel.Left ? "l" : "r");
            float angle = (float)(wheel.Roll - remainingMetres / axle.Radius);
            // Undo the model's nonuniform storage scale before turning the tyre.
            var frame = scale * Matrix4.CreateRotationY(angle) * pose.WheelFrames[i];
            ModelParts.Put(frame, model, part, atHub: true);
        }
    }

    // A yard manoeuvre can be sampled out of order (paused, reloaded or
    // interpolated). Integrate from its start on a fixed grid including both
    // gear changes, never from the previous rendered frame.
    internal static VehicleKinematics YardRig(RigProfile profile, RigAppearance fit,
        Func<float, Depot.YardPose> path, float progress)
    {
        static PlanPoint Axle(Depot.YardPose pose) => new(pose.Position.X / (double)WorldScale.MetresToWorld,
            pose.Position.Y / (double)WorldScale.MetresToWorld);
        var start = path(0);
        var rig = new VehicleKinematics(profile, Axle(start), start.Yaw) { WheelFit = fit };
        const int steps = 125;
        for (int i = 0; i <= steps; i++) {
            float at = Math.Min(progress, (float)i / steps);
            var p = i == 0 ? start : path(at);
            rig.MoveOnTrack(Axle(p), p.Yaw, p.Articulation);
            if (at >= progress) break;
        }
        // Use the tangent at the displayed time. A tiny final fractional step
        // alone loses precision near a stop and makes the steering flutter.
        const float h = 1f / steps;
        var a = path(Math.Max(0, progress - h));
        var b = path(Math.Min(1, progress + h));
        double turn = VehicleKinematics.Wrap(b.Yaw - a.Yaw);
        double distance = (Axle(b) - Axle(a)).Dot(PlanPoint.Forward(a.Yaw + turn * .5));
        if (Math.Abs(distance) > .0001) {
            float weight = TimberHandlingPose.Ease(Math.Min(progress, 1 - progress) / (3 * h));
            rig.AimOnTrack(distance, turn * weight, (turn + b.Articulation - a.Articulation) * weight);
        }
        return rig;
    }

    internal static RigModelFrames TruckFrames(VehicleKinematics rig, ITruckModel model, TerrainMap map, float legacyScale, RigModelBinding binding = null)
        => TruckFrames(rig, model, legacyScale, (x, y) => { map.TryGetDrivingSurfaceZ(x, y, out float z); return z; }, binding);

    internal static RigModelFrames TruckFrames(VehicleKinematics rig, ITruckModel model, float legacyScale, Func<float, float, float> height, RigModelBinding binding = null)
    {
        binding ??= VehicleGeometryProfiles.TruckBinding(GameTuning.Default);
        var appearance = model.Geometry.Fit(binding, legacyScale, model.WheelTrack, model.WheelRadius);
        var visual = new RigVisualPose(rig, appearance);
        return TruckGroundAlignment.Align(rig, model, appearance, visual, height, binding);
    }

    internal static void Wheels(VehicleKinematics rig, TerrainMap map, RigVisualPose visualPose, int visibleUnits = int.MaxValue,
        Func<float, float, float> height = null, double animationScale = 1)
    {
        var wheels = visualPose.Wheels;
        if (visualPose.WheelFrames == null)
            height ??= (x, y) => map.TryGetDrivingSurfaceZ(x, y, out float z) ? z : 0;
        var visual = RenderDevice.Visuals; var previous = visual?.Kind ?? SurfaceKind.Vehicle;
        if (visual != null) visual.Kind = SurfaceKind.Rubber;
        try {
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                for (int j = 0; j < wheels.Length; j++) {
                    var w = wheels[j]; var axle = rig.Profile.Axles[j / 2];
                    if (axle.Unit >= visibleUnits) continue;
                    float r = (float)axle.Radius * visualPose.Appearance.RadiusScale, halfWidth = r * .3f;
                    Matrix4 hub;
                    if (visualPose.WheelFrames is { } contacts) hub = contacts[j];
                    else {
                        float x = (float)w.Position.X, y = (float)w.Position.Y;
                        hub = RigVisualPose.WheelContact(w, r, height(x, y) + TruckGroundAlignment.Lift, height);
                    }
                    var frame = Matrix4.CreateRotationY((float)(w.Roll * animationScale)) * hub;
                    Vector3 P(float a, float side, float size = 1) => Vector3.TransformPosition(new Vector3(MathF.Cos(a) * r * size, side, MathF.Sin(a) * r * size), frame);
                    for (int i = 0; i < 16; i++) {
                        float a = i * MathF.Tau / 16, b = (i + 1) * MathF.Tau / 16;
                        DynamicPrimitiveBatch.Color4(i % 2 == 0 ? Color.FromArgb(38, 39, 41) : Color.FromArgb(51, 52, 54));
                        DynamicPrimitiveBatch.Vertex3(P(a, -halfWidth)); DynamicPrimitiveBatch.Vertex3(P(a, halfWidth));
                        DynamicPrimitiveBatch.Vertex3(P(b, halfWidth)); DynamicPrimitiveBatch.Vertex3(P(b, -halfWidth));
                        foreach (float side in new[] { -halfWidth, halfWidth }) {
                            DynamicPrimitiveBatch.Color4(Color.FromArgb(42, 43, 45));
                            DynamicPrimitiveBatch.Vertex3(P(a, side)); DynamicPrimitiveBatch.Vertex3(P(b, side));
                            DynamicPrimitiveBatch.Vertex3(P(b, side, .38f)); DynamicPrimitiveBatch.Vertex3(P(a, side, .38f));
                            // Recesses in the hub make the individual wheel speeds visible in reverse and on bends.
                            DynamicPrimitiveBatch.Color4(visualPose.WheelFrames != null && i % 4 == 0
                                ? Color.FromArgb(91, 94, 93) : Color.FromArgb(138, 139, 137));
                            DynamicPrimitiveBatch.Vertex3(P(a, side, .38f)); DynamicPrimitiveBatch.Vertex3(P(b, side, .38f));
                            DynamicPrimitiveBatch.Vertex3(Vector3.TransformPosition(new Vector3(0, side, 0), frame));
                            DynamicPrimitiveBatch.Vertex3(Vector3.TransformPosition(new Vector3(0, side, 0), frame));
                        }
                    }
                }
            });
        } finally { if (visual != null) visual.Kind = previous; }
    }
}
