using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Models;

namespace ForesTycoon;

/// <summary>One wheel found in a model, in the model's own units: X forward along the body, Unit 0 the front or tractor part.</summary>
internal readonly record struct SurveyedWheel(string Name, double X, double Side, double Height, int Unit);

/// <summary>What the editor reads from a vehicle's model without creating any GPU resource. Null fields mean the model has no such part.</summary>
internal sealed record VehicleModelSurvey(string File, bool Licensed, bool Jointed, SurveyedWheel[] Wheels, double? Joint)
{
    internal const double GroupTolerance = .22;
    /// <summary>Axle stations of one body part, front to back: wheels within a tyre's width of each other share an axle.</summary>
    internal double[] Axles(int unit)
    {
        var result = new List<double>();
        foreach (double x in Wheels.Where(w => w.Unit == unit).Select(w => w.X).OrderByDescending(x => x)) {
            if (result.Count == 0 || result[^1] - x > GroupTolerance) result.Add(x);
        }
        return result.ToArray();
    }
    /// <summary>Centre of an axle group, as the renderer measures it.</summary>
    internal double Centre(int unit) { var w = Wheels.Where(a => a.Unit == unit).ToArray(); return w.Length == 0 ? double.NaN : w.Average(a => a.X); }
    internal double Track(int unit) { var w = Wheels.Where(a => a.Unit == unit).ToArray(); return w.Length == 0 ? double.NaN : w.Max(a => Math.Abs(a.Side)) * 2; }

    // The six library cars share one rigid shell with disconnected tyre and rim islands.
    // Split only that export, in memory. An unfamiliar or already rigged model stays intact.
    internal static void PrepareCar(AnimatedGlbModel model)
    {
        if (model.Nodes.Length != 1 || model.Nodes[0].Name is not ['c','a','r','_','0','0', >= '1' and <= '6']
            || model.Meshes is not [{ Skin: -1 } mesh] || mesh.Indices.Length != 7092) return;
        var parts = Enumerable.Range(0, 5).Select(_ => new List<uint>()).ToArray();
        int Part(uint vertex)
        {
            int k = (int)vertex * 16;
            float x = mesh.Vertices[k], y = mesh.Vertices[k + 1], z = mesh.Vertices[k + 2];
            float dx = Math.Abs(x) - 1.314f, dy = y - .3568f;
            if (Math.Abs(z) is < .68f or > .96f || dx * dx + dy * dy > .358f * .358f) return 0;
            return (x > 0 ? 1 : 3) + (z > 0 ? 1 : 0);
        }
        for (int i = 0; i < mesh.Indices.Length; i += 3) {
            int part = Part(mesh.Indices[i]);
            for (int j = i; j < i + 3; j++) {
                if (Part(mesh.Indices[j]) != part) return;
                parts[part].Add(mesh.Indices[j]);
            }
        }
        if (parts.Skip(1).Any(p => p.Count != 308 * 3)) return;
        model.Nodes = [model.Nodes[0], new(), new(), new(), new()];
        model.Order = [0, 1, 2, 3, 4];
        model.Meshes = new AnimatedGlbModel.Mesh[5];
        for (int i = 0; i <= 4; i++) {
            var node = model.Nodes[i];
            if (i > 0) {
                node.Name = (i <= 2 ? "Wheel_front." : "Wheel_back_001.") + (i % 2 == 1 ? "L" : "R");
                node.Translation = new(i <= 2 ? 1.314f : -1.3143f, .3568f, i % 2 == 1 ? -.8137f : .8137f);
            }
            model.Meshes[i] = mesh.Part(i, parts[i], node.Translation);
        }
    }

    internal static VehicleModelSurvey Truck(TruckParts parts)
    {
        var model = parts.Load(out string label);
        if (model != null) return TexturedTruck(model, label);
        var fallback = Truck();
        return parts == default ? fallback : fallback with { File = fallback.File + " (helyettesítés) · " + label };
    }

    internal static VehicleModelSurvey Truck(string modelPath = null)
    {
        string path = modelPath ?? VehicleRenderer.ModelPath();
        return path.EndsWith("-textured.glb", StringComparison.Ordinal) ? TexturedTruck(AnimatedGlbModel.Load(path), Path.GetFileName(path)) : FlatTruck(path);
    }

    internal static VehicleModelSurvey Machine(ForestMachineKind kind, ForesTycoon.Rules.PresentationProfile profile = null)
    {
        profile ??= ForesTycoon.Rules.PresentationProfile.Default;
        string file = profile.MachineModels[MachineModelFile.Key(kind)].File;
        var model = MachineModelFile.Load(MachineModelFile.Key(kind), profile);
        if (model == null) return null;
        var pose = model.CreatePose(); pose.Evaluate(null, 0);
        int trailer = Array.FindIndex(model.Nodes, n => n.Name == "trailer");
        bool Rear(int node) { for (int p = node; p >= 0; p = model.Nodes[p].Parent) if (p == trailer && trailer >= 0) return true; return false; }
        var wheels = new List<SurveyedWheel>();
        for (int i = 0; i < model.Nodes.Length; i++)
            if ((model.Nodes[i].Name ?? "").StartsWith("wheel", StringComparison.Ordinal)) {
                var at = pose.World[i].Row3.Xyz; // glTF axes: X forward, Y up, Z sideways
                wheels.Add(new(model.Nodes[i].Name, at.X, at.Z, at.Y, Rear(i) ? 1 : 0));
            }
        return new(Path.GetFileName(file), file.StartsWith("Assets/Licensed/", StringComparison.Ordinal)
            || file.StartsWith(ContentFiles.Library, StringComparison.Ordinal) && !file.StartsWith(ContentFiles.Library + ContentFiles.OwnModels, StringComparison.Ordinal), trailer >= 0, wheels.ToArray(), trailer >= 0 ? pose.World[trailer].Row3.X : null);
    }

    private static VehicleModelSurvey FlatTruck(string path)
    {
        using var document = GlbDocument.Load(path);
        var wheels = new Dictionary<(float, float), SurveyedWheel>();
        foreach (var node in document.Root.GetProperty("nodes").EnumerateArray()) {
            var extras = node.GetProperty("extras");
            if (extras.GetProperty("category").GetString() != "wheel") continue;
            var pivot = extras.GetProperty("pivot");
            float x = pivot[0].GetSingle(), y = pivot[1].GetSingle();
            string name = node.GetProperty("name").GetString();
            // One flattened rim and tyre per wheel; a part on the centre line is a twin axle seen as a single pivot.
            bool front = name.Contains("Front", StringComparison.Ordinal);
            wheels[(MathF.Round(x, 2), MathF.Sign(y))] = new(name, x, front ? y : 0, pivot[2].GetSingle(), 0);
        }
        return new(Path.GetFileName(path), false, false, wheels.Values.ToArray(), null);
    }

    private static VehicleModelSurvey TexturedTruck(AnimatedGlbModel model, string nameOfRig)
    {
        var pose = model.CreatePose(); pose.Evaluate(null, 0);
        var wheels = new List<SurveyedWheel>(); double? kingpin = null;
        for (int i = 0; i < model.Nodes.Length; i++) {
            string name = model.Nodes[i].Name ?? ""; var at = pose.World[i].Row3.Xyz;
            if (name == "trailer") kingpin = at.X;
            else if (name.StartsWith("trailer_wheel_", StringComparison.Ordinal)) wheels.Add(new(name, at.X, at.Y, at.Z, 1));
            else if (name.StartsWith("wheel_", StringComparison.Ordinal)) wheels.Add(new(name, at.X, at.Y, at.Z, 0));
        }
        return new(nameOfRig, true, kingpin != null, wheels.ToArray(), kingpin);
    }
}
