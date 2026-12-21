using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;

internal enum RuleCardTab { Overview, Graph, Trial }

/// <summary>The one card of every rule kind: its header with a "…" menu, then the Áttekintés · Gráf · Próba tabs.</summary>
internal sealed class RuleCardView(RuleWorkspaceUiState state)
{
    private static readonly string[] Labels = { "Áttekintés", "Gráf", "Próba" };

    internal void Draw(Action header, Action overview, Action graph, Action trial, IReadOnlyList<(string Label, Action Run)> menu)
    {
        Header(header, menu);
        var shown = new List<(RuleCardTab Tab, Action Body)> { (RuleCardTab.Overview, overview) };
        if (graph != null) shown.Add((RuleCardTab.Graph, graph));
        if (trial != null) shown.Add((RuleCardTab.Trial, trial));
        int selected = Math.Max(0, shown.FindIndex(s => (int)s.Tab == state.RuleCardTab));
        if (shown.Count > 1 && EditorStyle.Tabs("rule-card-tabs", shown.Select(s => Labels[(int)s.Tab]).ToArray(), ref selected))
            state.RuleCardTab = (int)shown[selected].Tab;
        ImGui.Spacing();
        shown[selected].Body();
    }

    private static void Header(Action header, IReadOnlyList<(string Label, Action Run)> menu)
    {
        float top = ImGui.GetCursorPosY(), left = ImGui.GetCursorPosX(), width = ImGui.GetContentRegionAvail().X;
        float button = menu.Count == 0 ? 0 : ImGui.CalcTextSize("…").X + ImGui.GetStyle().FramePadding.X * 2;
        ImGui.PushTextWrapPos(left + Math.Max(200, width - button - 16));
        header();
        ImGui.PopTextWrapPos();
        if (menu.Count == 0) return;
        float bottom = ImGui.GetCursorPosY();
        ImGui.SetCursorPos(new Vec2(left + width - button, top));
        if (ImGui.Button("…##rule-card-menu")) ImGui.OpenPopup("rule-card-menu");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("További műveletek");
        if (ImGui.BeginPopup("rule-card-menu")) {
            foreach (var (label, run) in menu) if (ImGui.Selectable(label)) run();
            ImGui.EndPopup();
        }
        ImGui.SetCursorPos(new Vec2(left, Math.Max(bottom, ImGui.GetCursorPosY())));
    }
}
