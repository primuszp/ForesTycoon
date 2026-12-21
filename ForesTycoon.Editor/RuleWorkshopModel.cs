#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor;

internal sealed record WorkshopTopic(string Name, string[] Modules);

/// <summary>One thematic identity per rule. Other entry points navigate to that identity.</summary>
internal static class RuleWorkshopModel
{
    // The shared system vocabulary owns the taxonomy; the rule map, the workshop and agents use the same subsystems.
    internal static readonly WorkshopTopic[] Topics = SystemVocabulary.Default.Subsystems.Select(s => new WorkshopTopic(s.Name, s.Modules)).ToArray();
    internal static int Topic(GameRuleDefinition rule) => Math.Max(0, Array.FindIndex(Topics, t => t.Modules.Contains(rule.Module)));
    private static readonly Lazy<GameRuleCatalog> catalog = new(() => CurrentGameRules.Build());
    private static readonly Dictionary<(string Hook, string Kind), string[]> hookRules = new();
    /// <summary>The catalog rules whose numbers a graph's overview lists: those its hook belongs to (cached per hook).</summary>
    internal static GameRuleCatalog Catalog => catalog.Value;
    internal static string[] CatalogRules(BehaviorGraph graph)
    {
        if (hookRules.TryGetValue((graph.Hook, graph.Kind), out var ids)) return ids;
        var hook = WorldBehaviorPolicy.Hooks.FirstOrDefault(h => h.Id == graph.Hook && h.Kind == graph.Kind);
        ids = hook == null ? Array.Empty<string>() : catalog.Value.Rules.Where(r => HookBelongsTo(hook, r)).Select(r => r.Id).ToArray();
        return hookRules[(graph.Hook, graph.Kind)] = ids;
    }
    /// <summary>A rule-book rule lists the numbers of the catalog rule with its own id, if any.</summary>
    internal static string[] CatalogRules(WorldRule rule) => catalog.Value.Rules.Any(r => r.Id == rule.Id) ? new[] { rule.Id } : Array.Empty<string>();
    /// <summary>The topic of the catalog rule a graph's hook belongs to, or null for a hook no catalog rule names.</summary>
    internal static int? GraphTopic(BehaviorGraph graph)
    {
        var hook = WorldBehaviorPolicy.Hooks.FirstOrDefault(h => h.Id == graph.Hook && h.Kind == graph.Kind);
        var rule = hook == null ? null : catalog.Value.Rules.FirstOrDefault(r => HookBelongsTo(hook, r));
        return rule == null ? null : Topic(rule);
    }
    /// <summary>The catalog rule whose result a formula hook replaces or whose parameter it computes.</summary>
    internal static bool HookBelongsTo(BehaviorHook h, GameRuleDefinition rule) => h.Id == rule.Id
        || h.Kind == "gameplay" && GameplayRules.CatalogHooks.TryGetValue(rule.Id, out var hooks) && hooks.Contains(h.Id)
        || h.Id == "orders.allow" && rule.Id == "fleet.orders"
        || h.Id.StartsWith("depot.") && rule.Id == "fleet.depot"
        || h.Id.StartsWith("tuning.") && GameTuning.Spec(h.Id[7..])?.Rule == rule.Id
        || h.Id.StartsWith("route.") && rule.Id is "route.find" or "route.policy"
        || (h.Id.StartsWith("loading.") || h.Id == "unloading.amount") && (rule.Id == "loading.policy" || rule.Id == "machine.logTransfer" && h.Kind == "logisticsForwarder" || rule.Id == "vehicle.transfer" && h.Kind == "logisticsTruck")
        || h.Id.StartsWith("machine.") && rule.Id == (h.Kind == "logisticsForwarder" ? "machine.forwarder" : "machine.processor")
        || h.Id == "truck.return" && rule.Id == "fleet.orders"
        // Engine rules whose steps are a family of project graphs: climate, weather events, snow drift, canopy, new trees,
        // competition and regeneration.
        || h.Kind == "environment" && (rule.Id == "climate.regional" && h.Id.StartsWith("climate.", StringComparison.Ordinal)
            || rule.Id == "weather.events" && h.Id.StartsWith("weather.", StringComparison.Ordinal) && h.Id != "weather.evaporation"
            || rule.Id == "water.snowdrift" && h.Id.StartsWith("snow.", StringComparison.Ordinal)
            || rule.Id == "forest.canopy" && h.Id is "forest.crownArea" or "forest.interception" or "forest.leafArea" or "forest.cover" or "forest.canopyCapacity" or "forest.leafIndex")
        || h.Kind == "initialTree" && rule.Id == "forest.initialSize"
        || h.Kind is "competition" or "competitionPair" or "resource" && rule.Id == "forest.competition"
        || h.Kind == "regeneration" && rule.Id == "forest.regeneration";

    /// <summary>
    /// The game's system model with this project's own stocks, flows and the formulas that read model quantities, so a
    /// feedback loop authored in a project shows up next to the native ones. Shared by the editor and the agent CLI.
    /// </summary>
    internal static SystemModelAnalysis SystemModel(GameRuleCatalog catalog, DynamicsModel dynamics, IEnumerable<BehaviorGraph> graphs, Func<string, int> topicOf,
        IReadOnlyDictionary<string, QuantityPresentation>? quantities = null)
    {
        var vocabulary = SystemVocabulary.Default.With(quantities!);
        string Subsystem(int topic) => vocabulary.Subsystems[Math.Clamp(topic, 0, vocabulary.Subsystems.Count - 1)].Id;
        // Formula keys name either a project stock or the world quantity they observe.
        string? Quantity(string key) => key.StartsWith("stock.", StringComparison.Ordinal) ? key : vocabulary.Observed(key)?.Id;
        string[] Reads(BehaviorGraph graph) => graph.Nodes.Where(n => n.Operation == BehaviorOperation.NamedValue).Select(n => Quantity(n.Key)).OfType<string>().Distinct().ToArray();
        var stocks = dynamics.Stocks.Select(s => new SystemVariable { Id = "stock." + s.Id, Name = s.Name, Subsystem = Subsystem(topicOf("stock." + s.Id)),
            Kind = SystemVariableKind.Stock, Unit = s.Unit == "1" ? "" : s.Unit, Observe = "stock." + s.Id, Description = "Saját készlet ebben a projektben.",
            Layer = quantities != null && quantities.TryGetValue("stock." + s.Id, out var o) && vocabulary.LayerIndex(o.Layer) >= 0 ? o.Layer : "management" }).ToList();
        var processes = new List<SystemProcess>();
        foreach (var flow in dynamics.Flows) {
            var writes = new[] { flow.From, flow.To }.Where(e => e.Length > 0).Select(e => "stock." + e).ToArray();
            if (writes.Length > 0) processes.Add(new("flow." + flow.Id, "Áramlás · " + flow.Name, Subsystem(topicOf("flow." + flow.Id)), Reads(flow.Rate), writes));
        }
        foreach (var graph in graphs) {
            // A formula replaces the result of the processes bound to its hook; it adds its readings to theirs.
            var reads = Reads(graph);
            var hook = WorldBehaviorPolicy.Hooks.FirstOrDefault(h => h.Id == graph.Hook && h.Kind == graph.Kind);
            var rules = hook == null ? Array.Empty<GameRuleDefinition>() : catalog.Rules.Where(r => HookBelongsTo(hook, r)).ToArray();
            if (rules.Length == 0 || reads.Length == 0) continue;
            processes.Add(new("graph." + graph.Id, graph.Name + " (képlet)", Subsystem(Topic(rules[0])), reads, rules.SelectMany(r => r.Writes).Distinct().ToArray(), rules[0].Id));
        }
        return new SystemModelAnalysis(catalog, vocabulary, processes, stocks);
    }

    internal static string KindName(string kind) => LogisticsRules.Agent(kind) switch { "gameplay" => "Játékszabály", "vehicleResponse" => "Járműválasz", "environment" => "Környezeti válasz", "initialTree" => "Fa kezdő mérete", "regeneration" => "Természetes erdőmegújulás", "competitionPair" => "Fapár", "competition" => "Összegzett verseny", "resource" => "Fa erőforrásválasza", "site" => "Termőhely és vízválasz", "tree" => "Fa", "truck" => "Teherautó", "forwarder" => "Forwarder",
        "processor" => "Processzor", "road" => "Út", "tile" => "Csempe", "mill" => "Malom", "world" => "Világ", "wildlife" => "Vad", "depot" => "Telephely", "stack" => "Rakat", _ => GameWorld.RuleObjects.Find(kind)?.Name ?? kind };
}
