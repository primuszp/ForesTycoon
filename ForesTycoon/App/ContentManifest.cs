using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>
/// The purchased and library files the game can load: what a package must hold to look and sound complete, and nothing more.
/// The package script asks the game for this list, so the two cannot drift apart.
/// </summary>
internal static class ContentManifest
{
    private const string Licensed = "Assets/Licensed/";

    /// <summary>Purchased files the renderers ask for by name; a test keeps this in step with the literals in the code.</summary>
    internal static IReadOnlyList<string> NamedInCode { get; } = new[] {
            "depot.glb", "log-001.glb", "locomotive_002.glb", "train_platform_003.glb", "log-truck-textured.glb", "building_004.glb", "building_009.glb",
            "factory_007.glb", "liquid_storage_001.glb", "factory_010.glb", "hangar_001.glb", "building_010.glb", "cabin_002.glb", "gondola_car_001.glb", "tank_001.glb", "skidder.glb", "tractor_001.glb",
            "truck_001.glb", "truck_002.glb", "truck_003.glb", "truck_004.glb",
            "truck_trailer_001.glb", "truck_trailer_004.glb", "log_002.glb", "cart_001.glb",
            "wheeldozer_002.glb", "forklift_001.glb", "bulldozer_001.glb", "dump_truck_001.glb", "road_cone_001.glb" }
        .Concat(ForestMachineRenderer.PileShapes.Select(shape => shape.File)).Select(file => Licensed + file)
        // The ambient sound pack: the package script also takes the clips this manifest names.
        .Append(Licensed + "Audio/manifest.json").ToArray();

    /// <summary>Every "Library/…" and "Assets/Licensed/…" path in the given projects, the shipped bindings and the code. Sorted, no duplicates.</summary>
    internal static IReadOnlyList<string> Files(IEnumerable<string> projectJsons) =>
        projectJsons.Append(JsonSerializer.Serialize(PresentationProfile.Default)).SelectMany(Paths).Concat(NamedInCode)
            // A project without music of its own plays the shipped moods; the profile does not carry them.
            .Concat(MusicMoods.All.SelectMany(mood => mood.Default.Tracks))
            .Where(file => !Path.IsPathRooted(file) && !file.Contains(':') && !file.Split('/', '\\').Contains(".."))
            .Distinct().Order(StringComparer.Ordinal).ToArray();

    /// <summary>The list for the game as shipped: the default rule project and every scene beside the opening scene.</summary>
    internal static IReadOnlyList<string> Shipped()
    {
        using var rules = new StreamReader(typeof(RuleProject).Assembly.GetManifestResourceStream("ForesTycoon.Rules.DefaultProject")
            ?? throw new InvalidDataException("A beágyazott szabályprojekt hiányzik."));
        string scenes = Path.GetDirectoryName(WorldLoader.OpeningScenePath());
        return Files((scenes == null ? [] : Directory.GetFiles(scenes, "*.project.json")).Select(File.ReadAllText).Prepend(rules.ReadToEnd()));
    }

    private static IEnumerable<string> Paths(string json)
    {
        using var document = JsonDocument.Parse(json);
        var open = new Stack<JsonElement>(); open.Push(document.RootElement);
        var found = new List<string>();
        while (open.Count > 0) {
            var element = open.Pop();
            switch (element.ValueKind) {
                case JsonValueKind.Object: foreach (var property in element.EnumerateObject()) open.Push(property.Value); break;
                case JsonValueKind.Array: foreach (var item in element.EnumerateArray()) open.Push(item); break;
                case JsonValueKind.String:
                    string text = element.GetString();
                    if (text.StartsWith(ContentFiles.Library, StringComparison.Ordinal) || text.StartsWith(Licensed, StringComparison.Ordinal)) found.Add(text);
                    break;
            }
        }
        return found;
    }
}
