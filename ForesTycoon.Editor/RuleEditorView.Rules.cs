using System.Collections.Generic;
using System;
using System.Linq;
using ForesTycoon.Rules;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;
internal sealed partial class RuleEditorView
{
    private readonly RuleWorkspaceView ruleWorkspace;
    private (long Version, bool Editing, IReadOnlyList<ForesTycoon.Editor.Core.RuleItem> Items) ruleIndex = (-1, false, System.Array.Empty<ForesTycoon.Editor.Core.RuleItem>());
    /// <summary>Every rule of the document for the Rules page, rebuilt only when the document changed; the modified marks wait for the gesture's end.</summary>
    private IReadOnlyList<ForesTycoon.Editor.Core.RuleItem> RuleItems()
    {
        bool editing = document.History.IsEditing;
        if (ruleIndex.Version != document.Version || ruleIndex.Editing != editing)
            ruleIndex = (document.Version, editing, ForesTycoon.Editor.Core.RuleIndex.Build(document, RuleWorkshopModel.GraphTopic, RuleWorkshopModel.KindName,
                key => ForesTycoon.Editor.Core.RuleNumbers.TuningChanged(document, CatalogRules(key)), editing && ruleIndex.Version >= 0 ? ruleIndex.Items : null));
        return ruleIndex.Items;
    }
    internal void ShowRuleBook(int index = 0) => ruleWorkspace.ShowRuleBook(index);
    internal void ShowRuleCardTabForTest(RuleCardTab tab) => ui.Rules.RuleCardTab = (int)tab;
    private string[] CatalogRules(string key) =>
        key.StartsWith("rule:", StringComparison.Ordinal) && document.Rules.FirstOrDefault(r => "rule:" + r.Id == key) is { } rule ? RuleWorkshopModel.CatalogRules(rule)
        : key.StartsWith("behavior:", StringComparison.Ordinal) && document.Behaviors.Draft.Graphs.FirstOrDefault(g => "behavior:" + g.Id == key) is { } graph ? RuleWorkshopModel.CatalogRules(graph)
        : Array.Empty<string>();
    private IReadOnlyList<ForesTycoon.Editor.Core.RuleNumber> Numbers(string key) => ForesTycoon.Editor.Core.RuleNumbers.For(document, key, CatalogRules(key));
    internal void ShowRuleCalculation(int index, int effect = -1) => ruleWorkspace.ShowRuleCalculation(index, effect);
    internal void ShowCommonRule(string key) => ruleWorkspace.ShowCommonRule(key);
    internal void AddResponseCurve(string hook) => ruleWorkspace.AddResponseCurve(hook);
    internal void ShowRuleLibrary() => ruleWorkspace.ShowRuleLibrary();
    internal void ShowThematicStock(string id, int topic) => ruleWorkspace.ShowThematicStock(id, topic);
    internal void ShowObject(string id) => ruleWorkspace.ShowObject(id);
    internal void ShowRuleOverview() => ruleWorkspace.ShowRuleOverview();
    internal void ResetVisualRule(GameWorld world, string ruleId) => ruleWorkspace.ResetVisualRule(world, ruleId);
    internal void RunStumpComparison(GameWorld world, WorldRule rule) => ruleWorkspace.RunStumpComparison(world, rule);
    internal Dictionary<string, Vec2> InfluenceGraphAnchors => ruleWorkspace.InfluenceGraphAnchors;
    internal Dictionary<string, string> InfluenceGraphSourceLabels => ruleWorkspace.InfluenceGraphSourceLabels;
    internal IReadOnlyList<string> InfluenceSentences => ruleWorkspace.InfluenceSentences;
    internal Dictionary<string, Vec2> RuleCardAnchors => ruleWorkspace.RuleCardAnchors;
    internal static string ResponseFamily(string kind) => RuleWorkspaceView.ResponseFamily(kind);
    internal static string ScheduleChip(string schedule) => RuleFieldCatalog.ScheduleChip(schedule);
    internal static readonly string[] EditableModes = RuleWorkspaceView.EditableModes;
    internal static IReadOnlyList<RuleFieldUse> FieldUses(IReadOnlyList<WorldRule> rules) => RuleWorkspaceView.FieldUses(rules);
}
