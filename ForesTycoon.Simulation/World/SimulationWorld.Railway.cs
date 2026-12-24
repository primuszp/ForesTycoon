using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal sealed record RailBuildCommand(RailPlan Plan) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RailBuild, Plan.From, Plan.To,
        0, 0, false, JsonSerializer.Serialize(Plan));
}

internal sealed record RailServiceCommand(int From, bool Running) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RailService, From, 0, 0, 0, Running);
}

partial class SimulationWorld
{
    internal void QueueRailBuild(RailPlan plan) => Enqueue(new RailBuildCommand(plan with { Tiles = plan.Tiles.ToArray(), BedHeights = null }));
    internal void QueueRailService(int from, bool running) => Enqueue(new RailServiceCommand(from, running));

    private IEnumerable<int> BuildRailwayWork(RailPlan approved)
    {
        RailPlan current;
        if (approved.Edit is { } edit) {
            current = edit.Station ? Logistics.PlanStation(edit.Start, edit.End) : Logistics.PlanTrack(edit.Start, edit.End, edit.Bend);
        } else {
            // Complete lines from earlier command logs retain their original route and price checks.
            var updated = new WorkResult<RailPlan>();
            foreach (int unit in Logistics.PlanRailwayWork(approved.From, approved.To, updated)) yield return unit;
            current = updated.Value;
        }
        if (current.Problem != null || approved.Problem != null || current.Cost != approved.Cost ||
            current.From != approved.From || current.To != approved.To ||
            approved.Tiles == null || !current.Tiles.SequenceEqual(approved.Tiles)) {
            Logistics.Status = current.Problem ?? "A nyomvonal vagy az ár megváltozott. Tervezd újra a kisvasutat.";
            yield break;
        }
        if (!CanAfford(current.Cost)) { Logistics.Status = Economy.NoFunds; yield break; }
        // A station beside a compartment stands on a new landing.
        if (approved.Edit is { Station: true } && current.From >= 0 && Logistics.StackAt(current.From) == null && Logistics.SupplyYard(current.From) == null &&
            !Logistics.PlaceStack(current.From, railAccess: true)) yield break;
        // Forest in the way of new track is felled onto a landing beside the line, like road construction.
        var wooded = approved.Edit is { Station: false } ? current.Tiles.Where(forest.HasPhysicalObjects).ToArray() : [];
        var landing = new WorkResult<int> { Value = -1 };
        float recovered = 0;
        if (wooded.Length > 0) {
            foreach (int unit in Logistics.ConstructionLandingWork(current.Tiles, landing)) yield return unit;
            bool wood = wooded.Any(t => forest.AvailableTimber(t) > 0 || forest.IndividualTrees.TryGet(t, out var p) && (p.Count > 0 || p.DeadTrees?.Count > 0 || p.Logs?.Count > 0));
            if (wood && landing.Value < 0) { Logistics.Status = "A kivágott fának nincs szabad saranghely a sín mellett. Hagyj szabad, járható csempét a nyomvonal szélén."; yield break; }
            var clear = wooded.ToList();
            if (wood && Logistics.StackAt(landing.Value) == null && forest.HasPhysicalObjects(landing.Value)) clear.Add(landing.Value);
            var cleared = new WorkResult<ForestClearance[]>();
            foreach (int unit in forest.ClearForConstructionWork(clear.ToArray(), cleared)) yield return unit;
            if (landing.Value >= 0)
                foreach (var item in cleared.Value) { Logistics.StoreConstructionTimber(landing.Value, item); recovered += item.Volume; yield return 1; }
        }
        foreach (int unit in Logistics.AddRailwayWork(current)) yield return unit;
        Expenses += current.Cost;
        if (recovered > 0) Logistics.Status += $" Sínépítés: {recovered:F1} m³ faanyag a #{landing.Value} sarangon.";
    }
}
