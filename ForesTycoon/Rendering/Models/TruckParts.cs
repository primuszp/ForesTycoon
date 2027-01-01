using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Models;
using ForesTycoon.Rendering;
using ForesTycoon.Rules;
using OpenTK.Mathematics;
using Mesh = ForesTycoon.Models.AnimatedGlbModel.Mesh;

namespace ForesTycoon;

// Assemble library parts in memory in the same frame and node convention as
// convert_licensed_truck.py. Rendering, wheel animation and clearance all use this rig.
internal readonly record struct TruckParts(string Cab, string Trailer)
{
    // Without a choice of the project the game's own tractor and trailer run, when the content library holds them.
    internal static TruckParts From(PresentationProfile profile) => profile == null ? default :
        new(profile.SceneModels.GetValueOrDefault(SceneModels.TruckCab)?.File ?? OwnCab,
            profile.SceneModels.GetValueOrDefault(SceneModels.TruckTrailer)?.File ?? OwnTrailer);

    private static readonly string OwnCab = Own("truck-tractor.glb"), OwnTrailer = Own("semi-log.glb");
    private static string Own(string file) => File.Exists(ContentFiles.Find("Assets/Models/" + file)) ? "Assets/Models/" + file : null;

    internal AnimatedGlbModel Load(out string description)
    {
        description = "";
        if (this == default) return null;
        string cab = ContentFiles.Find(Cab ?? "Assets/Licensed/truck_001.glb");
        string bed = ContentFiles.Find(Trailer ?? "Assets/Licensed/truck_trailer_004.glb");
        string log = ContentFiles.Find("Assets/Licensed/log_002.glb");
        description = Path.GetFileName(cab) + " + " + Path.GetFileName(bed);
        try {
            foreach (var path in new[] { cab, bed, log })
                if (!File.Exists(path)) throw new InvalidDataException(Path.GetFileName(path) + " hiányzik");
            return Assemble(cab, bed, log, out _);
        } catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) {
            description += " · " + e.Message;
            return null;
        }
    }

    // Parts of a trailer that move with its load; FreightRig draws them. The pile a tipper leaves falls into the pit of the plant.
    internal static bool Moves(string node) => node != null && (node.StartsWith("cargo_", StringComparison.Ordinal) || node is "tipper" or "gate" or "ram" or "bulk" or "slope" or "pour" or "spray");

    /// <summary>The rig without anything on the trailer, and the way from the trailer's file to the rig's frame.</summary>
    internal (AnimatedGlbModel Model, Matrix4 Frame)? LoadEmpty()
    {
        try {
            var model = Assemble(ContentFiles.Find(Cab), ContentFiles.Find(Trailer), null, out var frame);
            return (model, frame);
        } catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A truck of the game's library without a trailer, in its own metres. Its crane is left out: it follows the logs and is drawn apart.</summary>
    internal static AnimatedGlbModel LoadRigid(string file)
    {
        string path = ContentFiles.Find("Assets/Models/" + file);
        if (!File.Exists(path)) return null;
        try {
            var images = new List<PngImage>();
            var nodes = new List<AnimatedGlbModel.Node> { new() { Name = "body" } };
            var meshes = new List<Mesh>();
            foreach (var p in Read(path, images, rigid: true)) {
                int node = 0;
                if (p.Wheel || p.Name.StartsWith("cargo_", StringComparison.Ordinal)) {
                    node = nodes.FindIndex(n => n.Name == p.Name);
                    if (node < 0) { node = nodes.Count; nodes.Add(new() { Name = p.Name, Translation = p.Pivot }); }
                }
                var pivot = nodes[node].Translation; var v = p.Mesh.Vertices;
                for (int i = 0; i < v.Length; i += 16) { v[i] -= pivot.X; v[i + 1] -= pivot.Y; v[i + 2] -= pivot.Z; }
                p.Mesh.Center = p.Centre - pivot; p.Mesh.Node = node;
                meshes.Add(p.Mesh);
            }
            return new() { Nodes = nodes.ToArray(), Meshes = meshes.ToArray(), Images = images.ToArray(), Order = Enumerable.Range(0, nodes.Count).ToArray(), Skins = [] };
        } catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) {
            System.Diagnostics.Trace.WriteLine($"Skipping truck model {file}: {e.Message}");
            return null;
        }
    }

    private sealed record Part(Mesh Mesh, BodyBounds Bounds, bool Wheel, string Name, Vector3 Pivot)
    {
        internal Vector3 Centre => (Bounds.Min + Bounds.Max) * .5f;
    }

    private static AnimatedGlbModel Assemble(string cabPath, string trailerPath, string logPath, out Matrix4 frame)
    {
        var images = new List<PngImage>();
        var cab = Read(cabPath, images);
        var trailer = Read(trailerPath, images);
        var wheels = cab.Where(p => p.Wheel).OrderByDescending(p => p.Centre.X).ToArray();
        if (wheels.Length != 6 || trailer.Count(p => p.Wheel) != 6 || cab.All(p => p.Wheel) || trailer.All(p => p.Wheel))
            throw new InvalidDataException("A vontatóhoz és a félpótkocsihoz is hat külön kerék kell.");
        float front = wheels[0].Centre.X, pin = wheels.Skip(2).Average(p => p.Centre.X);
        var bed = Bounds(trailer);
        float shift = pin + 1.2f - bed.Max.X;
        var bounds = Bounds(cab).Union(new BodyBounds(bed.Min + Vector3.UnitX * shift, bed.Max + Vector3.UnitX * shift));
        float scale = 3.3f / (bounds.Max.X - bounds.Min.X);
        if (!(front > pin && bed.Max.X - bed.Min.X > .7f && float.IsFinite(scale) && scale > 0 && bed.Max.Y - bed.Min.Y > .5f &&
            trailer.Where(p => p.Wheel).All(p => p.Centre.X + shift < pin)))
            throw new InvalidDataException("Érvénytelen tengely- vagy kapcsolópont.");
        var origin = new Vector3((bounds.Min.X + bounds.Max.X) / 2, (bounds.Min.Y + bounds.Max.Y) / 2, bounds.Min.Z);
        // Measure the deck in metres before Place converts vertices to model units.
        var deck = new List<float>();
        foreach (var p in trailer.Where(p => !p.Wheel)) {
            var v = p.Mesh.Vertices;
            for (int i = 0; i < v.Length; i += 16)
                if (v[i + 5] > .9f && v[i + 2] < 2) deck.Add(v[i + 2]);
        }
        deck.Sort();
        float height = deck.Count == 0 ? 1.4f : deck[(int)(.9 * deck.Count)];
        var nodes = new List<AnimatedGlbModel.Node>();
        var meshes = new List<Mesh>();
        int body = Node("body", Vector3.Zero);
        int hinge = Node("trailer", Vector3.UnitX * ((pin - origin.X) * scale));
        foreach (var p in cab) {
            string prefix = front - p.Centre.X < .3f ? "wheel_front_" : "wheel_rear_";
            int node = p.Wheel ? Node(prefix + nodes.Count, (p.Centre - origin) * scale) : body;
            Place(p.Mesh, node, Vector3.Zero, Vector3.One);
        }
        foreach (var p in trailer) {
            var offset = Vector3.UnitX * shift;
            int node = p.Wheel ? Node("trailer_wheel_" + nodes.Count, (p.Centre + offset - origin) * scale) : hinge;
            Place(p.Mesh, node, offset, Vector3.One);
        }

        frame = Matrix4.CreateRotationX(MathF.PI / 2) * Matrix4.CreateTranslation(Vector3.UnitX * shift - origin) * Matrix4.CreateScale(scale);
        AnimatedGlbModel Built() => new() { Nodes = nodes.ToArray(), Meshes = meshes.ToArray(), Images = images.ToArray(),
            Order = Enumerable.Range(0, nodes.Count).ToArray(), Skins = [] };
        if (logPath == null) return Built();

        // Two stacks, ordered bottom-up for partial loads. The source log stands upright.
        var logs = Read(logPath, images);
        var wood = Bounds(logs);
        var size = wood.Max - wood.Min;
        if (!(size.X > 0 && size.Y > 0 && size.Z > 0)) throw new InvalidDataException("Hibás rönkmodell.");
        float radius = Math.Min((bed.Max.Y - bed.Min.Y - .5f) / 8, .36f);
        float length = (bed.Max.X - bed.Min.X - .7f) / 2;
        var fit = new Vector3(.96f * length / size.Z, 2 * radius / size.Y, 2 * radius / size.X);
        for (int row = 0; row < 3; row++)
            for (int stack = 0; stack < 2; stack++)
                for (int k = 0; k < 4 - row; k++) {
                    int node = Node($"cargo_{stack}_{row}_{k}", Vector3.Zero);
                    var centre = new Vector3(bed.Min.X + shift + .3f + (stack + .5f) * length,
                        (2 * k - 3 + row) * radius, height + radius + row * 1.73f * radius);
                    foreach (var p in logs) {
                        var mesh = p.Mesh.Part(node, new(p.Mesh.Indices), (wood.Max + wood.Min) / 2);
                        Place(mesh, node, centre, fit, true);
                    }
                }
        return Built();

        static BodyBounds Bounds(Part[] parts) => parts.Aggregate(BodyBounds.Empty, (b, p) => b.Union(p.Bounds));
        int Node(string name, Vector3 pivot)
        {
            nodes.Add(new() { Name = name, Translation = pivot });
            return nodes.Count - 1;
        }
        void Place(Mesh mesh, int node, Vector3 offset, Vector3 fit, bool log = false)
        {
            var v = mesh.Vertices;
            var placed = BodyBounds.Empty;
            for (int i = 0; i < v.Length; i += 16) {
                if (log) {
                    (v[i], v[i + 2]) = (v[i + 2], -v[i]);
                    (v[i + 3], v[i + 5]) = (v[i + 5], -v[i + 3]);
                }
                var at = (new Vector3(v[i], v[i + 1], v[i + 2]) * fit + offset - origin) * scale - nodes[node].Translation;
                (v[i], v[i + 1], v[i + 2]) = (at.X, at.Y, at.Z);
                placed = placed.Include(at);
            }
            mesh.Center = (placed.Min + placed.Max) / 2;
            mesh.Node = node;
            meshes.Add(mesh);
        }
    }

    private static Part[] Read(string path, List<PngImage> images, bool rigid = false)
    {
        var model = AnimatedGlbModel.Load(path);
        var pose = model.CreatePose();
        pose.Evaluate(null, 0);
        int first = images.Count;
        images.AddRange(model.Images);
        // A trailer may come with its own load; the game lays the logs of its cargo itself.
        bool Crane(int node) => node >= 0 && (model.Nodes[node].Name == "crane" || Crane(model.Nodes[node].Parent));
        return model.Meshes.Where(mesh => rigid ? !Crane(mesh.Node) : !Moves(model.Nodes[mesh.Node].Name) && model.Nodes[mesh.Node].Name != "heap").Select(mesh => {
            var bounds = BodyBounds.Empty;
            var v = mesh.Vertices;
            for (int i = 0; i < v.Length; i += 16) {
                var m = pose.World[mesh.Node];
                if (mesh.Skin >= 0) {
                    m = Matrix4.Zero;
                    for (int j = 0; j < 4; j++)
                        if (v[i + 12 + j] > 0) m += pose.JointMatrix(mesh.Skin, (int)v[i + 8 + j]) * v[i + 12 + j];
                }
                var p = Vector3.TransformPosition(new(v[i], v[i + 1], v[i + 2]), m);
                var n = Vector3.TransformVector(new(v[i + 3], v[i + 4], v[i + 5]), m).Normalized();
                (v[i], v[i + 1], v[i + 2]) = (p.X, -p.Z, p.Y);
                (v[i + 3], v[i + 4], v[i + 5]) = (n.X, -n.Z, n.Y);
                bounds = bounds.Include(new(p.X, -p.Z, p.Y));
            }
            mesh.Skin = -1;
            if (mesh.Image >= 0) mesh.Image += first;
            return new Part(mesh, bounds, model.Nodes[mesh.Node].Name?.Contains("wheel", StringComparison.OrdinalIgnoreCase) == true,
                model.Nodes[mesh.Node].Name ?? "", new(pose.World[mesh.Node].Row3.X, -pose.World[mesh.Node].Row3.Z, pose.World[mesh.Node].Row3.Y));
        }).ToArray();
    }
}
