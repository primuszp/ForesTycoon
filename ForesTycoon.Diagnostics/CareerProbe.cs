using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>
/// Plays a career scene with the game's own orders and prints when each element was opened and bought, in hours at normal speed.
/// The computer forester plays; the probe only jumps over the closed months, saves, and tells who stands in whose way.
/// </summary>
internal static class CareerProbe
{
    internal static void Run(string scene, double hours, params string[] tuning)
    {
        using var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(scene), enableRendering: false);
        if (world.Career == null && Environment.GetEnvironmentVariable("CAREER_IDLE") == null) throw new InvalidDataException("This scene is no career.");
        foreach (string problem in world.SceneProblems) Console.WriteLine("SCENE " + problem);
        if (tuning.Length > 0) world.QueueTuning(tuning.Select(t => t.Split('=')).ToDictionary(t => t[0], t => double.Parse(t[1], System.Globalization.CultureInfo.InvariantCulture)));
        // CAREER_FROM=<save>: goes on from there.
        if (Environment.GetEnvironmentVariable("CAREER_FROM") is { Length: > 0 } from) using (var file = File.OpenRead(from)) world.Load(file);
        new CareerProbePlayer(world).Play(hours);
    }
}

internal sealed class CareerProbePlayer(SimulationWorld world)
{
    private const double Step = 1d / 30, StepsPerHour = 3600 * 30 * ForestCalendar.OperationalPace;
    private ForestryLogistics L => world.Logistics;
    private int Rows => world.Map.Settings.TileRows;
    private int Columns => world.Map.Settings.TileColumns;
    private long step;
    private double Hours => step / StepsPerHour;
    private void Say(string text) => Console.WriteLine(FormattableString.Invariant(
        $"{Hours,6:0.00} h  year {world.Forest.ForestYear,5:0.0}  {world.DeliveredTimber,7:0.0} m3  {world.Balance,8:0} eFt  {text}"));

    internal void Play(double hours)
    {
        Say($"start: {string.Join(", ", L.Machines.Select(m => m.Name).Concat(L.Trucks.Select(t => t.Name)))}; standing {world.ForestStatistics.TotalTimber:0} m3");
        double report = .5;
        var forester = new ComputerForester(world) { Say = Say };
        // CAREER_LEVEL=Beginner, Skilled or Hard: how the rival plays.
        foreach (var e in L.Estates.Where(e => e.Forester != null)) {
            e.Forester.Say = text => Say($"[{e.Number}] {text}");
            if (Enum.TryParse(Environment.GetEnvironmentVariable("CAREER_LEVEL"), out RivalLevel level)) e.Forester.Level = level;
        }
        bool idle = Environment.GetEnvironmentVariable("CAREER_IDLE") != null;   // the forest alone
        while (Hours < hours) {
            for (int i = 0; i < 60; i++) { world.Update(Step); if (!idle) forester.Update(); step++; Count(); }
            Pace(); Stuck();
            if (Hours >= report) {
                foreach (var e in L.Estates.Skip(1)) { L.Act(e.Number); Say($"  [{e.Number}] {e.Name}: {L.Machines.Count(m => m.Estate == e.Number)} + {L.Trucks.Count(t => t.Estate == e.Number)}, {e.Status}"); L.Act(0); }
                if (world.Contest) Say($"  WORTH {string.Join(" : ", L.Estates.Select(e => FormattableString.Invariant($"{world.WorthOf(e).Worth:0} ({L.Land?.Owners.Count(o => o == e.Number)} parcels{(e.Dissolved ? ", dissolved" : "")})")))}, winner {world.ContestWinner?.Name ?? "-"}");
                // CAREER_SAVES=<folder>: a save every half hour, to open in the game.
                if (Environment.GetEnvironmentVariable("CAREER_SAVES") is { Length: > 0 } saves) using (var file = File.Create(Path.Combine(saves, FormattableString.Invariant($"{report:0.0}.json")))) world.Save(file);
                Forest(); report += .5; Say($"  standing {world.ForestStatistics.TotalTimber:0} m3, sites {L.Sites.Count}, stock {L.Stacks.Sum(s => s.Volume):0.0} m3, working {L.Machines.Count(m => m.Working)}/{L.Machines.Count} + {L.Trucks.Count(t => t.Phase != TruckPhase.Parked)}/{L.Trucks.Count}, {L.Status}"); Machines(); }
        }
        Say("end");
        foreach (var (what, steps) in spent.OrderByDescending(s => s.Value)) Console.WriteLine(FormattableString.Invariant($"{100d * steps / step,6:0.0} %  {what}"));
    }

    // What the health of the trees comes from: the site, and the scarcest of water, light and space.
    private void Forest()
    {
        var trees = new List<(string Group, ForestTree Tree, float Fit)>();
        for (int t = 0; t < world.Map.Tiles.Count; t++) if (world.Forest.IndividualTrees.TryGet(t, out var patch))
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i]; double age = tree.Age(world.Forest.ForestYear);
                trees.Add(($"{tree.Species} {(patch.Count > 8 ? "planted" : "wild")} {(age < 10 ? "<10" : age < 30 ? "<30" : "30+")}", tree, world.Forest.SiteFitness(tree.Species, t)));
            }
        Console.WriteLine(FormattableString.Invariant($"        forest health {world.ForestStatistics.AverageHealth:0.00}, {trees.Count} trees, per tree {trees.Average(t => t.Tree.Health):0.00}"));
        foreach (var g in trees.GroupBy(t => t.Group).OrderByDescending(g => g.Count()).Take(14)) Console.WriteLine(FormattableString.Invariant(
            $"          {g.Key,-28} {g.Count(),5}  health {g.Average(t => t.Tree.Health):0.00}  site {g.Average(t => t.Fit):0.00}  light {g.Average(t => t.Tree.Resources.LightResponse(t.Tree.Species)):0.00}  water {g.Average(t => t.Tree.Resources.Water):0.00}  space {g.Average(t => t.Tree.Resources.Space):0.00}"));
    }

    // A machine or truck that is on its way and has not moved for two minutes: who stands where, once.
    private readonly Dictionary<object, (PlanPoint At, long Since)> still = new();
    private void Stuck()
    {
        bool told = false;
        void Watch(object who, PlanPoint at, bool driving)
        {
            if (!driving || !still.TryGetValue(who, out var was) || (was.At - at).Length > .5) { still[who] = (at, step); return; }
            if (step - was.Since < 120 * 30 * ForestCalendar.OperationalPace || told) return;
            told = true; still[who] = (at, step + (long)StepsPerHour);
            Say($"STUCK {who} tile {L.TileMetres:0.0} m");
            Machines();
            foreach (var m in L.Machines) Console.WriteLine(FormattableString.Invariant($"      {m.Name} {m.Id} {m.State}>{m.Goal} phase {m.Crew?.Phase} at {m.PathPosition:0.00} of [{string.Join(' ', (m.Path ?? []).Select(t => $"{t / Rows},{t % Rows}"))}] broken {m.Upkeep.Broken} yields {m.YieldsTo} pass {m.Passing} blocked {m.PathBlocked} stands {m.Standing} held {m.Blocked:0} road {L.Vehicles.SharedRoadSpace(m, m.Path ?? [], m.PathPosition):0.00} steering {m.SteeringDriver?.BlockedReason} cargo {m.Cargo:0.0} dest {m.Destination} touches {string.Join(' ', (m.Kinematics == null ? [] : m.RoadContacts().Cast<PlanPoint?>()).Select(c => $"{c.Value.X / L.TileMetres + Columns / 2d:0.00},{c.Value.Y / L.TileMetres + Rows / 2d:0.00}"))}"));
            foreach (var m in L.Machines.Where(m => m.PathBlocked)) { int next = m.Path[Math.Min(m.Path.Length - 1, (int)m.PathPosition + 1)]; Console.WriteLine($"      BLOCKED at {next / Rows},{next % Rows}: trail {world.Map.IsSkidTrail(next)} network {world.Map.IsNetworkTile(next)} water {world.Map.HasDynamicWater(world.Map.Tiles[next])} dry {world.Map.IsDryForestFloor(next)} joined {world.Map.AreNetworkNeighbours(m.Tile, next)} {L.Status}"); }
            foreach (var v in world.Vehicles) Console.WriteLine(FormattableString.Invariant($"      vehicle {v.Id} speed {v.CurrentSpeed:0.0000} at {v.RoutePosition:0.00} {v.TransportState} transit {v.Transit} {v.TrafficReason} {v.TrafficWait:0} docked {v.DockQueued} freight {v.Freight?.Leg} limit {v.TrafficLimit:0.00} turning {v.Kinematics?.Turning} blocked {v.RouteBlocked} broken {v.Broken} head {v.BodySample(0).X / L.TileMetres + Columns / 2d:0.00},{v.BodySample(0).Y / L.TileMetres + Rows / 2d:0.00} tail {v.BodySample(1).X / L.TileMetres + Columns / 2d:0.00},{v.BodySample(1).Y / L.TileMetres + Rows / 2d:0.00} by {v.BlockingVehicle} local {v.LocalCargo} rig {(v.Kinematics == null ? "" : string.Join(' ', v.Kinematics.Units.Select(u => FormattableString.Invariant($"{u.Axle.X / L.TileMetres + Columns / 2d:0.00},{u.Axle.Y / L.TileMetres + Rows / 2d:0.00}<{u.Yaw * 180 / Math.PI:0}"))))} way [{string.Join(' ', (v.Route ?? []).Select(t => $"{t / Rows},{t % Rows}"))}]"));
        }
        foreach (var m in L.Machines) if (m.Kinematics != null) Watch(m, m.Kinematics.Units[0].Axle, m.State == ForestMachineState.Driving && !m.Upkeep.Broken);
        foreach (var t in L.Trucks) if (t.Vehicle?.RoadRoute != null) Watch(t, t.Vehicle.BodySample(.5), !t.Upkeep.Broken && (t.Phase is TruckPhase.ToHome or TruckPhase.ToWork ||
            t.Phase == TruckPhase.Working && t.Vehicle.TransportState is VehicleTransportState.Hauling or VehicleTransportState.Returning));
    }

    private void Machines()
    {
        Console.WriteLine("        stacks " + string.Join(' ', L.Stacks.Where(s => s.Volume > 1).Select(s => FormattableString.Invariant($"#{s.Id}@{s.Tile / Rows},{s.Tile % Rows}:{s.Volume:0}{(L.IsRoadLanding(s.Tile) ? "" : "p")}{(s.Loader ? "L" : "")}<{string.Join('+', L.Trucks.Where(t => t.Source == s).Select(t => t.Id))}"))) + $" await {L.LandingAwaitsTruck} {L.PileAwaitsForwarder}");
        foreach (var m in L.Machines) Console.WriteLine(FormattableString.Invariant($"        {m.Name} {m.Id} {m.State} {m.Crew?.Phase} people {string.Join('/', m.Crew?.Members.Select(c => c.Task.ToString()) ?? [])} next {m.Crew?.Next} notree {m.Crew?.NoTree} exhausted {m.Crew?.Exhausted} landed {m.Crew?.Landed.Count} cargo {m.Cargo:0.0} home {m.HomeRequested}/{m.AtHome} site {(m.Site == null ? "-" : $"{m.Site.Tiles.Sum(L.DesignatedTimber):0.0} m3")} season {L.WaitsForSeason(m)} from {m.Source?.Id} to {m.Target?.Id}/{m.Destination} work {m.HasWork} blocked {m.PathBlocked} waits {m.WaitWhenEmpty} broken {m.Upkeep.Broken} tile {m.Tile / Rows},{m.Tile % Rows}{(m.Crew is { Stand: >= 0 } c ? $" stand {c.Stand / Rows},{c.Stand % Rows} {world.Map.IsNetworkTile(c.Stand)} way {string.Join(' ', (world.Map.FindNetworkPath(m.Tile, c.Stand) ?? []).Select(t => FormattableString.Invariant($"{t / Rows},{t % Rows}:{world.Map.GetSkidTrailWear(t):0.0}")))}" : "")}"));
        Console.WriteLine("        sites " + string.Join(' ', L.Sites.Select(s => FormattableString.Invariant($"{s.Tiles.Length}t@{s.Tiles[0] / Rows},{s.Tiles[0] % Rows}:{s.Tiles.Sum(L.DesignatedTimber):0}{(L.AwaitsCrew(s) ? "?" : "")}{(L.CampOpen(s) ? "" : "closed")}"))));
        foreach (var t in L.Trucks) Console.WriteLine(FormattableString.Invariant($"        {t.Name} {t.Id} {t.Phase} moving {t.Manoeuvring} {t.Vehicle?.TransportState} cargo {t.Vehicle?.CargoAmount:0.0} arrived {t.Vehicle?.TransitArrived} reason {t.Vehicle?.TrafficReason} wait {t.Vehicle?.TrafficWait:0} depot move {t.Home.Move}"));
    }

    // CAREER_FOLLOW=2,1.50,1.53: machine 2 between these hours, about once a second.
    private static readonly (int Id, double From, double To)? Follow = Environment.GetEnvironmentVariable("CAREER_FOLLOW")?.Split(',') is { Length: 3 } w
        ? (int.Parse(w[0]), double.Parse(w[1], System.Globalization.CultureInfo.InvariantCulture), double.Parse(w[2], System.Globalization.CultureInfo.InvariantCulture)) : null;
    private static readonly bool Trace = Environment.GetEnvironmentVariable("CAREER_TRACE") != null;
    private readonly Dictionary<int, string> last = new();
    private readonly Dictionary<string, long> spent = new();
    private void Count()
    {
        if (Follow is { } f && Hours >= f.From && Hours <= f.To && step % 8 == 0 && L.Machines.Find(m => m.Id == f.Id) is { Kinematics: { } rig } seen)
            Console.WriteLine(FormattableString.Invariant($"   {Hours:0.0000} {seen.State} {seen.PathPosition:0.00} front {rig.Units[0].Axle.X / L.TileMetres + Columns / 2d:0.00},{rig.Units[0].Axle.Y / L.TileMetres + Rows / 2d:0.00} yaw {rig.Units[0].Yaw * 57.3:0} rear {rig.Units[1].Yaw * 57.3:0} standing {seen.Standing} yields {seen.YieldsTo} pass {seen.Passing} trucks {string.Join(" ", world.Vehicles.Select(v => FormattableString.Invariant($"{v.Id}:{v.BodySample(0).X / L.TileMetres + Columns / 2d:0.0}-{v.BodySample(1).X / L.TileMetres + Columns / 2d:0.0} {v.TransportState} {v.RoutePosition:0.0}")))}"));
        // A number over 99 follows a truck: every new reason to wait, with the machines around it.
        if (Follow is { Id: > 99 } g && Hours >= g.From && Hours <= g.To && world.Vehicles.FirstOrDefault(v => v.Id == g.Id) is { } rigid) {
            string state = $"{rigid.TransportState} {rigid.TrafficReason} {(int)(rigid.RoutePosition * 2)}";
            if (last.GetValueOrDefault(-1) != state) {
                last[-1] = state;
                Console.WriteLine(FormattableString.Invariant($"   {Hours:0.0000} {state} at {rigid.RoutePosition:0.00} of {rigid.Route.Length} [{rigid.Route[0]}..{rigid.Route[^1]}] wait {rigid.TrafficWait:0} ") +
                    string.Join(" | ", L.Machines.Select(m => FormattableString.Invariant($"{m.Id} {m.State} {m.PathPosition:0.00}/{m.Path.Length} tile {m.Tile / Rows},{m.Tile % Rows} yields {m.YieldsTo}"))));
            }
        }
        void Add(string what) => spent[what] = spent.GetValueOrDefault(what) + 1;
        if (Trace) foreach (var m in L.Machines.Where(m => m.Crew != null)) {
            string now = $"{m.Crew.Phase} {string.Join('/', m.Crew.Members.Select(c => c.Task))}{(L.WaitsForSeason(m) ? " season" : "")}";
            if (last.GetValueOrDefault(m.Id) == now) continue;
            last[m.Id] = now; Console.WriteLine(FormattableString.Invariant($"   {step / StepsPerHour * 3600,7:0.0} s  #{m.Id} {now} cargo {m.Cargo:0.0} choked {m.Crew.Choked.Count} landed {m.Crew.Landed.Count} x{world.EffectiveCalendarSpeed}"));
        }
        foreach (var m in L.Machines.Where(m => m.Skidder)) Add($"skidder {m.Id} {(m.Upkeep.Broken ? "broken" : m.Site == null ? "no job" : L.WaitsForSeason(m) ? "out of season" : m.Crew.Phase.ToString())}");
        foreach (var m in L.Machines.Where(m => !m.Skidder)) Add($"{m.Name} {m.Id} {(m.Upkeep.Broken ? "broken" : m.State.ToString())}");
        foreach (var t in L.Trucks) Add($"truck {t.Id} {(t.Upkeep.Broken ? "broken" : t.Phase.ToString())}");
        // Time lost in traffic, and how much of it in waits of more than half a minute of play.
        foreach (var v in world.Vehicles) if (v.TrafficWait > 0 && v.TrafficReason != null) Add($"wait {(v.TrafficWait > 120 ? "long" : "short")}: {v.TrafficReason}");
        foreach (var m in L.Machines) if (m.Standing) Add($"machine waits {(m.Blocked > 120 ? "long" : "short")}");
        foreach (var m in L.Machines.Where(m => m.Skidder && m.Site != null)) Add($"faller {m.Id} {m.Crew.Faller.Task}");
    }

    // The closed months are jumped over once the machines have nothing left to do, as the player's button does.
    private void Pace()
    {
        bool fell = new ForestWorkCalendar(world.Forest.ForestYear).Allows(world.Forest.Gameplay, "forest.fellSeason");
        int pace = !fell && L.Stacks.Sum(s => s.Volume) < 6 && L.Machines.All(m => !m.Working || m.Skidder && L.WaitsForSeason(m)) ? 48 : 1;
        if (world.EffectiveCalendarSpeed != pace) { world.QueueCalendarSpeed(pace); world.ExecutePendingCommands(); }
    }
}
