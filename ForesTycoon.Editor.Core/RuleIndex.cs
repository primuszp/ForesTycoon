#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor.Core;

internal enum RuleKind { Change, Calculate, Machine, Stock }   // változtat, számol, géplépés, készlet
internal sealed record RuleItem(string Key, string Name, RuleKind Kind, int Topic, bool? Enabled, bool Modified = false);

/// <summary>Every rule of the document, of every kind, as one list of rows: the Rules page lists only this.</summary>
internal static class RuleIndex
{
    internal static readonly string[] KindLabels = { "Változtat", "Számol", "Géplépés", "Készlet" };
    internal static readonly string[] Machines = { "forwarder", "processor", "truck" };

    /// <param name="numbersChanged">True when one of the item's tunable numbers differs from its default (the catalog lives in the Editor).</param>
    internal static IReadOnlyList<RuleItem> Build(EditorDocument document, Func<BehaviorGraph, int?> graphTopic, Func<string, string>? kindName = null,
        Func<string, bool>? numbersChanged = null, IReadOnlyList<RuleItem>? reuse = null)
    {
        var entries = document.Authoring.Entries;
        int Topic(string id, int derived) => entries.TryGetValue(id, out var entry) ? entry.Topic : derived;
        var draft = document.Behaviors.Draft;
        var items = new List<RuleItem>();
        items.AddRange(document.Rules.Select(r => new RuleItem("rule:" + r.Id, r.Name, RuleKind.Change, Topic(r.Id, ScopeTopic(r.Scope)), r.Enabled)));
        items.AddRange(draft.Graphs.Where(Listed).Select(g => new RuleItem("behavior:" + g.Id, BoundName(g.Name, g.ObjectId), RuleKind.Calculate,
            Topic(g.Id, graphTopic(g) ?? 5), EcologyResponseProgram.IsPureKind(g.Kind) ? !g.Disabled : null)));
        items.AddRange(draft.Controllers.Select(c => new RuleItem("controllerId:" + c.Id, BoundName(c.Name, c.ObjectId), RuleKind.Machine, Topic(c.Id, 2), null)));
        items.AddRange(MissingMachines(draft.Controllers).Select(kind => new RuleItem("controller:" + kind, (kindName ?? (k => k))(kind) + " · beépített vezérlés", RuleKind.Machine, 2, null)));
        items.AddRange(document.Dynamics.Stocks.Select(s => new RuleItem("stock:" + s.Id, s.Name, RuleKind.Stock, Topic("stock." + s.Id, 5), null)));
        items.AddRange(document.Dynamics.Flows.Select(f => new RuleItem("flow:" + f.Id, f.Name, RuleKind.Stock, Topic("flow." + f.Id, 5), null)));
        // During a gesture the earlier flags stand: comparing with the shipped project every frame of a drag is too slow.
        var earlier = reuse?.ToDictionary(i => i.Key, i => i.Modified);
        return items.Select(i => i with { Modified = earlier != null && earlier.TryGetValue(i.Key, out bool was) ? was
                : RuleDefaults.Modified(document, i.Key) || (numbersChanged?.Invoke(i.Key) ?? false) })
            .OrderBy(i => i.Topic).ThenBy(i => i.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>A tuning hook is listed only once someone replaced its built-in number with a calculation.</summary>
    internal static bool Listed(BehaviorGraph graph) => !graph.Hook.StartsWith("tuning.", StringComparison.Ordinal)
        || graph.Nodes.Any(n => n.Operation != BehaviorOperation.Native);

    /// <summary>The item to show when the selected one is gone: the first visible authored one, else none (the card then invites "+ Új").</summary>
    internal static string? Fallback(IReadOnlyList<RuleItem> items, RuleKind? kind, string query, bool changedOnly = false)
    {
        bool Authored(RuleItem i) => !i.Key.StartsWith("controller:", StringComparison.Ordinal) && (!changedOnly || i.Modified);
        return Filter(items, kind, query.Trim(), changedOnly).FirstOrDefault(Authored)?.Key ?? items.FirstOrDefault(Authored)?.Key;
    }

    internal static IEnumerable<string> MissingMachines(IEnumerable<BehaviorController> controllers) =>
        Machines.Where(kind => !controllers.Any(c => c.Kind == kind && c.ObjectId == null));

    /// <summary>A rule bound to one object carries its number, so it is not mistaken for the type rule it was copied from.</summary>
    internal static string BoundName(string name, ulong? objectId) => objectId.HasValue ? name + " · #" + objectId : name;

    internal static IReadOnlyList<RuleItem> Filter(IReadOnlyList<RuleItem> items, RuleKind? kind, string query, bool changedOnly = false) =>
        items.Where(i => (kind == null || i.Kind == kind) && (!changedOnly || i.Modified) && (query.Length == 0
            || new[] { i.Name, i.Key, KindLabels[(int)i.Kind] }.Any(t => t.Contains(query, StringComparison.CurrentCultureIgnoreCase)))).ToList();

    private static readonly (string[] Stems, int Topic)[] ScopeTopics = {
        (new[] { "tree", "stump", "stand", "forest", "animal", "wild" }, 0),
        (new[] { "tile", "soil", "water", "weather" }, 1),
        (new[] { "road", "trail", "vehicle", "machine", "track" }, 3),
        (new[] { "mill", "industry", "market" }, 4) };

    /// <summary>The topic a rule book rule falls into when its author chose none: guessed from what its scope is.</summary>
    internal static int ScopeTopic(string scope) =>
        ScopeTopics.Where(t => t.Stems.Any(s => scope.Contains(s, StringComparison.OrdinalIgnoreCase))).Select(t => t.Topic).DefaultIfEmpty(5).First();
}
