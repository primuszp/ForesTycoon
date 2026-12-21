using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
namespace ForesTycoon.Editor;

/// <summary>Kapcsolatok: the system map, the objects and the fields as three tabs over one usage query and one selection.</summary>
internal sealed partial class RuleEditorView
{
    internal void ShowRelations(RelationsTab tab) => ruleWorkspace.ShowRelations(tab);
    internal (int Drawn, int Listed) FieldRowsForTest => (ruleWorkspace.DrawnFieldRows, ruleWorkspace.VisibleFields.Count);

    private void RelationsPage(GameWorld world)
    {
        int tab = (int)ui.Relations.Tab;
        if (EditorStyle.Tabs("relations-tabs", new[] { "Térkép", "Objektumok", "Mezők" }, ref tab)) ui.Relations.Tab = (RelationsTab)tab;
        ImGui.Spacing();
        switch (ui.Relations.Tab) {
            case RelationsTab.Objects: ruleWorkspace.DrawObjects(world); break;
            case RelationsTab.Fields: ruleWorkspace.DrawFields(); break;
            default: SelectedFieldLine(); currentRules.Draw(world, ruleWorkspace.OpenHook, ruleWorkspace.OpenController); break;
        }
    }

    /// <summary>The field picked on the Mezők tab, with everything that writes and reads it; game rules open on this map.</summary>
    private void SelectedFieldLine()
    {
        string key = ui.Rules.SelectedField;
        var use = key == null ? null : Usage().Field(key);
        if (use == null) return;
        EditorStyle.Text(HudTheme.AmberAccent, "Kijelölt mező: " + ForesTycoon.Editor.Core.RuleFieldCatalog.KeyDisplay(key));
        ImGui.SameLine();
        if (ImGui.SmallButton("×##selected-field")) ui.Rules.SelectedField = null;
        foreach (var (title, users) in new[] { ("Írja", use.Writers), ("Olvassa", use.Readers) }) {
            if (users.Count == 0) continue;
            EditorStyle.Text(HudTheme.Muted, title + ":"); 
            foreach (var u in users) {
                ImGui.SameLine();
                if (ImGui.SmallButton(RuleCatalogPresentation.UserLabel(u) + "##field-user" + title + u.Key)) OpenUser(u.Key);
            }
        }
        ImGui.Separator();
    }
}
