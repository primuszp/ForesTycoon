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
    /// <summary>Set by the page before each draw: the item differs from the shipped project, and how to put it back (null: no default).</summary>
    internal (bool Modified, Action Restore) Status;
    internal Dictionary<string, Vec2> Anchors;

    internal void Draw(Action header, Action overview, Action graph, Action trial, IReadOnlyList<(string Label, Action Run)> menu)
    {
        Header(header, menu, Status, Anchors);
        Status = default;
        var shown = new List<(RuleCardTab Tab, Action Body)> { (RuleCardTab.Overview, overview) };
        if (graph != null) shown.Add((RuleCardTab.Graph, graph));
        if (trial != null) shown.Add((RuleCardTab.Trial, trial));
        int selected = Math.Max(0, shown.FindIndex(s => (int)s.Tab == state.RuleCardTab));
        if (shown.Count > 1 && EditorStyle.Tabs("rule-card-tabs", shown.Select(s => Labels[(int)s.Tab]).ToArray(), ref selected))
            state.RuleCardTab = (int)shown[selected].Tab;
        ImGui.Spacing();
        shown[selected].Body();
    }

    private static void Header(Action header, IReadOnlyList<(string Label, Action Run)> menu, (bool Modified, Action Restore) status, Dictionary<string, Vec2> anchors)
    {
        float top = ImGui.GetCursorPosY(), left = ImGui.GetCursorPosX(), width = ImGui.GetContentRegionAvail().X;
        float pad = ImGui.GetStyle().FramePadding.X * 2;
        float button = menu.Count == 0 ? 0 : ImGui.CalcTextSize("…").X + pad;
        float alap = status.Restore == null ? 0 : ImGui.CalcTextSize("Alap").X + pad + 6;
        float chip = status.Modified ? ImGui.CalcTextSize("módosítva").X + pad + 18 : 0;
        float right = button + alap + chip;
        ImGui.PushTextWrapPos(left + Math.Max(200, width - right - 16));
        header();
        ImGui.PopTextWrapPos();
        float bottom = ImGui.GetCursorPosY();
        if (status.Modified) {
            ImGui.SetCursorPos(new Vec2(left + width - right, top));
            EditorStyle.Chip("módosítva", HudTheme.AmberAccent, "card-modified");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Eltér a szállított alapprojekttől.");
            if (status.Restore != null) {
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Alap##rule-card-default")) status.Restore();
                if (anchors != null) anchors["alap"] = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Visszaállítja a szállított változatra; egy lépésben visszavonható.");
            }
        }
        if (menu.Count == 0) { ImGui.SetCursorPos(new Vec2(left, Math.Max(bottom, ImGui.GetCursorPosY()))); return; }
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
