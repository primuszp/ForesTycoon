using System;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Editor.Core;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>One rule list and workspace for object effects, hook graphs, controllers, stocks and flows.</summary>
internal sealed partial class RuleWorkspaceView
{
    /// <summary>Opens an item of the Rules page from anywhere; a kind filter or search that would hide it is cleared.</summary>
    internal void ShowCommonRule(string key)
    {
        if (ui.Rules.CommonSelection != key) ui.Rules.ScrollRuleCard = true;
        ui.Rules.CommonSelection = key;
        RevealSelection();
        ShowPage(EditorPage.Rules);
    }
    private static string VariantLabel(ulong? bound) => bound.HasValue ? "Másolat másik objektumhoz…" : "Saját változat egy objektumhoz…";

    /// <summary>An object's own copy says so in its header, with the way back to the type rule.</summary>
    private void BoundLine(GameWorld world, string key, string kind, ulong? bound)
    {
        if (!bound.HasValue) return;
        ImGui.PushTextWrapPos(0);
        EditorStyle.Text(HudTheme.Info, $"Ehhez kötve: {RuleWorkshopModel.KindName(kind)} #{bound}. Csak erre az objektumra érvényes, a többi a típusszabályt követi.");
        ImGui.PopTextWrapPos();
        if (ImGui.SmallButton("Vissza a típusszabályra")) RestoreItem(world, key);
    }

    /// <summary>Copies the selected graph or work cycle for one object and opens the copy; the type rule stays untouched.</summary>
    private void CopyForObject(GameWorld world, string key, ulong objectId)
    {
        if (key.StartsWith("behavior:", StringComparison.Ordinal) && behaviors.Graphs.FirstOrDefault(g => "behavior:" + g.Id == key) is { } graph)
            behaviors.CopyForObject(graph, objectId);
        else if (key.StartsWith("controllerId:", StringComparison.Ordinal) && behaviors.Controllers.FirstOrDefault(c => "controllerId:" + c.Id == key) is { } controller)
            behaviors.CopyForObject(controller, objectId);
    }

    private void RevealSelection()
    {
        var item = Items.FirstOrDefault(i => i.Key == ui.Rules.CommonSelection);
        if (item != null && RuleIndex.Filter(new[] { item }, ui.Rules.KindFilter, ui.Rules.CommonFilter.Trim(), ui.Rules.ChangedOnly).Count > 0) return;
        ui.Rules.KindFilter = null; ui.Rules.CommonFilter = ""; ui.Rules.ChangedOnly = false;
    }
    internal void AddResponseCurve(string hook)
    {
        var graph = behaviors.Graphs.Single(g => g.Hook == hook);
        behaviors.SelectGraph(graph.Id); behaviors.AddOutputCurve();
        ShowCommonRule("behavior:" + graph.Id);
    }

    private static readonly (string, Action)[] NoMenu = Array.Empty<(string, Action)>();

    /// <summary>The card of a non-rule-book item: a graph, a work cycle, a stock or flow; the library is drawn as it is.</summary>
    private void DrawCommonSelection(GameWorld world)
    {
        EditorStyle.BeginPanel("common-rule-workspace", Vec2.Zero);
        string key = ui.Rules.CommonSelection;
        var card = cards.Card;
        if (key == "library") library.Draw();
        else if (key.StartsWith("controllerId:", StringComparison.Ordinal)) {
            if (ui.Rules.ActiveCommonKey != key) behaviors.SelectControllerById(key[13..]);
            var controller = behaviors.Controllers.FirstOrDefault(c => c.Id == key[13..]);
            if (controller != null) {
                card.Draw(() => { CardHeader(RuleIndex.BoundName(controller.Name, controller.ObjectId), "Géplépés", true); BoundLine(world, key, controller.Kind, controller.ObjectId); },
                    () => EditorStyle.Text(HudTheme.Parchment, $"{RuleWorkshopModel.KindName(controller.Kind)} munkaciklusa: {controller.States.Count} állapot. A Gráf fülön az állapotok és az átmenetek szerkeszthetők."),
                    () => behaviors.DrawEmbedded(world), null, new (string, Action)[] {
                        (VariantLabel(controller.ObjectId), behaviors.RequestObjectVariant),
                        ("Sablonként mentés", () => StoreTemplate(controller)) });
                behaviors.ObjectVariant(world, controller.Kind, id => CopyForObject(world, key, id));
            }
        } else if (key.StartsWith("behavior:", StringComparison.Ordinal)) {
            behaviors.Configure(WorldBehaviorPolicy.Hooks, dynamicsEditor.NamedValues(), key => dynamicsEditor.Read(world, key));
            if (ui.Rules.ActiveCommonKey != key) behaviors.SelectGraph(key[9..]);
            var selected = behaviors.Graphs.FirstOrDefault(g => g.Id == key[9..]);
            behaviors.SourceDisplay = field => FieldTitle(selected?.Kind ?? "world", field);
            behaviors.PickField = (label, current, choices, set) => ObjectFieldPicker(label, selected?.Kind ?? "world", current, choices, set);
            if (selected != null) {
                bool pure = EcologyResponseProgram.IsPureKind(selected.Kind);
                bool objects = WorldBehaviorPolicy.Hooks.Any(h => h.Id == selected.Hook && h.Kind == selected.Kind && h.SupportsObjects);
                var menu = new System.Collections.Generic.List<(string, Action)>();
                if (objects) menu.Add((VariantLabel(selected.ObjectId), behaviors.RequestObjectVariant));
                menu.Add(("Sablonként mentés", () => StoreTemplate(selected)));
                card.Draw(() => { if (pure) ResponseHeader(selected); else ProcessHeader(selected); BoundLine(world, key, selected.Kind, selected.ObjectId); },
                    () => {
                        var facts = pure ? ResponseFacts(selected) : ProcessFacts(selected);
                        OverviewColumns(facts.Reads, () => DrawNumbers(key, behaviors.CommitEdit), facts.Targets);
                        ImGui.Spacing();
                        if (ImGui.CollapsingHeader("Mikor fut, mire hat, ki használja?##rule-details")) FactsTable(facts);
                    },
                    () => behaviors.DrawEmbedded(world), null, menu);
                if (objects) behaviors.ObjectVariant(world, selected.Kind, id => CopyForObject(world, key, id));
            }
        } else if (key.StartsWith("controller:", StringComparison.Ordinal)) {
            string kind = key[11..];
            card.Draw(() => CardHeader(RuleWorkshopModel.KindName(kind) + " · beépített vezérlés", "Géplépés", true),
                () => EditorStyle.Text(HudTheme.Parchment, "A gép a beépített vezérléssel dolgozik."),
                () => behaviors.DrawControllerKind(kind), null, NoMenu);
        } else {
            dynamicsEditor.EquationEditor.SourceDisplay = field => FieldTitle("world", field);
            bool stock = key.StartsWith("stock", StringComparison.Ordinal);
            string name = stock ? dynamicsEditor.Stocks.FirstOrDefault(s => s.Id == key[6..])?.Name : dynamicsEditor.Flows.FirstOrDefault(f => f.Id == key[5..])?.Name;
            card.Draw(() => CardHeader(name ?? key, stock ? "Készlet" : "Áramlás", true),
                () => dynamicsEditor.DrawSelected(world, key, name => dynamicsEditor.Read(world, name), (label, current, choices, set) => ObjectFieldPicker(label, "world", current, choices, set)),
                null, null, NoMenu);
        }
        ui.Rules.ActiveCommonKey = key;
        ImGui.EndChild();
    }

}
