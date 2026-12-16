#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor.Core;

/// <summary>Rule authoring queries (fields, names, sentences) and the validated edit commands.</summary>
internal sealed class RuleBookSession
{
    private readonly RuleBookEditor editor;
    private readonly EditorDocument document;
    private long analyzedVersion = -1;
    private IReadOnlyList<RuleFieldUse>? fieldUses;
    internal IReadOnlyList<WorldRule> Entries => document.Rules;
    internal IReadOnlyList<RuleFieldDefinition> CustomFields => document.Fields;
    internal RuleInfluenceEditor Influences => editor.Influences;
    internal RuleBookSession(EditorDocument document)
    {
        this.document = document; editor = document.RuleBook;
    }
    internal IReadOnlyList<FormulaName> ExpressionNames(string scope, IEnumerable<string> stocks) => RuleEngine.Names(scope, editor.CustomFields, stocks);
    internal string[] ReadableFields(RuleScope scope, IEnumerable<string> stocks) => scope.Fields.Select(field => field.Name)
        .Concat(editor.CustomFields.Where(field => field.Scope == scope.Id).Select(field => field.Name))
        .Concat(scope.Id == "world" ? Array.Empty<string>() : SimulationWorld.RuleWorldFields)
        .Concat(stocks.Select(id => "stock." + id)).Concat(GameTuning.Specs.Select(spec => "tuning." + spec.Id)).Distinct().ToArray();
    internal string[] WritableFields(RuleScope scope) => scope.Fields.Where(field => field.Write != null).Select(field => field.Name)
        .Concat(editor.CustomFields.Where(field => field.Scope == scope.Id).Select(field => field.Name)).Distinct().ToArray();
    internal IReadOnlyList<RuleFieldUse> FieldUses()
    {
        if (fieldUses == null || analyzedVersion != document.Version)
        {
            fieldUses = RuleFieldAnalysis.Build(RuleFieldCatalog.Objects, editor.Entries, RuleFieldCatalog.KeyDisplay); analyzedVersion = document.Version;
        }
        return fieldUses;
    }
    // Text generation only reads owned models; formatting never needs a mutable transfer copy.
    internal IReadOnlyList<string> Describe(WorldRule rule, RuleSentence sentence) => Array.AsReadOnly(sentence.Rule(rule).ToArray());
    internal string DescribeTerm(RuleEffect effect, InfluenceTerm term, RuleSentence sentence) => sentence.Term(effect, term);
    internal string DescribeCondition(InfluenceCondition condition, RuleSentence sentence) => sentence.Condition(condition);
    internal string DescribeFactor(InfluenceFactor factor, RuleSentence sentence) => sentence.Factor(factor);
    internal int IndexOf(WorldRule value) => editor.IndexOf(value);
    internal void EditEffect(WorldRule rule, RuleEffect effect, Action<RuleEffect> change) => editor.EditEffect(rule, effect, change);
    internal WorldRule CreateEmpty() => editor.CreateEmpty();
    internal WorldRule CreateForTarget(string scope, string target, string mode, string name) => editor.CreateForTarget(scope, target, mode, name);
    internal WorldRule AddStarter(WorldRule starter) => editor.AddStarter(starter);
    internal WorldRule Copy(WorldRule rule) => editor.Copy(rule);
    internal void Delete(WorldRule rule) => editor.Delete(rule);
    internal bool RestoreVisualRule(WorldRule rule) => editor.RestoreVisualRule(rule);
    internal void Edit(WorldRule rule, Action<WorldRule> edit) => editor.Edit(rule, edit);
    internal void SetScope(WorldRule rule, string scope) => editor.SetScope(rule, scope);
    internal string[] SchedulesFor(WorldRule rule) => editor.SchedulesFor(rule);
    internal void SetSchedule(WorldRule rule, string schedule) => editor.SetSchedule(rule, schedule);
    internal void MoveToGroup(WorldRule rule, string group) => editor.MoveToGroup(rule, group);
    internal void ClearGroups(IEnumerable<WorldRule> rules) => editor.ClearGroups(rules);
    internal RuleFieldDefinition AddField(string scope, string name, double initial, string unit) => editor.AddField(scope, name, initial, unit);
    internal void DeleteField(RuleFieldDefinition field) => editor.DeleteField(field);
    internal RuleEffect AddCalculation(WorldRule rule) => editor.AddCalculation(rule);
    internal RuleEffect EnsureVisualTarget(WorldRule rule, string target) => editor.EnsureVisualTarget(rule, target);
    internal void DeleteEffect(WorldRule rule, RuleEffect effect) => editor.DeleteEffect(rule, effect);
    internal void ClearCondition(WorldRule rule) => editor.ClearCondition(rule);
    internal void SetCalculation(WorldRule rule, RuleEffect? effect, BehaviorGraph graph) => editor.SetCalculation(rule, effect, graph);

}
