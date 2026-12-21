using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;

/// <summary>The one place where a rule's name, scope, schedule, group, own fields and condition are set: the card's "Beállítások…".</summary>
internal sealed partial class RuleBookView
{
    private const string SettingsTitle = "Szabály beállításai";
    private bool settingsRequested;
    private string settingsName = "", settingsGroup = "";

    private void OpenSettings(WorldRule rule) { settingsRequested = true; settingsName = rule.Name; settingsGroup = rule.Group ?? ""; }

    /// <summary>Renames a rule; a name without any text is refused and the rule keeps its name.</summary>
    private bool TryRename(WorldRule rule, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (rule.Name != name) ruleBook.Edit(rule, r => r.Name = name);
        return true;
    }

    private void RuleSettingsForm(GameWorld world, WorldRule rule, ref bool changed)
    {
        if (settingsRequested) { ImGui.OpenPopup(SettingsTitle); settingsRequested = false; }
        ImGui.SetNextWindowSize(new Vec2(620, 0), ImGuiCond.Appearing);
        bool open = true;
        if (!ImGui.BeginPopupModal(SettingsTitle, ref open)) return;
        ImGui.PushTextWrapPos(0);
        ImGui.PushItemWidth(-EditorStyle.LabelWidth());
        if (ImGui.InputText("Szabály neve", ref settingsName, 120)) TryRename(rule, settingsName);
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        if (string.IsNullOrWhiteSpace(settingsName)) EditorStyle.Text(HudTheme.Bad, "A név nem lehet üres.");
        if (ImGui.BeginCombo("Mely objektumokon fusson?", ObjectDisplay(rule.Scope, rule.Scope))) {
            foreach (var s in RuleEngine.Scopes.Where(s => s.Entity != null && (s.Fields.Any(f => f.Write != null) || s.Actions.Length > 0))) {
                // Existing effects stay: bindings the new scope lacks remain visible and need a deliberate replacement.
                if (ImGui.Selectable(ObjectDisplay(s.Id, s.Id) + "##" + s.Id, s.Id == rule.Scope) && s.Id != rule.Scope) {
                    SetRuleScope(rule, s.Id); state.ExpressionKey = null; changed = true;
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip((Objects.Find(s.Id)?.Help ?? "") + "\nKód: " + s.Id);
            }
            ImGui.EndCombo();
        }
        DrawSchedule(rule, ref changed);
        ImGui.InputTextWithHint("Csoport", "csoport nélkül", ref settingsGroup, 60);
        if (ImGui.IsItemDeactivatedAfterEdit()) MoveRuleToGroup(rule, settingsGroup.Trim());
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Saját csoport: a szabálylistában a téma alatt alcímként jelenik meg.");
        ImGui.PopItemWidth();
        DrawCustomFields(world, rule.Scope);
        EditorStyle.Section("Teljesülési feltétel");
        EditorStyle.Text(HudTheme.Muted, rule.ConditionGraph != null || rule.Condition.Length > 0
            ? "Ez a szabály csak akkor hat, ha a teljesülési feltétele igaz."
            : "Nincs feltétel: a szabály minden futáskor hat. A kapcsolatoknak saját feltételeik is lehetnek.");
        if (ImGui.Button("Feltétel és számítási csomópontok szerkesztése")) {
            state.EditRuleCalculation = true; state.SelectedCalculation = -1; state.ExpressionKey = null;
            state.RuleCardTab = (int)RuleCardTab.Graph; ImGui.CloseCurrentPopup();
        }
        if (rule.Template.Length > 0) EditorStyle.Text(HudTheme.Muted, "Mintából készült: " + rule.Template + ". A „…” menü „Visszaállítás a mintára” pontja a minta szerinti változatra állítja vissza.");
        ImGui.Spacing();
        if (ImGui.Button("Bezárás")) ImGui.CloseCurrentPopup();
        ImGui.PopTextWrapPos();
        ImGui.EndPopup();
    }
}
