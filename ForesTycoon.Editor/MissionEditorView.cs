using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>The scene's missions: goals over world values, checked by the game while it runs.</summary>
internal sealed class MissionEditorView(EditorPageContext context)
{
    private EditorSceneCommands scene => context.Scene;
    private ref int selectedMission => ref context.Ui.SelectedMission;

    internal void Show(int index = 0) { context.Navigate(EditorPage.Missions); selectedMission = index; }

    internal void Draw(GameWorld world)
    {
        var missions = scene.World.Missions;
        EditorStyle.ListDetail("missions-left", "missions-body", 280, () =>
        {
            EditorStyle.Section("Küldetések");
            for (int i = 0; i < missions.Count; i++)
                if (ImGui.Selectable($"{missions[i].Title}##mission{i}", selectedMission == i)) selectedMission = i;
            if (missions.Count == 0) EditorStyle.Text(HudTheme.Muted, "Ennek a pályának még nincs küldetése.");
            ImGui.Spacing();
            if (ImGui.Button("Új küldetés") && missions.Count < 32)
            {
                scene.AddMission();
                selectedMission = missions.Count - 1;
            }
            if (missions.Count > 0)
            {
                ImGui.SameLine();
                if (ImGui.Button("Törlés")) { scene.DeleteMission(missions[Math.Clamp(selectedMission, 0, missions.Count - 1)]); selectedMission = Math.Max(0, selectedMission - 1); }
            }
            ImGui.Spacing();
            ImGui.PushTextWrapPos(0);
            EditorStyle.Text(HudTheme.Muted, "A célok a jelenettel együtt mentődnek. A játék a birtok aktuális adataiból méri a haladást.");
            ImGui.PopTextWrapPos();
        }, () =>
        {
            if (missions.Count == 0)
            {
                EditorStyle.Text(HudTheme.Muted, "Az „Új küldetés” gomb felvesz egy célt: mérőszám, küszöb és határidő.");
                return;
            }
            selectedMission = Math.Clamp(selectedMission, 0, missions.Count - 1);
            var progress = world.MissionStatus(scene.World.Missions).ToArray();
            if (missions.Any(m => MissionGoal.IsEstate(m.Metric))) DrawEstateGoals(world, progress);
            var goal = missions[selectedMission];
            EditorStyle.Section("Küldetés");
            float field = Math.Clamp(ImGui.GetContentRegionAvail().X - 115, 200, 765);
            string title = goal.Title, description = goal.Description ?? "", id = goal.Id, metric = goal.Metric;
            ImGui.SetNextItemWidth(field); if (ImGui.InputText("Cím", ref title, 128) && title.Trim().Length > 0) scene.SetMissionTitle(goal, title);
            ImGui.SetNextItemWidth(field); if (ImGui.InputText("Azonosító", ref id, 64) && id.Trim().Length > 0 && !missions.Any(m => m != goal && m.Id == id)) scene.RenameMission(goal, id);
            if (ImGui.InputTextMultiline("Leírás", ref description, 1024, new Vec2(field, 70))) scene.Edit(goal, edited => edited.Description = description);

            EditorStyle.Section("Feltétel");
            string current = GameWorld.MissionMetrics.FirstOrDefault(m => m.Key == goal.Metric).Name ?? goal.Metric;
            ImGui.SetNextItemWidth(260);
            if (ImGui.BeginCombo("Mérőszám", current))
            {
                foreach (var (key, name) in GameWorld.MissionMetrics)
                    if (ImGui.Selectable(name, goal.Metric == key)) context.Try(() => scene.SetMissionMetric(goal, key));
                foreach (var (key, name) in scene.MissionStocks)
                    if (ImGui.Selectable($"{name} ({key})", goal.Metric == key)) context.Try(() => scene.SetMissionMetric(goal, key));
                ImGui.EndCombo();
            }
            if (field >= 590) ImGui.SameLine();
            ImGui.SetNextItemWidth(Math.Min(field, 315));
            if (ImGui.InputText("Kulcs", ref metric, 128) && (metric.StartsWith("world.", StringComparison.Ordinal) || metric.StartsWith("stock.", StringComparison.Ordinal)))
                context.Try(() => scene.SetMissionMetric(goal, metric));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Bármely world.* mező vagy a dinamika egy stock.* készlete.");
            int comparison = Math.Max(0, Array.IndexOf(MissionGoal.Comparisons, goal.Comparison));
            ImGui.SetNextItemWidth(124);
            if (ImGui.Combo("##cmp", ref comparison, new[] { "legalább", "legfeljebb" }, 2))
                context.Try(() => scene.SetMissionCondition(goal, MissionGoal.Comparisons[comparison], goal.Target));
            ImGui.SameLine(); double target = goal.Target; ImGui.SetNextItemWidth(160);
            if (ImGui.InputDouble("Cél", ref target, 0, 0, "%.3f"))
                context.Try(() => scene.SetMissionCondition(goal, goal.Comparison, target));
            double deadline = goal.DeadlineYear; ImGui.SetNextItemWidth(160);
            if (ImGui.InputDouble("Határidő (erdőév, 0 = nincs)", ref deadline, 0, 0, "%.2f")) context.Try(() => scene.SetMissionDeadline(goal, deadline));

            EditorStyle.Section("Most a tesztvilágban");
            try { goal.Validate(); } catch (System.IO.InvalidDataException e) { EditorStyle.Text(HudTheme.Bad, e.Message); }
            var status = progress[selectedMission];
            if (status.Error != null) EditorStyle.Text(HudTheme.Bad, status.Error);
            else {
                string unit = EstateGoals.Unit(goal.Metric);
                EditorStyle.Text(status.State switch { MissionState.Reached => HudTheme.Good, MissionState.Failed => HudTheme.Bad, _ => HudTheme.Muted },
                    $"{EstateGoals.Value(goal.Metric, status.Value, goal.Target)} {unit} · cél {(goal.Comparison == "<=" ? "legfeljebb" : "legalább")} {EstateGoals.Value(goal.Metric, goal.Target)} {unit} · "
                    + status.State switch { MissionState.Reached => "teljesül", MissionState.Failed => "lejárt", _ => "folyamatban" });
            }
        });
    }

    private void DrawEstateGoals(GameWorld world, MissionProgress[] progress)
    {
        var missions = scene.World.Missions;
        var calendar = new ForestWorkCalendar(world.Forest.ForestYear);
        EditorStyle.Section($"Éves birtokcélok  ·  {calendar.YearNumber}. erdőév");
        ImGui.TextWrapped("Márciusban újraindul a telepítés, az ápolás és a szállítás mérése. A bekötéshez a teljes erdőrészletnek elérhetőnek kell lennie.");
        if (!ImGui.BeginTable("estate-goals", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("Feladat", ImGuiTableColumnFlags.WidthStretch, 1.45f);
        ImGui.TableSetupColumn("Tesztvilág", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Feltétel", ImGuiTableColumnFlags.WidthStretch, .8f);
        ImGui.TableSetupColumn("Célérték", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Haladás", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableHeadersRow();
        for (int i = 0; i < missions.Count; i++) {
            var m = missions[i];
            if (!MissionGoal.IsEstate(m.Metric)) continue;
            var current = progress[i];
            string unit = EstateGoals.Unit(m.Metric);
            ImGui.PushID(i);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (ImGui.Selectable(m.Title, i == selectedMission)) selectedMission = i;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(m.Description);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(current.Error ?? $"{EstateGoals.Value(m.Metric, current.Value, m.Target)} {unit}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(m.Comparison == ">=" ? "legalább" : "legfeljebb");
            ImGui.TableNextColumn();
            double target = m.Target;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputDouble("##threshold", ref target, 0, 0, unit == "ha" ? "%.4f ha" : unit == "db" ? "%.0f db" : "%.2f m³")) {
                context.Try(() => scene.SetMissionCondition(m, m.Comparison, target));
                selectedMission = i;
            }
            ImGui.TableNextColumn();
            bool done = current.State == MissionState.Reached;
            bool failed = current.State == MissionState.Failed || current.Error != null;
            float ratio = EstateGoals.Fraction(current.State, m.Comparison, current.Value, m.Target);
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, done ? HudTheme.Good : failed ? HudTheme.Bad : HudTheme.AmberAccent);
            ImGui.ProgressBar(ratio, new Vec2(-1, ImGui.GetFrameHeight()), done ? "Kész" : failed ? "Lejárt" : $"{ratio:P0}");
            ImGui.PopStyleColor();
            ImGui.PopID();
        }
        ImGui.EndTable();
        ImGui.Spacing();
    }
}
