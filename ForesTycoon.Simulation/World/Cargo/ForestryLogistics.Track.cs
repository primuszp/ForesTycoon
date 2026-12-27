using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal sealed partial class ForestryLogistics
{
    /// <param name="wooded">Trees may stand on it: laying track fells them onto a landing, as road building does.</param>
    private bool FreeRailTile(int tile, HashSet<int> replacing = null, bool wooded = false) =>
        !terrain.IsNetworkTile(tile) && !terrain.IsBuildingTile(tile) &&
        (!terrain.HasGroundReservation(tile) || replacing?.Contains(tile) == true) && !terrain.HasMobileObject(tile) &&
        CompartmentAt(tile) == null && (wooded || !forest.HasPhysicalObjects(tile)) && terrain.IsDryForestFloor(tile);

    private bool RailGradeAllowed(int from, int to)
    {
        terrain.TryGetTileCenter(from, out var a);
        terrain.TryGetTileCenter(to, out var b);
        return Math.Abs(a.Z - b.Z) <= .12 * (b - a).Length;
    }

    private double RailCost(int tiles, int stations) => Tuning[Tune.MacadamBuild] * (tiles * 1.5 + stations * 3);

    /// <summary>A loading station and a switch stay this many tiles apart, so a train waiting to load is clear of the shared track.</summary>
    internal const int SwitchClearance = 3;

    /// <summary>The tiles of the track around <paramref name="tile"/> that it is joined to, across every line.</summary>
    internal int RailLinks(int tile) => TrackLinks().GetValueOrDefault(tile)?.Count ?? 0;

    private Dictionary<int, HashSet<int>> TrackLinks()
    {
        var links = new Dictionary<int, HashSet<int>>();
        foreach (var line in AllTracks)
            for (int k = 1; k < line.Tiles.Length; k++) {
                Link(line.Tiles[k - 1], line.Tiles[k]);
                Link(line.Tiles[k], line.Tiles[k - 1]);
            }
        return links;
        void Link(int a, int b) { if (!links.TryGetValue(a, out var set)) links[a] = set = new(); set.Add(b); }
    }

    /// <summary>The ways a train may pass through each track tile: the pairs of neighbours a track joins there, smaller first.</summary>
    private Dictionary<int, HashSet<(int, int)>> TrackMoves()
    {
        var moves = new Dictionary<int, HashSet<(int, int)>>();
        foreach (var line in AllTracks)
            for (int k = 1; k + 1 < line.Tiles.Length; k++) {
                int t = line.Tiles[k];
                if (!moves.TryGetValue(t, out var set)) moves[t] = set = new();
                set.Add(Move(line.Tiles[k - 1], line.Tiles[k + 1]));
            }
        return moves;
    }

    private static (int, int) Move(int a, int b) => a < b ? (a, b) : (b, a);
    private static bool Straight(int tile, (int A, int B) move) => move.A + move.B == 2 * tile;

    /// <summary>
    /// Null when the ways through a tile form a plain track, a switch (a straight and one curve off one of its ends) or a
    /// diamond crossing (two straights); otherwise why not.
    /// </summary>
    internal static string JointProblem(int tile, IReadOnlyCollection<(int A, int B)> moves)
    {
        if (moves.Count <= 1) return null;
        if (moves.Count > 2) return "Egy csempén legfeljebb egy váltó vagy keresztezés lehet.";
        var (a, b) = (moves.First(), moves.Last());
        if (Straight(tile, a) && Straight(tile, b)) return null;
        if (Straight(tile, b)) (a, b) = (b, a);
        return Straight(tile, a) && !Straight(tile, b) && (b.A == a.A || b.A == a.B || b.B == a.A || b.B == a.B)
            ? null : "Itt csak váltó vagy merőleges keresztezés lehet.";
    }

    /// <summary>The receiving dock at the end of each track that has one, with its mill; only those a train from <paramref name="origin"/> serves.</summary>
    private Dictionary<int, int> MillDocks(int origin = -1) =>
        AllTracks.Where(t => t.To >= 0 && (origin < 0 || Serves(origin, MillAt(t.To)))).GroupBy(t => t.Tiles[^1]).ToDictionary(g => g.Key, g => g.First().To);

    /// <summary>
    /// The shortest way over the track from <paramref name="start"/>, entered from <paramref name="previous"/> (-1 at a free
    /// end), to a receiving dock; null when none is reachable. A route never uses a tile twice.
    /// </summary>
    private int[] RouteToMill(int previous, int start, int origin = -1)
    {
        var links = TrackLinks();
        var moves = TrackMoves();
        var docks = MillDocks(origin);
        var parent = new Dictionary<(int, int), (int, int)>();
        var queue = new Queue<(int Prev, int Tile)>();
        queue.Enqueue((previous, start));
        parent[(previous, start)] = (-2, -2);
        while (queue.TryDequeue(out var here)) {
            if (here.Prev >= 0 && docks.ContainsKey(here.Tile)) {
                var route = new List<int>();
                for (var s = here; s.Tile != -2; s = parent[s]) route.Add(s.Tile);
                if (previous >= 0) route.Add(previous);
                route.Reverse();
                // shortcut: a route that must revisit a tile (a figure of eight through a crossing) is not served.
                return route.Distinct().Count() == route.Count ? route.ToArray() : null;
            }
            foreach (int next in links.GetValueOrDefault(here.Tile) ?? []) {
                if (next == here.Prev || here.Prev >= 0 && moves.GetValueOrDefault(here.Tile)?.Contains(Move(here.Prev, next)) != true) continue;
                if (parent.TryAdd((here.Tile, next), here)) queue.Enqueue((here.Tile, next));
            }
        }
        return null;
    }

    /// <summary>The unfinished track whose free end is <paramref name="tile"/>: a station or another track may join there.</summary>
    internal RailLine OpenTrack(int tile) => RailLinks(tile) == 1 ? UnfinishedTracks.Find(p => p.OpenEnd(tile)) : null;

    /// <summary>
    /// Where a stroke starts or ends on the middle of a track: a switch on a straight, with the branch leaving sideways
    /// towards <paramref name="next"/>. Returns the track tile the switch curve joins, or -1 with a reason.
    /// </summary>
    private int SwitchJoin(int tile, int next, int far, Dictionary<int, HashSet<(int, int)>> moves, out string problem)
    {
        problem = null;
        var here = moves.GetValueOrDefault(tile);
        if (here == null) { problem = "Csak szabad pályavéghez csatlakozhatsz: állomásos végen nem folytatódhat a sín."; return -1; }
        if (here.Count > 1) { problem = "Ezen a csempén már van váltó vagy keresztezés."; return -1; }
        var (before, after) = here.First();
        if (!Straight(tile, (before, after))) { problem = "Váltó csak egyenes pályaszakaszra kerülhet."; return -1; }
        if (next == before || next == after) { problem = "A leágazás oldalra indul a vonalról: fordítsd meg a kanyart (Tab)."; return -1; }
        // The curve turns towards a mill when only one way leads there; otherwise the branch runs on away from its far end.
        bool toBefore = RouteToMill(tile, before) != null, toAfter = RouteToMill(tile, after) != null;
        if (toBefore != toAfter) return toBefore ? before : after;
        int size = terrain.TilesPerSide, step = after - tile;
        int along = Math.Abs(step) == 1 ? far % size - tile % size : far / size - tile / size;
        return along * Math.Sign(step) > 0 ? before : after;
    }

    private string NearLanding(int tile) =>
        AllTracks.Any(l => l.From >= 0 && Array.IndexOf(l.Tiles, tile) is int k && k >= 0 && k < SwitchClearance)
            ? "A váltó és a keresztezés legalább három csempére legyen a rakodó állomástól." : null;

    internal const string CrossingNearStation = "Vasúti átjáró legalább három csempére legyen az állomástól.";

    // A train standing at a station covers this much of its track; a level crossing there would stay closed all that time.
    private static bool AtStation(int[] tiles, int from, int to, int k) =>
        k >= 0 && (from >= 0 && k < SwitchClearance || to >= 0 && k >= tiles.Length - SwitchClearance);

    /// <summary>Whether a track tile lies under a train standing at a station.</summary>
    internal bool NearStation(int tile) => AllTracks.Any(l => AtStation(l.Tiles, l.From, l.To, Array.IndexOf(l.Tiles, tile)));

    internal RailPlan PlanTrack(int start, int end, RoadBend bend = RoadBend.Natural)
    {
        int[] stroke = [];
        RailPlan Reject(string message, int tile = -1) => new RailPlan(-1, -1, stroke, 0, message) { Obstacle = tile };
        if (!terrain.IsValidTileId(start) || !terrain.IsValidTileId(end) || start == end)
            return Reject("Húzd a pályát legalább két csempén át.");
        stroke = terrain.BuildRoadPlan(terrain.Tiles[start], terrain.Tiles[end], bend: bend).Select(s => s.TileId).ToArray();
        var left = OpenTrack(start);
        var right = OpenTrack(end);
        if (left != null && left == right) return Reject("A pálya nem zárható hurokká.");
        var moves = TrackMoves();
        int joinStart = -1, joinEnd = -1, switches = 0, added = 0, wooded = 0;
        var junctions = new List<(int, bool)>();
        for (int i = 0; i < stroke.Length; i++) {
            int tile = stroke[i];
            bool first = i == 0, last = i == stroke.Length - 1;
            if (first && left != null || last && right != null) continue;
            if (terrain.IsRoadTile(tile)) {
                if (terrain.IsPassingPlace(tile)) return Reject("A kitérőn nem épülhet átjáró. Előbb bontsd el a szélesítést.", tile);
                // A straight across a straight road on level ground: a level crossing.
                if (first || last || !terrain.LevelCrossingFits(tile, terrain.GetNetworkEdges(tile), terrain.PassEdges(stroke[i - 1], tile, stroke[i + 1])))
                    return Reject("Utat csak merőlegesen, egyenes és vízszintes útszakaszon keresztezhet a sín.", tile);
                added++;
                continue;
            }
            if (!IsRail(tile)) {
                if (!FreeRailTile(tile, wooded: true)) return Reject(!terrain.IsDryForestFloor(tile) ? "A sínhez száraz terep kell."
                    : terrain.IsSkidTrail(tile) ? "Itt közelítőnyom fut. Az átjáróhoz építs rá egyenes utat, vagy kerüld meg."
                    : StackAt(tile) is { } stack ? $"A #{stack.Id} sarang útban van. Kerüld meg, vagy ürítsd ki és bontsd el."
                    : terrain.IsBuildingTile(tile) ? "Épület áll a nyomvonalon. Vezesd mellette a sínt."
                    : terrain.HasMobileObject(tile) ? "Jármű van a nyomvonalon. Várd meg, amíg elhalad."
                    : CompartmentAt(tile) != null ? "A sínt az erdőrészlet határa mentén vezesd." : "Szabad terület kell a sínhez.", tile);
                if (forest.HasPhysicalObjects(tile)) wooded++;
                added++;
                continue;
            }
            string problem;
            if (first || last) {
                // A stroke that starts or ends on the middle of a track branches off it through a switch.
                int join = SwitchJoin(tile, first ? stroke[1] : stroke[^2], first ? end : start, moves, out problem);
                if (first) joinStart = join; else joinEnd = join;
                switches++;
            } else {
                // A straight stroke crosses a straight track square on: a diamond crossing.
                var way = Move(stroke[i - 1], stroke[i + 1]);
                var here = moves.GetValueOrDefault(tile);
                problem = !Straight(tile, way) || here is not { Count: 1 } || !Straight(tile, here.First()) || here.Contains(way)
                    ? "Sínt csak merőlegesen, egyenes szakaszon keresztezhetsz." : null;
            }
            problem ??= NearLanding(tile);
            if (problem != null) return Reject(problem, tile);
            junctions.Add((tile, !first && !last));
        }
        if (added == 0) return Reject("Ez a szakasz már megvan.");
        bool extends = left != null || right != null;
        if (!extends && Railways.Count + UnfinishedTracks.Count >= 32)
            return Reject("Elérted a 32 vonalas határt.");

        // Join free ends end to end; a switch adds the track tile its curve leads onto. Keep the loading end first.
        var tiles = new List<int>();
        if (left != null) tiles.AddRange(left.Tiles[^1] == start ? left.Tiles : left.Tiles.Reverse());
        else if (joinStart >= 0) tiles.Add(joinStart);
        tiles.AddRange(stroke.AsSpan(left == null ? 0 : 1, stroke.Length - (left == null ? 0 : 1) - (right == null ? 0 : 1)));
        if (right != null) tiles.AddRange(right.Tiles[0] == end ? right.Tiles : right.Tiles.Reverse());
        else if (joinEnd >= 0) tiles.Add(joinEnd);
        if (left is { From: >= 0 } && right is { From: >= 0 } || left is { To: >= 0 } && right is { To: >= 0 })
            return Reject("Két azonos típusú állomás nem köthető össze.");
        if (left is { To: >= 0 } || right is { From: >= 0 }) tiles.Reverse();
        // A crossing may join two different lines, but a saved line must visit each tile only once.
        var visited = new HashSet<int>();
        foreach (int tile in tiles)
            if (!visited.Add(tile)) return Reject("A pálya nem keresztezheti önmagát.", tile);
        var laid = tiles.ToArray();
        int from = Math.Max(left?.From ?? -1, right?.From ?? -1), to = Math.Max(left?.To ?? -1, right?.To ?? -1);
        if (from >= 0 && to >= 0 && !Serves(from, MillAt(to)))
            return Reject("A két állomás között nincs mit szállítani: rakodóról fát fogadó üzembe, telephelyről ipari üzembe, forrásüzemből az áruját használó üzembe, üzemből a termékét vevőhöz jár vonat.");
        foreach (int tile in stroke)
            if (terrain.IsRoadTile(tile) && AtStation(laid, from, to, Array.IndexOf(laid, tile))) return Reject(CrossingNearStation, tile);
        var heights = new Dictionary<int, int>();
        int obstacle = terrain.FirstInvalidRailTile(tiles, heights);
        if (obstacle >= 0) return Reject(IsRail(obstacle) ? "A meglévő sín ágyazata ezt a csatlakozást nem engedi." : "Ide nem építhető töltés. Válassz másik nyomvonalat.", obstacle);
        int foundations = terrain.FoundationTiles(stroke.Where(t => !IsRail(t)), heights);
        return new(from, to, laid, RailCost(added,0) + foundations * Tuning[Tune.RailFoundationCost] + switches * Tuning[Tune.RailSwitchCost] + wooded * Tuning[Tune.BulldozeCostPerTile], Edit: new(start,end,false,bend)) { BedHeights = heights, Junctions = junctions.ToArray() };
    }

    internal double StationCost => RailCost(0,1);

    // Use the same adjacent facilities for the drag hint, station picker and command validation.
    internal int StationTargets(int endpoint, int from, int to, Span<int> targets)
    {
        int n = terrain.GetTileNeighbours(endpoint, targets), count = 0;
        for (int i = 0; i < n; i++) {
            int tile = targets[i];
            bool origin = from < 0 && (to < 0 || Serves(tile, MillAt(to)));
            if (origin && StackAt(tile) != null && RailGradeAllowed(endpoint,tile) && !AllTracks.Any(p => p.From == tile))
                targets[count++] = tile;
            // With no receiving station yet a plant is one itself; it starts a line only towards the buyer of its product.
            else if (origin && SupplyYard(tile) is { } yard && (to >= 0 || MillAt(tile) is not { Product: null })) {
                if (!AllTracks.Any(p => p.From == yard.TileId) && !targets[..count].Contains(yard.TileId)) targets[count++] = yard.TileId;
            }
            // A compartment beside the track: the station marks its landing there.
            else if (origin && StackAt(tile) == null && CompartmentAt(tile) != null && RailGradeAllowed(endpoint,tile) && CanPlaceStack(tile, railAccess: true))
                targets[count++] = tile;
            else if (to < 0 && MillAt(tile) is { } mill && (from < 0 || Serves(from, mill)) && !targets[..count].Contains(mill.TileId))
                targets[count++] = mill.TileId;
        }
        return count;
    }

    internal RailPlan PlanStation(int endpoint, int facility)
    {
        RailPlan Reject(string message) => new(-1,-1,[],0,message);
        var line = OpenTrack(endpoint);
        if (line == null) return Reject("Válassz szabad pályavéget.");
        Span<int> options = stackalloc int[4];
        int n = StationTargets(endpoint, line.From, line.To, options);
        facility = MillAt(facility)?.TileId ?? DepotAt(facility)?.TileId ?? facility;
        if (!options[..n].Contains(facility)) return Reject("A pályavég mellé szabad sarang, erdőrészlet, telephely vagy a másik állomáshoz illő üzem kell.");
        bool loading = line.To >= 0 || line.From < 0 && MillAt(facility) is not { Product: null };
        if (loading && (endpoint == line.Tiles[0] ? line.Tiles : line.Tiles.Reverse()).Take(SwitchClearance).Any(t => RailLinks(t) > 2))
            return Reject("A kiinduló állomás legalább három csempére legyen a váltótól.");
        var tiles = (endpoint == line.Tiles[0]) == loading ? line.Tiles.ToArray() : line.Tiles.Reverse().ToArray();
        for (int k = 0; k < tiles.Length; k++)
            if (terrain.IsRoadTile(tiles[k]) && AtStation(tiles, loading ? facility : -1, loading ? -1 : facility, k)) return Reject(CrossingNearStation);
        return new(loading ? facility : line.From, loading ? line.To : facility, tiles, StationCost,
            Edit: new(endpoint,facility,true));
    }
}
