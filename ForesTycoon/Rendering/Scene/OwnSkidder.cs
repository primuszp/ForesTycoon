using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using ForesTycoon.Models;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>
/// The Timberjack of the game's own library, a cable skidder: it folds at its middle joint, and the winch on its rear half pulls the
/// stems in on wire ropes that run through the fairlead of the arch. It has no crane.
/// </summary>
internal sealed class OwnSkidder : IDisposable
{
    private const float Drum = .22f; // metres, with the rope on it
    /// <summary>The rear plate and wheels in the machine's metres: no stem comes closer.</summary>
    private const float Plate = -2.7f;
    private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);
    private static readonly (string Barrel, string Rod)[] Cylinders = {
        ("steer_cyl_l_barrel", "steer_cyl_l_rod"), ("steer_cyl_r_barrel", "steer_cyl_r_rod"), ("blade_cyl_l_barrel", "blade_cyl_l_rod"), ("blade_cyl_r_barrel", "blade_cyl_r_rod") };
    private readonly AnimatedGlbModel model;
    private readonly AnimatedModelRenderer renderer;
    private readonly AnimatedGlbModel.Pose pose;
    private readonly Matrix4[] rest;
    private readonly int body, rear, blade, winch, fairlead, cable, hook;
    private readonly int[] wheels;
    private readonly (int Barrel, int Rod)[] cylinders;
    private readonly Dictionary<int, WinchLoad> loads = new();
    private Matrix4 root;

    /// <summary>Null when the bound machine is another one.</summary>
    internal static OwnSkidder For(AnimatedGlbModel model) =>
        model != null && Array.Exists(model.Nodes, n => n.Name == "cable_pivot") && Array.Exists(model.Nodes, n => n.Name == "rear") ? new OwnSkidder(model) : null;

    private OwnSkidder(AnimatedGlbModel model)
    {
        this.model = model;
        int Find(string name) => Array.FindIndex(model.Nodes, n => n.Name == name) is >= 0 and var i ? i : throw new InvalidDataException("Missing skidder node " + name);
        body = Find("body"); rear = Find("rear"); blade = Find("blade"); winch = Find("winch_drum"); fairlead = Find("cable_pivot"); cable = Find("cable"); hook = Find("hook");
        wheels = Array.ConvertAll(new[] { "wheel_fl", "wheel_fr", "wheel_rl", "wheel_rr" }, Find);
        cylinders = Array.ConvertAll(Cylinders, c => (Find(c.Barrel), Find(c.Rod)));
        renderer = new AnimatedModelRenderer(model) { Crafted = true };
        pose = model.CreatePose();
        pose.Evaluate(null, 0);
        rest = (Matrix4[])pose.World.Clone();
    }

    /// <summary>The ropes and stems of a machine, kept from one frame to the next.</summary>
    internal WinchLoad Load(int machine) => loads.TryGetValue(machine, out var load) ? load : loads[machine] = new();

    /// <summary>Forgets the loads of machines that were sold.</summary>
    internal void Keep(List<ForestMachine> machines)
    {
        if (loads.Count <= machines.Count) return;
        foreach (int id in new List<int>(loads.Keys)) if (!machines.Exists(m => m.Id == id)) loads.Remove(id);
    }

    /// <summary>Sets the machine up and returns where its rope leaves it, and its rear plate with the way that faces, all in world metres.</summary>
    /// <param name="place">The machine's metres, X ahead, Z up, to the world.</param>
    /// <param name="fold">How far the rear half is turned to the left, radians.</param>
    /// <param name="travelled">Metres the front and the rear wheels have rolled.</param>
    internal (Vector3 Fairlead, Vector3 Plate, Vector3 Ahead) Pose(Matrix4 place, float fold, (float Front, float Rear) travelled)
    {
        root = Axis * place;
        var world = pose.World;
        foreach (int i in model.Order) {
            var n = model.Nodes[i];
            var local = Matrix4.CreateScale(n.Scale) * Matrix4.CreateFromQuaternion(n.Rotation) * Matrix4.CreateTranslation(n.Translation);
            int wheel = Array.IndexOf(wheels, i);
            if (wheel >= 0) local = Matrix4.CreateRotationZ(-(wheel < 2 ? travelled.Front : travelled.Rear) / rest[i].Row3.Y) * local;
            else if (i == body) local *= Matrix4.CreateRotationY(-fold / 2);
            else if (i == rear) local = Matrix4.CreateRotationY(fold) * local;
            else if (i == blade) local = Matrix4.CreateRotationZ(.21f) * local; // carried clear of the ground
            world[i] = n.Parent < 0 ? local : local * world[n.Parent];
        }
        foreach (var (barrel, rod) in cylinders) {
            Vector3 was = rest[rod].Row3.Xyz - rest[barrel].Row3.Xyz, now = world[rod].Row3.Xyz - world[barrel].Row3.Xyz;
            var cross = Vector3.Cross(was, now);
            var turn = cross.LengthSquared < 1e-12f ? Matrix4.Identity : Matrix4.CreateFromAxisAngle(cross.Normalized(), Vector3.CalculateAngle(was, now));
            foreach (int end in new[] { barrel, rod }) {
                var at = world[end].Row3;
                world[end] = rest[end].ClearTranslation() * turn;
                world[end].Row3 = at;
            }
        }
        var half = rest[rear].Inverted() * world[rear] * root;
        const float metre = TimberHandlingPose.Scale;
        return (Vector3.TransformPosition(world[fairlead].Row3.Xyz, root) / metre, Vector3.TransformPosition(new(Plate, 0, 0), half) / metre, half.Row0.Xyz.Normalized());
    }

    /// <param name="load">The ropes to draw, or null for a parked machine with its hook at rest.</param>
    internal void Draw(WinchLoad load, GraphicsSettings settings)
    {
        const float metre = TimberHandlingPose.Scale;
        var world = pose.World;
        if (load != null) {
            world[winch] = Matrix4.CreateRotationZ(load.PaidOut / Drum) * world[winch];
            world[cable] = Matrix4.CreateScale(0);
            var end = load.Free is { } free ? Vector3.TransformPosition(free.At[^1] * metre, root.Inverted()) : default;
            world[hook] = load.Free == null ? Matrix4.CreateScale(0) : world[hook].ClearTranslation() * Matrix4.CreateTranslation(end);
        }
        renderer.Draw(pose, root, settings, VehicleRenderer.TakeOutline(), sourceMaterial: true);
        if (load == null) return;
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
            var steel = Color.FromArgb(66, 68, 72);
            foreach (var stem in load.Stems) {
                Rope(stem.Line);
                // The choker round the bark.
                var at = stem.At(stem.Tied);
                var along = (stem.B - stem.A).Normalized();
                var up = Vector3.Cross(along, Vector3.Cross(Vector3.UnitZ, along).Normalized());
                var ring = new Matrix4(new Vector4(Vector3.Cross(along, up), 0), new Vector4(along, 0), new Vector4(up, 0), new Vector4(at * metre, 1));
                ForestMachineRenderer.RoundLogLike(ring, new(0, -.035f * metre, 0), new(0, .035f * metre, 0), (stem.Thick(stem.Tied) + .025f) * metre, steel);
            }
            if (load.Free != null) Rope(load.Free);
            void Rope(WinchLoad.Line line)
            {
                for (int i = 1; i < line.At.Length; i++) ForestMachineRenderer.Link(line.At[i - 1] * metre, line.At[i] * metre, .024f, steel);
            }
        });
    }

    public void Dispose() => renderer.Dispose();
}
