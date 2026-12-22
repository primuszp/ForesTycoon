using System;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;
internal sealed partial class RuleBookView
{
    internal void ShowRuleCalculation(int index, int effect = -1) { ShowRuleBook(index); state.EditRuleCalculation = true; state.SelectedCalculation = effect; state.ExpressionKey = null; }
    private void DrawCustomFields(GameWorld world, string scope)
    {
        if (!ImGui.CollapsingHeader("Saját állapottulajdonságok")) return;
        var fields = RuleBookFields(world);
        foreach (var f in fields.Where(f => f.Scope == scope).ToArray()) {
            ImGui.TextUnformatted(f.Name); ImGui.SameLine();
            if (ImGui.SmallButton("Törlés##custom-" + f.Name)) { ruleBook.DeleteField(f); ApplyRuleBook(world, "Tulajdonság törölve."); }
        }
        string name = newField.Name; ImGui.InputText("Kódnév", ref name, 64); newField.Name = name;
        double initial = newField.Initial; ImGui.InputDouble("Kezdőérték", ref initial); newField.Initial = initial;
        string unit = newField.Unit; ImGui.InputText("Mértékegység", ref unit, 32); newField.Unit = unit;
        if (ImGui.Button("Tulajdonság felvétele")) {
            try {
                ruleBook.AddField(scope, newField.Name, newField.Initial, newField.Unit); ApplyRuleBook(world, "Tulajdonság felvéve.");
            } catch (Exception e) when (Expected(e)) { ruleBookError = e.Message; }
        }
    }

    private void DrawRuleCalculation(GameWorld world, WorldRule rule)
    {
        ImGui.BeginChild("rule-calculation", Vec2.Zero, ImGuiChildFlags.Borders);
        ImGui.PushItemWidth(-EditorStyle.LabelWidth());
        try { RuleCalculationBody(world, rule); } finally { ImGui.PopItemWidth(); }
        ImGui.EndChild();
    }

    private void RuleCalculationBody(GameWorld world, WorldRule rule)
    {
        bool changed = false;
        var scope = RuleEngine.Scope(rule.Scope);
        if (scope == null) { ImGui.TextWrapped("A szabály hatóköre nem érhető el: " + rule.Scope); return; }
        if (rule.Effects.All(e => e.Influence != null) && ImGui.Button("Hatáskapcsolatok gráfja")) state.EditRuleCalculation = false;
        state.SelectedCalculation = Math.Clamp(state.SelectedCalculation, -1, rule.Effects.Count - 1);
        if (ImGui.BeginCombo("Számítás kiválasztása", state.SelectedCalculation < 0 ? "A szabály teljesülési feltétele" : "Hatás: " + FieldDisplay(rule.Scope, rule.Effects[Math.Min(state.SelectedCalculation, rule.Effects.Count - 1)].Target))) {
            if (ImGui.Selectable("A szabály teljesülési feltétele")) { state.SelectedCalculation = -1; state.ExpressionKey = null; }
            for (int i = 0; i < rule.Effects.Count; i++)
                if (ImGui.Selectable($"{i + 1}. {FieldDisplay(rule.Scope, rule.Effects[i].Target)}")) { state.SelectedCalculation = i; state.ExpressionKey = null; }
            ImGui.EndCombo();
        }
        state.SelectedCalculation = Math.Clamp(state.SelectedCalculation, -1, rule.Effects.Count - 1);
        var effect = state.SelectedCalculation < 0 ? null : rule.Effects[state.SelectedCalculation];
        if (effect != null) {
            changed |= ObjectFieldPicker("Mit változtasson?", rule.Scope, effect.Target,
                effect.Mode == "action" ? scope.Actions.Select(a => a.Name).ToArray() : WritableFields(world, scope), v => ruleBook.EditEffect(rule, effect, value => value.Target = v));
            changed |= EffectModeField(rule, effect, true);
            if (effect.Mode == "approach") { double speed = effect.ApproachPerYear; if (CurveNumber("Közelítés / év", ref speed, 0, Math.Max(1, speed * 2), ref changed)) ruleBook.EditEffect(rule, effect, value => value.ApproachPerYear = speed); }
            if (effect.Mode == "flow") FlowSettings(world, rule, scope, effect, WritableFields(world, scope), ref changed);
        }
        if (ImGui.Button("Új hatás")) { ruleBook.AddCalculation(rule); state.SelectedCalculation = rule.Effects.Count - 1; state.ExpressionKey = null; changed = true; }
        if (effect != null) { ImGui.SameLine(); if (ImGui.Button("Hatás törlése")) { ruleBook.DeleteEffect(rule, effect); state.SelectedCalculation = -1; state.ExpressionKey = null; changed = true; } }
        if (state.SelectedCalculation < 0 && (rule.ConditionGraph != null || rule.Condition.Length > 0)) {
            ImGui.SameLine(); if (ImGui.Button("Feltétel törlése · mindig teljesüljön")) { ruleBook.ClearCondition(rule); state.ExpressionKey = null; changed = true; }
        }
        if (changed) ApplyRuleBook(world, "Szabály módosítva.");
        try {
            effect = state.SelectedCalculation < 0 ? null : rule.Effects[state.SelectedCalculation];
            string key = rule.Id + ":" + state.SelectedCalculation;
            var part = effect;
            string source = Revision("calc:" + key, () => part == null ? new { rule.Condition, rule.ConditionGraph } : part);
            var inputs = ruleBook.ExpressionNames(rule.Scope, context.StockIds());
            string[] fields = scope.Fields.Select(f => f.Name).Concat(RuleBookFields(world).Where(f => f.Scope == scope.Id).Select(f => f.Name)).ToArray();
            var hook = new BehaviorHook("rule.expression", rule.Name, "rule." + rule.Scope, "", -1e12, 1e12, "", "", "A kiválasztott hatás / feltétel", false, fields);
            if (state.ExpressionKey != key || state.ExpressionSource != source) {
                var existing = effect == null ? rule.ConditionGraph : effect.Computation;
                var graph = existing == null ? RuleFormula.Compile(effect == null ? (rule.Condition.Length == 0 ? "1" : rule.Condition) : effect.Executable().Formula.Length == 0 ? "1" : effect.Executable().Formula,
                    new BehaviorGraph { Id = "rule.expression", Hook = hook.Id, Kind = hook.Kind, Name = rule.Name }, inputs)
                    : new BehaviorModel { Graphs = { existing } }.Clone().Graphs[0];
                graph.Id = graph.Hook = hook.Id; graph.Kind = hook.Kind;
                expressionEditor.Configure(new[] { hook }, context.NamedValues(), name => context.ReadValue(world, name));
                expressionEditor.LoadDraft(new BehaviorModel { Graphs = { graph } }); storedExpression = ExpressionJson(); pendingExpressionChange = false; state.ExpressionKey = key; state.ExpressionSource = source;
            }
            expressionEditor.SourceDisplay = field => FieldTitle(rule.Scope, field);
            expressionEditor.PickField = (label, current, choices, set) => ObjectFieldPicker(label, rule.Scope, current, choices, set);
            long before = expressionEditor.Version;
            expressionEditor.DrawEquation(world);
            long after = expressionEditor.Version;
            InfluenceGraphAnchors["calculation"] = expressionEditor.OutputAnchor;
            // A drag is stored when it ends, so one taken back with Escape leaves the formula or the connections as they were.
            bool dragging = expressionEditor.DraggingBox;
            string edited = !dragging && (before != after || pendingExpressionChange) ? ExpressionJson() : storedExpression;
            if (edited == storedExpression) pendingExpressionChange = dragging || pendingExpressionChange && ImGui.IsAnyItemActive();
            else {
                storedExpression = edited;
                var graph = expressionEditor.Graphs.Single();
                ruleBook.SetCalculation(rule, effect, graph);
                state.ExpressionSource = effect == null ? JsonSerializer.Serialize(new { rule.Condition, rule.ConditionGraph }) : JsonSerializer.Serialize(effect);
                pendingExpressionChange = ImGui.IsAnyItemActive();
            }
        } catch (Exception e) when (Expected(e) || e is FormatException) { ImGui.TextWrapped(e.Message); }
        if (ruleBookError != null) ImGui.TextWrapped(ruleBookError);
    }
    private bool pendingExpressionChange;
    private string storedExpression;
    private string ExpressionJson() => JsonSerializer.Serialize(expressionEditor.Graphs.Single());
}
