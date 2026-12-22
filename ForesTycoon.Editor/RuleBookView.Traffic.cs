using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;

namespace ForesTycoon.Editor;

internal sealed partial class RuleBookView
{

    private void SetRuleScope(WorldRule rule, string scope) => ruleBook.SetScope(rule, scope);

    private void DrawSchedule(WorldRule rule, ref bool changed)
    {
        if (rule.Scope == "passage") { ImGui.TextUnformatted("Minden áthaladáskor"); return; }
        var schedules = ruleBook.SchedulesFor(rule);
        int choice = Math.Max(0, Array.IndexOf(schedules, rule.Schedule));
        var options = schedules.Select(s => s == "step" ? "Időszakonként" : s == "month" ? "Erdőhónaponként" : s == "wildlife" ? "Állati lépésenként (másodperc)" : s == "population" ? "Állománykezeléskor, élőhelyfelmérés után" : s == "birth" ? "Létrehozáskor, az új egyedeken" : "Növekedési ráta frissítésekor").ToArray();
        if (ImGui.Combo("Mikor fusson?", ref choice, options, options.Length)) {
            ruleBook.SetSchedule(rule, schedules[choice]); changed = true;
        }
    }

    private void PassagePreviewArea(GameWorld world, WorldRule rule)
    {
        ImGui.TextWrapped("Válassz utat vagy nyomot és egy járművet. Az előnézet egy áthaladás hatását mutatja; a próbagomb a tesztvilágot is megváltoztatja.");
        if (!world.Map.IsRoadTile(state.PassageTile) && !world.Map.IsSkidTrail(state.PassageTile))
            state.PassageTile = world.Map.RoadTiles.Concat(world.Map.SkidTrailTiles).FirstOrDefault(-1);
        if (state.PassageTile < 0) { ImGui.TextWrapped("A Térkép oldalon építs utat vagy jelölj ki közelítőnyomot a próbához."); return; }
        string Label(int tile) => (world.Map.IsRoadTile(tile) ? "Út" : "Nyom") + " · csempe " + tile;
        if (ImGui.BeginCombo("Hely", Label(state.PassageTile))) {
            foreach (int tile in world.Map.RoadTiles.Concat(world.Map.SkidTrailTiles).Take(400))
                if (ImGui.Selectable(Label(tile), tile == state.PassageTile)) state.PassageTile = tile;
            ImGui.EndCombo();
        }
        ImGui.InputInt("Csempeazonosító", ref state.PassageTile);
        ImGui.Combo("Jármű", ref state.PassageKind, new[] { "Teherautó", "Harveszter", "Kihordó" }, 3);
        ImGui.SliderFloat("Össztömeg (kg)", ref state.PassageMass, 0, 1000000, "%.0f");
        ImGui.InputFloat("Tömeg számmal (kg)", ref state.PassageMass, 100, 1000, "%.0f");
        ImGui.SliderFloat("Rakomány aránya", ref state.PassageFill, 0, 1, "%.2f");
        ImGui.InputFloat("Rakomány számmal", ref state.PassageFill, .01f, .1f, "%.2f");
        if (!float.IsFinite(state.PassageMass)) state.PassageMass = 36000;
        if (!float.IsFinite(state.PassageFill)) state.PassageFill = 1;
        state.PassageMass = Math.Clamp(state.PassageMass, 0, 1000000); state.PassageFill = Math.Clamp(state.PassageFill, 0, 1);
        if (!world.Map.IsRoadTile(state.PassageTile) && !world.Map.IsSkidTrail(state.PassageTile)) { ImGui.TextWrapped("Ezen a csempén nincs út vagy nyom."); return; }
        var passage = new TrafficPassage(state.PassageTile, (TrafficVehicleKind)state.PassageKind, 0, state.PassageMass, state.PassageFill);
        try {
            if (world.RuleBook.Rules.Any(r => r.Id == rule.Id && r.Schedule == "passage"))
                foreach (var row in world.PreviewPassage(rule.Id, passage)) {
                    ImGui.TextUnformatted($"{FieldDisplay(rule.Scope, row.Target)}: {row.Before:0.######} → {row.After:0.######}");
                    foreach (var part in row.Contributions)
                        EditorStyle.Text(part.Change == 0 ? HudTheme.Muted : HudTheme.Parchment, $"  {part.Name}: {part.Change:+0.######;-0.######;0}");
                }
            if (ImGui.Button("Egy áthaladás a tesztvilágban")) world.QueuePassage(passage);
            ImGui.TextWrapped("A próbagomb az összes bekapcsolt áthaladási szabályt futtatja, a szabálylista sorrendjében. A művelet a mentés és a visszajátszás naplójába is bekerül.");
        } catch (Exception e) when (Expected(e)) { EditorStyle.Text(HudTheme.Bad, e.Message); }
    }
}
