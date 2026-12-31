using System;
using System.Drawing;
using System.Linq;
using ForesTycoon.Rules;
using OpenTK.Mathematics;
using static ForesTycoon.VehicleCargoGeometry;

namespace ForesTycoon;

// The truck GLBs contain a log bed but no loader. Mount only the forestry crane's
// skinned parts, with their original pins, rotator and grapple, on the trailer.
internal sealed class TruckCrane : IDisposable
{
    private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);
    internal static readonly Color Steel = Color.FromArgb(56, 61, 64);
    private readonly ForwarderCraneRig rig;
    private readonly AnimatedGlbModel.Pose pose;
    private readonly AnimatedModelRenderer renderer;
    private readonly Matrix4 mount;
    internal float ContactError => rig?.Error ?? float.NaN;

    internal TruckCrane()
    {
        var model = MachineModelFile.Load("forwarder", PresentationProfile.Default);
        if (model == null) return;
        var joints = new ForwarderCraneRig(model);
        if (!joints.Available) return;
        model.Meshes = model.Meshes.Where(mesh => {
            if (mesh.Skin < 0) return false;
            var joint = model.Skins[mesh.Skin].Joints[(int)mesh.Vertices[8]];
            string bone = model.Nodes[joint].Name;
            return bone is "calw.L" or "claw,R" || bone.StartsWith("knee_", StringComparison.Ordinal);
        }).ToArray();
        if (model.Meshes.Length == 0) return;
        rig = joints;
        pose = model.CreatePose();
        renderer = new AnimatedModelRenderer(model) { Crafted = true };
        mount = Matrix4.CreateTranslation(-rig.Base) * Axis * Matrix4.CreateScale(TruckCranePose.LoaderScale);
    }

    internal void Pose(TruckCranePose lift)
    {
        if (rig == null) return;
        var inverse = Axis.Transposed();
        var target = rig.Base + Vector3.TransformVector(lift.Grip.Row3.Xyz, inverse) / TruckCranePose.LoaderScale;
        var orientation = Axis * lift.Grip.ClearTranslation() * inverse;
        rig.Solve(pose, target, lift.Jaw, orientation, telescopic: true);
    }

    internal void Draw(ITruckModel mesh, TruckCranePose lift)
    {
        Pose(lift);
        bool textured = mesh is TexturedTruckModel truck && truck.DrawTimber(lift);
        var frame = lift.Frame;
        if (renderer != null)
            renderer.Draw(pose, mount * frame, TexturedTruckModel.Settings ?? new GraphicsSettings(), sourceMaterial: true);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
            Cylinder(frame, new(0, 0, -.16f), .37f, .20f, Steel);
            if (rig == null) SimpleArm(lift);
            else if (rig.SleeveStart != rig.SleeveEnd) {
                var a = Vector3.TransformPosition(rig.SleeveStart, mount);
                var b = Vector3.TransformPosition(rig.SleeveEnd, mount);
                int stages = (int)Math.Ceiling((b - a).Length / 2.4f);
                for (int i = 0; i < stages; i++) {
                    var start = Vector3.Lerp(a, b, (float)i / stages);
                    var end = Vector3.Lerp(a, b, (i + 1f) / stages);
                    float radius = .18f - .09f * i / stages;
                    Beam(frame, start, end, radius, i == 0 ? Color.Goldenrod : Steel);
                    Beam(frame, start, Vector3.Lerp(start, end, .08f), radius + .035f, Color.DimGray);
                }
            }
            if (!textured) {
                var end = Vector3.UnitX * (lift.Length / 2);
                for (int i = 0; i < lift.Visible; i++)
                    ForestMachineRenderer.RoundLog(lift.Log(i), -end, end, lift.Diameter / 2, i);
            }
        });
    }

    internal static void Beam(Matrix4 frame, Vector3 a, Vector3 b, float radius, Color colour)
    {
        var x = (b - a).Normalized();
        var y = Vector3.Cross(Vector3.UnitZ, x);
        y = y.LengthSquared < .00001f ? Vector3.UnitY : y.Normalized();
        var basis = new Matrix4(new(x, 0), new(y, 0), new(Vector3.Cross(x, y), 0), new(a, 1));
        Box(basis * frame, new(-.02f, -radius, -radius), new((b - a).Length + .02f, radius, radius), colour);
    }

    // Built-in, unlicensed truck. Use the same contacts when no skinned model is installed.
    private static void SimpleArm(TruckCranePose lift)
    {
        var frame = lift.Frame;
        var pin = lift.Grip.Row3.Xyz + lift.Grip.Row2.Xyz * TimberSway.Hanger;
        var wrist = pin + Vector3.UnitZ * .36f;
        var basePin = Vector3.UnitZ * .95f;
        var d = wrist - basePin;
        var up = Vector3.Cross(d, Vector3.Cross(Vector3.UnitZ, d)).Normalized();
        float length = Math.Max(2.8f, d.Length - 1.65f);
        float along = (9 + d.LengthSquared - length * length) / (2 * d.Length);
        var elbow = basePin + d.Normalized() * along + up * MathF.Sqrt(Math.Max(0, 9 - along * along));
        Cylinder(frame, Vector3.Zero, .26f, .95f, Steel);
        Beam(frame, basePin, elbow, .19f, Color.Firebrick);
        Beam(frame, elbow, wrist, .13f, Steel);
        Beam(frame, wrist, pin, .11f, Color.Firebrick);
        for (int sign = -1; sign <= 1; sign += 2) {
            var claw = Matrix4.CreateRotationX(sign * lift.Jaw) * Matrix4.CreateTranslation(0, 0, TimberSway.Hanger) * lift.Grip * frame;
            var bend = new Vector3(0, sign * .43f, -.47f);
            Beam(claw, Vector3.Zero, bend, .065f, Steel);
            Beam(claw, bend, new(0, 0, -.85f), .065f, Steel);
        }
    }

    public void Dispose() => renderer?.Dispose();
}
