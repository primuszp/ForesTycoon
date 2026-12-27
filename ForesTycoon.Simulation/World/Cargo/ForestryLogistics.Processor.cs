using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal readonly record struct ProcessorStem(ulong Id, float X, float Y, float Z, ForestSpecies Species, bool Standing = false,
    float Diameter = 0, double GripTime = 0, double FallRemaining = 0, float DirectionX = 1, float DirectionY = 0)
{
    internal const double ReachSeconds = 1.2, CloseSeconds = .45, CutSeconds = 2.2, FallSeconds = 2.4;
    /// <summary>Preferred felling direction, turned left from straight ahead (radians).</summary>
    internal const float SideFall = 1.2f;
    internal const float GripHeight = .7f * WorldScale.MetresToWorld;
    internal bool HeldAfterCut => !Standing && GripTime >= CutSeconds;
    internal Vector3 Point => new(X, Y, Z);
    internal PlanPoint Metres => new(X / WorldScale.MetresToWorld, Y / WorldScale.MetresToWorld);
}

// Position of a batch on the forest floor. Only the grapple changes its lift.
internal readonly record struct GroundBundle(float X, float Y, float Yaw, float Lift = 0)
{
    internal const float Seconds = 1.8f;
    internal Matrix4 Rest(TerrainMap map) =>
        TimberFrames.Surface(map, new(X, Y), new(MathF.Cos(Yaw), MathF.Sin(Yaw)), 2.5f * WorldScale.MetresToWorld);
}

partial class ForestryLogistics
{
    internal Matrix4? RestingBundle(ForestMachine machine) => machine.Bundle?.Rest(terrain);

    private GroundBundle SetDown(ForestMachine machine, bool beside, float lift)
    {
        var front = TimberFrames.For(terrain, machine, default).Front;
        var centre = Vector3.TransformPosition((beside ? new Vector3(-1.2f, -2.9f, 0) :
            new Vector3(TimberHandlingPose.CarryCentre, 0, 0)) * WorldScale.MetresToWorld, front);
        return new(centre.X, centre.Y, MathF.Atan2(front.Row0.Y, front.Row0.X), lift);
    }

    private bool LowerBundle(ForestMachine machine, bool beside, double dt)
    {
        if (machine.Cargo <= .0001f) return false;
        var rest = machine.Bundle ?? SetDown(machine, beside, 1);
        if (rest.Lift <= 0) return false;
        machine.Bundle = rest with { Lift = Math.Max(0, rest.Lift - (float)dt / GroundBundle.Seconds) };
        return true;
    }

    internal const float ProcessorFeedSpeed = 5; // metres per machine second
    // Horizontal working reach from the processor's reference axle, in physical metres.
    internal const double ProcessorReach = 8, ProcessorStandOff = 7;
    // The cut stem is carried upright to this distance ahead of the machine and laid down there (metres).
    // shortcut: straight in along the boom and no nearer, closer the stem meets the machine's own body; swing it sideways to the trail side if the carry has to read longer
    internal const double ProcessorWorkPlace = 6;

    private const double BoomHalfAngle = .85;

    internal static bool WithinBoomReach(PlanPoint offset, double yaw)
    {
        double angle = VehicleKinematics.Wrap(Math.Atan2(offset.Y, offset.X) - yaw);
        return offset.Length is >= ProcessorStandOff and <= ProcessorReach && Math.Abs(angle) <= BoomHalfAngle;
    }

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
            // Work from the current stance before driving on. Keep nearest-first
            // ordering within each set, including when a reposition is unavoidable.
            double distance = delta.Dot(delta);
            if (machine.Kinematics is { } rig && WithinBoomReach(delta, rig.Units[0].Yaw))
                distance -= ProcessorReach * ProcessorReach + 1;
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
        if (result.Value.HasValue) yield break;
        ulong started = StartedStem(machine);
        bool open = Tuning[Tune.SeasonalForestry] < .5 || CampOpen(site);
        if (!open && started == 0) yield break;
        for (int i = 0; i < patch.Count; i++) {
            yield return 1;
            var tree = patch.Trees[i];
            if (!open && tree.Id != started || site.MarkedTrees != null && !site.MarkedTrees.Contains(tree.Id) || !forest.CanFell(tree)) continue;
            TerrainMap.SurfacePoint(tile, tree.U, tree.V, out float x, out float y, out float z);
            if (Consider(tree.Id, new(x, y, z + ProcessorStem.GripHeight), tree.Species,
                tree.At(forest.ForestYear).Diameter, standing: true)) yield break;
        }
    }

    /// <summary>The standing tree this processor has begun: a shift gates only the start of a cut, a calendar day can be shorter than the cut itself.</summary>
    private static ulong StartedStem(ForestMachine machine) =>
        machine.State == ForestMachineState.Felling && machine.ProcessorStem is { Standing: true } stem ? stem.Id : 0;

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

    // Approach the open end of the current bay. The boom swings about its base,
    // with the saw in the plane of the arm and the chassis clear of the logs.
    private (PlanPoint Axle, double Yaw) ProcessorLanding(ForestMachine machine, int tile)
    {
        TimberFrames.StackPlace(terrain, tile, out var centre, out var along);
        terrain.TryGetTileCenter(tile, out var site);
        var normal = new Vector2(-along.Y, along.X);
        if (Vector2.Dot(normal, site.Xy - centre) < 0) normal = -normal;
        int index = Math.Min(125, ForwarderLoading.Count(StackAt(tile)?.Volume ?? 0));
        var slot = machine.LastPiece is { } piece && StackAt(tile) is { } target
            ? target.Seat(piece).Slot : ForwarderLoading.Slot(index, false);
        // Leave the expansion end free for the forwarder and for new bays.
        // Once the first bay is full, approach subsequent bays from their far end.
        float end = slot.X == 0 ? -1 : 1;
        var facing = (normal - along * (end * .08f)).Normalized();
        var profile = machine.Kinematics?.Profile ?? VehicleGeometryProfiles.Machine(machine.Tuning, machine.Kind, machine.Skidder);
        float offset = profile.Steering == SteeringGeometry.Axle ? (float)profile.FrontLength * .5f : 0;
        var axle = centre + (along * (slot.X + end * TimberHandlingPose.SwingRadius)
            + new Vector2(-along.Y, along.X) * slot.Y - facing * (TimberHandlingPose.Shoulder + offset)) * ToolScale;
        return (new PlanPoint(axle.X / WorldScale.MetresToWorld, axle.Y / WorldScale.MetresToWorld), Math.Atan2(facing.Y, facing.X));
    }

    // Beside the stack on the landing, never on the road: the crane swings between the pile and its own deck.
    private (PlanPoint Axle, double Yaw)? ForwarderLanding(ForestMachine machine, ForestMachineState work, double travel)
    {
        var stack = work == ForestMachineState.Loading ? machine.Source : StackAt(machine.Destination);
        if (stack == null) return null;
        int index = ForwarderLoading.Count(stack.Volume) - (work == ForestMachineState.Loading ? 1 : 0);
        bool loading = work == ForestMachineState.Loading;
        if ((loading ? stack.Top(machine.DestinationGrade) : machine.LastPiece) is { } log)
            index = stack.Seat(log, loading ? stack.TopIndex(machine.DestinationGrade) : -1).Index;
        var (at, heading) = TimberFrames.Dock(terrain, stack.Tile, Math.Clamp(index, 0, 125), new((float)Math.Cos(travel), (float)Math.Sin(travel)), machine.Skidder);
        return (new PlanPoint(at.X / WorldScale.MetresToWorld, at.Y / WorldScale.MetresToWorld), Math.Atan2(heading.Y, heading.X));
    }

    /// <summary>Line up beside the landing one tile early, leaving a straight approach for both bogies.</summary>
    private PlanPoint PullOver(ForestMachine machine)
    {
        int n = machine.Path.Length;
        if (n < 3 || machine.Kind != ForestMachineKind.Forwarder || machine.Goal is not (ForestMachineState.Loading or ForestMachineState.Unloading) ||
            machine.Path[n - 1] - machine.Path[n - 2] != machine.Path[n - 2] - machine.Path[n - 3]) return default;
        Vector2 last = DrivingCentre(machine.Path[n - 1]).Xy, along = (last - DrivingCentre(machine.Path[n - 2]).Xy).Normalized();
        if (ForwarderLanding(machine, machine.Goal, Math.Atan2(along.Y, along.X)) is not { } dock) return default;
        var aside = new Vector2((float)dock.Axle.X, (float)dock.Axle.Y) * WorldScale.MetresToWorld - last;
        aside -= along * Vector2.Dot(aside, along);
        return new PlanPoint(aside.X, aside.Y) * (1d / WorldScale.MetresToWorld);
    }

    private bool ReachProcessorStem(ForestMachine machine, ProcessorStem target, double dt)
    {
        const double scale = WorldScale.MetresToWorld;
        // The boom has already brought this tree to the processing position. Do not
        // reverse the carrier and drop the head to start a second pickup of the same tree.
        if (target.HeldAfterCut) return true;
        var at = target.Metres;
        if (machine.SteeringDriver == null) {
            terrain.TryGetTileCenter(machine.Tile, out var centre);
            var axle = new PlanPoint(centre.X / scale, centre.Y / scale);
            var to = at - axle;
            machine.SteeringDriver = new(new VehicleKinematics(VehicleGeometryProfiles.Machine(machine.Tuning, machine.Kind, machine.Skidder),
                axle, Math.Atan2(to.Y, to.X)));
            machine.PreviousRigPose = machine.Kinematics.CapturePresentation();
        }
        var start = machine.Kinematics.Units[0].Axle;
        var offset = at - start;
        double length = offset.Length;
        // A tree behind the cab or inside the wheelbase cannot be gripped safely.
        double facing = length > 1e-5 ? Math.Atan2(offset.Y, offset.X) : Math.Atan2(target.DirectionY, target.DirectionX);
        // A slewing boom reaches a tree in the forward sector without moving the base.
        if (WithinBoomReach(offset, machine.Kinematics.Units[0].Yaw)) return true;
        if (machine.ProcessorStem?.Id != target.Id || machine.SteeringDriver.Leg != (long)target.Id)
            machine.SteeringDriver.NewLeg((long)target.Id);
        double speed = machine.Rule("machine.speed", dt) * terrain.TileWidth / scale;
        // The standing place is the nearest point of the reach band on the line to the tree, facing it.
        return machine.SteeringDriver.Park(at - PlanPoint.Forward(facing) * Math.Clamp(length, ProcessorStandOff, ProcessorReach),
            facing, speed * dt, SettleTurn * dt, dt);
    }
}
