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
    Mills = 32,
    Depots = 64,
    Rails = 128,
    GameFixtures = 256,
    All = Trees | Roads | SkidTrails | Stacks | Offices | Mills | Depots | Rails | GameFixtures
}

/// <summary>What one bulldozer stroke would remove.</summary>
internal sealed record BulldozePlan(int[] Area, int[] Trees, int[] Roads, int[] SkidTrails, int[] Stacks, ForestryOffice[] Offices,
    Sawmill[] Mills, Depot[] Depots, int[] Rails, int[] GameFixtures, float Timber, float Stored, double Cost)
{
    internal int Tiles => Trees.Concat(Roads).Concat(SkidTrails).Concat(Stacks).Concat(Rails).Concat(GameFixtures).Concat(Offices.SelectMany(o => o.Footprint))
        .Concat(Mills.SelectMany(m => m.Footprint)).Concat(Depots.SelectMany(d => d.Footprint)).Distinct().Count();
    internal bool FacilityGone(int tile) => Stacks.Contains(tile) || Mills.Any(m => m.TileId == tile) || Depots.Any(d => d.TileId == tile);
    internal bool Cleared(int tile) => Roads.Contains(tile) || SkidTrails.Contains(tile);
    internal bool Empty => Tiles == 0;
    /// <summary>Roads, track, buildings, stored wood or a large patch of standing forest: worth a confirmation before it goes.</summary>
    internal bool Risky => Roads.Length + Rails.Length + Offices.Length + Mills.Length + Depots.Length > 0 || Stored > 0 || Timber >= 20;
}

/// <summary>Demolishes a rectangle at once (no undo): trees go to a stack beside the area, roads and trails are cut.</summary>
internal sealed record BulldozeCommand(int Start, int End, BulldozeFilter Filter) : IWorldCommand
{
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
        var offices = new HashSet<ForestryOffice>(); var mills = new HashSet<Sawmill>(); var depots = new HashSet<Depot>(); var rails = new List<int>(); var fixtures = new List<int>();
        float timber = 0, stored = 0;
        foreach (int id in tiles) {
            if (filter.HasFlag(BulldozeFilter.Trees) && forest.HasPhysicalObjects(id)) {
                trees.Add(id);
                if (forest.IndividualTrees.TryGet(id, out var patch))
                    for (int i = 0; i < patch.Count; i++) timber += ForestTree.Volume(patch.Trees[i].At(forest.ForestYear));
            }
            if (filter.HasFlag(BulldozeFilter.Roads) && map.IsRoadTile(id) && !map.IsLaneTile(id)) roads.Add(id); // a plant's lane goes with the plant
            if (filter.HasFlag(BulldozeFilter.SkidTrails) && map.IsSkidTrail(id)) trails.Add(id);
            if (filter.HasFlag(BulldozeFilter.Stacks) && l.StackAt(id) is { } stack) { stacks.Add(id); stored += stack.Volume; }
            if (filter.HasFlag(BulldozeFilter.Offices) && l.OfficeAt(id) is { } office) offices.Add(office);
            if (filter.HasFlag(BulldozeFilter.Mills) && l.MillAt(id) is { } mill) mills.Add(mill);
            if (filter.HasFlag(BulldozeFilter.Depots) && l.DepotAt(id) is { } depot) depots.Add(depot);
            if (filter.HasFlag(BulldozeFilter.Rails) && map.IsRail(id)) rails.Add(id);
            if (filter.HasFlag(BulldozeFilter.GameFixtures) && l.GameFixtures.ContainsKey(id)) fixtures.Add(id);
        }
        var plan = new BulldozePlan(tiles, trees.ToArray(), roads.ToArray(), trails.ToArray(), stacks.ToArray(), offices.ToArray(),
            mills.ToArray(), depots.ToArray(), rails.ToArray(), fixtures.ToArray(), timber, stored, 0);
        return plan with { Cost = plan.Tiles * Tuning[Tune.BulldozeCostPerTile] };
    }

    private IEnumerable<int> BulldozeWork(int start, int end, BulldozeFilter filter)
    {
        var plan = PlanBulldoze(start, end, filter);
        if (plan.Empty) { Logistics.Status = "A kijelölésen nincs mit lebontani."; yield break; }
        if (plan.Roads.Any(BlocksPassingPlaceEdit)) { Logistics.Status = "A kitérő foglalt."; yield break; }
        // The first hall is free and brings the starting fleet; the foreign mill cannot be founded again.
        if (Career != null && plan.Depots.Any() && Logistics.Depots.All(d => d.Estate != Logistics.Acting.Number || d.Hall != null || plan.Depots.Contains(d))) { Logistics.Status = "Az utolsó telephelyedet nem bonthatod le. Előbb építs másikat."; yield break; }
        if (Career != null && plan.Mills.Any(m => m.Kind == ForestIndustry.EstateSawmill)) { Logistics.Status = "Ez az idegen fűrészmalom nem a tiéd, nem bonthatod le."; yield break; }
        if (Logistics.DepotsInUse(plan.Depots) is { } inUse) { Logistics.Status = inUse; yield break; }
        if (!CanAfford(plan.Cost)) { Logistics.Status = Economy.NoFunds; yield break; }
        if (Logistics.CutTracks(plan.Rails.ToHashSet(), plan.FacilityGone) == null) {
            Logistics.Status = "Ez a bontás túl sok darabra vágná a sínhálózatot. Bontsd kisebb részletekben."; yield break;
        }
        var notes = new List<string>();
        // Wood that loses its place needs a landing beside the area, like road construction.
        var landing = new WorkResult<int> { Value = -1 };
        foreach (int unit in Logistics.ConstructionLandingWork(plan.Area, landing)) yield return unit;
        if (plan.Stored > 0 && landing.Value < 0) {
            Logistics.Status = "A sarang fájának nincs szabad hely a terület mellett. Hagyj szabad, járható csempét a szélén.";
            yield break;
        }
        if (plan.Trees.Length > 0) {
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
        if (Career != null) foreach (var mill in plan.Mills) {
            if (mill.Kind == ForestIndustry.Sawmill) Career.Sawn += mill.Shipped;
            else if (mill.Kind == ForestIndustry.PaperMill) Career.Paper += mill.Shipped;
        }
        foreach (int unit in Logistics.DemolishWork(plan, landing.Value)) yield return unit;
        if (landing.Value >= 0 && Logistics.StackAt(landing.Value) != null && forest.HasPhysicalObjects(landing.Value))
        {
            var cleared = new WorkResult<ForestClearance[]>();
            foreach (int unit in forest.ClearForConstructionWork([landing.Value], cleared)) yield return unit;
            foreach (var item in cleared.Value) { Logistics.StoreConstructionTimber(landing.Value, item); yield return 1; }
        }
        foreach (var depot in plan.Depots.Where(d => d.Hall == null)) disasters.LoseHome(depot, Logistics);
        if (plan.Rails.Length > 0) notes.Add($"{plan.Rails.Length} síncsempe");
        if (plan.Stacks.Length > 0) notes.Add($"{plan.Stacks.Length} sarang" + (plan.Stored > 0 ? $" ({plan.Stored:F1} m³ átrakva)" : ""));
        if (plan.GameFixtures.Length > 0) { Logistics.RemoveGameFixtures(plan.GameFixtures); notes.Add($"{plan.GameFixtures.Length} vadgazdálkodási létesítmény"); }
        if (plan.Mills.Length > 0) notes.Add($"{plan.Mills.Length} üzem");
        int halls = plan.Depots.Count(d => d.Hall == null);
        if (halls > 0) notes.Add($"{halls} telephely");
        if (plan.Depots.Length > halls) notes.Add($"{plan.Depots.Length - halls} parkoló");
        foreach (var office in plan.Offices) {
            int dropped = Logistics.RemoveOffice(office);
            notes.Add(dropped > 0 ? $"{office.Name} ({dropped} várakozó munka törölve)" : office.Name);
            yield return 1;
        }
        foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile)) yield return unit;
        if (plan.Roads.Length > 0 || plan.SkidTrails.Length > 0 && map.Roads.HasPassingPlaces)
            foreach (int unit in RefreshRoadLanesWork()) yield return unit;
        Expenses += plan.Cost;
        Logistics.Status = $"Bontás · {string.Join(", ", notes)} · {plan.Cost:N0} eFt.";
        if (map.TryGetTileCenter(plan.Area[plan.Area.Length / 2], out var position)) effects.Spawn(WorldEffectKind.TerrainChanged, position);
    }
}
