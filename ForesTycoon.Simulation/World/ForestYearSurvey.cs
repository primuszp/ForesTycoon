using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Ecology;

namespace ForesTycoon;

internal enum ForestJob { Dispatch, Fighting, BuyEngine, Repair, Connect, Depot, Define, Mark, Haul, Plant, Tend, Maintain, Transport, Grow }
internal readonly record struct ForestTask(ForestJob Job, int Tile = -1, int Truck = -1);
internal readonly record struct WorkSeason(bool Open, int NextMonth);

/// <summary>Read-only advice. The world commands recheck the selected order when the player confirms.</summary>
internal sealed record ForestYearSurvey(WorkSeason Plant, WorkSeason Care, WorkSeason Fell, ForestTask Next,
    ForestTask? Other, int Roads, int Maintained, int Disconnected, int IsolatedTile, int WorstRoad, double Condition)
{
    internal static IEnumerable<int> ReadWork(SimulationWorld world, WorkResult<ForestYearSurvey> result)
    {
        var forest = world.Forest;
        var l = world.Logistics;
        var map = world.Map;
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
        var fell = Season("forest.fellSeason", seasonal);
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

        int mark = -1, sow = -1, tend = -1, haul = -1, isolated = -1, active = -1;
        for (int p = 0; p < l.Compartments.Count; p++) {
            var parcel = l.Compartments[p];
            bool served = true;
            foreach (int tile in parcel.Tiles) {
                yield return 1;
                if (!access.Serves(tile)) {
                    served = false;
                    if (isolated < 0) isolated = tile;
                    continue;
                }
                if (l.DesignatedTimber(tile) > 0) {
                    if (l.Machines.Exists(m => m.SourceCompartment == parcel.Number && m.Haul != null && l.HaulInService(m.Haul)))
                        active = tile;
                    else if (haul < 0) haul = tile;
                    continue;
                }
                if (plant.Open && sow < 0 && forest.PlantingObstacle(tile) == ForestryActionResult.None) sow = tile;
                if (!forest.IndividualTrees.TryGet(tile, out var patch)) continue;
                bool due = care.Open && tend < 0 && forest.CareDue(tile, out _);
                bool ready = fell.Open && mark < 0 && l.CanDesignate(tile, out _);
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

        var jobs = new List<ForestTask>();
        var fire = world.Disasters;
        double minimum = world.Tuning[Tune.MinimumServiceCondition];
        bool broken = worst >= 0 && condition < minimum;
        if (fire.Fires.Count > 0) {
            int tile = fire.Fires.Keys.First();
            var crew = fire.Trucks.FirstOrDefault(t => t.Phase is FireTruckPhase.Driving or FireTruckPhase.Fighting);
            if (crew != null) {
                jobs.Add(crew.Phase == FireTruckPhase.Driving && crew.Path.Length == 0
                    ? broken ? new(ForestJob.Repair, worst) : new(ForestJob.Connect, crew.Target)
                    : new(ForestJob.Fighting, crew.Target, crew.Id));
            } else if (fire.Trucks.Count == 0 && l.Depots.Count > 0) jobs.Add(new(ForestJob.BuyEngine, l.Depots[0].TileId));
            else if (l.Depots.Count > 0) {
                foreach (var engine in fire.Trucks.Where(t => t.Phase == FireTruckPhase.Parked)) {
                    var route = new WorkResult<(int Target, int[] Path)>();
                    foreach (int unit in fire.FirePathWork(engine.Tile, -1, route)) yield return unit;
                    if (route.Value.Path == null) continue;
                    jobs.Add(new(ForestJob.Dispatch, route.Value.Target, engine.Id));
                    break;
                }
                if (jobs.Count == 0) jobs.Add(broken ? new(ForestJob.Repair, worst) : new(ForestJob.Connect, tile));
            }
        }
        if (l.Depots.Count == 0) jobs.Add(new(ForestJob.Depot));
        if (broken && !jobs.Any(j => j.Job == ForestJob.Repair)) jobs.Add(new(ForestJob.Repair, worst));
        if (haul >= 0) jobs.Add(new(ForestJob.Haul, haul));
        if (mark >= 0) jobs.Add(new(ForestJob.Mark, mark));
        if (tend >= 0) jobs.Add(new(ForestJob.Tend, tend));
        if (sow >= 0) jobs.Add(new(ForestJob.Plant, sow));
        if (isolated >= 0 && !jobs.Any(j => j.Job == ForestJob.Connect)) jobs.Add(new(ForestJob.Connect, isolated));
        if (l.Compartments.Count == 0) jobs.Add(new(ForestJob.Define));
        if (active >= 0 || l.Trucks.Any(t => t.Phase == TruckPhase.Working)) jobs.Add(new(ForestJob.Transport, active));
        if (unmaintained >= 0) jobs.Add(new(ForestJob.Maintain, unmaintained));
        if (jobs.Count == 0) jobs.Add(new(ForestJob.Grow));
        result.Value = new(plant, care, fell, jobs[0], jobs.Count > 1 ? jobs[1] : null, map.RoadCount,
            world.MaintainedRoadCount, disconnected, isolated, worst, condition);
    }
}
