using System;
using System.IO;
using System.Linq;
using ForesTycoon.Models;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>
/// A timber crane of the game's own library: column, boom, stick and grapple follow the grip that also carries the logs.
/// The landing loader and the mill's crane on its column are drawn whole; of the crane truck only the crane is taken, to stand on a trailer.
/// </summary>
internal sealed class OwnCrane : IDisposable
{
    private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);
    // The pins and claws of tools/cad/animate_models.py: wide open, and closed round a bundle.
    private const float Open = 42, Closed = -8;
    private readonly AnimatedGlbModel model;
    private readonly AnimatedModelRenderer renderer;
    private readonly AnimatedGlbModel.Pose pose;
    private readonly int column, boom, stick, grapple, left, right;
    private readonly float hang;
    private readonly bool whole, wheeled;

    internal static OwnCrane Load(string file, string column, bool whole)
    {
        string path = ContentFiles.Find("Assets/Models/" + file);
        if (!File.Exists(path)) return null;
        try { return new OwnCrane(AnimatedGlbModel.Load(path), column, whole); }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException) {
            System.Diagnostics.Trace.WriteLine($"Skipping crane model {file}: {e.Message}");
            return null;
        }
    }

    private OwnCrane(AnimatedGlbModel model, string columnName, bool whole)
    {
        this.model = model; this.whole = whole;
        int Find(string name) => Array.FindIndex(model.Nodes, n => n.Name == name) is >= 0 and var i ? i : throw new InvalidDataException("Missing crane node " + name);
        column = Find(columnName); boom = Find("boom"); stick = Find("stick"); grapple = Find("grapple"); left = Find("claw_l"); right = Find("claw_r");
        int log = Find("log");
        hang = -model.Nodes[log].Translation.Y + .25f; // the middle of a bundle hangs lower than that of one log
        bool Part(int node) => node == column || node >= 0 && Part(model.Nodes[node].Parent);
        model.Meshes = model.Meshes.Where(m => m.Node != log && (whole || Part(m.Node))).ToArray();
        wheeled = whole && model.Nodes.Any(n => n.Name == "outrigger_0");
        renderer = new AnimatedModelRenderer(model) { Crafted = true };
        pose = model.CreatePose();
    }

    /// <summary>The bottom of the column in the model, metres, Z up.</summary>
    internal Vector3 Foot => new(model.Nodes[column].Translation.X, 0, model.Nodes[column].Translation.Y - .1f);

    /// <param name="place">The model's own metres, Z up, to the world.</param>
    /// <param name="grip">The middle of the held logs, X along them, metres to the world.</param>
    /// <param name="jaw">0 round a bundle, 1 wide open.</param>
    /// <param name="driven">Metres driven so far while the machine moves; NaN when it stands on its outriggers.</param>
    internal void Draw(Matrix4 place, Matrix4 grip, float jaw, GraphicsSettings settings, float driven = float.NaN)
    {
        pose.Evaluate(wheeled ? float.IsNaN(driven) ? "load" : "drive" : null, float.IsNaN(driven) ? 0 : driven / 4);
        var frame = Axis * place;
        var inverse = frame.Inverted();
        var pin = Vector3.TransformPosition(Vector3.TransformPosition(new(0, 0, hang), grip), inverse);
        Vector3 At(int node) => model.Nodes[node].Translation;
        var v = pin - At(column);
        float side = MathF.Sign(At(stick).X), away = new Vector2(v.X, v.Z).Length;
        float lean = MathF.Asin(Math.Clamp(-At(boom).Z / Math.Max(away, .01f), -1, 1));
        float yaw = MathF.Atan2(-v.Z, v.X) - (side > 0 ? lean : MathF.PI - lean);
        var target = new Vector2(v.X * MathF.Cos(yaw) - v.Z * MathF.Sin(yaw) - At(boom).X, v.Y - At(boom).Y);
        Vector2 upper = At(stick).Xy, lower = At(grapple).Xy;
        float a = upper.Length, b = lower.Length, d = Math.Clamp(target.Length, Math.Abs(a - b) + .05f, 40);
        // Beyond its own length the stick telescopes; a little bend stays in the elbow.
        float reach = Math.Max(b, MathF.Sqrt(a * a + d * d - 2 * a * d * .985f)), extra = d > (a + b) * .985f ? reach - b : 0;
        b += extra;
        float first = Bearing(target) + side * MathF.Acos(Math.Clamp((a * a + d * d - b * b) / (2 * a * d), -1, 1));
        var elbow = new Vector2(MathF.Cos(first), MathF.Sin(first)) * a;
        float lift = first - Bearing(upper), bend = Bearing(target - elbow) - Bearing(lower) - lift;
        Matrix4 Turned(int node, Matrix4 turn, Matrix4 parent) => turn * Matrix4.CreateTranslation(At(node)) * parent;
        var world = pose.World;
        world[column] = Turned(column, Matrix4.CreateRotationY(yaw), Matrix4.Identity);
        world[boom] = Turned(boom, Matrix4.CreateRotationZ(lift), world[column]);
        world[stick] = Turned(stick, Matrix4.CreateRotationZ(bend), world[boom]);
        var hanging = Axis * grip * inverse;
        hanging.Row3 = new(pin, 1);
        world[grapple] = hanging;
        float claw = MathHelper.DegreesToRadians(MathHelper.Lerp(Closed, Open, Math.Clamp(jaw, 0, 1)));
        world[left] = Turned(left, Matrix4.CreateRotationX(claw), hanging);
        world[right] = Turned(right, Matrix4.CreateRotationX(-claw), hanging);
        foreach (int node in model.Order)
            if (model.Nodes[node].Parent == column && node != boom) world[node] = Turned(node, Matrix4.Identity, world[column]);
        renderer.Draw(pose, frame, settings, sourceMaterial: true);
        if (extra <= 0) return;
        var tip = Vector3.TransformPosition(At(grapple), world[stick]);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
            var middle = Vector3.Lerp(tip, pin, .5f);
            TruckCrane.Beam(frame, tip, middle, .12f, TruckCrane.Steel);
            TruckCrane.Beam(frame, middle, pin, .08f, TruckCrane.Steel);
        });
    }

    private static float Bearing(Vector2 v) => MathF.Atan2(v.Y, v.X);
    public void Dispose() => renderer.Dispose();
}
