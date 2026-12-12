#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor.Core;
internal sealed record RuleFieldWrite(int Rule, string Name, string Mode, bool Enabled, string Schedule);
internal sealed record RuleFieldUse(string Key, string Entity, string Field, IReadOnlyList<RuleFieldWrite> Writers,
    IReadOnlyList<(int Rule, string Name, bool Enabled)> Readers, IReadOnlyList<string> Native)
{
    public bool Shared => Writers.Where(w => w.Enabled).Select(w => w.Rule).Distinct().Skip(1).Any();
}
internal static class RuleFieldAnalysis
{
    private sealed record Accumulator(string Key, string Entity, string Field, List<RuleFieldWrite> Writers,
        List<(int Rule, string Name, bool Enabled)> Readers, List<string> Native)
    {
        internal RuleFieldUse Freeze() => new(Key, Entity, Field, Writers.AsReadOnly(), Readers.AsReadOnly(), Native.AsReadOnly());
    }
    private static IEnumerable<string> Sources(InfluenceTerm term)
    {
        yield return term.AmountField;
        foreach (var factor in term.Factors) yield return factor.Source;
        foreach (var condition in term.Conditions) {
            yield return condition.Field; yield return condition.ValueField;
            if (condition.ValueCurve != null) yield return condition.ValueCurve.Source;
        }
    }
    internal static IEnumerable<string> Reads(WorldRule rule)
    {
        static IEnumerable<string> Inputs(BehaviorGraph? graph, string formula) => graph == null
            ? RuleCausalMap.Identifiers(formula)
            : graph.Nodes.Where(n => n.Operation is BehaviorOperation.Input or BehaviorOperation.NamedValue).Select(n => n.Key);
        return Inputs(rule.ConditionGraph, rule.Condition).Concat(rule.Effects.SelectMany(effect =>
            effect.Influence?.Terms.SelectMany(Sources) ?? Inputs(effect.Computation, effect.Formula)));
    }

    private static string? FieldKey(RuleSchema schema, string scope, string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var entity = schema.Find(scope);
        if (entity == null) return scope + "." + name;
        if (entity.Actions.Any(a => a.Name == name) || name.StartsWith("saját.", StringComparison.Ordinal)) return scope + "." + name;
        foreach (var collection in entity.Collections)
            if (name.StartsWith(collection.Name + ".", StringComparison.Ordinal) && !entity.Summaries.Any(s => s.Name == name))
                return collection.Target + name[collection.Name.Length..];
        return RuleCausalMap.Local(entity, name, schema);
    }

    internal static IReadOnlyList<RuleFieldUse> Build(RuleSchema schema, IReadOnlyList<WorldRule> rules, Func<string, string> display)
    {
        var uses = new Dictionary<string, Accumulator>(StringComparer.Ordinal);
        Accumulator? Use(string? key)
        {
            if (key == null) return null;
            if (!uses.TryGetValue(key, out var u)) {
                int dot = key.IndexOf('.');
                uses[key] = u = new(key, key[..dot], key[(dot + 1)..], new(), new(), new());
            }
            return u;
        }
        for (int i = 0; i < rules.Count; i++) {
            var rule = rules[i];
            foreach (var effect in rule.Effects) {
                var write = new RuleFieldWrite(i, rule.Name, effect.Mode, rule.Enabled, rule.Schedule);
                Use(FieldKey(schema, rule.Scope, effect.Target))?.Writers.Add(write);
                if (effect.IsFlow) Use(FieldKey(schema, rule.Scope, effect.To))?.Writers.Add(write);
            }
            foreach (var key in Reads(rule).Distinct().Select(name => FieldKey(schema, rule.Scope, name)).Distinct())
                Use(key)?.Readers.Add((i, rule.Name, rule.Enabled));
        }
        foreach (var edge in RuleCausalMap.Build(schema, Array.Empty<WorldRule>()).Edges.Where(e => e.Native))
            Use(edge.To)?.Native.Add($"{(edge.Sign > 0 ? "Nő" : edge.Sign < 0 ? "Csökken" : "Változik")} {RuleSentence.Article(display(edge.From))} {display(edge.From)} hatására ({edge.Rule})");
        return uses.Values.Select(u => u.Freeze()).OrderByDescending(u => u.Shared).ThenBy(u => schema.Find(u.Entity)?.Name ?? u.Entity, StringComparer.CurrentCulture)
            .ThenBy(u => u.Field, StringComparer.Ordinal).ToList().AsReadOnly();
    }

}
