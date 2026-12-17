using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal sealed record RailEdit(int Start, int End, bool Station,
    // Plans recorded before the bend choice existed omit it and keep the natural route.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] RoadBend Bend = RoadBend.Natural);
internal sealed record RailPlan(int From, int To, int[] Tiles, double Cost, string Problem = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RailEdit Edit = null)
{
    // Derived only for the cursor preview. Queued and restored commands replan before spending.
    internal Dictionary<int, int> BedHeights { get; init; }
    /// <summary>Preview only: tiles that become a switch, or a diamond when flagged.</summary>
    internal (int Tile, bool Diamond)[] Junctions { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] internal int Obstacle { get; init; } = -1;
}

/// <summary>One built piece of track, with a station at either end or a free end (or a switch) there.</summary>
internal sealed class RailLine
{
    internal int From, To;
    internal int[] Tiles;
    internal bool Complete => From >= 0 && To >= 0;
    internal bool OpenEnd(int tile) => From < 0 && Tiles[0] == tile || To < 0 && Tiles[^1] == tile;
}

internal sealed partial class ForestryLogistics
{
    /// <summary>Every built piece. Services run over their union.</summary>
    internal readonly List<RailLine> Tracks = new();
    internal bool IsRail(int tile) => terrain.IsRail(tile);

    internal RailPlan PlanRailway(int from, int to, bool allowNewStack = false, int ignoreFrom = -1)
    {
        var plan = new WorkResult<RailPlan>();
        SimulationWork.Complete(PlanRailwayWork(from, to, plan, allowNewStack, ignoreFrom));
        return plan.Value;
    }

    internal IEnumerable<int> PlanRailwayWork(int from, int to, WorkResult<RailPlan> result,
        bool allowNewStack = false, int ignoreFrom = -1)
    {
        RailPlan Reject(string message) => new(from, to, Array.Empty<int>(), 0, message);
        var previousLine = Tracks.Find(r => r.From == ignoreFrom);
        if (StackAt(from) == null && (!allowNewStack || !CanPlaceStack(from))) {
            result.Value = Reject("Válassz út melletti rakodót."); yield break;
        }
        if (Tracks.Count >= 32 && previousLine == null || Tracks.Any(r => r.From == from && r != previousLine)) {
            result.Value = Reject("A rakodón már van járat, vagy elérted a 32 pályaszakaszos határt."); yield break;
        }
        var mill = MillAt(to);
        if (mill == null || !mill.AcceptsWood) {
            result.Value = Reject("Válassz faanyagot fogadó üzemet."); yield break;
        }
        var replace = previousLine?.Tiles.ToHashSet();
        bool Free(int t) => t != from && FreeRailTile(t, replace);

        var neighbours = new int[4];
        var docks = new HashSet<int>();
        foreach (int tile in mill.Footprint) {
            int count = terrain.GetTileNeighbours(tile, neighbours);
            for (int i = 0; i < count; i++) docks.Add(neighbours[i]);
        }
        // Prefer straight runs, and use the incoming direction as part of the routing state.
        var open = new PriorityQueue<(int Tile, int Direction), (int Cost, int Order)>();
        var costs = new Dictionary<(int, int), int>();
        var parent = new Dictionary<(int, int), (int, int)>();
        int order = 0;
        open.Enqueue((from, 0), (0, order++));
        costs[(from, 0)] = 0;
        while (open.TryDequeue(out var here, out var priority)) {
            yield return 1;
            if (priority.Cost != costs[here]) continue;
            if (here.Tile != from && docks.Contains(here.Tile) && parent[here].Item1 != from) {
                var tiles = new List<int>();
                while (here.Tile != from) {
                    tiles.Add(here.Tile);
                    here = parent[here];
                    yield return 1;
                }
                // A dock next to the landing must not meet the two-tile minimum by looping back onto itself.
                if (tiles.Distinct().Count() != tiles.Count) continue;
                tiles.Reverse();
                if (terrain.FirstInvalidRailTile(tiles) >= 0) continue;
                double cost = RailCost(tiles.Count, 2);
                result.Value = new(from, mill.TileId, tiles.ToArray(), cost);
                yield break;
            }
            int n = terrain.GetTileNeighbours(here.Tile, neighbours);
            for (int i = 0; i < n; i++) {
                int tile = neighbours[i], direction = tile - here.Tile;
                if (direction == -here.Direction || !Free(tile)) continue;
                if (!RailGradeAllowed(here.Tile, tile)) continue;
                int cost = priority.Cost + 10 + (here.Direction != 0 && here.Direction != direction ? 4 : 0);
                var next = (tile, direction);
                if (costs.TryGetValue(next, out int best) && best <= cost) continue;
                parent[next] = here;
                costs[next] = cost;
                open.Enqueue(next, (cost, order++));
            }
        }
        result.Value = Reject("Nincs szabad nyomvonal. Kerüld a vizet, a meredek lejtőt, a részleteket és az utakat.");
    }

    internal void AddRailway(RailPlan plan) => SimulationWork.Complete(AddRailwayWork(plan));

    internal IEnumerable<int> AddRailwayWork(RailPlan plan)
    {
        if (plan.Edit is not { Station: true }) terrain.BuildRailBed(plan.Tiles);
        if (plan.Edit is { } edit)
            Tracks.RemoveAll(p => p.OpenEnd(edit.Start) || !edit.Station && p.OpenEnd(edit.End));
        var line = new RailLine { From = plan.From, To = plan.To, Tiles = plan.Tiles };
        Tracks.Add(line);
        int services = Railways.Count;
        RebuildServices();
        if (plan.Edit is { Station: true }) terrain.InvalidateSurface();
        else foreach (int unit in terrain.RebuildFlippedDiagonalTilesWork()) yield return unit;
        InvalidateOrderPreviews();
        Status = Railways.Count > services ? $"Kisvasút elkészült · {plan.Tiles.Length} csempe. A járat indításra vár."
            : plan.Edit is { Station: true } ? "Állomás elkészült. Jelöld ki a másik végállomást."
            : $"Pálya elkészült · {plan.Tiles.Length} csempe. Folytathatod a sínt vagy építhetsz állomást.";
    }

    private IEnumerable<int> RestoreRailwaysWork(RailCheckpoint[] saved)
    {
        var track = new HashSet<int>();
        var shared = new HashSet<int>();
        Tracks.Clear();
        Railways.Clear();
        if (saved == null) yield break;
        CheckpointGuard.Require(saved.Length <= 32, "railway count");
        var neighbours = new int[4];
        foreach (var line in saved) {
            CheckpointGuard.Require(line?.Tiles is { Length: >= 2 } && line.Tiles.Length <= terrain.Tiles.Count &&
                line.UnderConstruction == (line.From == -1 || line.To == -1) &&
                (line.From == -1 || StackAt(line.From) != null && !Tracks.Any(r => r.From == line.From)) &&
                (line.To == -1 || MillAt(line.To)?.TileId == line.To) &&
                // Train state lives on the piece that holds its landing.
                (line.From >= 0 || Idle(line)) && line.Position >= 0 &&
                line.Cargo is >= 0 and <= RailService.Capacity && (!line.Returning || line.Cargo == 0) &&
                (line.Position == 0 || line.Returning || line.Cargo > 0) && line.Dwell is >= 0 and <= 1.5, "rail shuttle");
            CheckpointGuard.NonNegative(line.Delivered, "rail deliveries");
            CheckpointGuard.NonNegative(line.Value, "rail freight value");
            line.Grades.Validate(line.Cargo, line.Value);
            int previous = line.From;
            var own = new HashSet<int>();
            foreach (int tile in line.Tiles) {
                int count = previous < 0 ? 0 : terrain.GetTileNeighbours(previous, neighbours);
                CheckpointGuard.Require(terrain.IsValidTileId(tile) && (previous < 0 || Array.IndexOf(neighbours, tile, 0, count) >= 0) &&
                    (!terrain.IsNetworkTile(tile) || terrain.IsRoadTile(tile)) &&
                    !terrain.IsBuildingTile(tile) && StackAt(tile) == null && own.Add(tile), "railway track");
                if (!track.Add(tile)) shared.Add(tile);
                previous = tile;
                yield return 1;
            }
            int n = terrain.GetTileNeighbours(previous, neighbours);
            CheckpointGuard.Require(line.To < 0 || MillAt(line.To).Footprint.Any(t => Array.IndexOf(neighbours, t, 0, n) >= 0), "rail terminal");
            terrain.RestoreRailBed(line.Tiles);
            CheckpointGuard.Require(Array.TrueForAll(line.Tiles, t => !terrain.IsRoadTile(t) ||
                terrain.IsLevelCrossing(t) && terrain.CanCrossRoad(t, terrain.GetRailEdges(t))), "level crossing");
            Tracks.Add(new RailLine { From = line.From, To = line.To, Tiles = line.Tiles.ToArray() });
        }
        // Pieces share a tile only where they meet at a switch or cross at a diamond.
        CheckpointGuard.Require(shared.All(terrain.IsRailJunction), "railway junction");
        // Unique routes and deadlock-free reservation rely on a loop-free network.
        CheckpointGuard.Require(RailForest(track), "railway network");
        RebuildServices(saved.Where(p => p.From >= 0 && (p.Mill ?? p.To) >= 0).ToDictionary(p => p.From, p => p.Mill ?? p.To));
        foreach (var line in saved) {
            if (line.From < 0) continue;
            var service = Railways.Find(s => s.From == line.From);
            if (service == null) { CheckpointGuard.Require(Idle(line), "rail shuttle"); continue; }
            CheckpointGuard.Require(line.Position <= service.Route.Length - 1, "rail shuttle");
            (service.Running, service.Returning, service.Position, service.Cargo, service.Value, service.Grades, service.Delivered, service.Dwell) =
                (line.Running, line.Returning, line.Position, line.Cargo, line.Value, line.Grades, line.Delivered, line.Dwell);
        }
        RebuildReservations();
        if (track.Count > 0)
            foreach (int unit in terrain.RebuildFlippedDiagonalTilesWork()) yield return unit;

        static bool Idle(RailCheckpoint line) => !line.Running && !line.Returning && line.Position == 0 && line.Cargo == 0 &&
            line.Delivered == 0 && line.Value == 0 && line.Dwell == 0;
    }

    private void AdvanceTrain(RailService line, double dt)
    {
        line.Waiting = false;
        if (!line.Running) return;
        if (line.Dwell > 0) { line.Dwell = Math.Max(0, line.Dwell - dt); return; }
        var mill = MillAt(line.To);
        if (!line.Returning && line.Cargo == 0) {
            if (mill?.AcceptsWood != true || mill.Works is { Operational: false }) return;
            var stack = StackAt(line.From);
            if (stack == null || stack.Available(mill.Kind) <= .0001f) return;
            (line.Cargo, line.Value) = stack.Take(RailService.Capacity, mill.Kind, out line.Grades);
            line.Dwell = 1.5;
            return;
        }
        double end = line.Route.Length - 1;
        double old = line.Position;
        line.Position = ReserveAhead(line, old, HoldBeforeBlockedCrossing(line, old, Math.Clamp(old + (line.Returning ? -.8 : .65) * dt, 0, end)));
        ReleaseBehind(line);
        RunningCosts += Gameplay.Evaluate("economy.fuelCost", Math.Abs(line.Position - old) * .35, Tuning[Tune.DieselPrice]);
        if (line.Returning && line.Position == 0) {
            line.Returning = false;
        } else if (!line.Returning && line.Position == end && mill?.AcceptsWood == true && mill.Works is not { Operational: false }) {
            Receive(line.To, line.Cargo, line.Value, line.Grades);
            line.Delivered += line.Cargo;
            line.Cargo = 0;
            line.Value = 0;
            line.Grades = default;
            line.Returning = true;
            line.Dwell = 1.5;
        }
    }
}
