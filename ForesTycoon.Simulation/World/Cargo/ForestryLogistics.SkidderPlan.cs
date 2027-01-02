using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>What one click on a marked stand would do. <paramref name="Problem"/> says why it cannot be done.</summary>
/// <param name="Stand">The trail tile the skidder works from first.</param>
/// <param name="NewTrail">The stroke it opens to get there, in drawing order; empty where a trail is in reach.</param>
/// <param name="Approach">Its way on the present network, up to the stand or to where the new trail begins.</param>
internal sealed record SkidderPlan(string Problem, HarvestSite Site = null, int Stand = -1, int[] NewTrail = null, int Landing = -1, bool NewLanding = false, int[] Approach = null);

partial class ForestryLogistics
{
    /// <summary>A trail a machine opened for itself starts as trodden as one that has seen a few turns.</summary>
    internal const float OpenedTrailWear = .3f;
    private const string MarkFirst = "Előbb jelöld ki vágásra.";

    /// <summary>A marked tree, a felled stem or loose wood of a stand. A standing tree and loose wood have one end.</summary>
    internal readonly record struct StandTimber(int Tile, ulong Id, PlanPoint At, PlanPoint Tip, float Volume, bool Standing);

    private PlanPoint Middle(int tile)
    {
        terrain.TryGetTileCenter(tile, out var at);
        return new PlanPoint(at.X, at.Y) * (1 / WorldScale.MetresToWorld);
    }

    private static PlanPoint Metres(OpenTK.Mathematics.Vector3 at) => new PlanPoint(at.X, at.Y) * (1 / WorldScale.MetresToWorld);

    /// <summary>Everything still to be brought out of a site, or only what a rope reaches from <paramref name="stand"/>.</summary>
    internal IEnumerable<int> StandTimberWork(HarvestSite site, List<StandTimber> result, int stand = -1)
    {
        // The network is surveyed only once there is wood to ask about.
        ForestAccess access = null;
        foreach (int id in site.Tiles) {
            yield return 1;
            if (!forest.IndividualTrees.TryGet(id, out var patch)) continue;
            int before = result.Count;
            if (patch.Logs != null) foreach (var log in patch.Logs) result.Add(OnGround(id, log));
            if (patch.UnattributedTimber > 0) result.Add(Loose(id, patch.UnattributedTimber));
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i];
                if (site.MarkedTrees != null && !site.MarkedTrees.Contains(tree.Id) || !forest.CanFell(tree)) continue;
                var at = TreeAt(id, tree);
                result.Add(new(id, tree.Id, at, at, ForestTree.Volume(tree.At(forest.ForestYear)), true));
            }
            if (stand >= 0) for (int i = result.Count - 1; i >= before; i--) if (!InRope(stand, result[i])) result.RemoveAt(i);
            if (result.Count == before || Tuning[Tune.ForestWorkReach] <= 0) continue;
            if (access == null) {
                access = new ForestAccess(terrain, this);
                foreach (int unit in access.SurveyWork()) yield return unit;
            }
            if (!access.Serves(id)) result.RemoveRange(before, result.Count - before);
        }
    }

    private StandTimber OnGround(int tile, GroundTimber log)
    {
        var (butt, tip, _) = terrain.GroundLogPlacement(terrain.Tiles[tile], log);
        return new(tile, log.Tree.Id, Metres(butt), Metres(tip), log.Volume, false);
    }
    private StandTimber Loose(int tile, float volume) => new(tile, 0, Middle(tile), Middle(tile), volume, false);

    private PlanPoint TreeAt(int tile, ForestTree tree) => TreeAt(tile, tree.U, tree.V);
    private PlanPoint TreeAt(int tile, float u, float v)
    {
        TerrainMap.SurfacePoint(terrain.Tiles[tile], u, v, out float x, out float y, out _);
        return new PlanPoint(x, y) * (1 / WorldScale.MetresToWorld);
    }

    // Planning and work measure the rope from the same point, so a stand never promises wood its crew cannot reach.
    internal bool InRope(int stand, in StandTimber timber)
    {
        var from = Middle(stand);
        var way = (timber.At - from).Length <= (timber.Tip - from).Length ? timber.At - from : timber.Tip - from;
        if (way.Length > Tuning[Tune.SkidderRope]) return false;
        // Nobody wades and nothing is winched through water.
        for (double t = TileMetres / 3; t < way.Length; t += TileMetres / 3) {
            var at = (from + way * (t / way.Length)) * WorldScale.MetresToWorld;
            if (terrain.TryGetTileCoordinates((float)at.X, (float)at.Y, out int u, out int v, out _, out _) && Wet(u * terrain.TilesPerSide + v)) return false;
        }
        return true;
    }

    /// <summary>Every road and trail tile a machine reaches from <paramref name="from"/>, with the steps to it.</summary>
    private IEnumerable<int> NetworkReachWork(int from, Dictionary<int, int> steps)
    {
        var queue = new Queue<int>(); steps[from] = 0; queue.Enqueue(from);
        int[] next = new int[4];
        while (queue.TryDequeue(out int tile)) {
            yield return 1;
            int count = terrain.GetTileNeighbours(tile, next);
            for (int i = 0; i < count; i++)
                if (!steps.ContainsKey(next[i]) && (terrain.IsNetworkTile(next[i]) || IsDepotTile(next[i])) && !Wet(next[i]) && CanDriveBetween(tile, next[i])) {
                    steps[next[i]] = steps[tile] + 1; queue.Enqueue(next[i]);
                }
        }
    }

    /// <summary>The trail tile whose rope reaches the most timber of the site; -1 when no trail comes near enough.</summary>
    internal IEnumerable<int> BestStandWork(HarvestSite site, int from, WorkResult<int> result, ForestMachine machine = null)
    {
        var timber = new List<StandTimber>(); var steps = new Dictionary<int, int>();
        foreach (int unit in StandTimberWork(site, timber)) yield return unit;
        foreach (int unit in NetworkReachWork(from, steps)) yield return unit;
        foreach (int unit in BestStandWork(timber, steps, machine, result)) yield return unit;
    }

    private IEnumerable<int> BestStandWork(List<StandTimber> timber, Dictionary<int, int> steps, ForestMachine machine, WorkResult<int> result)
    {
        result.Value = -1;
        double most = 0;
        foreach (var (tile, distance) in steps) {
            if (!terrain.IsSkidTrail(tile) || terrain.IsRoadTile(tile) || Machines.Exists(m => m != machine && m.Crew?.Stand == tile)) continue;
            yield return 1;
            double volume = 0;
            foreach (var item in timber) if (InRope(tile, item)) volume += item.Volume;
            if (volume <= .001 || volume < most - .001) continue;
            if (volume > most + .001 || (distance, tile).CompareTo((steps[result.Value], result.Value)) < 0) { most = volume; result.Value = tile; }
        }
    }

    // The nearest wooded tile of the stand that a stroke from the network reaches. It only looks.
    private IEnumerable<int> FindOpeningWork(List<StandTimber> timber, Dictionary<int, int> steps, WorkResult<int[]> result)
    {
        result.Value = [];
        var network = steps.Keys.Where(terrain.IsNetworkTile).Select(t => (Tile: t, At: Middle(t))).ToArray();
        var targets = new List<(double Distance, int Tile, int[] Starts)>();
        // It never stands on a road, not even for a stem that lies there: one beside it has that in reach.
        foreach (int tile in timber.Select(t => t.Tile).Distinct().Where(t => !terrain.IsRoadTile(t))) {
            yield return 1;
            var at = Middle(tile);
            var starts = network.OrderBy(n => (n.At - at).Length).ThenBy(n => n.Tile).Take(3).ToArray();
            if (starts.Length > 0) targets.Add(((starts[0].At - at).Length, tile, Array.ConvertAll(starts, s => s.Tile)));
        }
        targets.Sort((a, b) => (a.Distance, a.Tile).CompareTo((b.Distance, b.Tile)));
        var check = new WorkResult<(int Blocked, bool Connected)>();
        // shortcut: straight and L-shaped strokes from the three nearest tiles only; route round water if players meet stands it shuts off
        foreach (var target in targets.Take(12))
            foreach (int start in target.Starts)
                foreach (var (a, b) in new[] { (start, target.Tile), (target.Tile, start) }) {
                    foreach (int unit in terrain.CheckSkidTrailPathWork(a, b, check)) yield return unit;
                    if (!check.Value.Connected) continue;
                    int[] stroke = terrain.RoadPlanSteps(terrain.Tiles[a], terrain.Tiles[b]).Select(s => s.TileId).ToArray();
                    if (!Array.TrueForAll(stroke, OpenLand)) continue;
                    result.Value = stroke;
                    yield break;
                }
    }

    /// <summary>The landing nearest to where a trail runs into the road: one that stands there, or the place for a new one.</summary>
    /// <param name="stems">Whole stems are put down there: a clear place beside it along the road counts more than nearness.</param>
    private IEnumerable<int> FindLandingWork(int junction, Predicate<int> closed, bool stems, WorkResult<(int Tile, bool New)> result)
    {
        result.Value = (-1, false);
        double reach = CrewLandingReach * TileMetres;
        var from = Middle(junction);
        double Distance(int tile) => (Middle(tile) - from).Length;
        // Stems trail behind in line only after a straight run along the road: right at the trail mouth they would lie across it.
        double Reached(int tile) => Distance(tile) + (stems ? Math.Max(0, 3.2 * TileMetres - Distance(tile)) * 4 : 0);
        var path = new WorkResult<int[]>();
        foreach (var stack in Stacks.Where(s => Mine(s.Estate) && !closed(s.Tile) && Distance(s.Tile) <= reach && IsRoadLanding(s.Tile)).OrderBy(s => Reached(s.Tile))) {
            foreach (int unit in FindPathWork(null, junction, DestinationDocks(stack.Tile).Contains, path, networkOnly: true)) yield return unit;
            if (path.Value != null) { result.Value = (stack.Tile, false); yield break; }
        }
        double Cost(int tile) {
            double cost = Reached(tile) + (AtGate(tile) ? 100 * TileMetres : 0);
            if (!stems) return cost;
            int cramped = 0;
            Span<int> beside = stackalloc int[4];
            foreach (int next in beside[..terrain.GetTileNeighbours(tile, beside)]) if (terrain.IsBuildingTile(next) || !terrain.IsNetworkTile(next) && forest.HasPhysicalObjects(next)) cramped++;
            return cost + cramped * 2 * TileMetres;
        }
        foreach (bool clearing in stems ? new[] { false, true } : [false]) {
            var places = new List<(double Cost, int Tile)>();
            for (int tile = 0; tile < terrain.Tiles.Count; tile++) {
                if ((tile & 63) == 0) yield return 1;
                if (Distance(tile) > reach || closed(tile) || !(clearing ? CanOpenLanding(tile) : CanPlaceStack(tile)) || !IsRoadLanding(tile)) continue;
                places.Add((Cost(tile), tile));
            }
            places.Sort();
            foreach (var place in places.Take(8)) {
                foreach (int unit in FindPathWork(null, junction, DestinationDocks(place.Tile).Contains, path, networkOnly: true)) yield return unit;
                if (path.Value != null) { result.Value = (place.Tile, true); yield break; }
            }
        }
    }

    // A truck loading there would stand across the way out of a yard or a plant: only where there is no other place.
    private bool AtGate(int tile)
    {
        int rows = terrain.Settings.TileRows;
        foreach (int dock in DestinationDocks(tile))
            foreach (int[] building in Depots.Select(d => d.Footprint).Concat(Mills.Select(m => m.Footprint)))
                foreach (var (_, road) in terrain.GatesOf(building) ?? [])
                    if (Math.Abs(dock / rows - road / rows) + Math.Abs(dock % rows - road % rows) <= 2) return true;
        return false;
    }

    // As CanPlaceStack, for a place whose trees may go.
    private bool CanOpenLanding(int tile) => OwnLand(tile) && !terrain.IsNetworkTile(tile) && !terrain.IsBuildingTile(tile) && !terrain.HasMobileObject(tile) && terrain.CanCarrySkidTrail(tile) && terrain.HasNetworkDock(tile);

    /// <summary>Where a skidder sent to <paramref name="tile"/> would work and put its wood. It changes nothing.</summary>
    internal IEnumerable<int> PlanSkidderWork(ForestMachine machine, int tile, WorkResult<SkidderPlan> result)
    {
        var site = OwnFellingFor(tile);
        var timber = new List<StandTimber>();
        if (site != null) foreach (int unit in StandTimberWork(site, timber)) yield return unit;
        if (timber.Count == 0) { result.Value = new(site != null && Volume(site) > .001f ? "Ezt az erdőrészt innen még nem éri el az erdőművelés." : MarkFirst); yield break; }
        if (MachineOrderRejection(machine, null, false, true) is { } rejection) { result.Value = new(rejection); yield break; }
        int from = OrderOrigin(machine);
        var steps = new Dictionary<int, int>();
        foreach (int unit in NetworkReachWork(from, steps)) yield return unit;
        var stand = new WorkResult<int>();
        foreach (int unit in BestStandWork(timber, steps, machine, stand)) yield return unit;
        var opening = new WorkResult<int[]> { Value = [] };
        int joins = stand.Value;
        if (stand.Value < 0) {
            foreach (int unit in FindOpeningWork(timber, steps, opening)) yield return unit;
            if (opening.Value.Length == 0) {
                result.Value = new("Ide nem lehet nyomot nyitni: víz vagy épület zárja el. Húzz közelítőnyomot az úttól a vágásig.", site);
                yield break;
            }
            bool outward = steps.ContainsKey(opening.Value[0]) && terrain.IsNetworkTile(opening.Value[0]);
            (joins, stand.Value) = outward ? (opening.Value[0], opening.Value[^1]) : (opening.Value[^1], opening.Value[0]);
        }
        var way = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, joins, terrain.IsRoadTile, way, networkOnly: true)) yield return unit;
        if (way.Value == null) { result.Value = new("A közelítőnyom nem ér ki útra. Kösd úthoz, aztán küldd újra a gépet.", site); yield break; }
        var landing = new WorkResult<(int Tile, bool New)>();
        foreach (int unit in FindLandingWork(way.Value[^1], t => Array.IndexOf(opening.Value, t) >= 0, true, landing)) yield return unit;
        if (landing.Value.Tile < 0) { result.Value = new("Nincs hely rakodónak ott, ahol a nyom az útra ér. Tisztíts helyet az út mellett.", site); yield break; }
        foreach (int unit in FindPathWork(null, from, t => t == joins, way, networkOnly: true, agent: machine)) yield return unit;
        result.Value = way.Value == null ? new("A gép nem jut el idáig az úthálózaton.", site)
            : new(null, site, stand.Value, opening.Value, landing.Value.Tile, landing.Value.New, way.Value);
    }

    /// <summary>One click: the trail is opened where none reaches, the landing is chosen, and the skidder goes with its crew.</summary>
    internal IEnumerable<int> AssignSkidderWork(ForestMachine machine, int tile, WorkResult<bool> result)
    {
        var plan = new WorkResult<SkidderPlan>();
        foreach (int unit in PlanSkidderWork(machine, tile, plan)) yield return unit;
        if (plan.Value.Problem != null) { Status = plan.Value.Problem; yield break; }
        // Out at work the people come back first; a load in tow is put down before anything else.
        if (machine.Site != null && (machine.Cargo > 0 || machine.Crew.Landed.Count > 0 || Array.Exists(machine.Crew.Members, m => m.Task != CrewTask.Aboard))) {
            machine.HomeRequested = false;
            machine.Crew.Next = tile;
            Status = $"{MachineName(machine)} befejezi, ami a kezében van, aztán átáll a kijelölt vágásra.";
            result.Value = true; yield break;
        }
        foreach (int unit in StartSkidderWork(machine, plan.Value)) yield return unit;
        Status = $"{MachineName(machine)} a vágásba indult{(plan.Value.NewTrail.Length > 0 ? ", nyomot nyit magának" : "")}. Rakodó: #{StackAt(plan.Value.Landing).Id}.";
        result.Value = true;
    }

    private IEnumerable<int> StartSkidderWork(ForestMachine machine, SkidderPlan plan)
    {
        if (plan.NewLanding) {
            var cleared = new WorkResult<ForestClearance[]>();
            foreach (int unit in forest.ClearForConstructionWork([plan.Landing], cleared)) yield return unit;
            PlaceStack(plan.Landing);
            foreach (var wood in cleared.Value) { StoreConstructionTimber(plan.Landing, wood); yield return 1; }
        }
        foreach (int unit in OpenTrailWork(plan.NewTrail, plan.Landing)) yield return unit;
        Release(machine);
        machine.Site = plan.Site; machine.Destination = plan.Landing;
        machine.Crew.Stand = plan.Stand; machine.WorkTime = 0;
        Restart(machine);
    }

    // The machine breaks its own way in: free of charge, but the ground is trodden from the first pass on.
    private IEnumerable<int> OpenTrailWork(int[] stroke, int landing)
    {
        if (stroke.Length == 0) yield break;
        int[] fresh = Array.FindAll(stroke, t => !terrain.IsNetworkTile(t));
        var changed = new WorkResult<int[]>();
        foreach (int unit in terrain.MarkConnectedSkidTrailPathWork(stroke[0], stroke[^1], changed)) yield return unit;
        foreach (int tile in fresh) terrain.SetSkidTrailState(tile, OpenedTrailWear, 0);
        var wood = new List<ForestClearance>();
        foreach (int unit in forest.ClearStemsWork(Array.FindAll(stroke, terrain.IsSkidTrail), InTrailLane, wood)) yield return unit;
        foreach (var piece in wood) { StoreConstructionTimber(landing, piece); yield return 1; }
        InvalidateOrderPreviews();
    }

    /// <summary>Why the skidder waits for something its crew cannot help, or null.</summary>
    internal string SkidderWait(ForestMachine machine)
    {
        if (LandingFull(machine) && (machine.State == ForestMachineState.Unloading || machine.Crew.Phase == SkidderPhase.ToLanding || machine.Crew.Landed.Count > 0))
            return "A rakodó megtelt, ürítésre vár";
        if (AwaitsTrail(machine)) return "Vár: másik vonszoló jár a nyomon";
        if (WaitsForSeason(machine)) return "Idényen kívül szünetel";
        return null;
    }

    /// <summary>What the skidder and its people are doing.</summary>
    internal static string SkidderStatus(ForestMachine machine)
    {
        var crew = machine.Crew;
        return crew.Phase switch {
            SkidderPhase.ToStand => "A vágásba tart",
            SkidderPhase.AwaitStems => "Döntésre vár",
            SkidderPhase.Choke => $"Bekötés · {crew.Hooked}/{crew.Choked.Count}",
            SkidderPhase.Winch => "Behúzás",
            SkidderPhase.ToLanding => $"A rakodóra vonszol · {machine.Cargo:0.#} m³",
            SkidderPhase.Unhook => "Leteszi a törzseket",
            _ => "A brigád felszáll"
        };
    }
}
