using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal readonly record struct ProcessorStem(ulong Id, float X, float Y, float Z, ForestSpecies Species, bool Standing = false,
    float Diameter = 0, double GripTime = 0, double FallRemaining = 0, float DirectionX = 1, float DirectionY = 0)
{
    internal const double ReachSeconds = 1.2, CloseSeconds = .45, CutSeconds = 2.2, FallSeconds = 1.7;
    internal const float GripHeight = .7f * WorldScale.MetresToWorld;
    internal Vector3 Point => new(X, Y, Z);
    internal PlanPoint Metres => new(X / WorldScale.MetresToWorld, Y / WorldScale.MetresToWorld);
}

partial class ForestryLogistics
{
    // Horizontal working reach from the processor's reference axle, in physical metres.
    internal const double ProcessorReach = 8;

    private IEnumerable<int> FindProcessorStemWork(ForestMachine machine, HarvestSite site, WorkResult<ProcessorStem?> result)
    {
        if (!forest.IndividualTrees.TryGet(machine.Tile, out var patch)) yield break;
        var tile = terrain.Tiles[machine.Tile];
        terrain.TryGetTileCenter(machine.Tile, out var centre);
        var origin = machine.Kinematics?.Units[0].Axle ?? new PlanPoint(centre.X / WorldScale.MetresToWorld, centre.Y / WorldScale.MetresToWorld);
        // A cut stem already exists in the ground inventory while its owner is still lowering it.
        HashSet<ulong> busy = null;
        foreach (var other in Machines) {
            if (other == machine || other.State != ForestMachineState.Felling ||
                other.ProcessorStem is not { Id: > 0 } stem || other.Tile != machine.Tile || other.Upkeep.Broken) continue;
            (busy ??= new()).Add(stem.Id);
        }
        double best = double.PositiveInfinity;
        bool Consider(ulong id, Vector3 point, ForestSpecies species, float diameter = 0, bool standing = false, Vector2 direction = default)
        {
            if (busy?.Contains(id) == true) return false;
            if (direction == default) direction = Vector2.UnitX;
            var target = new ProcessorStem(id, point.X, point.Y, point.Z, species, standing, diameter,
                DirectionX: direction.X, DirectionY: direction.Y);
            if (machine.ProcessorStem is { } current && current.Id == id) {
                result.Value = target with { GripTime = current.GripTime, FallRemaining = current.FallRemaining };
                return true;
            }
            var delta = new PlanPoint(point.X / WorldScale.MetresToWorld, point.Y / WorldScale.MetresToWorld) - origin;
            double distance = delta.Dot(delta);
            if (distance < best || distance == best && id < result.Value?.Id) {
                result.Value = target;
                best = distance;
            }
            return false;
        }

        // Collect available shortwood before felling another tree. Marks constrain living trees.
        if (patch.Logs != null) foreach (var log in patch.Logs) {
            yield return 1;
            var butt = terrain.GroundLogButt(tile, log, out var direction, out _);
            if (Consider(log.Tree.Id, butt, log.Tree.Species, log.Tree.Dimensions.Diameter, direction: direction)) yield break;
        }
        if (patch.UnattributedTimber > 0) Consider(0, centre, ForestSpecies.None);
        if (result.Value.HasValue || Tuning[Tune.SeasonalForestry] >= .5 && !CampOpen(site)) yield break;
        for (int i = 0; i < patch.Count; i++) {
            yield return 1;
            var tree = patch.Trees[i];
            if (site.MarkedTrees != null && !site.MarkedTrees.Contains(tree.Id) || !forest.CanFell(tree)) continue;
            TerrainMap.SurfacePoint(tile, tree.U, tree.V, out float x, out float y, out float z);
            if (Consider(tree.Id, new(x, y, z + ProcessorStem.GripHeight), tree.Species,
                tree.At(forest.ForestYear).Diameter, standing: true)) yield break;
        }
    }

    internal string FellingSeason(bool thinning) =>
        thinning && Tuning[Tune.ForestWorkReach] > 0 ? "forest.careSeason" : "forest.fellSeason";

    internal bool CampOpen(HarvestSite site)
    {
        var calendar = new ForestWorkCalendar(forest.ForestYear);
        bool fed = site.LastFedDay == calendar.Day || site.Food >= (int)Gameplay.Evaluate("forest.campRation");
        return calendar.Allows(Gameplay, FellingSeason(site.Thinning)) &&
            Gameplay.Evaluate("forest.campShift", calendar.EvenShift ? 1 : 0, fed ? 1 : 0) >= .5;
    }

    private void ConsumeCampRation(HarvestSite site)
    {
        long day = new ForestWorkCalendar(forest.ForestYear).Day;
        int ration = (int)Gameplay.Evaluate("forest.campRation");
        if (site.LastFedDay == day || site.Food < ration) return;
        site.Food -= ration;
        site.LastFedDay = day;
    }

    private bool ReachProcessorStem(ForestMachine machine, ProcessorStem target, double dt)
    {
        const double scale = WorldScale.MetresToWorld;
        var at = target.Metres;
        if (machine.SteeringDriver == null) {
            terrain.TryGetTileCenter(machine.Tile, out var centre);
            var axle = new PlanPoint(centre.X / scale, centre.Y / scale);
            var to = at - axle;
            machine.SteeringDriver = new(new VehicleKinematics(VehicleGeometryProfiles.Machine(machine.Tuning, machine.Kind),
                axle, Math.Atan2(to.Y, to.X)));
            machine.PreviousRigPose = machine.Kinematics.CapturePresentation();
        }
        var start = machine.Kinematics.Units[0].Axle;
        var offset = at - start;
        double length = offset.Length;
        if (length <= ProcessorReach) return true;
        if (machine.ProcessorStem?.Id != target.Id || machine.SteeringDriver.Leg != (long)target.Id)
            machine.SteeringDriver.NewLeg((long)target.Id);
        double metresPerSecond = machine.Rule("machine.speed", dt) * terrain.TileWidth / scale;
        machine.Kinematics.MoveOnTrack(start + offset * (Math.Min(length, metresPerSecond * dt) / length));
        return (at - machine.Kinematics.Units[0].Axle).Length <= ProcessorReach;
    }
}
