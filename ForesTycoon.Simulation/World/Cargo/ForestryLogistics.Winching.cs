using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// The skidder's own round: to its stand, hook, winch in, to the landing, put down and back. The machine stands parked
// while people work round it; only its drives use the driving state of the other machines.
partial class ForestryLogistics
{
    internal const double ChokeSeconds = 6.4, WinchSpeed = 1, ClearDistance = 3.4;
    private const double RopeClearance = .4;

    // dt is plain time, for whoever walks; hands is the crew's working time and pace the machine's.
    private IEnumerable<int> UpdateSkidderWork(ForestMachine machine, double dt, double pace)
    {
        var crew = machine.Crew;
        double hands = dt * Tuning[Tune.SkidderHandling] / OutdoorWorkTimeFactor(machine.Tile);
        switch (crew.Phase) {
            case SkidderPhase.ToStand:
                if (machine.Tile != crew.Stand) {
                    foreach (int unit in GoToStandWork(machine, dt)) yield return unit;
                    yield break;
                }
                machine.State = ForestMachineState.Parked;
                crew.Backing = false;
                if (!FaceOut(machine, pace)) yield break;
                StepOut(machine, crew.Faller, 1, -.6); StepOut(machine, crew.Choker, -1, -2.6);
                crew.Phase = SkidderPhase.AwaitStems;
                break;
            case SkidderPhase.AwaitStems:
                foreach (int unit in AwaitStemsWork(machine, dt)) yield return unit;
                break;
            case SkidderPhase.Choke:
                foreach (int unit in ChokeWork(machine, dt, hands)) yield return unit;
                break;
            case SkidderPhase.Winch:
                foreach (int unit in WinchWork(machine, dt, hands)) yield return unit;
                break;
            case SkidderPhase.ToLanding:
                if (machine.State != ForestMachineState.Unloading) { foreach (int unit in GoToLandingWork(machine)) yield return unit; yield break; }
                if (machine.Kinematics is { } rig && ForwarderLanding(machine, ForestMachineState.Unloading, rig.Units[0].Yaw) is { } dock &&
                    !rig.BesideLanding(dock.Axle, dock.Yaw) && !machine.SteeringDriver.Park(dock.Axle, dock.Yaw, SettleSpeed * pace * (1 - rig.DriveSlip), SettleTurn * pace, pace) && (machine.WorkTime += dt) < FallPatience) yield break;
                StepOut(machine, crew.Bucker, -1, -2.6);
                crew.Phase = SkidderPhase.Unhook;
                break;
            case SkidderPhase.Unhook:
                if (!UnhookStep(machine, dt, hands)) yield break;
                // Its people wait at the stand, or they ride along and it looks for more.
                crew.Phase = crew.Faller.Task != CrewTask.Aboard || crew.Choker.Task != CrewTask.Aboard ? SkidderPhase.ToStand : SkidderPhase.Finished;
                break;
            case SkidderPhase.Finished:
                foreach (int unit in FinishWork(machine, dt)) yield return unit;
                break;
        }
    }

    private IEnumerable<int> AwaitStemsWork(ForestMachine machine, double dt)
    {
        var crew = machine.Crew; var man = crew.Choker;
        if (machine.HomeRequested || crew.Next >= 0) { crew.Phase = SkidderPhase.Finished; yield break; }
        if (man.Task != CrewTask.Idle) { if (man.Task != CrewTask.Walk || man.Goal is not { } goal || Walk(machine, man, goal, dt)) man.Begin(CrewTask.Idle); yield break; }
        if ((man.Time += dt) < LookAgainSeconds) yield break;
        man.Time = 0;
        var timber = new List<StandTimber>();
        foreach (int unit in StandTimberWork(machine.Site, timber)) yield return unit;
        var ready = ReadyStems(machine, timber).ToList();
        bool idle = crew.Faller.Task == CrewTask.Idle && crew.NoTree;
        if (ready.Count > 0 && (idle || ready.Sum(t => t.Volume) >= machine.Capacity)) { StartLoad(machine, ready); yield break; }
        if (!idle || ready.Count > 0 || Tuning[Tune.SeasonalForestry] >= .5 && !CampOpen(machine.Site) && timber.Exists(t => t.Standing)) yield break;
        // Wood of old saves that belongs to no stem goes with the last turns.
        var loose = timber.Where(t => t.Id == 0 && InRope(crew.Stand, t)).ToList();
        if (loose.Count > 0) { StartLoad(machine, loose); yield break; }
        crew.Phase = SkidderPhase.Finished;
    }

    /// <summary>The next place with timber in reach, by a trail that is there or a new one; without any the job is done.</summary>
    private IEnumerable<int> MoveOnWork(ForestMachine machine)
    {
        var crew = machine.Crew;
        var timber = new List<StandTimber>(); var steps = new Dictionary<int, int>(); var stand = new WorkResult<int>();
        foreach (int unit in StandTimberWork(machine.Site, timber)) yield return unit;
        foreach (int unit in NetworkReachWork(machine.Tile, steps)) yield return unit;
        foreach (int unit in BestStandWork(timber, steps, machine, stand)) yield return unit;
        if (stand.Value < 0 && timber.Count > 0) {
            var opening = new WorkResult<int[]>();
            foreach (int unit in FindOpeningWork(timber, steps, opening)) yield return unit;
            if (opening.Value.Length > 0) {
                foreach (int unit in OpenTrailWork(opening.Value, machine.Destination)) yield return unit;
                stand.Value = steps.ContainsKey(opening.Value[0]) ? opening.Value[^1] : opening.Value[0];
            } else Status = $"{MachineName(machine)}: {timber.Sum(t => t.Volume):0} m³ bent marad, mert oda nem lehet nyomot nyitni.";
        }
        machine.State = ForestMachineState.Parked;
        crew.NoTree = false; crew.Backing = false; machine.WorkTime = 0;
        if (stand.Value < 0) { crew.Exhausted = true; yield break; }
        crew.Stand = stand.Value; crew.Phase = SkidderPhase.ToStand;
    }

    // Everybody in, first at the stand, and on to the next one. After the last the bucker joins them once his stems are sawn.
    private IEnumerable<int> FinishWork(ForestMachine machine, double dt)
    {
        var crew = machine.Crew;
        if (!AllAboard(machine, dt)) yield break;
        if (!machine.HomeRequested && crew.Next < 0 && !crew.Exhausted) { foreach (int unit in MoveOnWork(machine)) yield return unit; yield break; }
        if (crew.Bucker.Task != CrewTask.Aboard || crew.Landed.Count > 0) {
            var docks = DestinationDocks(machine.Destination);
            if (!docks.Contains(machine.Tile)) { foreach (int unit in DriveSkidderWork(machine, docks.Contains, ForestMachineState.Parked)) yield return unit; yield break; }
            machine.State = ForestMachineState.Parked;
            if (crew.Landed.Count > 0 || !Board(machine, crew.Bucker, dt)) yield break;
        }
        int next = crew.Next;
        if (next >= 0 && !machine.HomeRequested) {
            // The way there may fell trees: not while a forest day is still walking the tree lists.
            if (forest.StructureHeld?.Invoke() == true) yield break;
            crew.Clear();
            var sent = new WorkResult<bool>();
            foreach (int unit in AssignSkidderWork(machine, next, sent)) yield return unit;
            if (sent.Value) yield break;
        }
        foreach (int unit in GoHomeWork(machine)) yield return unit;
    }

    /// <summary>The faller and the choker come to the machine and get in. The bucker has his own place at the landing.</summary>
    private bool AllAboard(ForestMachine machine, double dt)
    {
        bool faller = Board(machine, machine.Crew.Faller, dt), choker = Board(machine, machine.Crew.Choker, dt);
        return faller && choker;
    }

    private bool Board(ForestMachine machine, CrewMember man, double dt)
    {
        if (man.Task == CrewTask.Aboard) return true;
        // He finishes what he has begun.
        if (man.Task != CrewTask.Idle && (man.Task != CrewTask.Walk || man.Stem != 0)) return false;
        if (machine.Kinematics is not { } rig) { man.Begin(CrewTask.Aboard); return true; }
        if (man.Task == CrewTask.Idle) man.Begin(CrewTask.Walk);
        var front = rig.Units[0]; var left = PlanPoint.Left(front.Yaw);
        double side = (man.At - front.Axle).Dot(left) < 0 ? -1 : 1;
        man.Time += dt;
        if (!Walk(machine, man, front.Axle + left * (side * 2.1) - PlanPoint.Forward(front.Yaw) * .6, dt)) return false;
        man.Begin(CrewTask.Aboard);
        return true;
    }

    /// <summary>Where the rope leaves the machine: at the arch over its rear plate.</summary>
    internal static PlanPoint Fairlead(ForestMachine machine)
    {
        var rear = machine.Kinematics.Units[^1];
        return rear.Axle - PlanPoint.Forward(rear.Yaw) * 1.2;
    }

    private static (PlanPoint Near, PlanPoint Far) Ends(PlanPoint from, in StandTimber stem) =>
        (stem.At - from).Length <= (stem.Tip - from).Length ? (stem.At, stem.Tip) : (stem.Tip, stem.At);

    private void StartLoad(ForestMachine machine, List<StandTimber> ready)
    {
        var crew = machine.Crew;
        crew.Choked.Clear(); crew.Roped.Clear();
        crew.Choked.AddRange(ChooseLoad(machine, ready));
        crew.Hooked = 0; crew.Winched = 0; machine.WorkTime = 0;
        crew.Phase = SkidderPhase.Choke;
    }

    /// <summary>Whole stems up to the load, one in any case: those with a clear line to the winch first, the nearer the sooner.</summary>
    internal IEnumerable<LyingStem> ChooseLoad(ForestMachine machine, List<StandTimber> ready)
    {
        var from = Fairlead(machine);
        var trees = new List<(PlanPoint At, double Room)>();
        int n = terrain.TilesPerSide, reach = (int)(Tuning[Tune.SkidderRope] / TileMetres) + 1, row = machine.Tile / n, column = machine.Tile % n;
        for (int u = Math.Max(0, row - reach); u <= Math.Min(row + reach, n - 1); u++)
            for (int v = Math.Max(0, column - reach); v <= Math.Min(column + reach, n - 1); v++)
                if (forest.IndividualTrees.TryGet(u * n + v, out var patch))
                    for (int i = 0; i < patch.Count; i++) trees.Add((TreeAt(u * n + v, patch.Trees[i]), patch.Trees[i].At(forest.ForestYear).Diameter * .5 + RopeClearance));
        double Way(StandTimber t) => (Ends(from, t).Near - from).Length;
        bool Clear(StandTimber t) { var near = Ends(from, t).Near; return !trees.Exists(tree => Distance(tree.At, from, near) < tree.Room); }
        double load = 0;
        var chosen = new List<StandTimber>();
        foreach (var stem in ready.OrderBy(t => Clear(t) ? 0 : 1).ThenBy(Way).ThenBy(t => t.Id)) {
            if (chosen.Count > 0 && load + stem.Volume > machine.Capacity) continue;
            chosen.Add(stem); load += stem.Volume;
        }
        // He carries the rope outwards, from stem to stem.
        return chosen.OrderBy(Way).ThenBy(t => t.Id).Select(t => new LyingStem(t.Tile, t.Id));
    }

    // A stem lies in front of the choker, a third of a metre from its end; he kneels on the side he comes from.
    private (PlanPoint At, double Yaw) HookPlace(ForestMachine machine, CrewMember man, in StandTimber stem)
    {
        var (near, far) = Ends(Fairlead(machine), stem);
        var along = far - near;
        double length = along.Length, radius = 0;
        if (length < .5) { var to = near - man.At; return (near - to * (.6 / Math.Max(.6, to.Length)), Math.Atan2(to.Y, to.X)); }
        if (Lying(stem.Tile, stem.Id) is { } log) radius = log.Tree.Dimensions.Diameter * .5;
        double yaw = Math.Atan2(along.Y, along.X);
        var at = near + along * (Math.Min(.35, length / 2) / length);
        return Kneel(man, at, yaw, radius);
    }

    // Beside a stem that lies the way of yaw, facing it, on the side he comes from.
    private static (PlanPoint At, double Yaw) Kneel(CrewMember man, PlanPoint at, double yaw, double radius)
    {
        double side = (man.At - at).Dot(PlanPoint.Left(yaw)) < 0 ? -1 : 1;
        return (at + PlanPoint.Left(yaw) * (side * (.41 + radius)), VehicleKinematics.Wrap(yaw - side * Math.PI / 2));
    }

    private static RopedStem Rope(PlanPoint from, in StandTimber stem, GroundTimber? log) =>
        new(stem.Id, stem.At, stem.Tip, (stem.Tip - from).Length < (stem.At - from).Length, log?.Tree.Dimensions.Diameter ?? .4f);

    private StandTimber? Find(LyingStem stem)
    {
        if (stem.Id == 0) return forest.IndividualTrees.TryGet(stem.Tile, out var patch) && patch.UnattributedTimber > 0
            ? Loose(stem.Tile, patch.UnattributedTimber) : null;
        return Lying(stem.Tile, stem.Id) is { } log ? OnGround(stem.Tile, log) : null;
    }

    private IEnumerable<int> ChokeWork(ForestMachine machine, double dt, double hands)
    {
        var crew = machine.Crew; var man = crew.Choker;
        // Another machine may have taken one before the rope was round it.
        while (crew.Hooked < crew.Choked.Count && Find(crew.Choked[crew.Hooked]) == null) { crew.Choked.RemoveAt(crew.Hooked); man.Begin(CrewTask.Idle); }
        if (crew.Choked.Count == 0) { man.Begin(CrewTask.Idle); crew.Phase = SkidderPhase.AwaitStems; yield break; }
        if (crew.Hooked < crew.Choked.Count) {
            var target = crew.Choked[crew.Hooked]; var stem = Find(target).Value;
            if (man.Task == CrewTask.Choke) {
                if ((man.Time += hands) < ChokeSeconds) yield break;
                crew.Hooked++; man.Begin(CrewTask.Idle);
                yield break;
            }
            if (man.Task != CrewTask.HaulRope) man.Begin(CrewTask.HaulRope);
            man.Stem = target.Id; man.Tile = target.Tile;
            if (man.Goal == null) { var (place, yaw) = HookPlace(machine, man, stem); man.Goal = place; man.Angle = yaw; }
            man.Time += dt;
            var goal = man.Goal.Value;
            if (!Walk(machine, man, goal, dt)) yield break;
            man.Begin(CrewTask.Choke);
            man.Yaw = man.Angle;
            yield break;
        }
        // Clear of the ropes and of what comes along them, before the drum turns.
        if (man.Task == CrewTask.Idle) { man.Begin(CrewTask.Walk); man.Goal = ClearPlace(machine); }
        if (man.Task != CrewTask.Walk) yield break;
        man.Time += dt;
        if (!Walk(machine, man, man.Goal ?? man.At, dt)) yield break;
        man.Begin(CrewTask.Idle);
        crew.Phase = SkidderPhase.Winch;
    }

    // Beside the bonnet, on the side with the fewer ropes: the stems all come to the other end of the machine.
    private PlanPoint ClearPlace(ForestMachine machine)
    {
        var front = machine.Kinematics.Units[0]; var from = Fairlead(machine);
        double Room(PlanPoint p) => machine.Crew.Choked.Select(Find).Where(s => s != null).Select(s => Distance(p, from, Ends(from, s.Value).Near)).DefaultIfEmpty(99).Min();
        PlanPoint Beside(int side) => front.Axle + PlanPoint.Left(front.Yaw) * (side * ClearDistance) + PlanPoint.Forward(front.Yaw) * 2;
        return Room(Beside(1)) >= Room(Beside(-1)) ? Beside(1) : Beside(-1);
    }

    private IEnumerable<int> WinchWork(ForestMachine machine, double dt, double hands)
    {
        var crew = machine.Crew;
        var fairlead = Fairlead(machine);
        if (machine.Cargo <= 0 && (machine.WorkTime += dt) < FallPatience && crew.Choked.Exists(c => Find(c) is { } s && Distance(crew.Faller.At, fairlead, Ends(fairlead, s).Near) < 3)) yield break;
        // The stems change from the forest's books to the machine's as the ropes tighten.
        while (crew.Choked.Count > 0) {
            if (Find(crew.Choked[0]) is not { } stem) { crew.Choked.RemoveAt(0); continue; }
            foreach (int unit in TakeStemWork(machine, stem)) yield return unit;
            if (crew.Choked.Count > 0 && crew.Choked[0].Id == stem.Id && crew.Choked[0].Tile == stem.Tile) yield break;   // the forest is being surveyed
        }
        crew.Hooked = 0;
        if (machine.Cargo <= .0001f) { crew.Roped.Clear(); crew.Phase = SkidderPhase.AwaitStems; yield break; }
        Fuel(machine, dt * Tuning[Tune.FuelCrane]);
        double way = crew.Roped.Select(r => Math.Min((r.Butt - fairlead).Length, (r.Tip - fairlead).Length)).DefaultIfEmpty(1).Max();
        crew.Winched = Math.Min(1, crew.Winched + hands * WinchSpeed / Math.Max(2, way));
        if (crew.Winched < 1) yield break;
        // The last load of the stand takes the people along.
        if (crew.NoTree && crew.Faller is { Stem: 0, Task: CrewTask.Idle or CrewTask.Walk or CrewTask.Aboard }) {
            var timber = new List<StandTimber>();
            foreach (int unit in StandTimberWork(machine.Site, timber, crew.Stand)) yield return unit;
            if (timber.Count == 0 && !AllAboard(machine, dt)) yield break;
        }
        // The landing takes one load at a time.
        if (crew.Landed.Count == 0) crew.Phase = SkidderPhase.ToLanding;
    }

    private IEnumerable<int> TakeStemWork(ForestMachine machine, StandTimber stem)
    {
        var crew = machine.Crew;
        var log = stem.Id == 0 ? null : Lying(stem.Tile, stem.Id);
        var taken = new WorkResult<float>();
        float request = stem.Id == 0 ? Math.Min(stem.Volume, Math.Max(0, machine.Capacity - machine.Cargo)) : stem.Volume;
        foreach (int unit in forest.ExtractTimberWork(stem.Tile, request, taken, machine.Site.MarkedTrees, stem.Id)) yield return unit;
        if (taken.Value <= 0) yield break;
        double price = TimberPrice(log?.Tree.Species ?? ForestSpecies.None);
        var grades = log is { } wood ? Classify(wood.Tree.Dimensions.Diameter, taken.Value, price) : default;
        machine.Site.ExtractedVolume += taken.Value;
        machine.Cargo += taken.Value; machine.CargoValue += taken.Value * price; machine.Grades += grades;
        if (log is { } whole) CutLog.Feed(ref machine.Pieces, whole, grades);
        if (FollowedTreeId != 0 && stem.Id == FollowedTreeId) machine.FollowedTreeInLoad = stem.Id;
        crew.Roped.Add(Rope(Fairlead(machine), stem, log));
        crew.Choked.RemoveAt(0);
    }

    private IEnumerable<int> GoToLandingWork(ForestMachine machine)
    {
        var path = new WorkResult<int[]>();
        foreach (int unit in ForwarderPathWork(machine, machine.Tile, machine.Destination, path)) yield return unit;
        if (path.Value == null) { machine.State = ForestMachineState.Parked; machine.PathBlocked = true; yield break; }
        Drive(machine, path.Value, ForestMachineState.Unloading);
        if (machine.Cargo > 0) foreach (int unit in DescribeLoadedRoute(machine, path.Value)) yield return unit;
    }

    /// <summary>The crosscuts of a load grouped to the stems they are still part of.</summary>
    internal static IEnumerable<ArraySegment<CutLog>> Stems(CutLog[] pieces)
    {
        for (int i = 0, from = 0; i < pieces.Length; i++) {
            if (i + 1 < pieces.Length && pieces[i + 1].TreeId == pieces[i].TreeId && pieces[i + 1].Start >= pieces[i].Start + pieces[i].Length - .01f) continue;
            yield return new(pieces, from, i + 1 - from);
            from = i + 1;
        }
    }

    /// <summary>Metres per second with the winch end first.</summary>
    internal const double BackingSpeed = 2.5;
    private const int MostWaiting = 6;

    // It passes the mouth of the trail by one tile and reverses in from there. Where the road goes no further it drives in nose first.
    private IEnumerable<int> GoToStandWork(ForestMachine machine, double dt)
    {
        var crew = machine.Crew; var path = new WorkResult<int[]>();
        if (AwaitsTrail(machine) && (machine.WorkTime = Math.Max(0, machine.WorkTime - dt)) > 0) yield break;
        bool aboard = crew.Faller.Task == CrewTask.Aboard && crew.Choker.Task == CrewTask.Aboard;
        // A road was built over the stand: the people come back and it looks for another.
        if (terrain.IsRoadTile(crew.Stand)) { crew.Phase = SkidderPhase.Finished; yield break; }
        foreach (int unit in FindPathWork(null, machine.Tile, t => t == crew.Stand, path, networkOnly: true, agent: machine)) yield return unit;
        if (path.Value is not { } way) {
            machine.State = ForestMachineState.Parked;
            // Called home it waits where it is for its people, who walk out to it.
            if (machine.HomeRequested || aboard && crew.Next >= 0) crew.Phase = SkidderPhase.Finished; else machine.PathBlocked = true;
            yield break;
        }
        int mouth = Array.FindLastIndex(way, terrain.IsRoadTile);
        // From its yard or from past the trail mouth it sets out only when no other skidder is in there: a loaded one has nowhere to give way.
        // Those that wait stand in line along the road, so the first in line goes first.
        // shortcut: with three or more on one trail the last may wait until the others are done, give turns if players ever do that
        var taken = new WorkResult<bool>();
        if (mouth >= 0 && (crew.Backing || machine.AtHome || Beyond(machine, way, mouth) < 0)) {
            taken.Value = Machines.Exists(m => m != machine && m.Skidder && m.Site != null && m.Crew is { Phase: SkidderPhase.ToStand, Backing: true } && m.State == ForestMachineState.Parked &&
                Array.IndexOf(way, m.Tile, 0, mouth + 1) >= 0 && Array.IndexOf(m.Path, way[mouth]) >= 0);
            if (!taken.Value) foreach (int unit in TrailTakenWork(machine, way[(mouth + 1)..], taken)) yield return unit;
        }
        if (taken.Value) {
            machine.State = ForestMachineState.Parked;
            if (aboard && (machine.HomeRequested || crew.Next >= 0)) crew.Phase = SkidderPhase.Finished;
            else machine.WorkTime = LookAgainSeconds;
            yield break;
        }
        if (!crew.Backing && mouth >= 0 && Beyond(machine, way, mouth) is >= 0 and var past) {
            crew.Backing = true;
            foreach (int unit in FindPathWork(null, way[mouth], t => t == past, path, networkOnly: true, agent: machine)) yield return unit;
            Drive(machine, [.. way.AsSpan(0, mouth + 1), .. (path.Value ?? [way[mouth]]).AsSpan(1)], ForestMachineState.Parked);
            yield break;
        }
        crew.Backing |= mouth < 0 && machine.Kinematics != null;
        Drive(machine, way, ForestMachineState.Parked);
    }

    private static bool AwaitsTrail(ForestMachine machine) => machine.Crew.Phase == SkidderPhase.ToStand && machine.State == ForestMachineState.Parked && machine.WorkTime > 0;

    // Another skidder is on its way in, or in there and has to come out this way.
    private IEnumerable<int> TrailTakenWork(ForestMachine machine, int[] trail, WorkResult<bool> result)
    {
        foreach (var other in Machines.ToArray()) {
            if (other == machine || !other.Skidder || other.InYard || other.Path is not { Length: > 0 } path) continue;
            if (terrain.IsSkidTrail(other.Tile)) {
                var exit = new WorkResult<int[]>();
                foreach (int unit in FindPathWork(null, other.Tile, terrain.IsRoadTile, exit, networkOnly: true)) yield return unit;
                if (exit.Value != null && trail.AsSpan().IndexOfAny(exit.Value) >= 0) result.Value = true;
            } else if (!(other.State == ForestMachineState.Driving && !terrain.IsRoadTile(path[^1]) && other.Crew.Backing)) continue;
            if (result.Value |= trail.AsSpan().IndexOfAny(path) >= 0) yield break;
        }
    }

    // The place past the trail mouth from where it reverses in: the first along the road that no other skidder waits on or unloads at.
    private int Beyond(ForestMachine machine, int[] way, int mouth)
    {
        Span<int> next = stackalloc int[4];
        int from = mouth > 0 ? way[mouth - 1] : -1, at = way[mouth], trail = way[mouth + 1];
        for (int i = 0; i < MostWaiting; i++) {
            int best = -1;
            foreach (int tile in next[..terrain.GetNetworkNeighbours(at, next)])
                // Straight on along the road before a side road.
                if (tile != from && tile != trail && terrain.IsRoadTile(tile) && (best < 0 || tile - at == at - from)) best = tile;
            if (best < 0 || !Machines.Exists(m => m.Skidder && m.Site != null && (m != machine && m.Crew.Backing && m.Path is { Length: > 0 } path && path[^1] == best ||
                m.Destination >= 0 && DestinationDocks(m.Destination).Contains(best)))) return best;
            (from, at) = (at, best);
        }
        return -1;
    }

    private IEnumerable<int> DriveSkidderWork(ForestMachine machine, Func<int, bool> goal, ForestMachineState arrive)
    {
        var path = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, machine.Tile, goal, path, networkOnly: true, agent: machine)) yield return unit;
        if (path.Value != null) { Drive(machine, path.Value, arrive); yield break; }
        machine.State = ForestMachineState.Parked; machine.PathBlocked = true;
    }

    // The winch pulls from behind: the machine turns its back on the wood where trees and water leave it room.
    private bool FaceOut(ForestMachine machine, double dt)
    {
        if (machine.Path.Length < 2 || machine.Kinematics is not { } rig) return true;
        var away = Middle(machine.Path[^2]) - Middle(machine.Tile);
        double outbound = Math.Atan2(away.Y, away.X);
        if (!rig.NeedsTurn(outbound)) return true;
        int side = 0;
        if (!rig.Turning && (side = TurnSide(machine, rig.Units[0].Axle, outbound)) == 0) return true;
        if (rig.TurnOut(Middle(machine.Tile), outbound, SettleSpeed * .5 * dt, dt, side: side)) return false;
        machine.SteeringDriver.NewLeg();
        return true;
    }

    /// <summary>Gets a man down beside the machine: on its left (1) or right (-1), <paramref name="ahead"/> metres from the front axle.</summary>
    private static void StepOut(ForestMachine machine, CrewMember man, int side, double ahead)
    {
        if (man.Task != CrewTask.Aboard) return;
        var front = machine.Kinematics.Units[0];
        man.At = front.Axle + PlanPoint.Left(front.Yaw) * (side * 2.1) + PlanPoint.Forward(front.Yaw) * ahead;
        man.Yaw = front.Yaw;
        man.Begin(CrewTask.Idle);
    }
}
