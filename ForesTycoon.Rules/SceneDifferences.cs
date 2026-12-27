using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForesTycoon.Rules;

/// <summary>
/// A scene file with "base": "default" holds only its differences from the shipped project. Objects merge by property,
/// and arrays whose items all carry a unique "id" merge by item; any other value replaces. The patch of such an array is
/// {"$items": changed or added items, "$remove": ids, "$order": ids}; an object lists its dropped keys in "$remove".
/// "$order" appears only when the shipped order plus the added items is not the saved order: rules run in list order.
/// </summary>
internal static class SceneDifferences
{
    private const string Base = "base", DefaultBase = "default", Items = "$items", Remove = "$remove", Order = "$order";
    private static readonly Lazy<JsonObject> Shipped = new(() => (JsonObject)JsonNode.Parse(RuleProject.CreateDefault().ToJson()));

    /// <summary>Null when the document names no base, so it is a full project.</summary>
    internal static RuleProject Read(string json)
    {
        using (var document = JsonDocument.Parse(json)) {
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty(Base, out var name)) return null;
            if (name.ValueKind != JsonValueKind.String || name.GetString() != DefaultBase)
                throw new InvalidDataException("Ismeretlen alapprojekt: " + name.GetRawText());
        }
        try { return Overlay(Shipped.Value, JsonNode.Parse(json)).Deserialize<RuleProject>(RuleProject.JsonOptions); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException or JsonException) {
            throw new InvalidDataException("Sérült pályafájl: az eltérések nem illeszthetők az alapprojektre.", e);
        }
    }

    internal static string Write(RuleProject project)
    {
        // Identity and version stay explicit: a newer shipped project must not silently upgrade an older scene.
        var scene = new JsonObject { ["schema"] = project.Schema, ["version"] = project.Version, [Base] = DefaultBase, ["name"] = project.Name };
        foreach (var (key, value) in (JsonObject)Patch(Shipped.Value, JsonNode.Parse(project.ToJson())))
            if (!scene.ContainsKey(key)) scene[key] = value?.DeepClone();
        // Older scenes omit the optional widening layer. Keep untouched maps byte-for-byte stable.
        if (scene["world"] is JsonObject world && world["passingPlaces"] is JsonArray { Count: 0 })
            world.Remove("passingPlaces");
        return scene.ToJsonString(RuleProject.JsonOptions);
    }

    private static JsonNode Overlay(JsonNode basis, JsonNode overlay)
    {
        if (basis is JsonObject a && overlay is JsonObject b) {
            var removed = Names(b[Remove]).ToHashSet();
            var result = new JsonObject();
            foreach (var (key, old) in a)
                if (!removed.Contains(key)) result[key] = b.TryGetPropertyValue(key, out var changed) ? Overlay(old, changed) : old?.DeepClone();
            foreach (var (key, added) in b) if (key != Remove && !a.ContainsKey(key)) result[key] = added?.DeepClone();
            return result;
        }
        if (basis is JsonArray x && overlay is JsonObject patch && Keyed(x)) {
            var items = (patch[Items]?.AsArray() ?? new JsonArray()).ToDictionary(Id);
            var removed = Names(patch[Remove]).ToHashSet();
            var merged = x.Where(i => !removed.Contains(Id(i))).Select(i => items.Remove(Id(i), out var changed) ? changed : i).ToList();
            merged.AddRange(items.Values);
            var rank = Names(patch[Order]).Select((id, n) => (id, n)).ToDictionary(p => p.id, p => p.n);
            // Items shipped after the scene was saved are not in its order: they run last.
            if (rank.Count > 0) merged = merged.OrderBy(i => rank.GetValueOrDefault(Id(i), int.MaxValue)).ToList();
            return new JsonArray(merged.Select(i => i.DeepClone()).ToArray());
        }
        return overlay?.DeepClone();
    }

    private static JsonNode Patch(JsonNode basis, JsonNode current)
    {
        if (basis is JsonObject a && current is JsonObject b) {
            var patch = new JsonObject();
            foreach (var (key, value) in b)
                if (!a.TryGetPropertyValue(key, out var old)) patch[key] = value?.DeepClone();
                else if (!JsonNode.DeepEquals(old, value)) patch[key] = Patch(old, value);
            var removed = a.Select(p => p.Key).Where(k => !b.ContainsKey(k)).ToArray();
            if (removed.Length > 0) patch[Remove] = Strings(removed);
            return patch;
        }
        if (basis is JsonArray x && current is JsonArray y && Keyed(x) && Keyed(y)) {
            var before = x.ToDictionary(Id);
            var ids = y.Select(Id).ToHashSet();
            var changed = y.Where(i => !before.TryGetValue(Id(i), out var old) || !JsonNode.DeepEquals(old, i)).ToArray();
            var removed = before.Keys.Where(id => !ids.Contains(id)).ToArray();
            var patch = new JsonObject();
            if (changed.Length > 0) patch[Items] = new JsonArray(changed.Select(i => i.DeepClone()).ToArray());
            if (removed.Length > 0) patch[Remove] = Strings(removed);
            var merged = x.Select(Id).Where(ids.Contains).Concat(y.Select(Id).Where(id => !before.ContainsKey(id)));
            if (!merged.SequenceEqual(y.Select(Id))) patch[Order] = Strings(y.Select(Id));
            return patch;
        }
        return current?.DeepClone();
    }

    private static string Id(JsonNode item) => item["id"].GetValue<string>();
    private static bool Keyed(JsonArray items) =>
        items.All(i => i is JsonObject o && o["id"] is JsonValue v && v.GetValueKind() == JsonValueKind.String)
        && items.Select(Id).Distinct().Count() == items.Count;
    private static IEnumerable<string> Names(JsonNode list) => list?.AsArray().Select(n => n.GetValue<string>()) ?? Array.Empty<string>();
    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode)v).ToArray());
}
