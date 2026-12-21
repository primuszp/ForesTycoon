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
    private void RevealSelection()
    {
        var item = Items.FirstOrDefault(i => i.Key == ui.Rules.CommonSelection);
        if (item != null && RuleIndex.Filter(new[] { item }, ui.Rules.KindFilter, ui.Rules.CommonFilter.Trim()).Count > 0) return;
        ui.Rules.KindFilter = null; ui.Rules.CommonFilter = "";
    }
    internal void AddResponseCurve(string hook)
    {
        var graph = behaviors.Graphs.Single(g => g.Hook == hook);
        behaviors.SelectGraph(graph.Id); behaviors.AddOutputCurve();
        ShowCommonRule("behavior:" + graph.Id);
    }

    private void DrawCommonSelection(GameWorld world)
    {
        EditorStyle.BeginPanel("common-rule-workspace", Vec2.Zero);
        string key = ui.Rules.CommonSelection;
        if (key == "library") library.Draw();
        else if (key.StartsWith("controllerId:", StringComparison.Ordinal)) {
            if (ui.Rules.ActiveCommonKey != key) behaviors.SelectControllerById(key[13..]); behaviors.DrawEmbedded(world);
        } else if (key.StartsWith("behavior:", StringComparison.Ordinal)) {
            behaviors.Configure(WorldBehaviorPolicy.Hooks, dynamicsEditor.NamedValues(), key => dynamicsEditor.Read(world, key));
            if (ui.Rules.ActiveCommonKey != key) behaviors.SelectGraph(key[9..]);
            var selected = behaviors.Graphs.FirstOrDefault(g => g.Id == key[9..]);
            behaviors.SourceDisplay = field => FieldTitle(selected?.Kind ?? "world", field);
            behaviors.PickField = (label, current, choices, set) => ObjectFieldPicker(label, selected?.Kind ?? "world", current, choices, set);
            if (selected != null) {
                if (EcologyResponseProgram.IsPureKind(selected.Kind)) ResponseRuleCard(selected);
                else ProcessRuleCard(selected);
            }
            behaviors.DrawEmbedded(world);
        } else if (key.StartsWith("controller:", StringComparison.Ordinal)) {
            behaviors.DrawControllerKind(key[11..]);
        } else {
            dynamicsEditor.EquationEditor.SourceDisplay = field => FieldTitle("world", field);
            dynamicsEditor.DrawSelected(world, key, name => dynamicsEditor.Read(world, name), (label, current, choices, set) => ObjectFieldPicker(label, "world", current, choices, set));
        }
        ui.Rules.ActiveCommonKey = key;
        ImGui.EndChild();
    }

}
