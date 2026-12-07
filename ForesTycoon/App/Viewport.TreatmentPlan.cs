using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

sealed partial class Viewport
{
    private sealed class PlanDraft
    {
        internal List<TreatmentStep> Steps = new();
        internal int Revision, Issued, Selected;
        internal bool Dirty, Saving;
        internal string TemplateName = "";
    }

    private bool showTreatmentPlan;
    private ForestryLogistics draftOwner;
    private readonly Dictionary<int, PlanDraft> planDrafts = new();
    private static readonly CompartmentWork[] PlanOperations = [CompartmentWork.Thin, CompartmentWork.Tend, CompartmentWork.Plant, CompartmentWork.Harvest];

    private static string WorkName(CompartmentWork work) => work switch {
        CompartmentWork.Plant => "Telepítés", CompartmentWork.Tend => "Ápolás",
        CompartmentWork.Thin => "Gyérítés", CompartmentWork.Harvest => "Véghasználat",
        _ => throw new ArgumentOutOfRangeException(nameof(work))
    };

    private PlanDraft GetPlanDraft(ForestCompartment parcel, TreatmentPlan saved)
    {
        if (draftOwner != world.Logistics) { draftOwner = world.Logistics; planDrafts.Clear(); }
        if (!planDrafts.TryGetValue(parcel.Number, out var draft)) planDrafts.Add(parcel.Number, draft = new());
        int revision = saved?.Revision ?? 0;
        if (draft.Revision != revision) {
            bool acknowledged = draft.Saving && revision == draft.Revision + 1 && saved.Issued == draft.Issued;
            if (!acknowledged) {
                if (management.Selection.PlanningPreview) management.Selection.ClearPreview();
                draft.Steps = saved.Steps.ToList();
                draft.Issued = saved.Issued;
                draft.Selected = Math.Min(draft.Issued, draft.Steps.Count-1);
                draft.Dirty = false;
            }
            draft.Revision = revision;
            draft.Saving = false;
        } else if (draft.Saving && !world.HasQueuedOrRunningCommands) {
            draft.Saving = false; draft.Dirty = true;
        }
        return draft;
    }

    private void SelectPlanStep(PlanDraft draft, int index)
    {
        management.Selection.ClearPreview();
        draft.Selected = index;
    }

    private void ReplacePlanSteps(PlanDraft draft, TreatmentStep[] steps, int baseYear)
    {
        draft.Steps.RemoveRange(draft.Issued, draft.Steps.Count-draft.Issued);
        draft.Steps.AddRange(steps.Select(s => s with { Year = s.Year + baseYear }));
        SelectPlanStep(draft, Math.Min(draft.Issued, draft.Steps.Count-1));
        draft.Dirty = true;
    }

    private void OpenPlanPreview(PlanDraft draft)
    {
        int index = draft.Selected;
        var step = draft.Steps[index];
        management.Selection.RequestPreview(world, management.SelectedTile, step.Option, step.Marking, marking => {
            draft.Steps[index] = draft.Steps[index] with { Marking = marking };
            draft.Dirty = true;
        });
        showParcelStems = true;
    }

    private void DrawTreatmentPlan()
    {
        var selection = management.Selection;
        if (!showTreatmentPlan) return;
        if (selection.Parcel is not {} parcel || selection.Drawing || interaction.ActiveTool != TerrainEditTool.Compartment) {
            showTreatmentPlan = false; return;
        }
        float width = Math.Min(385, Width-20);
        if (!BeginGameWindow("Kezelési terv", ref showTreatmentPlan, new Vec2(16, 145), width)) return;
        var saved = world.Logistics.Plans.GetValueOrDefault(parcel.Number);
        var draft = GetPlanDraft(parcel, saved);
        double start = saved?.StartYear ?? world.Forest.ForestYear;
        int baseYear = draft.Issued == 0 ? 0 : Math.Max(draft.Steps[draft.Issued-1].Year, (int)Math.Ceiling(world.Forest.ForestYear-start));
        string state = draft.Saving ? "mentés folyamatban" : draft.Dirty ? "mentetlen módosítás" : saved == null ? "új terv" : "mentve";
        ImGui.TextUnformatted($"#{parcel.Number} erdőrészlet · {state}");
        ImGui.BeginDisabled(draft.Saving);
        DrawPlanActions(draft, saved, start);
        if (ImGui.BeginCombo("Kiindulás", "Egyedi terv vagy sablon…")) {
            if (ImGui.Selectable("Egyedi terv · üres lépéssor")) ReplacePlanSteps(draft, [], baseYear);
            foreach (var template in ForestryLogistics.BuiltInPlans)
                if (ImGui.Selectable(template.Name)) ReplacePlanSteps(draft, template.Steps, baseYear);
            foreach (var template in world.Logistics.PlanTemplates)
                if (ImGui.Selectable(template.Key + "##custom")) ReplacePlanSteps(draft, template.Value, baseYear);
            ImGui.EndCombo();
        }
        ImGui.SeparatorText("Beavatkozások");
        for (int i = 0; i < draft.Steps.Count; i++) {
            var step = draft.Steps[i];
            string detail = step.Work == CompartmentWork.Thin ? $" · {step.Option}%" :
                step.Work == CompartmentWork.Plant ? $" · {ForestSpeciesTraits.For((ForestSpecies)step.Option).Name}" : "";
            string issued = i < draft.Issued ? " · kiadva" : "";
            if (ImGui.Selectable($"{i+1}.  {new ForestWorkCalendar(start+step.Year).YearNumber}. erdőév · {WorkName(step.Work)}{detail}{issued}##step{i}", i == draft.Selected)
                && i != draft.Selected) SelectPlanStep(draft, i);
        }
        if (ImGui.BeginCombo("##add-step", "+ Beavatkozás hozzáadása")) {
            foreach (var work in PlanOperations) if (ImGui.Selectable(WorkName(work))) {
                int year = draft.Steps.Count > 0 ? Math.Max(baseYear, draft.Steps[^1].Year) : baseYear;
                draft.Steps.Add(new(work, year, work == CompartmentWork.Thin ? world.Logistics.TreatmentAt(management.SelectedTile).Percent :
                    work == CompartmentWork.Plant ? (int)ForestSpecies.Oak : 0));
                draft.Dirty = true; SelectPlanStep(draft, draft.Steps.Count-1);
            }
            ImGui.EndCombo();
        }
        if (draft.Selected >= draft.Issued && draft.Selected < draft.Steps.Count) DrawPlanStep(draft);
        ImGui.Separator();
        if (draft.Steps.Count > 0 && ImGui.TreeNode("Saját sablon mentése")) {
            ImGui.InputText("Név", ref draft.TemplateName, 80);
            ImGui.BeginDisabled(string.IsNullOrWhiteSpace(draft.TemplateName));
            if (ImGui.SmallButton("Sablon mentése")) world.QueueTreatmentTemplate(management.SelectedTile, draft.TemplateName, draft.Steps.ToArray());
            ImGui.EndDisabled();
            ImGui.TextWrapped("A sablon az időzítést és a beállításokat viszi át más részletekre. A fajelölések ehhez a részlethez tartoznak.");
            ImGui.TreePop();
        }
        ImGui.EndDisabled();
        if (!string.IsNullOrEmpty(world.Logistics.Status)) ImGui.TextWrapped(world.Logistics.Status.Replace("%","%%"));
        ImGui.End();
    }

    private void DrawPlanActions(PlanDraft draft, TreatmentPlan saved, double start)
    {
        var selection = management.Selection;
        ImGui.BeginDisabled(!draft.Dirty);
        if (ImGui.Button("Terv mentése")) {
            world.QueueTreatmentPlan(management.SelectedTile, draft.Revision, draft.Steps.Skip(draft.Issued).ToArray());
            draft.Saving = true; draft.Dirty = false;
        }
        ImGui.EndDisabled();
        if (saved != null && draft.Issued < draft.Steps.Count) {
            var next = draft.Steps[draft.Issued];
            bool ready = !draft.Dirty && !draft.Saving && saved.Steps.Length > saved.Issued &&
                draft.Selected == draft.Issued && world.Forest.ForestYear >= start+next.Year;
            bool thin = next.Work == CompartmentWork.Thin;
            ImGui.SameLine();
            ImGui.BeginDisabled(!ready || world.HasQueuedOrRunningCommands || thin && (!selection.PlanningPreview || selection.Preview?.CanIssue != true));
            if (ImGui.Button("Lépés kiadása")) {
                world.QueueTreatmentStep(management.SelectedTile, draft.Revision, thin ? selection.Preview : null);
                selection.ClearPreview();
            }
            ImGui.EndDisabled();
            if (!draft.Dirty && !draft.Saving) {
                if (draft.Selected != draft.Issued) ImGui.TextWrapped($"Következő kiadható beavatkozás: {draft.Issued+1}. lépés.");
                else if (world.Forest.ForestYear < start+next.Year) ImGui.TextUnformatted($"Esedékes a {new ForestWorkCalendar(start+next.Year).YearNumber}. erdőévben.");
                else if (thin && !selection.PlanningPreview) ImGui.TextWrapped("Kiadás előtt nézd át a fák jelölését.");
            }
        }
    }

    private void DrawPlanStep(PlanDraft draft)
    {
        int index = draft.Selected;
        var step = draft.Steps[index];
        int year = step.Year;
        if (ImGui.InputInt("Év a terv kezdetétől", ref year)) {
            int minimum = index == 0 ? 0 : draft.Steps[index-1].Year;
            int maximum = index+1 == draft.Steps.Count ? int.MaxValue : draft.Steps[index+1].Year;
            draft.Steps[index] = step = step with { Year = Math.Clamp(year, minimum, maximum) };
            draft.Dirty = true;
        }
        if (step.Work == CompartmentWork.Thin) {
            int percent = step.Option;
            if (ImGui.SliderInt("Körlapkivétel", ref percent, 1, 99, "%d%%")) {
                management.Selection.ClearPreview();
                draft.Steps[index] = step = step with { Option = percent }; draft.Dirty = true;
            }
            bool automatic = step.Marking?.Automatic ?? true;
            if (ImGui.Checkbox("Indulás javasolt fákkal", ref automatic)) {
                management.Selection.ClearPreview();
                draft.Steps[index] = step = step with { Marking = (step.Marking ?? StemMarking.Suggested) with { Automatic = automatic } };
                draft.Dirty = true;
            }
            if (ImGui.Button(management.Selection.PlanningPreview ? "Fajelölések frissítése" : "Fák jelölése")) OpenPlanPreview(draft);
            if (management.Selection.Preview is {} preview && management.Selection.PlanningPreview) {
                ImGui.SameLine();
                if (ImGui.SmallButton("Törzstérkép##plan")) showParcelStems = !showParcelStems;
                ImGui.TextUnformatted($"{preview.Marks.Count} kivételre jelölt fa · {preview.Survey.MarkedPercent:0.#}% körlapkivétel");
                if (preview.Problem != null) ImGui.TextWrapped(preview.Problem);
                if (preview.Marks.Count == 0) ImGui.TextWrapped("Nincs kivételre jelölt fa.");
            }
        } else if (step.Work == CompartmentWork.Plant && ImGui.BeginCombo("Fafaj", ForestSpeciesTraits.For((ForestSpecies)step.Option).Name)) {
            foreach (var species in ForestSpeciesTraits.Playable)
                if (ImGui.Selectable(ForestSpeciesTraits.For(species).Name, (int)species == step.Option)) {
                    draft.Steps[index] = step with { Option = (int)species }; draft.Dirty = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.SmallButton("Lépés eltávolítása")) {
            draft.Steps.RemoveAt(index); draft.Dirty = true;
            SelectPlanStep(draft, Math.Min(index, draft.Steps.Count-1));
        }
    }
}
