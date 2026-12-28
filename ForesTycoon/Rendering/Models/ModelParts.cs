using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using OpenTK.Mathematics;
using ForesTycoon.Models;

namespace ForesTycoon;

/// <summary>
/// The game's own models (Assets/Models, made by tools/cad/build_models.py): X forward, Y left, Z up. The algorithms that lay
/// tracks, fences and yards only place these; no shape is described in code.
/// </summary>
internal static class ModelParts
{
    private readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, Color Colour);
    private sealed record Part(string Name, Vector3 Origin, Face[] Faces);
    private static readonly ConcurrentDictionary<string, Part[]> models = new();

    internal static string PathOf(string model) => ContentFiles.Find("Assets/Models/" + model + ".glb");

    /// <summary>The next drawing reads the files again.</summary>
    internal static void Reload() => models.Clear();

    internal static bool HasPart(string model, string name) =>
        Array.Exists(models.GetOrAdd(model, Read), p => p.Name == name);

    /// <summary>Puts a model, or one named part of it, into the open quad batch.</summary>
    /// <param name="above">Leaves out what lies wholly below this height: a yard that comes with the building.</param>
    /// <param name="roll">Turns the part about its own cross axle, forwards.</param>
    internal static void Put(Matrix4 frame, string model, string part = null, Color? tint = null, float roll = 0, bool atHub = false, float above = float.NegativeInfinity)
    {
        bool found = false;
        foreach (var piece in models.GetOrAdd(model, Read))
        {
            if (part != null && piece.Name != part) continue;
            found = true;
            var at = atHub ? frame : Matrix4.CreateTranslation(piece.Origin) * frame;
            if (roll != 0) at = Matrix4.CreateRotationY(roll) * at;
            foreach (var face in piece.Faces)
            {
                if (piece.Origin.Z + Math.Max(face.A.Z, Math.Max(face.B.Z, face.C.Z)) < above) continue;
                var a = Vector3.TransformPosition(face.A, at);
                var b = Vector3.TransformPosition(face.B, at);
                var c = Vector3.TransformPosition(face.C, at);
                DynamicPrimitiveBatch.Color4(Shade(tint ?? face.Colour, Vector3.Cross(b - a, c - a)));
                DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b);
                DynamicPrimitiveBatch.Vertex3(c); DynamicPrimitiveBatch.Vertex3(c);
            }
        }
        if (!found) throw new ArgumentException($"Model {model} has no part {part}.");
    }

    // The light of VehicleCargoGeometry.Box, blended over slanted faces.
    private static Color Shade(Color colour, Vector3 normal)
    {
        float length = normal.LengthSquared;
        float light = length < 1e-20f ? 1 : (normal.X * normal.X * .9f + normal.Y * normal.Y * (normal.Y > 0 ? .7f : .8f)
            + normal.Z * normal.Z * (normal.Z > 0 ? 1.05f : .55f)) / length;
        int Channel(byte value) => (int)Math.Min(255, value * light);
        return Color.FromArgb(colour.A, Channel(colour.R), Channel(colour.G), Channel(colour.B));
    }

    private static Part[] Read(string model)
    {
        var file = AnimatedGlbModel.Load(PathOf(model));
        var parts = new Part[file.Nodes.Length];
        static Vector3 Up(Vector3 v) => new(v.X, -v.Z, v.Y);
        for (int n = 0; n < parts.Length; n++)
        {
            var faces = new List<Face>();
            foreach (var mesh in file.Meshes)
            {
                if (mesh.Node != n) continue;
                Vector3 At(uint i) => Up(new(mesh.Vertices[i * 16], mesh.Vertices[i * 16 + 1], mesh.Vertices[i * 16 + 2]));
                int Channel(float value) => (int)MathF.Round(value * 255);
                var colour = Color.FromArgb(Channel(mesh.Color.X), Channel(mesh.Color.Y), Channel(mesh.Color.Z));
                for (int i = 0; i < mesh.Indices.Length; i += 3)
                    faces.Add(new(At(mesh.Indices[i]), At(mesh.Indices[i + 1]), At(mesh.Indices[i + 2]), colour));
            }
            parts[n] = new(file.Nodes[n].Name, Up(file.Nodes[n].Translation), faces.ToArray());
        }
        return parts;
    }
}
