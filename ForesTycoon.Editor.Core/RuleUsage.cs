#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor.Core;

internal enum UserKind { Rule, Graph, Machine, Flow, Engine, Number }
/// <summary>One user of a field; <see cref="Key"/> is the Rules list key, or <c>catalog:{id}</c> for a rule the game runs itself.</summary>
internal sealed record RuleUser(string Key, string Name, UserKind Kind, bool Enabled);
internal sealed record FieldUsage(string Field, string Entity, IReadOnlyList<RuleUser> Writers, IReadOnlyList<RuleUser> Readers, IReadOnlyList<string> Native)
{
    /// <summary>More than one switched-on rule-book rule writes it: only there does the run order decide. A graph stands in
    /// for a whole game rule, so it would mark every field of that rule.</summary>
    public bool Shared => Writers.Where(w => w.Enabled && w.Kind == UserKind.Rule).Select(w => w.Key).Distinct().Skip(1).Any();
}

/// <summary>
/// Who writes and who reads each field: the rule book, the game's catalog, graphs, work cycles and flows in one answer.
/// Fields merge by their exact name; the catalog and the rule book share a name only where they mean the same field.
/// </summary>
internal sealed class RuleUsage
{
    private readonly Dictionary<string, FieldUsage> byKey;
    private readonly Dictionary<string, List<RuleUser>> numberUsers;
    private readonly List<(string Agent, RuleUser User)> agents;
    private readonly Dictionary<string, RuleUser> overrides;
    internal IReadOnlyList<FieldUsage> Fields { get; }

    private RuleUsage(IReadOnlyList<FieldUsage> fields, Dictionary<string, List<RuleUser>> numbers, List<(string, RuleUser)> agents,
        Dictionary<string, RuleUser> overrides)
    {
        Fields = fields; byKey = fields.ToDictionary(f => f.Field, StringComparer.Ordinal); numberUsers = numbers; this.agents = agents;
        this.overrides = overrides;
    }

    /// <summary>What reads this very number, apart from the graph that computes it.</summary>
    internal IReadOnlyList<RuleUser> NumberReaders(string tuningId)
    {
        string? over = NumberOverride(tuningId)?.Key;
        return (Field("tuning." + tuningId)?.Readers ?? Array.Empty<RuleUser>()).Where(u => u.Key != over).ToList();
    }

    /// <summary>A game rule and the graphs standing in for it: one rule, so none of them is another user of its fields.</summary>
    internal IReadOnlyCollection<string> StandIns(string catalogId) =>
        numberUsers.TryGetValue(catalogId, out var users) ? users.Select(u => u.Key).ToHashSet(StringComparer.Ordinal) : new HashSet<string> { "catalog:" + catalogId };

    /// <summary>The switched-on graph that computes a number in place of its value, if any.</summary>
    internal RuleUser? NumberOverride(string tuningId) => overrides.TryGetValue(tuningId, out var user) ? user : null;

    internal FieldUsage? Field(string key) => byKey.TryGetValue(key, out var f) ? f : null;

    /// <summary>Everything that reads a field whose key starts with one of the prefixes, each user once.</summary>
    internal IReadOnlyList<RuleUser> ReadersOf(params string[] prefixes) =>
        Fields.Where(f => prefixes.Any(p => f.Field.StartsWith(p, StringComparison.Ordinal))).SelectMany(f => f.Readers).DistinctBy(u => u.Key).ToList();

    /// <summary>The game rule a number tunes and every graph that stands in for that rule.</summary>
    internal IReadOnlyList<RuleUser> NumberUsers(string tuningId) =>
        GameTuning.Spec(tuningId) is { } spec && numberUsers.TryGetValue(spec.Rule, out var users) ? users : Array.Empty<RuleUser>();

    /// <summary>Everything that acts on one kind of object: users of its fields and the graphs and work cycles bound to it.</summary>
    /// <summary>Everything that acts on one kind of object: users of its fields, the graphs and work cycles bound to it,
    /// and the game numbers those users read.</summary>
    private readonly Dictionary<string, IReadOnlyList<RuleUser>> byObject = new(StringComparer.Ordinal);

    /// <summary>Everything that acts on one object; worked out once, since a usage is never changed after it is built.</summary>
    internal IReadOnlyList<RuleUser> ForObject(string entityId)
    {
        if (byObject.TryGetValue(entityId, out var known)) return known;
        var users = Fields.Where(f => f.Entity == entityId).SelectMany(f => f.Writers.Concat(f.Readers))
            .Concat(agents.Where(a => a.Agent == entityId).Select(a => a.User))
            .GroupBy(u => u.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var keys = users.Select(u => u.Key).ToHashSet(StringComparer.Ordinal);
        users.AddRange(GameTuning.Specs.Where(s => !s.Presentation && numberUsers.TryGetValue(s.Rule, out var by) && by.Any(u => keys.Contains(u.Key)))
            .Select(s => new RuleUser("number:" + s.Id, s.Name, UserKind.Number, true)));
        return byObject[entityId] = users;
    }

    internal static RuleUsage Build(EditorDocument document, GameRuleCatalog catalog, Func<BehaviorGraph, string[]> catalogRules,
        Func<string, string>? kindName = null)
    {
        var rules = document.Rules;
        var writers = new Dictionary<string, List<RuleUser>>(StringComparer.Ordinal);
        var readers = new Dictionary<string, List<RuleUser>>(StringComparer.Ordinal);
        var native = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        void Add(Dictionary<string, List<RuleUser>> into, string field, RuleUser user)
        {
            if (string.IsNullOrEmpty(field)) return;
            if (!writers.ContainsKey(field) && !readers.ContainsKey(field)) order.Add(field);
            if (!into.TryGetValue(field, out var list)) into[field] = list = new();
            if (!list.Any(u => u.Key == user.Key)) list.Add(user);
        }
        foreach (var use in RuleFieldAnalysis.Build(RuleFieldCatalog.Objects, rules, RuleFieldCatalog.KeyDisplay)) {
            foreach (var w in use.Writers) Add(writers, use.Key, new("rule:" + rules[w.Rule].Id, w.Name, UserKind.Rule, w.Enabled));
            foreach (var r in use.Readers) Add(readers, use.Key, new("rule:" + rules[r.Rule].Id, r.Name, UserKind.Rule, r.Enabled));
            if (!writers.ContainsKey(use.Key) && !readers.ContainsKey(use.Key)) order.Add(use.Key);
            native[use.Key] = use.Native;
        }
        var byId = catalog.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        foreach (var rule in catalog.Rules) {
            var user = new RuleUser("catalog:" + rule.Id, rule.Name, UserKind.Engine, true);
            foreach (var f in rule.Writes) Add(writers, f, user);
            foreach (var f in rule.Reads) Add(readers, f, user);
        }
        var numbers = new Dictionary<string, List<RuleUser>>(StringComparer.Ordinal);
        foreach (var rule in catalog.Rules) numbers[rule.Id] = new() { new("catalog:" + rule.Id, rule.Name, UserKind.Engine, true) };
        var agents = new List<(string, RuleUser)>();
        static IEnumerable<string> Inputs(BehaviorGraph graph) =>
            graph.Nodes.Where(n => n.Operation is BehaviorOperation.Input or BehaviorOperation.NamedValue).Select(n => n.Key);
        var draft = document.Behaviors.Draft;
        foreach (var graph in draft.Graphs.Where(RuleIndex.Listed)) {
            var user = new RuleUser("behavior:" + graph.Id, RuleIndex.BoundName(graph.Name, graph.ObjectId), UserKind.Graph, !graph.Disabled);
            foreach (var id in catalogRules(graph)) {
                if (!byId.TryGetValue(id, out var rule)) continue;
                foreach (var f in rule.Writes) Add(writers, f, user);
                if (numbers.TryGetValue(id, out var users) && !users.Any(u => u.Key == user.Key)) users.Add(user);
            }
            foreach (var key in Inputs(graph)) Add(readers, key, user);
            agents.Add((LogisticsRules.Agent(graph.Kind), user));
        }
        // A work cycle drives what the rules that run work cycles write.
        var cycleWrites = catalog.Rules.Where(r => r.Reads.Contains("machine.controllerState")).SelectMany(r => r.Writes).Distinct().ToArray();
        foreach (var controller in draft.Controllers) {
            var user = new RuleUser("controllerId:" + controller.Id, RuleIndex.BoundName(controller.Name, controller.ObjectId), UserKind.Machine, true);
            foreach (var f in cycleWrites) Add(writers, f, user);
            agents.Add((LogisticsRules.Agent(controller.Kind), user));
        }
        // A machine without a work cycle of its own runs the built-in one; it acts on the machine all the same.
        foreach (string kind in RuleIndex.MissingMachines(draft.Controllers)) {
            var user = new RuleUser("controller:" + kind, (kindName ?? (k => k))(kind) + " · beépített vezérlés", UserKind.Machine, true);
            foreach (var f in cycleWrites) Add(writers, f, user);
            agents.Add((kind, user));
        }
        foreach (var flow in document.Dynamics.Flows) {
            var user = new RuleUser("flow:" + flow.Id, flow.Name, UserKind.Flow, true);
            foreach (var end in new[] { flow.From, flow.To }.Where(e => e.Length > 0)) Add(writers, "stock." + end, user);
            foreach (var key in Inputs(flow.Rate)) Add(readers, key, user);
        }
        var fields = order.Distinct(StringComparer.Ordinal).Select(key => {
            int dot = key.IndexOf('.');
            return new FieldUsage(key, dot > 0 ? key[..dot] : key,
                writers.TryGetValue(key, out var w) ? w.AsReadOnly() : Array.Empty<RuleUser>(),
                readers.TryGetValue(key, out var r) ? r.AsReadOnly() : Array.Empty<RuleUser>(),
                native.TryGetValue(key, out var n) ? n : Array.Empty<string>());
        }).OrderByDescending(f => f.Shared).ThenBy(f => RuleFieldCatalog.Objects.Find(f.Entity)?.Name ?? f.Entity, StringComparer.CurrentCulture)
            .ThenBy(f => f.Field, StringComparer.Ordinal).ToList();
        // A number's graph made only of the game's own step leaves the value as tuned; any other one computes it instead.
        var overrides = new Dictionary<string, RuleUser>(StringComparer.Ordinal);
        foreach (var graph in draft.Graphs.Where(g => !g.Disabled && g.Hook.StartsWith("tuning.", StringComparison.Ordinal) && RuleIndex.Listed(g)))
            overrides.TryAdd(graph.Hook[7..], new RuleUser("behavior:" + graph.Id, RuleIndex.BoundName(graph.Name, graph.ObjectId), UserKind.Graph, true));
        return new(fields, numbers, agents, overrides);
    }
}
