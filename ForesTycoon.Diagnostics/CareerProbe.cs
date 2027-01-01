using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>
/// Plays a career scene with the game's own orders and prints when each element was opened and bought, in hours at normal speed.
/// The player it stands for is steady, not clever: fells the best wood in reach, replants, opens what it can and buys in a fixed order.
/// </summary>
internal static class CareerProbe
{
    internal static void Run(string scene, double hours, params string[] tuning)
    {
        using var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(scene), enableRendering: false);
        if (world.Career == null) throw new InvalidDataException("This scene is no career.");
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
    private readonly HashSet<int> felled = new();
    private readonly HashSet<HarvestSite> shut = new();   // no crew can get there
    private readonly HashSet<string> noted = new();
    private static readonly FleetVehicleType[] Wishes = [FleetVehicleType.CraneRear, FleetVehicleType.Skidder, FleetVehicleType.Truck, FleetVehicleType.Processor,
        FleetVehicleType.Forwarder, FleetVehicleType.Truck, FleetVehicleType.Semi];
    private static readonly ForestIndustry[] Plants = [ForestIndustry.Sawmill, ForestIndustry.TimberMerchant, ForestIndustry.PowerPlant, ForestIndustry.PaperMill,
        ForestIndustry.KaolinPit, ForestIndustry.ChemicalWorks, ForestIndustry.PrintWorks];
    private int bought, founded;

    private double Hours => step / StepsPerHour;
    private void Say(string text) => Console.WriteLine(FormattableString.Invariant(
        $"{Hours,6:0.00} h  year {world.Forest.ForestYear,5:0.0}  {world.DeliveredTimber,7:0.0} m3  {world.Balance,8:0} eFt  {text}"));
    private void Do(Action order) { order(); world.ExecutePendingCommands(); }

    internal void Play(double hours)
    {
        Say($"start: {string.Join(", ", L.Machines.Select(m => m.Name).Concat(L.Trucks.Select(t => t.Name)))}; standing {world.ForestStatistics.TotalTimber:0} m3");
        int month = -1; double report = .5;
        while (Hours < hours) {
            for (int i = 0; i < 60; i++) { world.Update(Step); step++; Count(); }   // eight seconds of play between two looks
            Orders(); Stuck();
            var date = new ForestWorkCalendar(world.Forest.ForestYear);
            if (date.Month != month) { month = date.Month; Monthly(date); }
            if (Hours >= report) {
                // CAREER_SAVES=<folder>: a save every half hour, to open in the game.
                if (Environment.GetEnvironmentVariable("CAREER_SAVES") is { Length: > 0 } saves) using (var file = File.Create(Path.Combine(saves, FormattableString.Invariant($"{report:0.0}.json")))) world.Save(file);
                report += .5; Say($"  standing {world.ForestStatistics.TotalTimber:0} m3, sites {L.Sites.Count}, stock {L.Stacks.Sum(s => s.Volume):0.0} m3, working {L.Machines.Count(m => m.Working)}/{L.Machines.Count} + {L.Trucks.Count(t => t.Phase != TruckPhase.Parked)}/{L.Trucks.Count}, {L.Status}"); Machines(); }
        }
        Say("end");
        foreach (var (what, steps) in spent.OrderByDescending(s => s.Value)) Console.WriteLine(FormattableString.Invariant($"{100d * steps / step,6:0.0} %  {what}"));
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
            foreach (var m in L.Machines) Console.WriteLine(FormattableString.Invariant($"      {m.Name} {m.Id} {m.State}>{m.Goal} phase {m.Crew?.Phase} at {m.PathPosition:0.00} of [{string.Join(' ', (m.Path ?? []).Select(t => $"{t / Rows},{t % Rows}"))}] broken {m.Upkeep.Broken} yields {m.YieldsTo} pass {m.Passing} blocked {m.PathBlocked} cargo {m.Cargo:0.0} dest {m.Destination} touches {string.Join(' ', (m.Kinematics == null ? [] : m.RoadContacts().Cast<PlanPoint?>()).Select(c => $"{c.Value.X / L.TileMetres + Columns / 2d:0.00},{c.Value.Y / L.TileMetres + Rows / 2d:0.00}"))}"));
            foreach (var m in L.Machines.Where(m => m.PathBlocked)) { int next = m.Path[Math.Min(m.Path.Length - 1, (int)m.PathPosition + 1)]; Console.WriteLine($"      BLOCKED at {next / Rows},{next % Rows}: trail {world.Map.IsSkidTrail(next)} network {world.Map.IsNetworkTile(next)} water {world.Map.HasDynamicWater(world.Map.Tiles[next])} dry {world.Map.IsDryForestFloor(next)} joined {world.Map.AreNetworkNeighbours(m.Tile, next)} {L.Status}"); }
            foreach (var v in world.Vehicles) Console.WriteLine(FormattableString.Invariant($"      vehicle {v.Id} speed {v.CurrentSpeed:0.0000} at {v.RoutePosition:0.00} {v.TransportState} transit {v.Transit} blocked {v.RouteBlocked} broken {v.Broken} head {v.BodySample(0).X / L.TileMetres + Columns / 2d:0.00},{v.BodySample(0).Y / L.TileMetres + Rows / 2d:0.00} tail {v.BodySample(1).X / L.TileMetres + Columns / 2d:0.00},{v.BodySample(1).Y / L.TileMetres + Rows / 2d:0.00} way [{string.Join(' ', (v.Route ?? []).Select(t => $"{t / Rows},{t % Rows}"))}]"));
        }
        foreach (var m in L.Machines) if (m.Kinematics != null) Watch(m, m.Kinematics.Units[0].Axle, m.State == ForestMachineState.Driving && !m.Upkeep.Broken);
        foreach (var t in L.Trucks) if (t.Vehicle?.RoadRoute != null) Watch(t, t.Vehicle.BodySample(.5), t.Phase is TruckPhase.ToHome or TruckPhase.ToWork && !t.Upkeep.Broken);
    }

    private void Machines()
    {
        Console.WriteLine("        stacks " + string.Join(' ', L.Stacks.Where(s => s.Volume > 1).Select(s => FormattableString.Invariant($"#{s.Id}@{s.Tile / Rows},{s.Tile % Rows}:{s.Volume:0}{(L.IsRoadLanding(s.Tile) ? "" : "p")}{(s.Loader ? "L" : "")}<{string.Join('+', L.Trucks.Where(t => t.Source == s).Select(t => t.Id))}"))) + $" await {L.LandingAwaitsTruck} {L.PileAwaitsForwarder}");
        foreach (var m in L.Machines) Console.WriteLine(FormattableString.Invariant($"        {m.Name} {m.Id} {m.State} {m.Crew?.Phase} people {string.Join('/', m.Crew?.Members.Select(c => c.Task.ToString()) ?? [])} next {m.Crew?.Next} notree {m.Crew?.NoTree} exhausted {m.Crew?.Exhausted} landed {m.Crew?.Landed.Count} cargo {m.Cargo:0.0} home {m.HomeRequested}/{m.AtHome} site {(m.Site == null ? "-" : $"{m.Site.Tiles.Sum(L.DesignatedTimber):0.0} m3")} season {L.WaitsForSeason(m)}"));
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
        foreach (var m in L.Machines.Where(m => m.Skidder && m.Site != null)) Add($"faller {m.Id} {m.Crew.Faller.Task}");
    }

    private void Orders()
    {
        int crews = L.Machines.Count(m => (m.Skidder || m.Kind == ForestMachineKind.Harvester) && (!m.Working || m.Skidder && L.WaitsForSeason(m)) && !m.HomeRequested && !m.Upkeep.Broken);
        bool waiting = L.Sites.Any(s => !shut.Contains(s) && L.CampOpen(s) && s.Tiles.Any(t => L.DesignatedTimber(t) > 0) && L.AwaitsCrew(s));
        bool fell = new ForestWorkCalendar(world.Forest.ForestYear).Allows(world.Forest.Gameplay, "forest.fellSeason");
        // The closed months are jumped over once the machines have nothing left to do, as the player's button does.
        int pace = !fell && L.Stacks.Sum(s => s.Volume) < 6 && L.Machines.All(m => !m.Working || m.Skidder && L.WaitsForSeason(m)) ? 48 : 1;
        if (world.EffectiveCalendarSpeed != pace) Do(() => world.QueueCalendarSpeed(pace));
        if (crews > 0 && !waiting) Mark();
        foreach (var site in L.Sites.ToArray())
            if (crews > 0 && !shut.Contains(site) && L.CampOpen(site) && L.AwaitsCrew(site)) {
                Do(() => world.QueueDispatchCrew(site.Tiles[0])); Say($"{(site.Thinning ? "thin" : "fell")} {site.Tiles.Sum(L.DesignatedTimber):0} m3: {L.Status}");
                if (L.AwaitsCrew(site) && !L.Machines.Exists(m => m.Crew?.Next is { } next && Array.IndexOf(site.Tiles, next) >= 0)) shut.Add(site); else crews--;
            }
        if (L.LandingAwaitsTruck || L.PileAwaitsForwarder) Do(() => world.QueueDispatchCrew(-1));
    }

    // The fullest square near the network; a trail is drawn to its middle first.
    private void Mark()
    {
        bool fell = new ForestWorkCalendar(world.Forest.ForestYear).Allows(world.Forest.Gameplay, "forest.fellSeason");
        if (!fell) return;
        const int Side = 5;   // the trail to its middle serves every corner
        var roads = Enumerable.Range(0, world.Map.Tiles.Count).Where(world.Map.IsNetworkTile).ToArray();
        (double Score, int Start, int End, int Middle, int Road) best = default;
        for (int u = 2; u < Columns - Side - 2; u += 2)
            for (int v = 2; v < Rows - Side - 2; v += 2) {
                double volume = 0; bool free = true;
                for (int du = 0; du < Side && free; du++) for (int dv = 0; dv < Side; dv++) {
                    int tile = (u + du) * Rows + v + dv;
                    if (felled.Contains(tile) || L.SiteAt(tile) != null || world.Map.HasDynamicWater(world.Map.Tiles[tile])) { free = false; break; }
                    volume += world.Forest.AvailableTimber(tile);
                }
                if (!free || volume < 12) continue;
                int mu = u + Side / 2, mv = v + Side / 2, road = -1, away = int.MaxValue;
                foreach (int r in roads) { int d = Math.Abs(r / Rows - mu) + Math.Abs(r % Rows - mv); if (d < away) { away = d; road = r; } }
                double score = volume / (6 + away);
                if (away <= 16 && score > best.Score) best = (score, u * Rows + v, (u + Side - 1) * Rows + v + Side - 1, mu * Rows + mv, road);
            }
        if (best.Score == 0) { Once("no wood", "no wood in reach"); return; }
        if (!world.Map.IsNetworkTile(best.Middle)) Do(() => world.QueueSkidTrailPath(best.Road, best.Middle, false));
        Do(() => world.QueueHarvestForestArea(best.Start, best.End));
        for (int u = best.Start / Rows; u <= best.End / Rows; u++) for (int v = best.Start % Rows; v <= best.End % Rows; v++) felled.Add(u * Rows + v);
        if (L.Sites.Count == 0) Once("mark " + L.Status, L.Status);
    }

    private void Monthly(ForestWorkCalendar date)
    {
        // With the forest's own machines bought, an open plant is what it saves for.
        bool saves = bought >= 5 && founded < Plants.Length && world.Opened(DevelopmentTree.For(Plants[founded]));
        if (!saves) foreach (var node in DevelopmentTree.Nodes)
            if (world.StateOf(node) == DevelopmentState.Ready && world.Balance - node.Fee > 600) { Do(() => world.QueueOpenDevelopment(node.Id)); Say("OPEN " + node.Name); }
        if (date.Month is 3 or 9) Replant();
        var depot = L.Depots[0];
        if (!saves && bought < Wishes.Length && world.Opened(DevelopmentTree.For(Wishes[bought]))) {
            if (L.FreeYard(depot) == null) { if (world.Opened(DevelopmentTree.Yard) && world.Balance > 2500) Park(depot); }
            else if (world.Balance - L.PurchasePrice(Wishes[bought]) > 800) { var type = Wishes[bought++]; Do(() => world.QueuePurchase(depot.TileId, type)); Say($"BUY {type}: {L.Status}"); }
        }
        if (founded < Plants.Length && world.Opened(DevelopmentTree.For(Plants[founded])) && world.Balance - L.PlantPrice(Plants[founded]) > 2000) Found(Plants[founded]);
        foreach (var mill in L.Mills.Where(m => m.Works != null).ToArray()) Serve(mill);
    }

    private void Serve(Sawmill mill)
    {
        foreach (var cargo in Enum.GetValues<IndustrySupply>()) {
            if (!mill.Accepts(cargo)) continue;
            int level = cargo == IndustrySupply.ConstructionMaterials ? mill.Works.MaterialNeeded > 0 ? 0 : 99 : cargo == IndustrySupply.Export ? 0 : L.Inventory.Mills[mill.TileId].SupplyLevel(cargo);
            for (int i = 0; i < 4 && level + L.InTransit(mill.TileId, cargo) < 24; i++) {
                int before = L.InTransit(mill.TileId, cargo);
                Do(() => world.QueueIndustrySupply(mill.TileId, cargo));
                if (L.InTransit(mill.TileId, cargo) == before) break;
            }
        }
    }

    private void Found(ForestIndustry kind)
    {
        int side = kind.PlotSide(), depot = L.Depots[0].TileId, count = L.Mills.Count;
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).OrderBy(t => Math.Abs(t / Rows - depot / Rows) + Math.Abs(t % Rows - depot % Rows))) {
            if (world.PlantLane(tile, side, 0) == 0) continue;
            Do(() => world.QueuePlantInvestment(tile, kind));
            if (L.Mills.Count > count) { founded++; Say($"FOUND {kind} at {tile}"); return; }
        }
        Once("plant " + kind, $"no place for {kind}: {L.Status}");
    }

    private void Park(Depot depot)
    {
        int lots = L.Lots(depot);
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).Where(t => Math.Abs(t / Rows - depot.TileId / Rows) <= 4 && Math.Abs(t % Rows - depot.TileId % Rows) <= 4)) {
            Do(() => world.QueuePlaceParking(tile));
            if (L.Status.Contains("buldózer")) { Do(() => world.QueueBulldoze(tile, tile + Rows + 1, BulldozeFilter.Trees)); Do(() => world.QueuePlaceParking(tile)); }
            if (L.Lots(depot) > lots) { Say($"PARKING at {tile / Rows},{tile % Rows}"); return; }
            if (!L.Status.Contains("egy csarnok")) Once($"parking {tile}", $"parking {tile / Rows},{tile % Rows}: {L.Status}");
        }
        Once("parking", $"no place for parking beside {string.Join(' ', depot.Footprint.Select(t => $"{t / Rows},{t % Rows}"))}");
    }

    private void Replant()
    {
        int planted = 0;
        foreach (int tile in felled.ToArray()) {
            if (world.Balance < 700 || planted >= 40) break;
            if (world.Map.IsNetworkTile(tile) || L.SiteAt(tile) != null || world.Forest.AvailableTimber(tile) > 0) continue;
            double before = world.Expenses; Do(() => world.QueuePlantForest(tile, ForestSpecies.Spruce));
            if (world.Expenses > before) { planted++; felled.Remove(tile); }
        }
        if (planted > 0) Once("plant", $"planted {planted} tiles");
    }

    private void Once(string key, string text) { if (noted.Count < 60 && noted.Add(key)) Say(text); }
}
