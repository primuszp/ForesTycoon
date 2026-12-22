using System;
using System.Collections.Generic;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;
/// <summary>Composes catalog navigation, map, inspector, tuning and vehicle components.</summary>
internal sealed partial class CurrentRulesView : IDisposable
{
    private readonly EditorTuning tuning;
    private readonly bool ownsTuning;
    private readonly RuleCatalogSession session;
    private readonly RuleCatalogLayout layout = new();
    private readonly RuleCatalogNavigation navigation;
    private readonly RuleCatalogSidebarView sidebar;
    private readonly RuleCatalogMapView map;
    private readonly RuleCatalogInspectorView inspector;
    private readonly RuleTuningView tuningView;
    private readonly VehicleGeometryView vehicles;
    internal VehicleGeometryView Vehicles => vehicles;
    /// <summary>Records several edits as one undo step (the document's history); without it they apply one by one.</summary>
    internal Action<string, Action> Batch { get; set; }
    internal CurrentRulesView(EditorTuning tuning = null, Action<string, double> setValue = null, CurrentRulesUiState ui = null, VehicleGeometryUiState vehicleUi = null,
        Func<string, string> readNotes = null, Action<string, string> writeNotes = null)
    {
        ownsTuning = tuning == null; this.tuning = tuning ?? new();
        var set = setValue ?? this.tuning.Set;
        session = new(this.tuning, ownsTuning);
        navigation = new(session, layout, ui ?? new());
        sidebar = new(navigation); map = new(navigation);
        tuningView = new(navigation, set, EnsureCatalog, rule => RuleTarget?.Invoke(rule), () => Usage?.Invoke(), key => OpenUser?.Invoke(key));
        inspector = new(navigation, readNotes, writeNotes, rule => RuleTarget?.Invoke(rule), () => Usage?.Invoke(), key => OpenUser?.Invoke(key), name => OpenNumber?.Invoke(name));
        vehicles = new(new(this.tuning, vehicleUi ?? new(), () => Catalog, set, EnsureCatalog, DrawTuning,
            (summary, change) => { if (Batch != null) Batch(summary, change); else change(); }, () => Usage?.Invoke(), key => OpenUser?.Invoke(key), () => Draft?.Invoke(), () => Revision?.Invoke(), change => { EditPresentation?.Invoke(change); return EditPresentation != null; }));
    }
    internal GameRuleCatalog Catalog => session.Catalog;
    internal GameRuleIndex Index => session.Index;
    internal Func<GameRuleDefinition, Action> RuleTarget { get; set; }
    /// <summary>Who uses each field; the inspector lists every kind of user from it.</summary>
    internal Func<ForesTycoon.Editor.Core.RuleUsage> Usage { get; set; }
    internal Action<string> OpenUser { get; set; }
    /// <summary>The edited project and its revision: the motion trial runs under these rules before they are applied.</summary>
    internal Func<RuleProject> Draft { get; set; }
    internal Func<string> Revision { get; set; }
    internal Action<Action<PresentationBindings>> EditPresentation { get; set; }
    internal Action<string> OpenNumber { get; set; }
    internal void FocusTuning(string text) => tuningView.Focus(text);
    /// <summary>Selects a game rule; before the catalog loads, the selection waits for it.</summary>
    internal void SelectRule(string id) { if (session.Index != null) navigation.Navigate(id); else navigation.State.Selected = id; }
    internal void EnsureCatalog(GameWorld world) { if (Catalog == null) Load(world.DescribeCurrentRules()); }
    internal void Load(GameRuleCatalog loaded, string file = null, GameRuleCatalog current = null)
    {
        session.Load(loaded, file, current); layout.Load(Index); navigation.Reset(); inspector.Reset();
    }
    internal void SelectModule(string value) => navigation.SelectModule(value);
    internal void SetTuning(IReadOnlyDictionary<string, double> overrides) => tuning.Replace(overrides);
    internal Dictionary<string, double> TuningOverrides(GameWorld world)
    {
        if (Catalog == null && ownsTuning && world != null) EnsureCatalog(world);
        return session.CaptureTuning();
    }
    internal bool TuningField(string key, string id) => tuningView.Field(key, id);
    internal bool TuningChanged(string key) => tuningView.Changed(key);
    internal void ResetTuning(string key) => tuningView.Reset(key);
    internal void DrawTuning(GameWorld world, Func<string, bool> include = null) => tuningView.Draw(world, include);
    public void Dispose() { vehicles.Dispose(); session.Dispose(); }
    internal void Draw(GameWorld world, Action<BehaviorHook> editBehavior = null, Action<string> editController = null)
    {
        EnsureCatalog(world);
        float height = Math.Max(260, ImGui.GetContentRegionAvail().Y);
        ImGui.BeginChild("rules-sidebar", new Vec2(250, height), ImGuiChildFlags.Borders);
        sidebar.Draw();
        ImGui.EndChild(); ImGui.SameLine();
        float canvasWidth = Math.Max(200, ImGui.GetContentRegionAvail().X - 370);
        ImGui.BeginChild("rules-map", new Vec2(canvasWidth, height), ImGuiChildFlags.Borders, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (navigation.State.Module == "gaps") RuleCatalogGapsView.Draw(Catalog); else map.Draw();
        ImGui.EndChild(); ImGui.SameLine();
        ImGui.BeginChild("rules-inspector", new Vec2(0, height), ImGuiChildFlags.Borders);
        inspector.Draw(world, editBehavior, editController);
        ImGui.EndChild();
    }

}
