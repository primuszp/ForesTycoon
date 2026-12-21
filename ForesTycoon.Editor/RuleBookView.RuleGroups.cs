using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;

namespace ForesTycoon.Editor;

/// <summary>
/// The author's own rule groups ("Útfenntartás", "Erdőfelújítás"): a subheading inside the rule's topic on the Rules page.
/// Groups only order the editor's list; the game runs the rules in the same order either way.
/// </summary>
internal sealed partial class RuleBookView
{
    private HashSet<string> emptyRuleGroups => state.EmptyGroups;

    private IEnumerable<string> CustomRuleGroups(IReadOnlyList<WorldRule> rules) =>
        rules.Select(r => r.Group?.Trim()).Where(g => !string.IsNullOrEmpty(g)).Concat(emptyRuleGroups).Distinct().OrderBy(g => g, StringComparer.CurrentCulture);

    private void MoveRuleToGroup(WorldRule rule, string group)
    {
        ruleBook.MoveToGroup(rule, group);
        message = group.Length == 0 ? $"{rule.Name}: csoport nélkül." : $"{rule.Name} → {group}";
    }

    /// <summary>Right-click on a rule: move it to one of the author's groups, a new one, or out of its group.</summary>
    internal void RuleGroupMenu(WorldRule rule)
    {
        if (!ImGui.BeginPopupContextItem("rule-group-" + rule.Id)) return;
        EditorStyle.Text(HudTheme.Muted, "Áthelyezés csoportba");
        foreach (string g in CustomRuleGroups(ruleBook.Entries))
            if (ImGui.Selectable(g + "##to-" + g, rule.Group == g)) MoveRuleToGroup(rule, g);
        if (!string.IsNullOrWhiteSpace(rule.Group) && ImGui.Selectable("Csoport nélkül")) MoveRuleToGroup(rule, "");
        ImGui.Separator();
        ImGui.SetNextItemWidth(220);
        if (ImGui.InputTextWithHint("##group-here", "Új csoport neve + Enter", ref state.NewRuleGroup, 60, ImGuiInputTextFlags.EnterReturnsTrue)
            && state.NewRuleGroup.Trim().Length > 0) { MoveRuleToGroup(rule, state.NewRuleGroup.Trim()); state.NewRuleGroup = ""; ImGui.CloseCurrentPopup(); }
        ImGui.EndPopup();
    }
}
