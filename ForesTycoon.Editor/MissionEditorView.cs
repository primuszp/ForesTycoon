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
        var progress = world.MissionStatus(missions).ToArray();
        EditorStyle.ListDetail("missions-left", "missions-body", 280, () =>
        {
            EditorStyle.Section("Küldetések");
            for (int i = 0; i < missions.Count; i++)
                if (MissionRow(progress[i], selectedMission == i, i)) selectedMission = i;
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
            if (progress.Length != missions.Count) progress = world.MissionStatus(missions).ToArray();   // added or deleted in the list just now
            if (missions.Any(m => MissionGoal.IsEstate(m.Metric))) DrawEstateGoals(world, progress);
            var goal = missions[selectedMission];
            EditorStyle.Section("Küldetés");
            float field = Math.Clamp(ImGui.GetContentRegionAvail().X - 115, 200, 765);
            string title = goal.Title, description = goal.Description ?? "";
            ImGui.SetNextItemWidth(field); if (ImGui.InputText("Cím", ref title, 128) && title.Trim().Length > 0) scene.SetMissionTitle(goal, title);
            if (ImGui.InputTextMultiline("Leírás", ref description, 1024, new Vec2(field, 70))) scene.Edit(goal, edited => edited.Description = description);

            EditorStyle.Section("Feltétel");
            string metric = MetricName(goal.Metric);
            var (_, unit) = MissionSentence.Split(metric);
            ImGui.SetNextItemWidth(Math.Min(field, 330)); MetricCombo(goal, metric);
            if (field >= 720) { ImGui.SameLine(); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("legyen"); ImGui.SameLine(); }
            int comparison = Math.Max(0, Array.IndexOf(MissionGoal.Comparisons, goal.Comparison));
            ImGui.SetNextItemWidth(124);
            if (ImGui.Combo("##cmp", ref comparison, new[] { "legalább", "legfeljebb" }, 2))
                context.Try(() => scene.SetMissionCondition(goal, MissionGoal.Comparisons[comparison], goal.Target));
            ImGui.SameLine(); double target = goal.Target; ImGui.SetNextItemWidth(130);
            if (ImGui.InputDouble("##target", ref target, 0, 0, "%.3f"))
                context.Try(() => scene.SetMissionCondition(goal, goal.Comparison, target));
            if (unit.Length > 0) { ImGui.SameLine(); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(unit); }
            double deadline = goal.DeadlineYear; ImGui.SetNextItemWidth(130);
            if (ImGui.InputDouble("Határidő: ennyi erdőév (0 = nincs)", ref deadline, 0, 0, "%.2f")) context.Try(() => scene.SetMissionDeadline(goal, deadline));
            ImGui.Spacing();
            ImGui.TextWrapped(MissionSentence.Text(goal, metric));
            ImGui.PushTextWrapPos(0);
            EditorStyle.Text(HudTheme.Muted, "A játék a pillanatnyi értéket nézi: a cél kész, amíg a feltétel teljesül, akkor is, ha a határidő már elmúlt.");
            ImGui.PopTextWrapPos();

            EditorStyle.Section("Most a tesztvilágban");
            try { goal.Validate(); } catch (System.IO.InvalidDataException e) { EditorStyle.Text(HudTheme.Bad, e.Message); }
            var status = progress[selectedMission];
            if (status.Error != null) EditorStyle.Text(HudTheme.Bad, status.Error);
            else {
                var (state, colour) = MissionSentence.State(status);
                EditorStyle.Text(colour, $"{EstateGoals.Value(goal.Metric, status.Value, goal.Target)}{(unit.Length > 0 ? " " + unit : "")} · {new ForestWorkCalendar(world.Forest.ForestYear).YearNumber}. erdőév · {state}");
            }

            ImGui.Spacing();
            if (!ImGui.TreeNode("Haladó: nyers kulcs és azonosító")) return;
            string id = goal.Id, key = goal.Metric;
            ImGui.SetNextItemWidth(Math.Min(field, 330));
            if (ImGui.InputText("Mérőszám kulcsa", ref key, 128) && (key.StartsWith("world.", StringComparison.Ordinal) || key.StartsWith("stock.", StringComparison.Ordinal)))
                context.Try(() => scene.SetMissionMetric(goal, key));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Bármely world.* mező vagy a dinamika egy stock.* készlete.");
            ImGui.SetNextItemWidth(Math.Min(field, 330));
            if (ImGui.InputText("Azonosító", ref id, 64) && id.Trim().Length > 0 && !missions.Any(m => m != goal && m.Id == id)) scene.RenameMission(goal, id);
            ImGui.TreePop();
        });
    }

    private static bool MissionRow(MissionProgress progress, bool selected, int index)
    {
        float line = ImGui.GetTextLineHeight();
        Vec2 at = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.Selectable("##mission" + index, selected, ImGuiSelectableFlags.None, new Vec2(0, line * 2 + 6));
        var (state, colour) = MissionSentence.State(progress);
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(at + new Vec2(6, 2), EditorStyle.TextBright, progress.Goal.Title);
        draw.AddText(at + new Vec2(6, line + 3), EditorStyle.U(colour), state);
        return clicked;
    }

    /// <summary>The metric's name with its unit; an own key the lists do not know stays as it is.</summary>
    private string MetricName(string key) => GameWorld.MissionMetrics.Concat(scene.MissionStocks).FirstOrDefault(m => m.Key == key).Name ?? key;

    private string metricFilter = "";
    private void MetricCombo(MissionGoal goal, string current)
    {
        if (!ImGui.BeginCombo("##metric", current, ImGuiComboFlags.HeightLarge)) return;
        if (ImGui.IsWindowAppearing()) { metricFilter = ""; ImGui.SetKeyboardFocusHere(); }
        ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##metric-filter", "Keresés…", ref metricFilter, 60);
        string filter = metricFilter.Trim(); bool any = false;
        foreach (var (key, name) in GameWorld.MissionMetrics.Concat(scene.MissionStocks))
        {
            if (!Matches(filter, name, key)) continue;
            any = true;
            if (ImGui.Selectable(name + "##" + key, goal.Metric == key)) context.Try(() => scene.SetMissionMetric(goal, key));
        }
        if (!any) EditorStyle.Text(HudTheme.Muted, "Nincs ilyen mérőszám.");
        ImGui.EndCombo();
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
            var (state, colour) = MissionSentence.State(current);
            bool active = state == "folyamatban";
            float ratio = EstateGoals.Fraction(current.State, m.Comparison, current.Value, m.Target);
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, active ? HudTheme.AmberAccent : colour);
            ImGui.ProgressBar(ratio, new Vec2(-1, ImGui.GetFrameHeight()), active ? $"{ratio:P0}" : char.ToUpper(state[0]) + state[1..]);
            ImGui.PopStyleColor();
            ImGui.PopID();
        }
        ImGui.EndTable();
        ImGui.Spacing();
    }
}
