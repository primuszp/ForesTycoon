using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Editor.Core;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;
internal sealed partial class RuleWorkspaceView
{
    /// <summary>Opens the graph bound to a hook, creating the type-level graph when the project has none yet.</summary>
    internal void OpenHook(BehaviorHook hook)
    {
        var graph = behaviors.Graphs.FirstOrDefault(g => g.Hook == hook.Id && g.Kind == hook.Kind && g.ObjectId == null);
        if (graph == null) { behaviors.SelectHook(hook); graph = behaviors.Graphs.Last(g => g.Hook == hook.Id && g.Kind == hook.Kind && g.ObjectId == null); }
        ShowCommonRule("behavior:" + graph.Id);
    }

    internal void OpenController(string kind)
    {
        var controller = behaviors.Controllers.FirstOrDefault(c => c.Kind == kind && c.ObjectId == null);
        ShowCommonRule(controller != null ? "controllerId:" + controller.Id : "controller:" + kind);
    }

    internal static string ResponseFamily(string kind) => kind switch {
        "site" => "Termőhely és víz",
        "competition" or "competitionPair" or "resource" => "Verseny, fény és erőforrás",
        "regeneration" => "Felújulás",
        "initialTree" => "Kezdő állomány",
        "environment" => "Környezet és időjárás",
        "vehicleResponse" => "Járművek",
        "gameplay" => "Játékmenet és gazdaság",
        _ when LogisticsRules.IsKind(kind) => "Logisztika · " + RuleWorkshopModel.KindName(kind),
        _ => kind
    };

    // ── The Rules page: one list of every kind of rule, the selected one's card beside it ──
    internal IReadOnlyList<RuleItem> Items => context.RuleItems();

    private void RulesPage(GameWorld world)
    {
        var items = Items; string key = ui.Rules.CommonSelection;
        if (key != "library" && !items.Any(i => i.Key == key))
            ui.Rules.CommonSelection = RuleIndex.Filter(items, ui.Rules.KindFilter, ui.Rules.CommonFilter).FirstOrDefault()?.Key ?? items.FirstOrDefault()?.Key;
        EditorStyle.BeginPanel("rule-list", new Vec2(RuleListView.Width, 0));
        list.Draw(items, () => NewMenu(world), SelectItem, (item, enabled) => EnableItem(world, item, enabled), ItemGroup, ItemMenu);
        EditorStyle.EndPanel();
        ImGui.SameLine();
        key = ui.Rules.CommonSelection;
        if (key == null) {
            EditorStyle.BeginPanel("rule-card-empty", Vec2.Zero);
            EditorStyle.Text(HudTheme.Muted, "Még nincs szabály. Az „+ Új” gombbal kezdhetsz.");
            EditorStyle.EndPanel();
        } else if (key.StartsWith("rule:", StringComparison.Ordinal)) {
            int rule = RuleIndexOf(key);
            if (rule >= 0) book.DrawRuleDetail(world, rule);
        } else DrawCommonSelection(world);
    }

    private int RuleIndexOf(string key) => context.Book.Entries.ToList().FindIndex(r => "rule:" + r.Id == key);

    private void SelectItem(RuleItem item)
    {
        if (item.Kind == RuleKind.Change) ShowRuleBook(RuleIndexOf(item.Key)); else ShowCommonRule(item.Key);
    }

    private void EnableItem(GameWorld world, RuleItem item, bool enabled)
    {
        if (item.Kind == RuleKind.Change) book.SetEnabled(world, RuleIndexOf(item.Key), enabled);
        else if (behaviors.Graphs.FirstOrDefault(g => "behavior:" + g.Id == item.Key) is { } graph) RequestResponseAvailability(graph, enabled);
    }

    private string ItemGroup(RuleItem item)
    {
        if (item.Kind != RuleKind.Change) return "";
        int rule = RuleIndexOf(item.Key);
        return rule < 0 ? "" : context.Book.Entries[rule].Group?.Trim() ?? "";
    }

    private void ItemMenu(RuleItem item)
    {
        if (item.Kind == RuleKind.Change && RuleIndexOf(item.Key) is int rule and >= 0) book.RuleGroupMenu(context.Book.Entries[rule]);
    }

    // shortcut: the creations of the old pages side by side; Task 5 of stage 4a orders them into the final menu.
    private void NewMenu(GameWorld world)
    {
        if (ImGui.Selectable("Üres szabály")) book.CreateEmptyRule();
        if (ImGui.BeginMenu("Szabály mintából")) {
            foreach (var template in RuleEngine.StarterRules()) {
                if (ImGui.Selectable(template.Name + "##starter-" + template.Id)) book.AddStarterRule(world, template);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(template.Description);
            }
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Folyamatkapcsolat")) {
            foreach (var hook in WorldBehaviorPolicy.Hooks.Where(h => !h.Id.StartsWith("tuning.", StringComparison.Ordinal)))
                if (ImGui.Selectable(hook.Name + " · " + hook.Kind)) OpenHook(hook);
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Munkaciklus", RuleIndex.MissingMachines(behaviors.Controllers).Any())) {
            foreach (string kind in RuleIndex.MissingMachines(behaviors.Controllers))
                if (ImGui.Selectable(RuleWorkshopModel.KindName(kind))) ShowCommonRule("controller:" + kind);
            ImGui.EndMenu();
        }
        if (ImGui.Selectable("Készlet")) ShowCommonRule("stock:" + dynamicsEditor.CreateStock());
        if (ImGui.Selectable("Áramlás", false, dynamicsEditor.Stocks.Count == 0 ? ImGuiSelectableFlags.Disabled : 0)) ShowCommonRule("flow:" + dynamicsEditor.CreateFlow());
        ImGui.Separator();
        if (ImGui.Selectable("Sablontár")) ShowCommonRule("library");
    }
}
