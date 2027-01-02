using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Map;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>A proposal only. The ordinary road commands own clearing, charging, wear and replay.</summary>
internal sealed class RoadNetworkPlan
{
    internal readonly record struct Stroke(int Start, int End);
    private readonly TerrainMap map;
    private readonly ulong revision;
    internal RoadPaving Paving { get; }
    internal Stroke[] Roads { get; }
    internal uint[] Overlay { get; }
    internal int TileCount { get; }
    internal (Vector3 Min, Vector3 Max) Bounds { get; }
    internal int Junctions { get; }
    internal double Cost { get; }
    internal readonly record struct Estimate(double Cost, double Timber, bool Connected, int InvalidTile, bool HasLanding,
        int NewTiles, int RebuiltTiles, ForestryLogistics.Opening Opens = default);

    internal static List<int> AccessTiles(SimulationWorld world, int site, bool extra)
    {
        var l = world.Logistics;
        var mill = l.MillAt(site);
        if (mill == null && l.StackAt(site) == null) return new();
        if (!extra) return l.DestinationDocks(site);

        var map = world.Map;
        var choices = new List<int>();
        Span<int> neighbours = stackalloc int[4];
        foreach (int id in mill?.Footprint ?? new[] { site }) {
            int length = map.GetTileNeighbours(id, neighbours);
            foreach (int next in neighbours[..length]) {
                if (map.IsNetworkTile(next) || l.StackAt(next) != null || choices.Contains(next)) continue;
                if (map.CanBuildRoadStep(new(next, RoadEdge.NW | RoadEdge.SE)) ||
                    map.CanBuildRoadStep(new(next, RoadEdge.WS | RoadEdge.EN))) choices.Add(next);
            }
        }
        choices.Sort();
        return choices;
    }

    internal sealed record AccessOffer(TerrainMap Map, ulong Revision, int Site, bool Extra,
        int From, int To, RoadPaving Surface, Estimate Quote, bool Shared)
    {
        internal static AccessOffer Create(SimulationWorld world, int site, bool extra, int from, int to, RoadPaving surface)
        {
            var map = world.Map;
            if (from == to || !map.IsValidTileId(from) || !map.IsValidTileId(to)) return null;
            var options = AccessTiles(world, site, extra);
            if (!options.Contains(from) && !options.Contains(to)) return null;
            var steps = map.BuildRoadPlan(map.Tiles[from], map.Tiles[to]);
            if (!extra) {
                var dock = options.Contains(from) ? steps[0] : steps[^1];
                if (map.HasRoadStep(dock) || !steps.Any(s => s.TileId != dock.TileId && map.JoinsNetwork(s, dock.TileId))) return null;
            }
            var quote = Inspect(world, steps, surface);
            if (!quote.Connected || quote.InvalidTile >= 0 || !quote.HasLanding) return null;
            var docks = world.Logistics.DestinationDocks(site);
            if (steps.All(map.HasRoadStep) || steps.Any(step => world.Logistics.StackAt(step.TileId) != null)) return null;
            bool shared = !extra || steps.Any(step => docks.Contains(step.TileId));
            return new(map, map.NavigationVersion, site, extra, from, to, surface, quote, shared);
        }

        internal bool TryQueue(SimulationWorld world)
        {
            if (Map != world.Map || Revision != Map.NavigationVersion ||
                this != Create(world, Site, Extra, From, To, Surface)) return false;
            world.QueueRoadPath(From, To, false, Surface, measureTraffic: true);
            return true;
        }
    }

    internal static Estimate Inspect(SimulationWorld world, int from, int to, RoadPaving paving, RoadBend bend = RoadBend.Natural) =>
        Inspect(world, world.Map.BuildRoadPlan(world.Map.Tiles[from], world.Map.Tiles[to], bend: bend), paving);

    private static Estimate Inspect(SimulationWorld world, List<TerrainMap.RoadPlanStep> steps, RoadPaving paving)
    {
        var map = world.Map;
        var changes = steps.Where(s => map.ChangesRoad(s, paving)).ToArray();
        int rebuilt = changes.Count(s => map.IsRoadTile(s.TileId));
        double timber = changes.Where(s => world.Logistics.OwnLand(s.TileId)).Sum(s => (double)world.Forest.AvailableTimber(s.TileId));
        bool storage = true;
        if (timber > 0 || changes.Any(s => world.Forest.IndividualTrees.TryGet(s.TileId, out var patch) && patch.DeadTrees?.Count > 0)) {
            var landing = new WorkResult<int>();
            SimulationWork.Complete(world.Logistics.ConstructionLandingWork(steps.Select(s => s.TileId).ToArray(), landing));
            storage = landing.Value >= 0;
        }
        return new(StrokeCost(world, changes.Length, paving), timber, steps.Any(s => map.JoinsNetwork(s)), Foreign(world, steps) is >= 0 and var tile ? tile : map.FirstInvalidRoadTile(steps), storage,
            changes.Length - rebuilt, rebuilt, world.Logistics.OpeningBy(changes.Select(s => s.TileId), paving));
    }

    internal const string NoLanding = "Az útépítéshez nincs szabad saranghely a nyomvonal mellett. A faanyag megőrzéséhez hagyj szabad területet.";

    /// <summary>The first tile of a stroke that lies on another estate's land, or -1.</summary>
    private static int Foreign(SimulationWorld world, List<TerrainMap.RoadPlanStep> steps) =>
        steps.FindIndex(s => !world.Logistics.OpenLand(s.TileId)) is >= 0 and var i ? steps[i].TileId : -1;

    /// <summary>Why a stroke would not be built whole, and the tile that blocks it (-1: no single tile).</summary>
    internal readonly record struct RouteProblem(int Tile, string Message);

    /// <summary>The answer the road and trail commands act on, without changing the world. No paving asks about a skid trail; null means it can be built.</summary>
    internal static RouteProblem? Problem(SimulationWorld world, int from, int to, RoadPaving? paving)
    {
        int blocked;
        if (Foreign(world, world.Map.BuildRoadPlan(world.Map.Tiles[from], world.Map.Tiles[to])) is >= 0 and var foreign) return new(foreign, SimulationWorld.ForeignLand);
        if (paving is { } surface) {
            var estimate = Inspect(world, from, to, surface);
            blocked = estimate.InvalidTile;
            if (blocked < 0) return estimate.HasLanding ? null : new(-1, NoLanding);
        } else {
            var check = new WorkResult<(int Blocked, bool Connected)>();
            SimulationWork.Complete(world.Map.CheckSkidTrailPathWork(from, to, check));
            return TrailProblem(world.Map, from, to, check.Value);
        }
        return Blocked(blocked);
    }

    private static RouteProblem Blocked(int tile) => new(tile, $"A nyomvonal nem építhető a #{tile} csempén. Válassz másik végpontot.");

    /// <summary>The trail answer from a finished path check; a command runs that check in slices.</summary>
    internal static RouteProblem? TrailProblem(TerrainMap map, int from, int to, (int Blocked, bool Connected) check)
    {
        if (check.Blocked >= 0) return Blocked(check.Blocked);
        if (!check.Connected) return new(-1, "A közelítőnyom nem ér el utat. Úthoz vagy úthoz kötött nyomhoz csatlakoztasd.");
        return map.BuildRoadPlan(map.Tiles[from], map.Tiles[to]).Any(step => map.CanMarkSkidTrail(step.TileId)
            && (map.GetNetworkEdges(step.TileId) | step.Edges) != map.GetSkidTrailEdges(step.TileId))
            ? null : new(-1, "Itt már végig út vagy közelítőnyom van.");
    }

    internal readonly record struct PassingEstimate(int From, int To, int Step, double Cost, double UsableMetres,
        double RequiredMetres, RouteProblem? Problem)
    {
        internal string Summary => $"Hasznos {UsableMetres:0.#} m · szükséges {RequiredMetres:0.#} m · {Cost:0.#} eFt";
    }

    internal static PassingEstimate PassingPlace(SimulationWorld world, int from, int to, bool remove = false, bool startingEstate = false)
    {
        var map = world.Map;
        var truck = TruckGeometry.Standard;
        double required = (truck.Cab.Max.X - truck.Trailer.Min.X) * truck.RoadScale / WorldScale.MetresToWorld
            + 2 * world.Tuning[Tune.StandstillGap];
        double cost = 0, usable = 0;
        int rows = map.Settings.TileRows, step = from / rows == to / rows ? 1 : rows;
        if (from > to) (from, to) = (to, from);
        PassingEstimate Reject(int tile, string error) => new(from, to, step, cost, usable, required, new(tile, error));
        if (!map.IsValidTileId(from) || !map.IsValidTileId(to) || map.StrokeBends(from, to))
            return Reject(-1, "A kitérőt egyenes szakaszon jelöld ki.");
        if (from == to) {
            if (!remove) return Reject(from, "Egyetlen csempén nem fér el kitérő.");
            step = Math.Max(1, map.PassingAxis(from));
        }

        // Adjacent strokes form one run. A former taper turned into a full lane costs just the missing half.
        bool Continues(int a, int b) => map.IsPassingPlace(b) && map.PassingAxis(b) == step && map.AreNetworkNeighbours(a, b);
        if (!remove) {
            while (Continues(from, from - step)) from -= step;
            while (Continues(to, to + step)) to += step;
        }
        double length = (step == 1 ? map.TileHeight : map.TileWidth) / WorldScale.MetresToWorld;
        usable = Math.Max(0, (to - from) / step - 1) * length;
        if (!remove && usable < required)
            return Reject(-1, $"A két átmenettel legalább {2 + Math.Ceiling(required / length)} csempe kell.");
        int limit = Math.Min(map.TileWidth, map.TileHeight);
        float wide = TerrainMap.SurfaceWidth(RoadPaving.Asphalt);
        if (!remove && limit < wide) return Reject(-1, "A csempe túl keskeny két sávhoz.");
        for (int tile = from; tile <= to; tile += step) {
            bool marked = map.IsPassingPlace(tile);
            if (remove && !marked) return Reject(tile, $"A #{tile} csempén nincs kitérő.");
            if (remove && tile != from && !map.AreNetworkNeighbours(tile - step, tile))
                return Reject(tile, "Bontáshoz egyetlen összefüggő kitérőt jelölj ki.");
            var paving = map.GetRoadPaving(tile);
            if (!remove && (paving.TwoLanes() || map.PassingAxis(tile) != step ||
                tile != from && !map.AreNetworkNeighbours(tile - step, tile)))
                return Reject(tile, $"A #{tile} csempén összefüggő, egyenes II. osztályú út kell, átjáró nélkül.");
            if (!remove && (map.HasGroundReservation(tile) || map.IsBuildingTile(tile)))
                return Reject(tile, $"A #{tile} csempét más építmény foglalja.");
            if (Occupied(world, tile)) return Reject(tile, $"A #{tile} csempén jármű áll vagy halad.");
            if (remove || startingEstate) continue;
            double added = (tile == from || tile == to ? .5 : 1) - (!marked ? 0 : map.HasPassingWidth(tile) ? 1 : .5);
            if (added <= 0) continue;
            double width = TerrainMap.SurfaceWidth(paving);
            cost += added * StrokeCost(world, 1, paving) * (wide - width) / width;
        }
        if (remove && (Continues(from, from - step) && Occupied(world, from - step)
            || Continues(to, to + step) && Occupied(world, to + step)))
            return Reject(-1, "Az új átmenet helye foglalt.");
        if (cost > 0 && !world.CanAfford(cost)) return Reject(-1, Economy.NoFunds);
        return new(from, to, step, cost, usable, required, null);
    }

    internal static bool Occupied(SimulationWorld world, int tile) =>
        world.Map.HasMobileObject(tile) || world.Logistics.CrossingTaken(tile);

    internal static double StrokeCost(SimulationWorld world, int changes, RoadPaving paving) => changes == 0 ? 0
        : world.Logistics.Gameplay.Evaluate("road.buildCost", changes, RoadCosts.Build(paving, world.Tuning), (int)paving.Surface());

    private RoadNetworkPlan(SimulationWorld world, RoadPaving paving, Stroke[] roads)
    {
        map = world.Map;
        revision = map.NavigationVersion;
        Paving = paving;
        Roads = roads;
        Overlay = new uint[map.Tiles.Count];
        var arms = new Dictionary<int, RoadEdge>();
        foreach (var road in roads) {
            int changes = 0;
            foreach (var step in map.BuildRoadPlan(map.Tiles[road.Start], map.Tiles[road.End])) {
                int tile = step.TileId;
                bool first = !arms.ContainsKey(tile);
                if (!map.HasRoadStep(step) || first && map.GetRoadPaving(tile) != paving) changes++;
                arms[tile] = arms.GetValueOrDefault(tile) | step.Edges | map.GetNetworkEdges(tile);
            }
            Cost += StrokeCost(world, changes, paving);
        }
        TileCount = arms.Count;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var (id, edges) in arms) {
            var tile = map.Tiles[id];
            Include(tile.W); Include(tile.S); Include(tile.E); Include(tile.N);
            bool junction = TerrainMap.CountEdges(edges) >= 3;
            if (junction) Junctions++;
            Overlay[id] = junction ? 0xDA37BFFF : 0xC0F2C538;
        }
        Bounds = (min, max);

        void Include(Node node)
        {
            var point = new Vector3(node.xPos, node.yPos, node.zPos);
            min = Vector3.ComponentMin(min, point);
            max = Vector3.ComponentMax(max, point);
        }
    }

    /// <summary>
    /// The shortest buildable link from the network to a tile on or beside the compartment, as a one-stroke plan:
    /// its overlay is the ghost road and TryQueue lays exactly that stroke. Null without a network or a buildable link.
    /// </summary>
    internal static RoadNetworkPlan ToCompartment(SimulationWorld world, ForestCompartment parcel, RoadPaving paving)
    {
        var map = world.Map;
        int count = map.Tiles.Count;
        var inside = parcel.Tiles.ToHashSet();
        // Breadth-first from every network tile; the first tile touching the compartment ends the link.
        // shortcut: the search ignores water and buildings, so a blocked nearest link gives no ghost; search buildable steps if that bites.
        var from = new int[count];
        Array.Fill(from, -1);
        var queue = new Queue<int>();
        for (int id = 0; id < count; id++)
            if (map.IsNetworkTile(id)) { from[id] = id; queue.Enqueue(id); }
        Span<int> next = stackalloc int[4];
        while (queue.TryDequeue(out int tile)) {
            bool touches = inside.Contains(tile);
            int n = map.GetTileNeighbours(tile, next);
            for (int i = 0; i < n && !touches; i++) touches = inside.Contains(next[i]);
            if (touches && from[tile] != tile) {
                var plan = new RoadNetworkPlan(world, paving, [new(from[tile], tile)]);
                var quote = Inspect(world, from[tile], tile, paving);
                return quote.Connected && quote.InvalidTile < 0 ? plan : null;
            }
            for (int i = 0; i < n; i++)
                if (from[next[i]] < 0) { from[next[i]] = from[tile]; queue.Enqueue(next[i]); }
        }
        return null;
    }

    internal bool IsCurrent(SimulationWorld world) => map == world.Map && revision == map.NavigationVersion;

    internal bool TryQueue(SimulationWorld world)
    {
        if (!IsCurrent(world)) return false;
        // Mobile occupancy, ground reservations and the price can change without a topology edit.
        var current = Create(world, Paving);
        if (current == null || !Roads.SequenceEqual(current.Roads) || Cost != current.Cost) return false;
        foreach (var road in Roads) world.QueueRoadPath(road.Start, road.End, false, Paving);
        return true;
    }

    internal static RoadNetworkPlan Create(SimulationWorld world, RoadPaving paving)
    {
        var terrain = world.Map;
        int rows = terrain.Settings.TileRows, count = terrain.Tiles.Count;
        const RoadEdge along = RoadEdge.NW | RoadEdge.SE, across = RoadEdge.WS | RoadEdge.EN;
        var allowed = new RoadEdge[count];
        var score = new int[count];
        var neighbours = new int[4];
        for (int id = 0; id < count; id++) {
            var tile = terrain.Tiles[id];
            if (terrain.AnalyzeRoadPlacement(tile, along).IsValid) allowed[id] |= along;
            if (terrain.AnalyzeRoadPlacement(tile, across).IsValid) allowed[id] |= across;
            // Keep a flat centre for both crossing arms.
            if (allowed[id] == (along | across) && !terrain.AnalyzeRoadPlacement(tile, along | across).IsValid)
                allowed[id] = RoadEdge.None;
            score[id] = terrain.IsBuildingTile(id) ? 0 : 1;
            int n = terrain.GetTileNeighbours(id, neighbours);
            for (int i = 0; i < n; i++) {
                int other = neighbours[i];
                if (terrain.IsBuildingTile(other) || world.Logistics.StackAt(other) != null) score[id] += 100;
            }
        }

        // Grow both arms only along uninterrupted buildable runs, never across a row boundary.
        int Reach(int tile, int step, RoadEdge direction, int max)
        {
            int length = 0;
            for (; length < max; length++) {
                int next = tile + step;
                if ((uint)next >= count || Math.Abs(step) == 1 && tile / rows != next / rows ||
                    (allowed[next] & direction) == 0) break;
                tile = next;
            }
            return length;
        }

        int best = 0;
        Stroke[] roads = null;
        foreach (int du in new[] { rows, 1 }) {
            int dv = du == rows ? 1 : rows;
            var u = du == rows ? along : across;
            var v = du == rows ? across : along;
            for (int a = 0; a < count; a++) {
                if (allowed[a] != (along | across)) continue;
                int left = Reach(a, -du, u, 4), right = Reach(a, du, u, 11);
                int up = Reach(a, -dv, v, 5), down = Reach(a, dv, v, 5);
                if (left < 1 || up < 1 || down < 1) continue;
                for (int gap = 3; gap <= Math.Min(7, right - 1); gap++) {
                    int b = a + gap * du;
                    if (allowed[b] != (along | across)) continue;
                    int top = Reach(b, -dv, v, 5), bottom = Reach(b, dv, v, 5);
                    if (top < 1 || bottom < 1) continue;
                    int start = a - left * du, end = a + Math.Min(right, gap + 4) * du;
                    int value = 0, additions = 0;
                    bool joins = false;
                    void Include(int id)
                    {
                        value += score[id];
                        joins |= terrain.IsNetworkTile(id);
                        if (!terrain.IsRoadTile(id)) additions++;
                    }
                    for (int i = start; i <= end; i += du) Include(i);
                    for (int i = -up; i <= down; i++) if (i != 0) Include(a + i * dv);
                    for (int i = -top; i <= bottom; i++) if (i != 0) Include(b + i * dv);
                    value += additions + (joins ? 80 : 0);
                    if (additions == 0 || value <= best) continue;
                    Stroke[] candidate = [new(start, end), new(a - up * dv, a + down * dv), new(b - top * dv, b + bottom * dv)];
                    if (!terrain.CanBuildRoadSequence(candidate.SelectMany(road =>
                        terrain.BuildRoadPlan(terrain.Tiles[road.Start], terrain.Tiles[road.End])))) continue;
                    best = value;
                    roads = candidate;
                }
            }
        }
        if (roads == null) return null;
        var plan = new RoadNetworkPlan(world, paving, roads);
        return plan.HasStorage(world) ? plan : null;
    }

    private bool HasStorage(SimulationWorld world)
    {
        // A stroke can create a new timber stack. Check its actual first choice,
        // including the roads that will already exist when later strokes run.
        var built = new HashSet<int>();
        foreach (var road in Roads) {
            var tiles = map.BuildRoadPlan(map.Tiles[road.Start], map.Tiles[road.End]).Select(s => s.TileId).ToArray();
            if (tiles.Any(tile => !built.Contains(tile) && (world.Forest.AvailableTimber(tile) > 0 ||
                world.Forest.IndividualTrees.TryGet(tile, out var patch) && patch.DeadTrees?.Count > 0))) {
                var landing = new WorkResult<int>();
                SimulationWork.Complete(world.Logistics.ConstructionLandingWork(tiles, landing, built));
                if (landing.Value < 0 || Overlay[landing.Value] != 0) return false;
            }
            built.UnionWith(tiles);
        }
        return true;
    }
}
