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
    private (long Version, ForesTycoon.Editor.Core.RuleUsage Usage) usage = (-1, null);
    /// <summary>Who uses each field, rebuilt only when the document changed.</summary>
    private ForesTycoon.Editor.Core.RuleUsage Usage()
    {
        if (usage.Version != document.Version)
            usage = (document.Version, ForesTycoon.Editor.Core.RuleUsage.Build(document, RuleWorkshopModel.Catalog, RuleWorkshopModel.CatalogRules, RuleWorkshopModel.KindName));
        return usage.Usage;
    }
    /// <summary>Opens a field user: a game rule on the system map, anything else as its rule card.</summary>
    private void OpenUser(string key)
    {
        if (key.StartsWith("catalog:", StringComparison.Ordinal)) { ShowSystemMap(); currentRules.SelectRule(key[8..]); }
        else if (key.StartsWith("number:", StringComparison.Ordinal)) OpenNumber(key[7..]);
        else if (key.StartsWith("rule:", StringComparison.Ordinal)) {
            int at = document.Rules.FindIndex(r => "rule:" + r.Id == key);
            if (at >= 0) ShowRuleBook(at);
            else message = "Ez a szabály már nem létezik.";   // a link drawn before the rule was deleted
        }
        else ShowCommonRule(key);
    }
    /// <summary>A number opens where it is edited: a vehicle, machine or upkeep number on Járművek, any other on Játékszámok.</summary>
    private void OpenNumber(string id)
    {
        var spec = GameTuning.Spec(id);
        if (spec != null && NumberPlaces.Page(spec.Rule, spec.Id) == EditorPage.Vehicles) {
            ShowPage(EditorPage.Vehicles);
            ui.Vehicles.Kind = NumberPlaces.VehicleFor(spec.Rule, spec.Id, ui.Vehicles.Kind);
            bool shape = spec.Rule.Contains("geometry", StringComparison.Ordinal) || spec.Rule == "vehicle.modelBinding";
            ui.Vehicles.Tab = !shape ? VehicleGeometryView.GeometryOperatingTab
                : spec.Rule == "vehicle.modelBinding" ? VehicleGeometryView.GeometryBindingTab : VehicleGeometryView.GeometryLayoutTab;
        }
        else if (NumberPlaces.InRoadMatrix(id)) { ShowRoads(); return; }   // the matrix shows it; a search would only empty the list
        else ShowPage(EditorPage.Parameters);
        currentRules.FocusTuning(spec?.Name ?? id);
    }
    internal void ShowRoads(bool open = true) { ShowPage(EditorPage.Parameters); tuningEditor.ShowRoads(open); }
    internal void ShowVehicle(int kind, int tab) { ShowPage(EditorPage.Vehicles); ui.Vehicles.Kind = kind; ui.Vehicles.Tab = tab; }
    /// <summary>Where a missing model or sound is fixed.</summary>
    /// <returns>Why the file cannot be shown; null when it can.</returns>
    internal string ShowLibrary(ContentGroup group, string file = null) { ShowPage(EditorPage.Content); libraryEditor.Show(group, file); return libraryEditor.Error; }
    internal SoundBookView ShowSounds(string key) { ShowPage(EditorPage.Sounds); soundEditor.Show(key); return soundEditor; }
    private void ShowPresentationProblem() => ShowPage(EditorPage.Presentation);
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
