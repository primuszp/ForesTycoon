using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal sealed record RigModelFrames(Matrix4 Tractor, Matrix4 Trailer, bool HasTrailer, RigVisualPose Visual);

/// <summary>Presentation of the simulation's configured axles. Wheels never infer steering from a road polyline.</summary>
internal static class RigRenderer
{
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

    internal static RigModelFrames TruckFrames(VehicleKinematics rig, ITruckModel model, TerrainMap map, float legacyScale, RigModelBinding binding = null,
        Func<PlanPoint, double, double, double> trailerYaw = null)
        => TruckFrames(rig, model, legacyScale, (x, y) => { map.TryGetDrivingSurfaceZ(x, y, out float z); return z; }, binding, trailerYaw);

    internal static RigModelFrames TruckFrames(VehicleKinematics rig, ITruckModel model, float legacyScale, Func<float, float, float> height, RigModelBinding binding = null,
        Func<PlanPoint, double, double, double> trailerYaw = null)
    {
        binding ??= VehicleGeometryProfiles.TruckBinding(GameTuning.Default);
        var scales = model.Geometry.Scales(binding, legacyScale);
        var appearance = new RigAppearance(legacyScale, scales.Long, model.WheelTrack * legacyScale / (float)binding.Track,
            model.WheelRadius * legacyScale / (float)binding.WheelRadius, scales.Trailer, scales.HitchBias);
        var visual = new RigVisualPose(rig, appearance, trailerYaw);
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
