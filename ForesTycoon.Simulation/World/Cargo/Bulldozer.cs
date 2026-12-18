using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Ecology;
using ForesTycoon.Engine;
using ForesTycoon.Map;

namespace ForesTycoon;

/// <summary>What the bulldozer may take in the marked rectangle.</summary>
[Flags]
internal enum BulldozeFilter
{
    None = 0,
    Trees = 1,
    Roads = 2,
    SkidTrails = 4,
    Stacks = 8,
    Offices = 16,
    All = Trees | Roads | SkidTrails | Stacks | Offices
}

/// <summary>What one bulldozer stroke would remove, and what it leaves because it may not.</summary>
internal sealed record BulldozePlan(int[] Area, int[] Trees, int[] Roads, int[] SkidTrails, int[] Stacks, ForestryOffice[] Offices,
    float Timber, int KeptMills, int KeptDepots, int KeptFullStacks, int KeptBusyOffices, double Cost)
{
    internal int Tiles => Trees.Concat(Roads).Concat(SkidTrails).Concat(Stacks).Concat(Offices.SelectMany(o => o.Footprint)).Distinct().Count();
    internal bool Empty => Tiles == 0;
    /// <summary>Roads, offices or a large patch of standing forest: worth a confirmation before it goes.</summary>
    internal bool Risky => Roads.Length > 0 || Offices.Length > 0 || Timber >= 20;
}

/// <summary>Demolishes a rectangle at once (no undo): trees go to a stack beside the area, roads and trails are cut.</summary>
internal sealed record BulldozeCommand(int Start, int End, BulldozeFilter Filter) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => throw new NotSupportedException("Queue bulldozing through the world command queue.");
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.Bulldoze, Start, End, (int)Filter, 0, false);
}

partial class SimulationWorld
{
    public void QueueBulldoze(int start, int end, BulldozeFilter filter) => Enqueue(new BulldozeCommand(start, end, filter));

    public BulldozePlan PlanBulldoze(int start, int end, BulldozeFilter filter)
    {
        var area = new int[TerrainMap.MaximumAreaTiles];
        int count = map.IsValidTileId(start) && map.IsValidTileId(end) ? map.GetTileRectangle(start, end, area) : 0;
        var tiles = area.AsSpan(0, count).ToArray();
        var l = Logistics;
        var trees = new List<int>(); var roads = new List<int>(); var trails = new List<int>(); var stacks = new List<int>();
        var offices = new HashSet<ForestryOffice>();
        int mills = 0, depots = 0, full = 0, busy = 0;
        float timber = 0;
        var seenMills = new HashSet<object>(); var seenDepots = new HashSet<object>(); var seenBusy = new HashSet<ForestryOffice>();
        foreach (int id in tiles) {
            if (filter.HasFlag(BulldozeFilter.Trees) && forest.HasPhysicalObjects(id)) {
                trees.Add(id);
                if (forest.IndividualTrees.TryGet(id, out var patch))
                    for (int i = 0; i < patch.Count; i++) timber += ForestTree.Volume(patch.Trees[i].At(forest.ForestYear));
            }
            if (filter.HasFlag(BulldozeFilter.Roads) && map.IsRoadTile(id)) roads.Add(id);
            if (filter.HasFlag(BulldozeFilter.SkidTrails) && map.IsSkidTrail(id)) trails.Add(id);
            if (l.StackAt(id) is { } stack) {
                if (stack.Volume > 0) full++;
                else if (filter.HasFlag(BulldozeFilter.Stacks)) stacks.Add(id);
            }
            if (l.OfficeAt(id) is { } office) {
                if (office.Foresters.Any(f => f.Phase != ForesterPhase.Parked)) { if (seenBusy.Add(office)) busy++; }
                else if (filter.HasFlag(BulldozeFilter.Offices)) offices.Add(office);
            }
            if (l.MillAt(id) is { } mill && seenMills.Add(mill)) mills++;
            if (l.Depots.Find(d => Array.IndexOf(d.Footprint, id) >= 0) is { } depot && seenDepots.Add(depot)) depots++;
        }
        var plan = new BulldozePlan(tiles, trees.ToArray(), roads.ToArray(), trails.ToArray(), stacks.ToArray(), offices.ToArray(),
            timber, mills, depots, full, busy, 0);
        return plan with { Cost = plan.Tiles * Tuning[Tune.BulldozeCostPerTile] };
    }

    private IEnumerable<int> BulldozeWork(int start, int end, BulldozeFilter filter)
    {
        var plan = PlanBulldoze(start, end, filter);
        if (plan.Empty) { Logistics.Status = "A kijelölésen nincs mit lebontani."; yield break; }
        if (!CanAfford(plan.Cost)) { Logistics.Status = Economy.NoFunds; yield break; }
        var notes = new List<string>();
        // Trees first: their wood needs a landing beside the area, like road construction.
        if (plan.Trees.Length > 0) {
            var landing = new WorkResult<int> { Value = -1 };
            foreach (int unit in Logistics.ConstructionLandingWork(plan.Area, landing)) yield return unit;
            bool wood = plan.Trees.Any(t => forest.AvailableTimber(t) > 0 || forest.IndividualTrees.TryGet(t, out var p) && (p.Count > 0 || p.DeadTrees?.Count > 0 || p.Logs?.Count > 0));
            if (wood && landing.Value < 0) {
                Logistics.Status = "A kivágott fának nincs szabad saranghely a terület mellett. Hagyj szabad, járható csempét a szélén.";
                yield break;
            }
            var clear = plan.Trees.ToList();
            if (wood && Logistics.StackAt(landing.Value) == null && forest.HasPhysicalObjects(landing.Value)) clear.Add(landing.Value);
            var cleared = new WorkResult<ForestClearance[]>();
            foreach (int unit in forest.ClearForConstructionWork(clear.ToArray(), cleared)) yield return unit;
            float recovered = 0;
            foreach (var item in cleared.Value) { Logistics.StoreConstructionTimber(landing.Value, item); recovered += item.Volume; yield return 1; }
            notes.Add(recovered > 0 ? $"{plan.Trees.Length} csempe erdő, {recovered:F1} m³ fa a #{landing.Value} sarangon" : $"{plan.Trees.Length} csempe tisztítva");
        }
        if (plan.Roads.Length > 0) {
            var changed = new WorkResult<int[]>();
            foreach (int unit in map.ClearRoadTilesWork(plan.Roads, changed)) yield return unit;
            foreach (int id in changed.Value) { roadMaintenance.Remove(id); yield return 1; }
            notes.Add($"{changed.Value.Length} útcsempe");
        }
        if (plan.SkidTrails.Length > 0) {
            foreach (int id in plan.SkidTrails) { map.RemoveSkidTrail(id); yield return 1; }
            notes.Add($"{plan.SkidTrails.Length} közelítő nyom");
        }
        int stacksGone = 0;
        foreach (int id in plan.Stacks) { if (Logistics.RemoveStack(id)) stacksGone++; yield return 1; }
        if (stacksGone > 0) notes.Add($"{stacksGone} üres sarang");
        foreach (var office in plan.Offices) {
            int dropped = Logistics.RemoveOffice(office);
            notes.Add(dropped > 0 ? $"{office.Name} ({dropped} várakozó munka törölve)" : office.Name);
            yield return 1;
        }
        foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile, map.AreNetworkNeighbours)) yield return unit;
        Expenses += plan.Cost;
        var kept = new List<string>();
        if (plan.KeptMills > 0) kept.Add("üzemet");
        if (plan.KeptDepots > 0) kept.Add("telephelyet");
        if (plan.KeptFullStacks > 0) kept.Add("teli sarangot");
        if (plan.KeptBusyOffices > 0) kept.Add("terepen dolgozó erdészetet");
        Logistics.Status = $"Bontás · {string.Join(", ", notes)} · {plan.Cost:N0} eFt" + (kept.Count > 0 ? $". Nem bontható: {string.Join(", ", kept)}." : ".");
        if (map.TryGetTileCenter(plan.Area[plan.Area.Length / 2], out var position)) effects.Spawn(WorldEffectKind.TerrainChanged, position);
    }
}

internal sealed partial class ForestryLogistics
{
    /// <summary>Takes an idle office down; its waiting jobs are dropped. Returns how many jobs went with it.</summary>
    internal int RemoveOffice(ForestryOffice office)
    {
        if (!Offices.Contains(office) || office.Foresters.Any(f => f.Phase != ForesterPhase.Parked)) return 0;
        int dropped = ForesterJobs.RemoveAll(j => j.OfficeId == office.Id);
        Offices.Remove(office);
        terrain.ClearBuildingFootprint(office.Footprint);
        OfficeRevision++;
        return dropped;
    }
}
