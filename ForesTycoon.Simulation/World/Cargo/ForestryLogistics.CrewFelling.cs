using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

// The faller: to the nearest marked tree in reach of the rope, down with it, along the stem taking its limbs off, and on.
// He works ahead of the machine and does not wait for it.
partial class ForestryLogistics
{
    internal const double FellSeconds = 9.2, LimbSeconds = 3.8;
    internal const int LimbPlaces = 3;
    // He kneels behind the tree, turned this far left of the way it falls, with the bar's length between them.
    internal const double FellerTurn = 35 * Math.PI / 180, FellerStand = .63, LimberStand = .4, LimbPace = .163;
    private const double LookAgainSeconds = 1, FallPatience = 10;

    /// <summary>The whole crew's time of one step. People go on working while their machine is on its way or broken down.</summary>
    private IEnumerable<int> UpdateCrewWork(ForestMachine machine, double dt)
    {
        // The rate of the hands; nobody walks faster for it.
        double hands = dt * Tuning[Tune.SkidderHandling] / OutdoorWorkTimeFactor(machine.Tile);
        foreach (int unit in UpdateFallerWork(machine, dt, hands)) yield return unit;
        UpdateBucker(machine, dt, hands);
    }

    /// <summary>Felled and limbed stems the machine can take from where it stands, not in anybody's hands.</summary>
    internal IEnumerable<StandTimber> ReadyStems(ForestMachine machine, List<StandTimber> timber) =>
        timber.Where(t => !t.Standing && t.Id != 0 && InRope(machine.Crew.Stand, t) && !InHand(machine, t.Id));

    private bool InHand(ForestMachine machine, ulong stem) =>
        Machines.Exists(m => m.Crew != null && (m.Crew.Faller.Stem == stem || m != machine && m.Crew.Choked.Exists(c => c.Id == stem)) ||
            m.ProcessorStem?.Id == stem);

    private IEnumerable<int> UpdateFallerWork(ForestMachine machine, double dt, double hands)
    {
        var man = machine.Crew.Faller;
        switch (man.Task) {
            case CrewTask.Idle:
                man.Time += dt;
                if (machine.HomeRequested || machine.Crew.Next >= 0 || man.Time < LookAgainSeconds) yield break;
                man.Time = 0;
                machine.Crew.NoTree = true;
                foreach (int unit in PickTreeWork(machine)) yield return unit;
                break;
            case CrewTask.Walk:
                if (man.Stem == 0 || man.Goal is not { } goal) break;
                man.Time += dt;
                if (Lying(man.Tile, man.Stem) is { } stem) {
                    // Along the felled stem to its next handhold.
                    var (at, yaw) = LimbPlace(man, stem);
                    if (!Walk(machine, man, at, dt)) break;
                    int round = man.Round; man.Begin(CrewTask.Limb); man.Round = round; man.At = at; man.Yaw = yaw;
                } else if (!IsStanding(man.Tile, man.Stem)) man.Begin(CrewTask.Idle);   // a machine or the storm was quicker
                else if (Walk(machine, man, goal, dt)) {
                    man.Begin(CrewTask.Fell); man.At = goal; man.Yaw = man.Angle - FellerTurn;
                }
                break;
            case CrewTask.Fell:
                if (!IsStanding(man.Tile, man.Stem)) { man.Begin(CrewTask.Idle); break; }
                if (man.Time < FellSeconds) { man.Time = Math.Min(FellSeconds, man.Time + hands); man.Round = man.Time < FellSeconds / 2 ? 0 : 1; break; }
                var tree = StandingTree(man.Tile, man.Stem);
                if (!FallIsSafe(TreeAt(man.Tile, tree), man.Angle, tree.At(forest.ForestYear).Height)) {
                    // The last strokes wait until the ground is clear. Somebody who stays there turns the tree another way.
                    if ((man.Blocked += dt) > FallPatience) man.Begin(CrewTask.Idle);
                    break;
                }
                var site = machine.Site; var cut = new WorkResult<bool>();
                foreach (int unit in forest.CutStemWork(man.Tile, man.Stem, null, (float)man.Angle, cut)) yield return unit;
                if (!cut.Value) break;   // the forest is being surveyed: the tree comes down in the next step
                if (Tuning[Tune.SeasonalForestry] >= .5) ConsumeCampRation(site);
                man.Begin(CrewTask.StandClear);
                break;
            case CrewTask.StandClear:
                if (Lying(man.Tile, man.Stem) is not { } fallen) { man.Begin(CrewTask.Idle); break; }
                if ((man.Time += dt) < ProcessorStem.FallSeconds) break;
                man.Begin(CrewTask.Walk);
                man.Goal = LimbPlace(man, fallen).At;
                break;
            case CrewTask.Limb:
                if (Lying(man.Tile, man.Stem) == null) { man.Begin(CrewTask.Idle); break; }
                man.Time += hands;
                man.At += PlanPoint.Forward(man.Yaw) * (LimbPace * hands);
                if (man.Time < LimbSeconds) break;
                int next = man.Round + 1;
                man.Begin(next < LimbPlaces ? CrewTask.Walk : CrewTask.Idle);
                if (next < LimbPlaces) { man.Round = next; man.Goal = man.At; }
                break;
        }
    }

    /// <summary>His place at one of the handholds along the crown half: beside the stem with it on his right, looking to the tip.</summary>
    private (PlanPoint At, double Yaw) LimbPlace(CrewMember man, GroundTimber stem)
    {
        var (butt, tip, _) = terrain.GroundLogPlacement(terrain.Tiles[man.Tile], stem);
        var from = Metres(butt); var along = Metres(tip) - from;
        double yaw = Math.Atan2(along.Y, along.X);
        return (from + along * (.55 + .17 * man.Round) + PlanPoint.Left(yaw) * LimberStand, yaw);
    }

    private GroundTimber? Lying(int tile, ulong stem)
    {
        if (!forest.IndividualTrees.TryGet(tile, out var patch) || patch.Logs == null) return null;
        int i = patch.Logs.FindIndex(l => l.Tree.Id == stem);
        return i < 0 ? null : patch.Logs[i];
    }

    private bool IsStanding(int tile, ulong stem) =>
        forest.IndividualTrees.TryGet(tile, out var patch) && Array.FindIndex(patch.Trees, 0, patch.Count, t => t.Id == stem) >= 0;
    private ForestTree StandingTree(int tile, ulong stem) =>
        forest.IndividualTrees.TryGet(tile, out var patch) ? patch.Trees[Array.FindIndex(patch.Trees, 0, patch.Count, t => t.Id == stem)] : default;

    private IEnumerable<int> PickTreeWork(ForestMachine machine)
    {
        var crew = machine.Crew; var man = crew.Faller;
        if (crew.Stand < 0 || Tuning[Tune.SeasonalForestry] >= .5 && !CampOpen(machine.Site)) yield break;
        var timber = new List<StandTimber>();
        foreach (int unit in StandTimberWork(machine.Site, timber)) yield return unit;
        // Two loads ahead are enough: more would lie across his own way.
        if (ReadyStems(machine, timber).Sum(t => t.Volume) >= 2 * machine.Capacity) yield break;
        var trees = timber.Where(t => t.Standing && InRope(crew.Stand, t) && !InHand(machine, t.Id))
            .OrderBy(t => (t.At - man.At).Length).ThenBy(t => t.Id).Take(6).ToArray();
        bool lying = timber.Exists(t => !t.Standing && InRope(crew.Stand, t));
        // Over other felled stems only when nothing lies there to be taken away first.
        foreach (bool across in lying ? new[] { false } : [false, true])
            foreach (var target in trees) {
                yield return 1;
                if (!FindFall(machine, target, across, out double angle)) continue;
                var tree = StandingTree(target.Tile, target.Id);
                crew.NoTree = false;
                man.Begin(CrewTask.Walk);
                (man.Stem, man.Tile, man.Angle) = (target.Id, target.Tile, angle);
                man.Goal = target.At - PlanPoint.Forward(angle - FellerTurn) * (FellerStand + tree.At(forest.ForestYear).Diameter * .5);
                yield break;
            }
    }

    // The best free direction round the whole circle: clear of standing crowns and of the trail, one end of the stem to the
    // machine. In a closed stand the crown may brush its neighbours; the road stays the last resort.
    private bool FindFall(ForestMachine machine, in StandTimber target, bool across, out double angle)
    {
        const float k = WorldScale.MetresToWorld;
        angle = 0;
        var tile = terrain.Tiles[target.Tile];
        var tree = StandingTree(target.Tile, target.Id).Settle(forest.ForestYear);
        TerrainMap.SurfacePoint(tile, tree.U, tree.V, out float x, out float y, out float z);
        var stem = new ProcessorStem(target.Id, x, y, z + ProcessorStem.GripHeight, tree.Species, Diameter: tree.Dimensions.Diameter);
        var home = Middle(machine.Crew.Stand) - target.At;
        double homeward = Math.Atan2(home.Y, home.X);
        // Off the line to the machine by this much, whichever end looks that way.
        double Off(int i) { double turn = Math.Abs(VehicleKinematics.Wrap(i * Math.PI / 18 - homeward)); return Math.Min(turn, Math.PI - turn); }
        int[] order = [.. Enumerable.Range(0, 36).OrderBy(i => Math.Max(Off(i), Math.PI / 6)).ThenBy(i => i)];
        var stump = target.At;
        // Where a fall that way would come to lie: 0 clear, 1 over the trail, 2 over the road, -1 on somebody. It is looked at once.
        var falls = new ((Vector3 Butt, Vector3 Tip, float Radius) Lies, int Over)?[36];
        ((Vector3 Butt, Vector3 Tip, float Radius) Lies, int Over) Fall(int i)
        {
            double way = i * Math.PI / 18;
            if (!FallIsSafe(stump, way, tree.Dimensions.Height)) return (default, -1);
            var lies = terrain.GroundLogPlacement(tile, new GroundTimber(tree, ForestTree.Volume(tree.Dimensions), (float)way));
            return (lies, LiesOnRoad(lies.Butt, lies.Tip) ? 2 : LiesOn(lies.Butt, lies.Tip, InTrailLane) ? 1 : 0);
        }
        foreach (bool crowns in new[] { true, false }) {
            GatherTimber(machine, target.Id, standing: crowns, lying: !across, around: target.Tile);
            foreach (int limit in new[] { 0, 1, 2 }) foreach (int i in order) {
                double way = i * Math.PI / 18;
                var (lies, over) = falls[i] ??= Fall(i);
                if (over != limit || !ClearFall(stem with { DirectionX = MathF.Cos((float)way), DirectionY = MathF.Sin((float)way) }, lies, ProcessorStem.FallSeconds, 0)) continue;
                angle = VehicleKinematics.Wrap(way);
                return true;
            }
        }
        return false;
    }
}
