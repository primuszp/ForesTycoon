using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal sealed record TreatmentStep(CompartmentWork Work, int Year, int Option = 0, StemMarking Marking = null)
{
    internal bool Valid => Year >= 0 && Work switch {
        CompartmentWork.Thin => Option is >= 1 and <= 99 && Marking?.Valid != false,
        CompartmentWork.Plant => Option is >= 0 and <= byte.MaxValue && ForestSpeciesTraits.Playable.Contains((ForestSpecies)Option) && Marking == null,
        CompartmentWork.Tend or CompartmentWork.Harvest => Option == 0 && Marking == null,
        _ => false
    };

    internal static bool ValidSequence(TreatmentStep[] steps, int earliest = 0)
    {
        if (steps == null) return false;
        foreach (var step in steps) {
            if (step?.Valid != true || step.Year < earliest) return false;
            earliest = step.Year;
        }
        return true;
    }
}

internal sealed record TreatmentPlan(int Revision, double StartYear, int Issued, TreatmentStep[] Steps);
internal sealed record TreatmentTemplate(string Name, TreatmentStep[] Steps);

internal sealed partial class ForestryLogistics
{
    internal readonly Dictionary<int, TreatmentPlan> Plans = new();
    internal readonly Dictionary<string, TreatmentStep[]> PlanTemplates = new(StringComparer.OrdinalIgnoreCase);
    internal static readonly TreatmentTemplate[] BuiltInPlans = [
        new("Ismételt gyérítés", [new(CompartmentWork.Thin, 0, 25), new(CompartmentWork.Thin, 10, 20)]),
        new("Telepítés és ápolás", [new(CompartmentWork.Plant, 0, (int)ForestSpecies.Oak), new(CompartmentWork.Tend, 1), new(CompartmentWork.Tend, 2)])
    ];

    internal void SavePlan(int parcel, int revision, TreatmentStep[] remaining)
    {
        var plan = Plans.GetValueOrDefault(parcel) ?? new TreatmentPlan(0, forest.ForestYear, 0, []);
        if (revision != plan.Revision) { Status = "A terv időközben megváltozott."; return; }
        if (!TreatmentStep.ValidSequence(remaining, plan.Issued == 0 ? 0 : plan.Steps[plan.Issued-1].Year)) {
            Status = "A lépéseket időrendben, érvényes beállításokkal add meg."; return;
        }
        Plans[parcel] = plan with { Revision = revision + 1, Steps = [..plan.Steps.Take(plan.Issued), ..remaining] };
        Status = $"#{parcel} · kezelési terv mentve.";
    }

    internal void SaveTemplate(TreatmentTemplate template)
    {
        if (template == null || string.IsNullOrWhiteSpace(template.Name) || !TreatmentStep.ValidSequence(template.Steps) || template.Steps.Length == 0) {
            Status = "A sablonhoz adj nevet és legalább egy lépést."; return;
        }
        string name = template.Name.Trim();
        if (PlanTemplates.ContainsKey(name) || BuiltInPlans.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))) {
            Status = "Ezen a néven már létezik sablon."; return;
        }
        // A template describes timing and silviculture. Individual tree IDs belong to one parcel.
        PlanTemplates.Add(name, template.Steps.Select(s => s with {
            Marking = s.Marking is { Automatic: false } ? new(false, [], []) : null
        }).ToArray());
        Status = $"„{name}” sablon elmentve.";
    }
}

partial class SimulationWorld
{
    internal void QueueTreatmentPlan(int tile, int revision, TreatmentStep[] remaining) =>
        Enqueue(new CompartmentOrderCommand(tile, CompartmentWork.SavePlan, revision, JsonSerializer.Serialize(remaining)));
    internal void QueueTreatmentTemplate(int tile, string name, TreatmentStep[] steps) =>
        Enqueue(new CompartmentOrderCommand(tile, CompartmentWork.SaveTemplate, 0, JsonSerializer.Serialize(new TreatmentTemplate(name, steps))));
    internal void QueueTreatmentStep(int tile, int revision, CompartmentThinningPreview preview = null) =>
        Enqueue(new CompartmentOrderCommand(tile, CompartmentWork.IssueStep, revision, preview == null ? null : JsonSerializer.Serialize(preview.Order())));
}
