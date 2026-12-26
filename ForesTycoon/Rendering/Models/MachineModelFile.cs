using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Models;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>Loads a machine's model under its binding: every part's bone carries the name the crane, head and frame code looks for.</summary>
internal static class MachineModelFile
{
    internal static string Key(ForestMachineKind kind) => kind == ForestMachineKind.Forwarder ? "forwarder" : "harvester";
    internal const string Skidder = "skidder";
    internal static string FullPath(string file)
    {
        string path = ContentFiles.Find(file);
        // The installer names tractor_001 "skidder". The source library keeps its original name.
        return file == "Assets/Licensed/skidder.glb" && !File.Exists(path)
            ? ContentFiles.Find("Assets/Licensed/tractor_001.glb") : path;
    }

    /// <summary>The bone names of a model, read without its meshes and pictures.</summary>
    internal static string[] Bones(string file)
    {
        using var reader = new BinaryReader(File.OpenRead(FullPath(file)));
        reader.BaseStream.Position = 12;
        int length = reader.ReadInt32(); reader.ReadInt32();
        if (length < 2 || length > reader.BaseStream.Length - 20) throw new InvalidDataException("Hibás GLB: " + file);
        using var json = JsonDocument.Parse(reader.ReadBytes(length));
        return json.RootElement.TryGetProperty("nodes", out var nodes)
            ? nodes.EnumerateArray().Select(n => n.TryGetProperty("name", out var name) ? name.GetString() : "").ToArray() : Array.Empty<string>();
    }

    /// <summary>Installed models with enough bones to be a machine.</summary>
    internal static string[] Candidates() => new[] { "Assets/Licensed", "Assets/Models", "Assets/Vehicles",
            ContentFiles.Library + ContentFiles.BoughtModels, ContentFiles.Library + ContentFiles.DerivedModels, ContentFiles.Library + ContentFiles.OwnModels }.Where(d => Directory.Exists(FullPath(d)))
        .SelectMany(d => Directory.GetFiles(FullPath(d), "*.glb").Select(f => d + "/" + Path.GetFileName(f)))
        .Where(f => { try { return Bones(f).Count(n => n.StartsWith("wheel", StringComparison.Ordinal)) >= 2; } catch (Exception e) when (e is IOException or InvalidDataException or JsonException) { return false; } })
        .Order(StringComparer.Ordinal).ToArray();

    /// <summary>Null when the model is not installed.</summary>
    internal static AnimatedGlbModel Load(string machine, PresentationProfile profile)
    {
        var binding = profile.MachineModels.TryGetValue(machine, out var bound) ? bound : MachineModels.Defaults()[machine];
        if (!File.Exists(FullPath(binding.File))) return null;
        var model = AnimatedGlbModel.Load(FullPath(binding.File));
        var parts = MachineModels.Parts[machine];
        int[] bones = MachineModels.Pair(machine, binding, model.Nodes.Select(n => n.Name ?? "").ToArray());
        foreach (var node in model.Nodes) if (parts.Any(p => p.Bone == node.Name)) node.Name = "-" + node.Name;
        for (int i = 0; i < bones.Length; i++) if (bones[i] >= 0) model.Nodes[bones[i]].Name = parts[i].Bone;
        return model;
    }
}
