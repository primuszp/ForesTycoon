using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Editor.Core;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;
namespace ForesTycoon.Editor;
internal static class RuleCardPresentation
{
    /// <summary>What a card tells about its rule: when it runs, what it reads and changes, who uses the result.</summary>
    internal sealed record CardFacts(string Kind, string When, string[] Reads, string Targets, string Consumers, bool Enabled, string Off);

    /// <summary>The card's title and a row of chips: the kind of rule, whether it runs, and any further facts.</summary>
    internal static void CardHeader(string name, string kind, bool enabled, params (string Text, Vec4 Colour, string Tip)[] chips)
    {
        EditorStyle.Title(name, true);
        EditorStyle.Chip(kind, EditorStyle.PresentationKind, "card-kind");
        ImGui.SameLine(0, 6);
        EditorStyle.Chip(enabled ? "aktív" : "kikapcsolva", enabled ? HudTheme.Good : HudTheme.Muted, "card-state");
        for (int i = 0; i < chips.Length; i++) {
            if (string.IsNullOrEmpty(chips[i].Text)) continue;
            ImGui.SameLine(0, 6);
            EditorStyle.Chip(chips[i].Text, chips[i].Colour, "card-chip" + i);
            if (chips[i].Tip != null && ImGui.IsItemHovered()) ImGui.SetTooltip(chips[i].Tip);
        }
    }

    internal static void FactsTable(CardFacts f)
    {
        if (!EditorStyle.BeginFacts("rule-card-facts")) return;
        EditorStyle.Fact("Mikor fut?", f.When);
        string inputs = f.Kind == "Értéket számol" && !f.Enabled ? "A megadott fix értékből; a gráf forrásait most nem olvassa."
            : f.Reads.Length == 0 ? "Állandókból; nincs bekötött forrás."
            : string.Join("; ", f.Reads.Take(6)) + (f.Reads.Length > 6 ? $"; +{f.Reads.Length - 6} további forrás a gráfon" : "");
        EditorStyle.Fact("Miből számol?", inputs);
        if (ImGui.IsItemHovered() && f.Reads.Length > 0) ImGui.SetTooltip(string.Join("\n", f.Reads));
        EditorStyle.Fact("Mire hat?", f.Targets);
        EditorStyle.Fact("Ki használja?", f.Consumers);
        EditorStyle.Fact("Kikapcsolva", f.Off, f.Enabled ? null : HudTheme.AmberAccent);
        ImGui.EndTable();
    }

    /// <summary>The overview's top: what the rule reads, its numbers, what it changes (MIBŐL · SZÁMOK · MIRE).</summary>
    internal static void OverviewColumns(string[] reads, Action numbers, string targets)
    {
        if (!ImGui.BeginTable("rule-overview-columns", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("MIBŐL", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("SZÁMOK", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("MIRE", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableNextRow();
        foreach (string title in new[] { "MIBŐL", "SZÁMOK", "MIRE" }) { ImGui.TableNextColumn(); EditorStyle.Text(HudTheme.Muted, title); }
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); ImGui.PushTextWrapPos(0);
        if (reads.Length == 0) EditorStyle.Text(HudTheme.Muted, "Állandókból");
        foreach (string read in reads) EditorStyle.Text(HudTheme.Parchment, read);
        ImGui.PopTextWrapPos();
        ImGui.TableNextColumn(); numbers();
        ImGui.TableNextColumn(); ImGui.PushTextWrapPos(0); EditorStyle.Text(HudTheme.Parchment, targets); ImGui.PopTextWrapPos();
        ImGui.EndTable();
    }

    /// <summary>A rule's own numbers: name, field with unit, its default, a dot and "alap" when it differs.</summary>
    internal static void NumbersTable(IReadOnlyList<RuleNumber> numbers, Action<string, double> set, Action finished, Dictionary<string, Vec2> anchors)
    {
        if (numbers.Count == 0) { EditorStyle.Text(HudTheme.Muted, "Nincs saját száma."); return; }
        if (!ImGui.BeginTable("rule-numbers", 3, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Név", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn("Érték", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Alap", ImGuiTableColumnFlags.WidthFixed, 70);
        foreach (var n in numbers) {
            ImGui.PushID(n.Id); ImGui.TableNextRow(); ImGui.TableNextColumn();
            if (n.Changed) {
                var at = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddCircleFilled(at + new Vec2(-6, ImGui.GetFrameHeight() / 2), 3, EditorStyle.Selection);
            }
            ImGui.AlignTextToFramePadding(); ImGui.PushTextWrapPos(0); EditorStyle.Text(HudTheme.Parchment, n.Name); ImGui.PopTextWrapPos();
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1);
            var spec = n.Id.StartsWith("tuning:", StringComparison.Ordinal)
                ? TuningInput.Spec(new RuleParameter(n.Name, n.Value, n.Unit, n.Id[7..], n.Min, n.Max, n.Default))
                : new NumberSpec(n.Min, n.Max, double.IsNaN(n.Default) ? null : n.Default, TuningInputKind.Number,
                    "%.6g" + (n.Unit.Length > 0 && n.Unit != "0–1" ? " " + n.Unit.Replace("%", "%%") : ""), Array.Empty<string>(), Math.Max(Math.Abs(n.Value) * .005, .001));
            if (EditorFields.Number("##value", n.Value, spec, v => set(n.Id, v))) finished();
            anchors["number:" + n.Id] = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(n.Name + (n.Unit.Length > 0 ? " (" + n.Unit + ")" : "") + "\nHúzás: hangolás · Ctrl+kattintás: beírás");
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
            if (n.Changed) { if (ImGui.SmallButton("alap")) { set(n.Id, n.Default); finished(); } if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Alapérték: {n.Default:G6}"); }
            else EditorStyle.Text(HudTheme.Muted, double.IsNaN(n.Default) ? "—" : n.Default.ToString("G4"));
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    /// <summary>Header and folded facts of a response or process card.</summary>
    internal static void Facts(string name, string kind, string when, string[] reads, string targets, string consumers, bool enabled, string off)
    {
        var facts = new CardFacts(kind, when, reads, targets, consumers, enabled, off);
        CardHeader(name, kind, enabled);
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Mikor fut, mire hat, ki használja?##rule-details")) FactsTable(facts);
        else if (!enabled) EditorStyle.Text(HudTheme.AmberAccent, off);
        ImGui.Separator();
    }

}
