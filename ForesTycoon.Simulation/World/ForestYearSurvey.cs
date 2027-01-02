using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Ecology;

namespace ForesTycoon;

internal enum ForestJob { Dispatch, Fighting, Returning, BuyEngine, Repair, Connect, Depot, Define, Mark, Thin, Haul, Plant, Tend, Maintain, Transport, Grow }
internal readonly record struct ForestTask(ForestJob Job, int Tile = -1, int Truck = -1);
internal readonly record struct WorkSeason(bool Open, int NextMonth);

/// <summary>Read-only advice. The world commands recheck the selected order when the player confirms.</summary>
internal sealed record ForestYearSurvey(WorkSeason Plant, WorkSeason Care, WorkSeason Thin, WorkSeason Fell, ForestTask Next,
    ForestTask? Other, int Roads, int Maintained, int Disconnected, int IsolatedTile, int WorstRoad, double Condition)
{
    private IReadOnlyList<ForestTask> Jobs { get; init; } = Array.Empty<ForestTask>();

    // A goal opens the relevant tool. Never reuse the first card blindly, as it can dispatch a truck.
    internal ForestTask? GoalAction(string metric)
    {
        foreach (var task in Jobs) {
            bool matches = metric switch {
                MissionGoal.Plant => task.Job == ForestJob.Plant,
                MissionGoal.Tend => task.Job == ForestJob.Tend,
                MissionGoal.Access => task.Job is ForestJob.Depot or ForestJob.Repair or ForestJob.Connect or ForestJob.Maintain,
                MissionGoal.Deliver => task.Job is ForestJob.Haul or ForestJob.Mark or ForestJob.Thin or ForestJob.Transport,
                _ => false
            };
            if (matches) return task;
        }
        return null;
    }

    internal static (WorkSeason Plant, WorkSeason Care, WorkSeason Thin, WorkSeason Fell) Seasons(SimulationWorld world)
    {
        var forest = world.Forest;
        var l = world.Logistics;
        var calendar = new ForestWorkCalendar(forest.ForestYear);
        bool seasonal = world.Tuning[Tune.SeasonalForestry] >= .5;
        WorkSeason Season(string hook, bool timed)
        {
            if (!timed || calendar.Allows(forest.Gameplay, hook)) return new(true, calendar.Month);
            for (int i = 1; i < 12; i++) {
                int m = (calendar.Month - 1 + i) % 12 + 1;
                if (forest.Gameplay.Evaluate(hook, m) >= .5) return new(false, m);
            }
            return new(false, 0);
        }
        var plant = Season("forest.plantSeason", seasonal);
        var care = Season("forest.careSeason", true);
        var thin = Season(l.FellingSeason(true), seasonal);
        var fell = Season(l.FellingSeason(false), seasonal);
        return (plant, care, thin, fell);
    }

    internal static IEnumerable<int> ReadWork(SimulationWorld world, WorkResult<ForestYearSurvey> result)
    {
        var forest = world.Forest;
        var l = world.Logistics;
        var map = world.Map;
        var (plant, care, thin, fell) = Seasons(world);
        var access = new ForestAccess(world);
        foreach (int unit in access.SurveyWork()) yield return unit;
        int worst = -1, unmaintained = -1, disconnected = 0;
        double condition = 1;
        foreach (int road in map.RoadTiles) {
            double value = map.GetRoadCondition(road);
            if (value < condition || value == condition && (worst < 0 || road < worst)) { condition = value; worst = road; }
            if (!world.IsMaintainedRoad(road) && (unmaintained < 0 || road < unmaintained)) unmaintained = road;
            yield return 1;
        }

        var occupied = new HashSet<int>();
        if (fell.Open || thin.Open)
            foreach (int unit in l.CollectOccupiedWork(occupied, null)) yield return unit;
        var sources = new HashSet<int>();
        int mark = -1, thinTile = -1, sow = -1, tend = -1, haul = -1, isolated = -1, active = -1;
        for (int p = 0; p < l.Compartments.Count; p++) {
            var parcel = l.Compartments[p];
            var treatment = l.TreatmentAt(parcel.Tiles[0]);
            bool resting = treatment.ContinuousCover && forest.ForestYear < l.NextSelection(parcel);
            bool inService = l.OwnMachines.Exists(m => m.SourceCompartment == parcel.Number && l.HaulInService(m.Haul));
            bool served = true;
            foreach (int tile in parcel.Tiles) {
                yield return 1;
                if (!access.Serves(tile)) {
                    served = false;
                    if (isolated < 0) isolated = tile;
                    continue;
                }
                if (l.SiteAt(tile) is { } site && forest.AvailableTimber(tile, site.MarkedTrees) > 0) {
                    if (inService) active = tile;
                    else if ((site.Thinning ? thin : fell).Open ||
                        forest.IndividualTrees.TryGet(tile, out var cut) && cut.Depot > 0) sources.Add(tile);
                    continue;
                }
                if (plant.Open && sow < 0 && forest.CanPlantAnySpecies(tile)) sow = tile;
                if (!forest.IndividualTrees.TryGet(tile, out var patch)) continue;
                bool due = care.Open && tend < 0 && forest.CareDue(tile, out _);
                bool ready = fell.Open && mark < 0 && !treatment.ContinuousCover;
                bool canThin = thin.Open && thinTile < 0 && !resting && (!fell.Open || treatment.ContinuousCover);
                if ((ready || canThin) && (occupied.Contains(tile) || !l.CanDesignate(tile, out _))) ready = canThin = false;
                if (canThin) {
                    var marks = new HashSet<ulong>();
                    foreach (int unit in l.MarkThinningWork(tile, treatment.Percent, marks, new())) yield return unit;
                    if (marks.Count > 0) thinTile = tile;
                }
                if (!ready && !due) continue;
                for (int i = 0; i < patch.Count; i++) {
                    yield return 1;
                    if (due && forest.TryGetPlantation(tile, out var planting) && planting.Contains(patch.Trees[i])) tend = tile;
                    if (ready && forest.CanFell(patch.Trees[i])) mark = tile;
                    if ((!ready || mark >= 0) && (!due || tend >= 0)) break;
                }
            }
            if (!served) disconnected++;
        }

        // The processor needs a continuous driving route. Planting range is not a vehicle path.
        var machines = l.OwnMachines;
        for (int i = 0; sources.Count > 0 && i < machines.Count; i++) {
            var machine = machines[i];
            if (machine.Kind != ForestMachineKind.Harvester) continue;
            var path = new WorkResult<int[]>();
            foreach (int unit in l.FindHaulSourceWork(machine, sources, path)) yield return unit;
            if (path.Value == null) continue;
            haul = path.Value[^1];
            break;
        }
        var jobs = new List<ForestTask>();
        bool broken = worst >= 0 && condition < world.Tuning[Tune.MinimumServiceCondition];
        foreach (int unit in FireAdviceWork(world, broken ? worst : -1, jobs)) yield return unit;
        if (l.OwnDepots.Count == 0) jobs.Add(new(ForestJob.Depot));
        if (broken && !jobs.Any(j => j.Job == ForestJob.Repair)) jobs.Add(new(ForestJob.Repair, worst));
        if (haul >= 0) jobs.Add(new(ForestJob.Haul, haul));
        if (mark >= 0) jobs.Add(new(ForestJob.Mark, mark));
        if (tend >= 0) jobs.Add(new(ForestJob.Tend, tend));
        if (thinTile >= 0) jobs.Add(new(ForestJob.Thin, thinTile));
        if (sow >= 0) jobs.Add(new(ForestJob.Plant, sow));
        if (haul < 0 && sources.Count > 0 && !jobs.Any(j => j.Job == ForestJob.Connect))
            jobs.Add(new(ForestJob.Connect, sources.First()));
        if (isolated >= 0 && !jobs.Any(j => j.Job == ForestJob.Connect)) jobs.Add(new(ForestJob.Connect, isolated));
        if (l.Compartments.Count == 0) jobs.Add(new(ForestJob.Define));
        if (active >= 0 || l.OwnTrucks.Any(t => t.Phase == TruckPhase.Working)) jobs.Add(new(ForestJob.Transport, active));
        if (unmaintained >= 0) jobs.Add(new(ForestJob.Maintain, unmaintained));
        if (jobs.Count == 0) jobs.Add(new(ForestJob.Grow));
        result.Value = new(plant, care, thin, fell, jobs[0], jobs.Count > 1 ? jobs[1] : null, map.RoadCount,
            world.MaintainedRoadCount, disconnected, isolated, worst, condition) { Jobs = jobs };
    }

    private static IEnumerable<int> FireAdviceWork(SimulationWorld world, int repair, List<ForestTask> jobs)
    {
        var fire = world.Disasters;
        ForestTask Link(int tile, int id = -1) =>
            repair >= 0 ? new(ForestJob.Repair, repair, id) : new(ForestJob.Connect, tile, id);
        var stranded = fire.Trucks.FirstOrDefault(t => t.Phase == FireTruckPhase.Returning && t.Path.Length == 0);
        if (fire.Fires.Count == 0) {
            if (stranded != null) jobs.Add(Link(stranded.Tile, stranded.Id));
            yield break;
        }
        if (world.Logistics.OwnDepots.Count == 0) yield break;
        if (fire.Trucks.Count == 0) {
            jobs.Add(new(ForestJob.BuyEngine, world.Logistics.OwnDepots[0].TileId));
            yield break;
        }

        var covered = new HashSet<int>();
        double reach = world.Tuning[Tune.FireTruckReach] + .5;
        foreach (var truck in fire.Trucks) {
            if (truck.Phase == FireTruckPhase.Driving && truck.Path.Length > 0) covered.Add(truck.Target);
            if (truck.Phase == FireTruckPhase.Fighting)
                foreach (int tile in fire.Fires.Keys)
                    if (fire.TileDistance(truck.Tile, tile) <= reach) covered.Add(tile);
        }
        // A vehicle can be purchased while a long route search is paused between frames.
        var parked = fire.Trucks.Where(t => t.Phase == FireTruckPhase.Parked).ToArray();
        int unserved = fire.Fires.Keys.FirstOrDefault(t => !covered.Contains(t), -1);
        if (unserved >= 0) {
            foreach (var engine in parked) {
                var route = new WorkResult<(int Target, int[] Path)>();
                foreach (int unit in fire.FirePathWork(engine.Tile, -1, route, covered)) yield return unit;
                if (route.Value.Path == null) continue;
                jobs.Add(new(ForestJob.Dispatch, route.Value.Target, engine.Id));
                yield break;
            }
        }
        var blocked = fire.Trucks.FirstOrDefault(t => t.Phase == FireTruckPhase.Driving && t.Path.Length == 0);
        var crew = fire.Trucks.FirstOrDefault(t => t.Phase is FireTruckPhase.Driving or FireTruckPhase.Fighting);
        if (blocked != null) jobs.Add(Link(blocked.Target, blocked.Id));
        else if (stranded != null) jobs.Add(Link(stranded.Tile, stranded.Id));
        else if (crew != null) jobs.Add(new(ForestJob.Fighting, crew.Target, crew.Id));
        else if (parked.Length == 0 && fire.Trucks.FirstOrDefault(t => t.Phase == FireTruckPhase.Returning) is { } returning)
            jobs.Add(new(ForestJob.Returning, returning.Tile, returning.Id));
        else if (unserved >= 0) jobs.Add(Link(unserved));
    }
}
