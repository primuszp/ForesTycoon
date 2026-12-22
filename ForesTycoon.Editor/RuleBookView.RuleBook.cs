using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>
/// The rule book: a rule reads as a sentence – WHEN · WHERE · IF · THEN – and is run by the game. Every rule is the
/// project's own: a starter rule only seeds a new project and can be edited, switched off, reset to its starter or deleted.
/// </summary>
internal sealed partial class RuleBookView
{
    private RuleBookEditor ruleBook => context.Book;
    private string ruleBookError;
    private RuleFieldDefinition newField => state.NewField;

    private void LoadRuleBook(RuleProject project)
    {
        state.SelectedBookRule = Math.Clamp(state.InitialBookSelection ?? 0, 0, Math.Max(0, project.Rules.Count - 1)); ruleBookError = null;
        // A rule opened before the project was there is selected once it is.
        if (state.InitialBookSelection != null && project.Rules.Count > 0) state.CommonSelection = "rule:" + project.Rules[state.SelectedBookRule].Id;
        state.InitialBookSelection = null;
    }
    private IReadOnlyList<WorldRule> RuleBookRules(GameWorld world) => ruleBook.Entries;
    private IReadOnlyList<RuleFieldDefinition> RuleBookFields(GameWorld world) => ruleBook.CustomFields;

    /// <summary>Deletes a rule. A starter it was made from is remembered, so loading the project does not add it back.</summary>
    private void DeleteRule(GameWorld world, WorldRule rule)
    {
        var rules = RuleBookRules(world);
        ruleBook.Delete(rule);
        state.SelectedBookRule = Math.Clamp(state.SelectedBookRule, 0, Math.Max(0, rules.Count - 1));
        ApplyRuleBook(world, rule.Name + ": törölve.");
    }

    /// <summary>Adds a starter rule as a new own rule, with a fresh id when the starter's is taken.</summary>
    internal void AddStarterRule(GameWorld world, WorldRule starter)
    {
        var rules = RuleBookRules(world);
        var added = ruleBook.AddStarter(starter);
        ShowRuleBook(ruleBook.IndexOf(added)); state.SelectedInfluence = state.SelectedTerm = 0;
        ApplyRuleBook(world, added.Name + ": hozzáadva a mintából.");
    }
    internal void ShowRuleBook(int index = 0)
    {
        state.ScrollRuleCard = true; ShowPage(EditorPage.Rules); state.RuleCardTab = (int)RuleCardTab.Graph; state.SelectedBookRule = index; state.EditRuleCalculation = false;
        if (!projectInitialized) state.InitialBookSelection = index;
        state.CommonSelection = index >= 0 && index < ruleBook.Entries.Count ? "rule:" + ruleBook.Entries[index].Id : null;
    }

    /// <summary>A restored rule starts clean: no influence or term picked, no trial of the old version.</summary>
    internal void Restored(GameWorld world)
    {
        state.SelectedInfluence = state.SelectedTerm = 0;
        stumpTrial = null; stumpTrialError = null;
        ApplyRuleBook(world, "Alapértelmezett szabály visszaállítva.");
    }

    /// <summary>Checks the whole book as the game will; on success the test world runs it at once.</summary>
    private void ApplyRuleBook(GameWorld world, string what)
    {
        try {
            ApplyProject(world, false);
            ruleBookError = null;
            message = what + " A tesztvilág alkalmazása naplózva.";
        } catch (Exception e) when (Expected(e)) { ruleBookError = message = e.Message; }
    }

    private const string ScheduleHelp = "Időszakos: 0,5 játékmásodpercenként. Havi: erdőhónap végén. Áthaladási: jármű belépésekor. "
        + "Állati: állati lépésenként. Állomány: élőhelyfelmérés után. Létrehozáskor: az új egyedeken. Azonos indításnál a szabálykönyv sorrendjében futnak.";

    internal void CreateEmptyRule()
    {
        var rule = ruleBook.CreateEmpty();
        ShowRuleBook(ruleBook.IndexOf(rule));
        message = "Új szabály: válaszd ki, hol fusson, és adj hozzá hatást.";
    }

    internal void SetEnabled(GameWorld world, int index, bool enabled)
    {
        var entry = ruleBook.Entries[index];
        ruleBook.Edit(entry, r => r.Enabled = enabled);
        ApplyRuleBook(world, entry.Name + (enabled ? ": bekapcsolva." : ": kikapcsolva."));
    }

}
