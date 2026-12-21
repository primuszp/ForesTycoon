using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Editor.Core;
using ImGuiNET;
namespace ForesTycoon.Editor;

/// <summary>The one list of the Rules page: every kind of rule, by topic, with a kind filter and a search.</summary>
internal sealed class RuleListView(RuleWorkspaceUiState state, RuleCardWidgets cards)
{
    internal const float Width = 360;
    /// <summary>The "+ Új" menu: one item per kind of rule; ImGui marks the ones that open a submenu.</summary>
    internal static readonly string[] NewMenuItems = { "Üres szabály", "Szabály mintából", "Folyamatkapcsolat", "Munkaciklus", "Készlet", "Áramlás",
        "Sablontár és sablon importálása…" };
    private static readonly string[] KindTabs = new[] { "Mind" }.Concat(RuleIndex.KindLabels).ToArray();
    // shortcut: letter tags, the UI font has no glyphs for ↻ ƒ ⚙ ▤; switch when the font gains them.
    private static readonly string[] KindTags = { "V", "Sz", "G", "K" };

    internal void Draw(IReadOnlyList<RuleItem> items, Action newMenu, Action<RuleItem> select, Action<RuleItem, bool> enable,
        Func<RuleItem, string> group, Action<RuleItem> context)
    {
        if (EditorStyle.PrimaryButton("+ Új")) ImGui.OpenPopup("rule-new");
        cards.Anchors["new"] = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Új szabály, folyamatkapcsolat, munkaciklus, készlet vagy áramlás; sablon a sablontárból.");
        if (ImGui.BeginPopup("rule-new")) { newMenu(); ImGui.EndPopup(); }
        string query = EditorStyle.Search("##common-filter", "Keresés…", ref state.CommonFilter);
        ImGui.Checkbox("Csak módosított", ref state.ChangedOnly);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Csak a szállított alapprojekttől eltérő szabályok.");
        int tab = state.KindFilter is RuleKind kind ? (int)kind + 1 : 0;
        if (EditorStyle.Tabs("rule-kinds", KindTabs, ref tab)) state.KindFilter = tab == 0 ? null : (RuleKind)(tab - 1);
        var visible = RuleIndex.Filter(items, state.KindFilter, query, state.ChangedOnly);
        ImGui.BeginChild("rule-list-scroll");
        if (items.Count(i => !i.Key.StartsWith("controller:", StringComparison.Ordinal)) == 0 && query.Length == 0)
            EditorStyle.Text(HudTheme.Muted, "Még nincs szabály. Az „+ Új” gombbal kezdhetsz.");
        else if (visible.Count == 0) EditorStyle.Text(HudTheme.Muted, state.ChangedOnly && query.Length == 0 && state.KindFilter == null ? "Nincs módosított szabály." : "Nincs találat.");
        foreach (var topic in visible.GroupBy(i => i.Topic)) {
            string title = topic.Key < RuleWorkshopModel.Topics.Length ? RuleWorkshopModel.Topics[topic.Key].Name : "Egyéb";
            if (query.Length > 0 || topic.Any(i => i.Key == state.CommonSelection)) ImGui.SetNextItemOpen(true, query.Length > 0 ? ImGuiCond.Always : ImGuiCond.Once);
            if (!ImGui.CollapsingHeader($"{title}  ({topic.Count()})##topic-{topic.Key}", ImGuiTreeNodeFlags.DefaultOpen)) continue;
            string shownGroup = "";
            foreach (var item in topic.OrderBy(i => group(i), StringComparer.CurrentCulture)) {
                string g = group(item);
                if (g != shownGroup) { shownGroup = g; if (g.Length > 0) EditorStyle.Text(HudTheme.Muted, "  " + g); }
                Row(item, select, enable);
                context(item);
            }
        }
        ImGui.EndChild();
    }

    private void Row(RuleItem item, Action<RuleItem> select, Action<RuleItem, bool> enable)
    {
        bool selected = state.CommonSelection == item.Key;
        // The dot sits at the row's right end: the list's left edge is clipped.
        if (item.Modified) {
            var at = new System.Numerics.Vector2(ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - 6, ImGui.GetCursorScreenPos().Y + ImGui.GetFrameHeight() / 2);
            ImGui.GetWindowDrawList().AddCircleFilled(at, 3, EditorStyle.Selection);
            if (ImGui.IsMouseHoveringRect(at - new System.Numerics.Vector2(5, 5), at + new System.Numerics.Vector2(5, 5))) ImGui.SetTooltip("Módosítva: eltér a szállított alapprojekttől.");
        }
        string tag = KindTags[(int)item.Kind], label = item.Name + "##" + item.Key;
        if (item.Enabled is bool on) {
            cards.Entry(item.Key, tag + "  " + item.Name, "", selected, on, () => select(item), enabled => enable(item, enabled),
                on ? "Kikapcsolva nem fut; a már elért állapot megmarad." : "Kikapcsolva. Kattintás: visszakapcsolás.");
            return;
        }
        ImGui.Dummy(new System.Numerics.Vector2(ImGui.GetFrameHeight() * 1.6f, 0)); ImGui.SameLine(0, 8);
        if (ImGui.Selectable(tag + "  " + label, selected)) select(item);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(RuleIndex.KindLabels[(int)item.Kind]);
        if (selected && state.ScrollRuleCard) { ImGui.SetScrollHereY(.4f); state.ScrollRuleCard = false; }
    }
}
