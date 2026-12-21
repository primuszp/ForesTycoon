using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;
internal sealed partial class RuleBookView
{
    /// <summary>A state rule's card: header, the description and facts, its graph or calculation, and its trial.</summary>
    /// <param name="numbers">Draws the rule's numbers in the overview; the page owns them because they reach the document.</param>
    internal void DrawRuleDetail(GameWorld world, int index, Action<Action> numbers)
    {
        state.SelectedBookRule = index;
        var rule = RuleBookRules(world)[index];
        bool influences = rule.Effects.All(e => e.Influence != null) && !state.EditRuleCalculation, changed = false, delete = false;
        EditorStyle.BeginPanel("rule-card", Vec2.Zero);
        cards.Card.Draw(() => RuleHeader(world, rule), () => RuleOverview(world, rule, ref changed, numbers),
            influences ? () => InfluenceArea(world, rule) : () => DrawRuleCalculation(world, rule),
            influences ? () => { InfluencePreviewArea(world, rule, RuleEngine.Scope(rule.Scope)); StumpComparisonArea(world, rule); } : null,
            RuleMenu(world, rule, () => delete = true));
        RuleSettingsForm(world, rule, ref changed);
        EditorStyle.EndPanel();
        if (changed) ApplyRuleBook(world, "Szabály módosítva.");
        if (delete) DeleteRule(world, rule);
    }

    /// <summary>A state rule's header: its title and chips, why it is off, who else writes the same values, and its last error.</summary>
    private void RuleHeader(GameWorld world, WorldRule rule)
    {
        var facts = WorldRuleFacts(world, rule);
        CardHeader(rule.Name, "Állapotot változtat", rule.Enabled,
            (ScheduleChip(rule.Schedule), EditorStyle.OperationKind, facts.When),
            (ObjectDisplay(rule.Scope, rule.Scope), EditorStyle.InputKind, "Ezen az objektumon fut: " + (Objects.Find(rule.Scope)?.Help ?? rule.Scope)),
            (string.IsNullOrWhiteSpace(rule.Group) ? null : rule.Group, HudTheme.AmberAccent, "Saját csoport a szabálylistában."));
        if (!rule.Enabled) EditorStyle.Text(HudTheme.AmberAccent, facts.Off);
        OtherWriters(world, rule);
        if (ruleBookError != null) EditorStyle.Text(HudTheme.Bad, ruleBookError);
        if (world.RuleBook.LastError != null) EditorStyle.Text(HudTheme.Bad, world.RuleBook.LastError);
    }

    /// <summary>The Áttekintés tab: what the rule does in words and facts.</summary>
    private void RuleOverview(GameWorld world, WorldRule rule, ref bool changed, Action<Action> numbers)
    {
        var facts = WorldRuleFacts(world, rule);
        bool edited = false;
        OverviewColumns(facts.Reads, () => numbers(() => edited = true), facts.Targets);
        changed |= edited;
        ImGui.Spacing();
        ImGui.PushTextWrapPos(0);
        EditorStyle.Section("A szabály szövegesen");
        foreach (string line in Sentences(world, rule.Scope).Rule(rule)) EditorStyle.Text(HudTheme.Parchment, "• " + line);
        if (!string.IsNullOrWhiteSpace(rule.Description)) EditorStyle.Text(HudTheme.Muted, rule.Description);
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Mikor fut, mire hat, ki használja?##rule-details")) FactsTable(facts);
        if (ImGui.Button("Beállítások…")) OpenSettings(rule);
        ImGui.PopTextWrapPos();
    }

    /// <summary>The card's "…" menu for a state rule.</summary>
    private List<(string, Action)> RuleMenu(GameWorld world, WorldRule rule, Action delete)
    {
        var menu = new List<(string, Action)> {
            ("Beállítások…", () => OpenSettings(rule)),
            ("Másolat", () => { ShowRuleBook(ruleBook.IndexOf(ruleBook.Copy(rule))); ApplyRuleBook(world, rule.Name + ": kikapcsolt másolat a lista végén."); })
        };
        menu.Add(("Törlés", delete));
        return menu;
    }

    private CardFacts WorldRuleFacts(GameWorld world, WorldRule rule)
    {
        var all = RuleBookRules(world); int self = ruleBook.IndexOf(rule);
        var uses = FieldUses(all);
        // Include directly authored sources too, including custom fields absent from the built-in object schema.
        var authored = rule.Effects.Where(e => e.Influence != null).SelectMany(e => e.Influence.Terms
            .SelectMany(t => GraphInputs(rule.Scope, e, t).Select(input => input.Source).Append(t.AmountField)))
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => FieldTitle(rule.Scope, f));
        var condition = rule.ConditionGraph;
        var equations = rule.Effects.Select(effect => effect.Computation).Where(graph => graph != null)
            .Concat(condition == null ? Array.Empty<BehaviorGraph>() : new[] { condition });
        var equationReads = equations.SelectMany(ResponseRuleDescription.ConnectedNodes)
            .Where(n => n.Operation is BehaviorOperation.Input or BehaviorOperation.NamedValue).Select(n => FieldTitle(rule.Scope, n.Key));
        var reads = authored.Concat(equationReads).Concat(uses.Where(u => u.Readers.Any(r => r.Rule == self)).Select(u => KeyDisplay(u.Key))).Distinct().ToArray();
        var targets = rule.Effects.SelectMany(e => e.Mode == "flow" ? new[] { e.Target, e.To } : new[] { e.Target }).Where(f => f.Length > 0).Select(f => FieldTitle(rule.Scope, f)).Distinct();
        var consumers = uses.Where(u => u.Writers.Any(w => w.Rule == self)).SelectMany(u => u.Readers.Where(r => r.Rule != self && r.Enabled).Select(r => r.Name)).Distinct().ToArray();
        string when = rule.Schedule switch { "passage" => "Jármű áthaladásakor", "month" => "Minden erdőhónap végén", "growth" => "A fa növekedési rátájának frissítésekor", "wildlife" => "Minden állati lépésben; a lépés időegysége másodperc", "population" => "Állománykezeléskor, élőhelyfelmérés után; másodpercben", "birth" => "Létrehozáskor, csak az új egyedeken; egyszeri kezdőállapot", _ => "0,5 játékmásodpercenként, szeletelt feldolgozással" };
        return new("Állapotot változtat", when, reads, string.Join("; ", targets),
            consumers.Length > 0 ? string.Join("; ", consumers) : "Az érintett objektum állapotát használó folyamatok, a megjelenítés és a mentés.", rule.Enabled,
            "Kikapcsolva nem hajtja végre a hatásait. A korábbi változtatásokat nem vonja vissza; más szabályok tovább hathatnak az objektumra.");
    }
}
