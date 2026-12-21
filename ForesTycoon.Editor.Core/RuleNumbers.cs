#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>One number of a rule: its own constant or a tunable game number. <see cref="Default"/> is NaN when nothing ships it.</summary>
internal sealed record RuleNumber(string Id, string Name, double Value, double Default, string Unit, double Min, double Max)
{
    internal bool Changed => !double.IsNaN(Default) && Value != Default;
}

/// <summary>The numbers a rule's overview lists and edits without opening its graph; every edit is one undoable document command.</summary>
internal static class RuleNumbers
{
    internal static IReadOnlyList<RuleNumber> For(EditorDocument document, string key, IEnumerable<string> catalogRules)
    {
        var numbers = new List<RuleNumber>();
        if (key.StartsWith("rule:", StringComparison.Ordinal) && document.Rules.FirstOrDefault(r => "rule:" + r.Id == key) is { } rule) {
            var shipped = RuleDefaults.ShippedRule(rule.Id);
            for (int e = 0; e < rule.Effects.Count; e++) {
                var effect = rule.Effects[e];
                var original = shipped?.Effects.ElementAtOrDefault(e) is { } se && se.Target == effect.Target ? se : null;
                string unit = RuleFieldCatalog.FieldUnit(rule.Scope, effect.Target);
                if (effect.Influence != null)
                    for (int t = 0; t < effect.Influence.Terms.Count; t++) {
                        var term = effect.Influence.Terms[t];
                        if (term.AmountField.Length > 0) continue;
                        double def = original?.Influence?.Terms.ElementAtOrDefault(t)?.Amount ?? double.NaN;
                        numbers.Add(new($"term:{e}:{t}", term.Name, term.Amount, def, unit, 0, double.PositiveInfinity));
                    }
                if (effect.Mode == "approach")
                    numbers.Add(new($"approach:{e}", "Közelítés / év", effect.ApproachPerYear, original?.ApproachPerYear ?? double.NaN, "/ év", 0, double.PositiveInfinity));
            }
        } else if (key.StartsWith("behavior:", StringComparison.Ordinal) && document.Behaviors.Draft.Graphs.FirstOrDefault(g => "behavior:" + g.Id == key) is { } graph) {
            var shipped = RuleDefaults.ShippedGraph(graph);
            foreach (var node in ResponseRuleDescription.ConnectedNodes(graph).Where(n => n.Operation == BehaviorOperation.Constant)) {
                double def = shipped?.Nodes.FirstOrDefault(n => n.Id == node.Id && n.Operation == BehaviorOperation.Constant)?.Value ?? double.NaN;
                numbers.Add(new("node:" + node.Id, node.Name.Length > 0 ? node.Name : "Állandó érték", node.Value, def, "", 0, 0));
            }
        } else return numbers;
        foreach (var spec in Tuning(catalogRules))
            numbers.Add(new("tuning:" + spec.Id, spec.Name, document.Tuning.Get(spec.Id), spec.Default, spec.Unit, spec.Min, spec.Max));
        return numbers;
    }

    /// <summary>True when a tunable game number of these catalog rules differs from its default; cheap enough for every list rebuild.</summary>
    internal static bool TuningChanged(EditorDocument document, IEnumerable<string> catalogRules) =>
        Tuning(catalogRules).Any(spec => document.Tuning.Get(spec.Id) != spec.Default);

    private static IEnumerable<TuningSpec> Tuning(IEnumerable<string> catalogRules)
    {
        var rules = catalogRules as ICollection<string> ?? catalogRules.ToHashSet();
        return rules.Count == 0 ? Enumerable.Empty<TuningSpec>() : GameTuning.Specs.Where(s => !s.Presentation && rules.Contains(s.Rule));
    }

    internal static void Set(EditorDocument document, string key, string numberId, double value)
    {
        string[] part = numberId.Split(':');
        if (part[0] == "tuning") { var spec = GameTuning.Spec(part[1]); if (spec != null) document.Scene.SetTuning(spec.Id, Math.Clamp(value, spec.Min, spec.Max)); return; }
        if (part[0] == "node") {
            var graph = document.Behaviors.Draft.Graphs.First(g => "behavior:" + g.Id == key);
            var node = graph.Nodes.First(n => n.Id == numberId[5..]);
            document.Behaviors.Graphs.EditNode(graph, node, n => n.Value = value);
            return;
        }
        var rule = document.Rules.First(r => "rule:" + r.Id == key);
        var effect = rule.Effects[int.Parse(part[1])];
        double amount = Math.Max(0, value);
        if (part[0] == "approach") document.RuleBook.EditEffect(rule, effect, e => e.ApproachPerYear = amount);
        else document.RuleBook.Influences.EditTerm(rule, effect, effect.Influence!.Terms[int.Parse(part[2])], t => t.Amount = amount);
    }
}
