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

    /// <summary>A hook named by id, from a page that has no hook catalogue: the Rules page when the id is unknown.</summary>
    internal void OpenHook(string id)
    {
        if (WorldBehaviorPolicy.Hooks.FirstOrDefault(h => h.Id == id) is { } hook) OpenHook(hook);
        else ShowPage(EditorPage.Rules);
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
        // A graph the list leaves out (an untouched native tuning hook) still opens from the library; only a vanished item falls back.
        if (key != "library" && !items.Any(i => i.Key == key) && !behaviors.Graphs.Any(g => "behavior:" + g.Id == key))
            ui.Rules.CommonSelection = RuleIndex.Fallback(items, ui.Rules.KindFilter, ui.Rules.CommonFilter, ui.Rules.ChangedOnly);
        EditorStyle.BeginPanel("rule-list", new Vec2(RuleListView.Width, 0));
        list.Draw(items, () => NewMenu(world), SelectItem, (item, enabled) => EnableItem(world, item, enabled), ItemGroup, ItemMenu);
        EditorStyle.EndPanel();
        ImGui.SameLine();
        key = ui.Rules.CommonSelection;
        cards.Card.Anchors = cards.Anchors;
        if (key != null && items.FirstOrDefault(i => i.Key == key) is { Modified: true }) {
            string restoring = key;
            cards.Card.Status = (true, context.CanRestore(key) ? () => RestoreItem(world, restoring) : null);
        }
        if (key == null) {
            EditorStyle.BeginPanel("rule-card-empty", Vec2.Zero);
            EditorStyle.Text(HudTheme.Muted, "Még nincs szabály. Az „+ Új” gombbal kezdhetsz.");
            EditorStyle.EndPanel();
        } else if (key.StartsWith("rule:", StringComparison.Ordinal)) {
            int rule = RuleIndexOf(key);
            if (rule >= 0) book.DrawRuleDetail(world, rule, finished => DrawNumbers(key, finished));
        } else DrawCommonSelection(world);
    }

    /// <summary>The selected item's numbers; <paramref name="finished"/> runs when an edit is complete, so the caller applies it.</summary>
    private void DrawNumbers(string key, Action finished) =>
        NumbersTable(context.Numbers(key), (id, value) => context.SetNumber(key, id, value), finished, cards.Anchors);

    private void RestoreItem(GameWorld world, string key)
    {
        // An object's own copy or work cycle disappears; its card then shows the type rule it falls back to.
        var graph = behaviors.Graphs.FirstOrDefault(g => "behavior:" + g.Id == key);
        var controller = behaviors.Controllers.FirstOrDefault(c => "controllerId:" + c.Id == key);
        context.Restore(key);
        if (key.StartsWith("rule:", StringComparison.Ordinal)) book.Restored(world);
        else if (graph?.ObjectId != null && behaviors.Graphs.FirstOrDefault(g => g.Hook == graph.Hook && g.Kind == graph.Kind && g.ObjectId == null) is { } type)
            ShowCommonRule("behavior:" + type.Id);
        else if (controller != null)
            ShowCommonRule(controller.ObjectId != null && behaviors.Controllers.FirstOrDefault(c => c.Kind == controller.Kind && c.ObjectId == null) is { } typeCycle
                ? "controllerId:" + typeCycle.Id : "controller:" + controller.Kind);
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

    /// <summary>Every kind is created from here, one click each; the new item is selected.</summary>
    private void NewMenu(GameWorld world)
    {
        var items = RuleListView.NewMenuItems;
        if (ImGui.Selectable(items[0])) book.CreateEmptyRule();
        if (ImGui.BeginMenu(items[1])) {
            foreach (var template in RuleEngine.StarterRules()) {
                if (ImGui.Selectable(template.Name + "##starter-" + template.Id)) book.AddStarterRule(world, template);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(template.Description);
            }
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu(items[2])) {
            foreach (var hook in WorldBehaviorPolicy.Hooks.Where(h => !h.Id.StartsWith("tuning.", StringComparison.Ordinal)))
                if (ImGui.Selectable(hook.Name + " · " + hook.Kind)) OpenHook(hook);
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu(items[3], RuleIndex.MissingMachines(behaviors.Controllers).Any())) {
            foreach (string kind in RuleIndex.MissingMachines(behaviors.Controllers))
                if (ImGui.Selectable(RuleWorkshopModel.KindName(kind))) ShowCommonRule("controller:" + kind);
            ImGui.EndMenu();
        }
        if (ImGui.Selectable(items[4])) ShowCommonRule("stock:" + dynamicsEditor.CreateStock());
        if (ImGui.Selectable(items[5], false, dynamicsEditor.Stocks.Count == 0 ? ImGuiSelectableFlags.Disabled : 0)) ShowCommonRule("flow:" + dynamicsEditor.CreateFlow());
        if (dynamicsEditor.Stocks.Count == 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Áramlás két készlet között; előbb készlet kell.");
        ImGui.Separator();
        if (ImGui.Selectable(items[6])) ShowCommonRule("library");
    }
}
