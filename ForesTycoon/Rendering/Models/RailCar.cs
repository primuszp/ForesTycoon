using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;
using ForesTycoon.Models;

namespace ForesTycoon;

/// <summary>
/// A railway vehicle whose body rides on two bogies: each bogie turns with the rail under it and its wheels roll with the
/// distance run. The game's own cars name these parts; a bought one-piece model is taken apart by its loose pieces.
/// </summary>
internal sealed class RailCar : IDisposable
{
    /// <summary>Bogie 0 is the front one. The axle is in model units; Bogie is -1 for the body, Rolls marks a wheelset.</summary>
    internal readonly record struct Gear(int Bogie, bool Rolls, Vector3 Axle);
    internal readonly AnimatedGlbModel Model;
    internal readonly Gear[] Gears;
    private readonly AnimatedModelRenderer renderer;
    private readonly AnimatedGlbModel.Pose pose;
    private readonly Matrix4 shape;
    private readonly float[] pivots = new float[2];

    /// <param name="shape">Takes the model (glTF axes) to the car's frame: tiles, X along the rails, Z = 0 on the rail heads.</param>
    internal RailCar(string path, Matrix4 shape)
    {
        this.shape = shape;
        Model = AnimatedGlbModel.Load(path);
        Gears = Array.Exists(Model.Nodes, n => n.Name?.StartsWith("bogie") == true) ? Named(Model) : TakeApart(Model);
        for (int i = 0; i < 2; i++)
        {
            var axles = Gears.Where(g => g.Rolls && g.Bogie == i).Select(g => g.Axle.X).ToArray();
            if (axles.Length > 0) pivots[i] = Vector3.TransformPosition(new(axles.Average(), 0, 0), shape).X;
        }
        pose = Model.CreatePose();
        renderer = new AnimatedModelRenderer(Model) { Crafted = true };
    }

    internal void Draw(in RailwayTrack.CarPose car, GraphicsSettings settings)
    {
        Place(Model, Gears, shape, pivots, car, pose.World);
        renderer.Draw(pose, Matrix4.Identity, settings);
    }

    internal static void Place(AnimatedGlbModel model, Gear[] gears, Matrix4 shape, float[] pivots, in RailwayTrack.CarPose car, Matrix4[] world)
    {
        float tile = car.Body.Row0.Xyz.Length;
        for (int n = 0; n < world.Length; n++)
        {
            var gear = gears[n];
            var rest = Matrix4.CreateTranslation(model.Nodes[n].Translation);
            if (gear.Bogie < 0) { world[n] = rest * shape * car.Body; continue; }
            if (gear.Rolls)
            {
                // The rail is at height 0, so the axle's height is the wheel's radius.
                float turn = car.Distance / (gear.Axle.Y * shape.Row0.X * tile) % MathF.Tau;
                rest *= Matrix4.CreateTranslation(-gear.Axle) * Matrix4.CreateRotationZ(-turn) * Matrix4.CreateTranslation(gear.Axle);
            }
            world[n] = rest * shape * Matrix4.CreateTranslation(-pivots[gear.Bogie], 0, 0) * (gear.Bogie == 0 ? car.Front : car.Rear);
        }
    }

    private static Gear[] Named(AnimatedGlbModel model) => Array.ConvertAll(model.Nodes, n =>
        n.Name.StartsWith("bogie") ? new Gear(n.Name[^1] - '0', false, default)
        : n.Name.StartsWith("wheelset") ? new Gear(n.Name[^2] - '0', true, n.Translation) : new Gear(-1, false, default));

    // Wheels are loose, thin, upright discs on the rail; two pairs at each end make a bogie with whatever small, low pieces
    // lie between them. Anything else, or a model without four such axles, stays on the body.
    private static Gear[] TakeApart(AnimatedGlbModel model)
    {
        var body = new Gear(-1, false, default);
        if (model.Nodes.Length != 1) return Array.ConvertAll(model.Nodes, _ => body);
        var ids = new Dictionary<(int, int, int), int>();
        var points = new List<Vector3>();
        var parent = new List<int>();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        int Weld(AnimatedGlbModel.Mesh mesh, uint index)
        {
            var p = new Vector3(mesh.Vertices[index * 16], mesh.Vertices[index * 16 + 1], mesh.Vertices[index * 16 + 2]);
            var key = ((int)MathF.Round(p.X * 1000), (int)MathF.Round(p.Y * 1000), (int)MathF.Round(p.Z * 1000));
            if (!ids.TryGetValue(key, out int id)) { ids[key] = id = points.Count; points.Add(p); parent.Add(id); }
            return id;
        }
        var corners = model.Meshes.Select(mesh => Array.ConvertAll(mesh.Indices, i => Weld(mesh, i))).ToArray();
        foreach (var mesh in corners)
            for (int i = 0; i < mesh.Length; i += 3) { parent[Find(mesh[i + 1])] = Find(mesh[i]); parent[Find(mesh[i + 2])] = Find(mesh[i]); }
        var bounds = new Dictionary<int, (Vector3 Min, Vector3 Max)>();
        for (int i = 0; i < points.Count; i++)
        {
            int piece = Find(i);
            bounds[piece] = bounds.TryGetValue(piece, out var b)
                ? (Vector3.ComponentMin(b.Min, points[i]), Vector3.ComponentMax(b.Max, points[i])) : (points[i], points[i]);
        }
        static bool Wheel((Vector3 Min, Vector3 Max) b)
        {
            var size = b.Max - b.Min;
            return Math.Abs(b.Min.Y) < .1f * size.Y && size.Y > .4f && Math.Abs(size.X - size.Y) < .1f * size.Y && size.Z < .4f * size.Y;
        }
        var axles = new List<(float X, float Radius)>();
        foreach (var b in bounds.Values.Where(Wheel).OrderByDescending(b => b.Max.X))
        {
            float x = (b.Min.X + b.Max.X) * .5f;
            if (axles.Count == 0 || axles[^1].X - x > .1f) axles.Add((x, (b.Max.Y - b.Min.Y) * .5f));
        }
        if (axles.Count != 4) return [body];

        // Nodes: the body, then per bogie its frame and its two wheelsets.
        var gears = new Gear[7];
        gears[0] = body;
        for (int bogie = 0; bogie < 2; bogie++)
        {
            gears[1 + bogie * 3] = new(bogie, false, default);
            for (int k = 0; k < 2; k++) gears[2 + bogie * 3 + k] = new(bogie, true, new(axles[bogie * 2 + k].X, axles[bogie * 2 + k].Radius, 0));
        }
        int NodeOf((Vector3 Min, Vector3 Max) b)
        {
            float x = (b.Min.X + b.Max.X) * .5f;
            if (Wheel(b)) return Enumerable.Range(1, 6).Where(n => gears[n].Rolls).MinBy(n => Math.Abs(gears[n].Axle.X - x));
            for (int bogie = 0; bogie < 2; bogie++)
            {
                var (front, radius) = axles[bogie * 2];
                if (b.Max.X <= front + radius && b.Min.X >= axles[bogie * 2 + 1].X - radius && b.Max.Y < 1.5f * radius) return 1 + bogie * 3;
            }
            return 0;
        }
        var nodeOf = bounds.ToDictionary(b => b.Key, b => NodeOf(b.Value));
        var meshes = new List<AnimatedGlbModel.Mesh>();
        for (int m = 0; m < corners.Length; m++)
        {
            var source = model.Meshes[m];
            foreach (var group in Enumerable.Range(0, corners[m].Length / 3).GroupBy(t => nodeOf[Find(corners[m][t * 3])]))
            {
                // Only the piece's own vertices: the renderer sorts and uploads each mesh by itself.
                var indices = group.SelectMany(t => new[] { source.Indices[t * 3], source.Indices[t * 3 + 1], source.Indices[t * 3 + 2] }).ToArray();
                var vertices = new float[indices.Length * 16];
                for (int i = 0; i < indices.Length; i++) Array.Copy(source.Vertices, indices[i] * 16, vertices, i * 16, 16);
                meshes.Add(new() { Node = group.Key, Skin = source.Skin, Image = source.Image, Vertices = vertices,
                    Indices = Enumerable.Range(0, indices.Length).Select(i => (uint)i).ToArray(), Color = source.Color, Alpha = source.Alpha,
                    AlphaCutoff = source.AlphaCutoff, DoubleSided = source.DoubleSided, Center = source.Center, FlatColor = source.FlatColor });
            }
        }
        model.Meshes = meshes.ToArray();
        model.Nodes = gears.Select((_, n) => n == 0 ? model.Nodes[0] : new AnimatedGlbModel.Node { Name = "gear" + n,
            Translation = model.Nodes[0].Translation }).ToArray();
        model.Order = Enumerable.Range(0, gears.Length).ToArray();
        return gears;
    }

    public void Dispose() => renderer.Dispose();
}
