#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>What each rule list item looks like in the shipped project, whether it differs, and how to put it back.</summary>
internal static class RuleDefaults
{
    private static readonly Lazy<RuleProject> shipped = new(RuleProject.CreateDefault);

    internal static WorldRule? ShippedRule(string id) => shipped.Value.Rules.FirstOrDefault(r => r.Id == id);

    /// <summary>The shipped graph with the same id; for an object's own copy, the type-level graph of its hook.</summary>
    internal static BehaviorGraph? ShippedGraph(BehaviorGraph graph) =>
        shipped.Value.Behaviors.Graphs.FirstOrDefault(g => g.Id == graph.Id && graph.ObjectId == null)
        ?? shipped.Value.Behaviors.Graphs.FirstOrDefault(g => g.Hook == graph.Hook && g.Kind == graph.Kind && g.ObjectId == null);

    /// <summary>Differs from the shipped project. Grouping and switching on or off are not changes; an item the project does not ship is one.</summary>
    internal static bool Modified(EditorDocument document, string key)
    {
        if (key.StartsWith("rule:", StringComparison.Ordinal)) {
            var rule = document.Rules.FirstOrDefault(r => "rule:" + r.Id == key);
            var original = rule == null ? null : ShippedRule(rule.Id);
            if (rule == null) return false;
            if (original == null)   // a template copy differs only in what Alap would put back (RuleBookEditor.RestoreVisualRule)
                return RuleEngine.StarterRules().Find(s => s.Id == rule.Template) is not { } starter
                    || Json(new { rule.Effects, rule.Description, rule.Condition, rule.ConditionGraph, rule.Scope, rule.Schedule })
                    != Json(new { starter.Effects, starter.Description, starter.Condition, starter.ConditionGraph, starter.Scope, starter.Schedule });
            var mine = Clone(rule); mine.Group = original.Group; mine.Enabled = original.Enabled;
            return Json(mine) != Json(original);
        }
        if (key.StartsWith("behavior:", StringComparison.Ordinal)) {
            var graph = document.Behaviors.Draft.Graphs.FirstOrDefault(g => "behavior:" + g.Id == key);
            if (graph == null) return false;
            if (graph.ObjectId != null) return true;
            var original = shipped.Value.Behaviors.Graphs.FirstOrDefault(g => g.Id == graph.Id);
            if (original == null) return true;
            var mine = Clone(graph); mine.Disabled = original.Disabled; mine.DisabledValue = original.DisabledValue;
            foreach (var node in mine.Nodes)   // where a node sits on the canvas is layout, not the rule
                if (original.Nodes.FirstOrDefault(n => n.Id == node.Id) is { } was) { node.X = was.X; node.Y = was.Y; }
            return Json(mine) != Json(original);
        }
        if (key.StartsWith("controllerId:", StringComparison.Ordinal)) return document.Behaviors.Draft.Controllers.Any(c => "controllerId:" + c.Id == key);
        if (key.StartsWith("stock:", StringComparison.Ordinal)) return document.Dynamics.Stocks.Any(s => "stock:" + s.Id == key);
        if (key.StartsWith("flow:", StringComparison.Ordinal)) return document.Dynamics.Flows.Any(f => "flow:" + f.Id == key);
        return false;
    }

    /// <summary>"Alap" can put the item back: a shipped or template rule, a shipped graph, or an own work cycle (back to the type or built-in one).</summary>
    internal static bool CanRestore(EditorDocument document, string key)
    {
        if (key.StartsWith("rule:", StringComparison.Ordinal))
            return document.Rules.FirstOrDefault(r => "rule:" + r.Id == key) is { } rule && (ShippedRule(rule.Id) != null || rule.Template.Length > 0);
        if (key.StartsWith("behavior:", StringComparison.Ordinal))
            return document.Behaviors.Draft.Graphs.FirstOrDefault(g => "behavior:" + g.Id == key) is { } graph
                && (graph.ObjectId != null || shipped.Value.Behaviors.Graphs.Any(g => g.Id == graph.Id));
        return key.StartsWith("controllerId:", StringComparison.Ordinal) && document.Behaviors.Draft.Controllers.Any(c => "controllerId:" + c.Id == key);
    }

    /// <summary>Puts the item back as one undoable step; an object's own copy is removed so the type rule applies again.</summary>
    internal static void Restore(EditorDocument document, string key)
    {
        if (!CanRestore(document, key)) return;
        if (key.StartsWith("rule:", StringComparison.Ordinal)) {
            var rule = document.Rules.First(r => "rule:" + r.Id == key);
            if (ShippedRule(rule.Id) is { } original) document.RuleBook.Replace(rule, Clone(original));
            else document.RuleBook.RestoreVisualRule(rule);
        } else if (key.StartsWith("behavior:", StringComparison.Ordinal)) {
            var graph = document.Behaviors.Draft.Graphs.First(g => "behavior:" + g.Id == key);
            if (graph.ObjectId != null) document.Behaviors.Graphs.RestoreDefault(graph.Hook, graph.Kind, graph.ObjectId);
            else document.Behaviors.Graphs.Replace(graph, Clone(shipped.Value.Behaviors.Graphs.First(g => g.Id == graph.Id)));
        } else document.Behaviors.Controllers.Delete(document.Behaviors.Draft.Controllers.First(c => "controllerId:" + c.Id == key));
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);
    private static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}
