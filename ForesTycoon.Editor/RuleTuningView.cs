using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;

internal sealed class RuleTuningView(RuleCatalogNavigation navigation,
    Action<string, double> setTuningValue, Action<GameWorld> ensureCatalog, Func<GameRuleDefinition, Action> ruleTarget,
    Func<ForesTycoon.Editor.Core.RuleUsage> usage, Action<string> openUser)
{
    private string tuningSearch = "";
    private bool changedOnly;
    private Func<GameRuleDefinition, Action> RuleTarget => ruleTarget;
    private GameRuleCatalog catalog => navigation.Session.Catalog;
    private GameRuleIndex index => navigation.Session.Index;
    private List<(RuleCatalogLayout.Domain Domain, string[] Modules)> groups => navigation.Layout.Groups;
    internal bool Field(string key, string id)
    {
        if (catalog == null) return false;
        foreach (var rule in catalog.Rules)
            for (int i = 0; i < rule.Parameters.Count; i++)
            {
                var p = rule.Parameters[i];
                if (p.Key != key) continue;
                if (p.Changed) {
                    Vec2 at = ImGui.GetCursorScreenPos();
                    ImGui.GetWindowDrawList().AddCircleFilled(at + new Vec2(-5, ImGui.GetFrameHeight() / 2), 2.5f, EditorStyle.Selection);
                }
                ImGui.SetNextItemWidth(-1);
                bool finished = Input(rule, i, "##" + id);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{p.Name}\nAlapérték: {p.Default:G6} {p.Unit}\n{InputHelp(p)}");
                return finished;
            }
        ImGui.TextDisabled("—");
        return false;
    }

    private (GameRuleCatalog Of, Dictionary<string, (GameRuleDefinition Rule, int At)> Places) places;

    /// <summary>A number's place in the catalog; the road matrix asks for every cell every frame, so the places are kept
    /// until the catalog is replaced. The value itself is always read fresh.</summary>
    private RuleParameter Find(string key, out GameRuleDefinition owner, out int at)
    {
        owner = null; at = -1;
        if (catalog == null || key == null) return null;   // a matrix cell with no number
        if (!ReferenceEquals(places.Of, catalog)) {
            var found = new Dictionary<string, (GameRuleDefinition, int)>(StringComparer.Ordinal);
            foreach (var rule in catalog.Rules)
                for (int i = 0; i < rule.Parameters.Count; i++) { if (rule.Parameters[i].Key is { } k) found.TryAdd(k, (rule, i)); }   // a fixed number has no key
            places = (catalog, found);
        }
        if (!places.Places.TryGetValue(key, out var place)) return null;
        owner = place.Rule; at = place.At;
        return owner.Parameters[at];
    }
    internal bool Changed(string key) => Find(key, out _, out _)?.Changed == true;
    internal void Reset(string key) { if (Find(key, out var rule, out int i) is { Changed: true } p) SetParameter(rule, i, p.Default); }

    /// <summary>The one field of a game number; returns true when an edit is complete.</summary>
    private bool Input(GameRuleDefinition rule, int index, string id)
    {
        var p = rule.Parameters[index];
        return EditorFields.Number(id, p.Value, TuningInput.Spec(p), value => SetParameter(rule, index, value));
    }
    private static string InputHelp(RuleParameter p) => TuningInput.Kind(p) is TuningInputKind.Count or TuningInputKind.Number
        ? "Húzás: hangolás · Ctrl+kattintás: beírás" : "Kattints a módosításhoz.";

    private void SetParameter(GameRuleDefinition rule, int index, double value) => setTuningValue(rule.Parameters[index].Key, value);


    private static bool BeginParameterTable(string id, bool withDefault)
    {
        if (!ImGui.BeginTable(id, withDefault ? 6 : 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX)) return false;
        ImGui.TableSetupColumn("Paraméter", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn("Érték", ImGuiTableColumnFlags.WidthStretch, 1.0f);
        if (withDefault) ImGui.TableSetupColumn("Alap", ImGuiTableColumnFlags.WidthStretch, 0.55f);
        ImGui.TableSetupColumn("Egység", ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 44);
        ImGui.TableSetupColumn("Használja", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        if (withDefault) ImGui.TableHeadersRow();
        return true;
    }

    /// <summary>One parameter: a drag field when tunable (Ctrl+click to type), its unit and a reset to the default.</summary>
    private void ParameterRow(GameRuleDefinition rule, int index, bool withDefault)
    {
        var p = rule.Parameters[index];
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        if (p.Changed)
        {
            Vec2 at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddCircleFilled(at + new Vec2(-6, ImGui.GetTextLineHeight() / 2 + 3), 3, EditorStyle.Selection);
        }
        ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(); EditorStyle.Text(p.Tunable ? HudTheme.Parchment : HudTheme.Muted, p.Name); ImGui.PopTextWrapPos();
        if (ImGui.IsItemHovered() && p.Tunable)
            ImGui.SetTooltip($"{p.Name}\nKulcs: {p.Key}\nAlapérték: {p.Default:G6} {p.Unit}\nTartomány: {p.Min:G6} – {p.Max:G6}\n{InputHelp(p)}");
        ImGui.TableNextColumn();
        if (p.Tunable)
        {
            ImGui.SetNextItemWidth(-1);
            Input(rule, index, "##" + rule.Id + p.Key);
        }
        else { ImGui.AlignTextToFramePadding(); EditorStyle.Text(EditorStyle.Fade(HudTheme.Muted, 0.85f), p.Value.ToString("G6")); }
        if (withDefault)
        {
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
            EditorStyle.Text(HudTheme.Muted, p.Tunable ? p.Default.ToString("G6") : "");
        }
        ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(); EditorStyle.Text(HudTheme.Muted, p.Unit); ImGui.PopTextWrapPos();
        ImGui.TableNextColumn();
        if (p.Changed)
        {
            if (EditorStyle.QuietButton("alap##" + rule.Id + p.Key, $"Vissza az alapértékre: {p.Default:G6}")) SetParameter(rule, index, p.Default);
        }
        ImGui.TableNextColumn();
        Users(p.Key);
    }

    /// <summary>The graph that computes the number instead, then whatever reads this very number; each opens where it is
    /// edited, one per line. Users of the whole rule stand once beside the rule's name.</summary>
    private void Users(string key)
    {
        if (usage?.Invoke() is not { } uses) return;
        if (uses.NumberOverride(key) is { } over) {
            ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.AmberAccent);
            if (ImGui.SmallButton("felülírja: " + RuleCatalogPresentation.UserLabel(over) + " ›##ov" + key)) openUser?.Invoke(over.Key);
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ezt a számot egy számítás adja; az itt beállított érték csak akkor hat, ha a számítást kikapcsolod.");
        }
        foreach (var user in uses.NumberReaders(key))
            if (ImGui.SmallButton(RuleCatalogPresentation.UserLabel(user) + "##" + key + user.Key)) openUser?.Invoke(user.Key);
    }

    /// <summary>The rule's other users (the graphs standing in for it) after its name, once per rule.</summary>
    private void RuleUsers(GameRuleDefinition rule)
    {
        if (usage?.Invoke() is not { } uses || rule.Parameters.FirstOrDefault(p => p.Tunable) is not { } any) return;
        foreach (var user in uses.NumberUsers(any.Key).Where(u => u.Key != "catalog:" + rule.Id)) {
            string label = RuleCatalogPresentation.UserLabel(user);
            ImGui.SameLine(0, 6);
            if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2) ImGui.NewLine();
            if (ImGui.SmallButton(label + "##ru" + rule.Id + user.Key)) openUser?.Invoke(user.Key);
        }
    }

    /// <summary>Every tunable number of the game in one list, by system and rule.</summary>
    /// <summary>The tuning tables; <paramref name="include"/> limits them to some rules (by rule id), as the Vehicles tab does.</summary>
    internal void Draw(GameWorld world, Func<string, bool> include = null)
    {
        if (catalog == null) ensureCatalog(world);
        include ??= _ => true;
        var all = Listed(include).ToList();
        int changed = all.Count(p => p.Changed);
        ImGui.SetNextItemWidth(320);
        ImGui.InputTextWithHint("##tuning-search", "Keresés: paraméter, szabály, rendszer…", ref tuningSearch, 120);
        ImGui.SameLine(); ImGui.Checkbox("Csak a módosítottak", ref changedOnly);
        ImGui.SameLine(0, 18); ImGui.AlignTextToFramePadding();
        EditorStyle.Text(HudTheme.Muted, $"{all.Count} hangolható szám · ");
        ImGui.SameLine(0, 0); EditorStyle.Text(changed > 0 ? HudTheme.AmberAccent : HudTheme.Muted, $"{changed} eltér az alapértéktől");
        string query = tuningSearch.Trim();
        bool Match(GameRuleDefinition r, RuleParameter p) =>
            include(r.Id) && !NumberPlaces.InRoadMatrix(p.Key) && (!changedOnly || p.Changed) && (query.Length == 0 || p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.Key.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.Module.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (changed > 0)
        {
            ImGui.SameLine(0, 18);
            if (EditorStyle.QuietButton(query.Length > 0 ? "Láthatók alapra" : "Mind alapra", "A listában látható hangolt értékeket visszaállítja az alapértékre."))
                foreach (var rule in catalog.Rules)
                    for (int i = 0; i < rule.Parameters.Count; i++)
                        if (rule.Parameters[i].Changed && Match(rule, rule.Parameters[i])) SetParameter(rule, i, rule.Parameters[i].Default);
        }
        ImGui.Spacing();
        // At least a readable height: above it the page may hold the road matrix, and then the page scrolls.
        ImGui.BeginChild("tuning-list", new Vec2(0, Math.Max(ImGui.GetContentRegionAvail().Y, 420)), ImGuiChildFlags.Borders);
        bool any = false;
        foreach (var (domain, modules) in groups)
            foreach (string m in modules)
            {
                var rules = index.InModule(m).Where(r => r.Parameters.Any(p => p.Tunable && Match(r, p))).ToList();
                if (rules.Count == 0) continue;
                any = true;
                ImGui.Spacing();
                EditorStyle.Chip(m, domain.Colour, "tm" + m);
                foreach (var rule in rules)
                {
                    ImGui.Indent(10);
                    ImGui.Spacing();
                    ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.Parchment);
                    if (RuleTarget?.Invoke(rule) is { } open)
                    {
                        if (EditorStyle.QuietButton(rule.Name + " ›##tr" + rule.Id, "A szabály megnyitása, amely ezeket a számokat használja.")) open();
                    }
                    else { ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(rule.Name); }
                    ImGui.PopStyleColor();
                    ImGui.SameLine(); ImGui.AlignTextToFramePadding(); EditorStyle.Text(EditorStyle.Fade(HudTheme.Muted, 0.8f), rule.Scope);
                    RuleUsers(rule);
                    if (BeginParameterTable("tt" + rule.Id, true))
                    {
                        for (int i = 0; i < rule.Parameters.Count; i++)
                            if (rule.Parameters[i].Tunable && Match(rule, rule.Parameters[i])) ParameterRow(rule, i, true);
                        ImGui.EndTable();
                    }
                    ImGui.Unindent(10);
                }
            }
        if (!any) EditorStyle.Text(HudTheme.Muted, changedOnly ? "Nincs az alapértéktől eltérő szám." : "Nincs találat.");
        ImGui.EndChild();
    }

    /// <summary>How many listed numbers differ from their default; the road matrix counts its own.</summary>
    internal int ChangedInList(Func<string, bool> include) => Listed(include).Count(p => p.Changed);
    private IEnumerable<RuleParameter> Listed(Func<string, bool> include) =>
        catalog.Rules.Where(r => include(r.Id)).SelectMany(r => r.Parameters).Where(p => p.Tunable && !NumberPlaces.InRoadMatrix(p.Key));

    /// <summary>Opens the list on one number, by its name.</summary>
    internal void Focus(string text) => tuningSearch = text;
}
