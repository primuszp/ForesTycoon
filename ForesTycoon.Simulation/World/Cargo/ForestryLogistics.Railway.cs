using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Engine;

namespace ForesTycoon;

internal sealed record RailEdit(int Start, int End, bool Station,
    // Plans recorded before the bend choice existed omit it and keep the natural route.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] RoadBend Bend = RoadBend.Natural);
internal sealed record RailPlan(int From, int To, int[] Tiles, double Cost, string Problem = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RailEdit Edit = null)
{
    // Derived only for the cursor preview. Queued and restored commands replan before spending.
    internal Dictionary<int, int> BedHeights { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal int Obstacle { get; init; } = -1;
    /// <summary>The switches and diamond crossings the stroke makes, for the cursor preview.</summary>
    internal (int Tile, bool Diamond)[] Junctions { get; init; } = [];
}

/// <summary>One dedicated shuttle: timber from a landing to a mill, or supplies from a depot to a plant and its product back.</summary>
internal sealed class RailLine
{
    /// <summary>Supplies and products travel in units, so many of them to a train.</summary>
    internal const float SupplyCapacity = 12;
    internal int From, To;
    internal int[] Tiles;
    internal bool Complete => From >= 0 && To >= 0;
    internal bool OpenEnd(int tile) => From < 0 && Tiles[0] == tile || To < 0 && Tiles[^1] == tile;
    internal bool Running, Returning;
    /// <summary>Held before occupied track or a level crossing. Not saved.</summary>
    internal bool Waiting;
    internal RouteMotion Motion;
    internal readonly Presented<double> ShownPosition = new();
    internal WheelSuspension? WagonSpring;
    /// <summary>Along the tiles, in tiles from the landing or depot. Setting it puts the train there at a standstill.</summary>
    internal double Position { get => Motion.Position; set => Motion.Place(value); }
    /// <summary>How far ahead of itself the train closes level crossings. Not saved.</summary>
    internal double Warning;
    internal double Value, Delivered, Dwell;
    internal float Cargo;
    internal TimberGrades Grades;
    /// <summary>What a depot's train carries, in units; null for timber or an empty wagon. <see cref="IndustrySupply.Export"/> is the product on its way to be sold.</summary>
    internal IndustrySupply? Supply;
    internal HaulLedger Ledger;
    internal float Timber => Supply == null ? Cargo : 0;
}

internal sealed partial class ForestryLogistics
{
    internal readonly List<RailLine> Railways = new();
    internal readonly List<RailLine> UnfinishedTracks = new();
    internal IEnumerable<RailLine> AllTracks => UnfinishedTracks.Count == 0 ? Railways : Railways.Concat(UnfinishedTracks);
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
        var yard = SupplyYard(from);
        if (yard != null) from = yard.Value.TileId;
        int[] starts = yard?.Footprint ?? [from];
        RailPlan Reject(string message) => new(from, to, Array.Empty<int>(), 0, message);
        var previousLine = Railways.Find(r => r.From == ignoreFrom);
        if (yard == null && StackAt(from) == null && (!allowNewStack || !CanPlaceStack(from))) {
            result.Value = Reject("Válassz út melletti rakodót vagy telephelyet."); yield break;
        }
        if (Railways.Count + UnfinishedTracks.Count >= 32 && previousLine == null || AllTracks.Any(r => r.From == from && r != previousLine)) {
            result.Value = Reject("Innen már indul járat, vagy elérted a 32 vonalas határt."); yield break;
        }
        var mill = MillAt(to);
        if (mill == null || !Serves(from, mill)) {
            result.Value = Reject(yard == null ? "Válassz faanyagot fogadó üzemet." : "Válassz ellátást igénylő ipari üzemet."); yield break;
        }
        var replace = previousLine?.Tiles.ToHashSet();
        bool Free(int t) => !starts.Contains(t) && FreeRailTile(t, replace);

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
        foreach (int start in starts) {
            open.Enqueue((start, 0), (0, order++));
            costs[(start, 0)] = 0;
        }
        while (open.TryDequeue(out var here, out var priority)) {
            yield return 1;
            if (priority.Cost != costs[here]) continue;
            if (!starts.Contains(here.Tile) && docks.Contains(here.Tile) && !starts.Contains(parent[here].Item1)) {
                var tiles = new List<int>();
                while (!starts.Contains(here.Tile)) {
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
        if (plan.Edit is { } edit) {
            var joined = new[] { OpenTrack(edit.Start), edit.Station ? null : OpenTrack(edit.End) };
            UnfinishedTracks.RemoveAll(p => joined.Contains(p));
        }
        var line = new RailLine { From = plan.From, To = plan.To, Tiles = plan.Tiles };
        (line.Complete ? Railways : UnfinishedTracks).Add(line);
        var linked = LinkLines();
        if (plan.Edit is { Station: true }) terrain.InvalidateSurface();
        else foreach (int unit in terrain.RebuildFlippedDiagonalTilesWork()) yield return unit;
        InvalidateOrderPreviews();
        Status = line.Complete || linked != null ? $"Kisvasút elkészült · {(linked ?? line).Tiles.Length} csempe. A járat indításra vár."
            : plan.Edit.Station ? "Állomás elkészült. Jelöld ki a másik végállomást."
            : $"Pálya elkészült · {plan.Tiles.Length} csempe. Folytathatod a sínt vagy építhetsz állomást.";
    }

    /// <summary>
    /// Turns every loading station the track network now joins to a receiving dock into a line of its own, over the shortest
    /// way. Unfinished tracks the new route runs along end to end are part of it and go. Returns the last line made.
    /// </summary>
    private RailLine LinkLines()
    {
        RailLine made = null;
        foreach (var landing in UnfinishedTracks.Where(p => p.From >= 0 && p.To < 0).ToList()) {
            if (Railways.Any(r => r.From == landing.From) || RouteToMill(-1, landing.Tiles[0], landing.From) is not { } route) continue;
            made = new RailLine { From = landing.From, To = MillDocks(landing.From)[route[^1]], Tiles = route, Ledger = landing.Ledger };
            Railways.Add(made);
            UnfinishedTracks.RemoveAll(p => Runs(p.Tiles, route));
        }
        return made;

        static bool Runs(int[] part, int[] route)
        {
            int at = Array.IndexOf(route, part[0]);
            if (at < 0) return false;
            int step = at + 1 < route.Length && route[at + 1] == part[1] ? 1 : -1;
            for (int k = 0; k < part.Length; k++, at += step)
                if (at < 0 || at >= route.Length || route[at] != part[k]) return false;
            return true;
        }
    }

    private IEnumerable<int> RestoreRailwaysWork(RailCheckpoint[] saved)
    {
        var track = new HashSet<int>();
        Railways.Clear();
        UnfinishedTracks.Clear();
        if (saved == null) yield break;
        CheckpointGuard.Require(saved.Length <= 32, "railway count");
        var neighbours = new int[4];
        bool Beside(int tile, int[] footprint)
        {
            int count = terrain.GetTileNeighbours(tile, neighbours);
            return footprint.Any(t => Array.IndexOf(neighbours, t, 0, count) >= 0);
        }
        foreach (var line in saved) {
            bool supplies = line != null && SupplyYard(line.From) != null;
            CheckpointGuard.Require(line?.Tiles is { Length: >= 2 } && line.Tiles.Length <= terrain.Tiles.Count &&
                line.UnderConstruction == (line.From == -1 || line.To == -1) &&
                (line.From == -1 || (StackAt(line.From) != null || SupplyYard(line.From)?.TileId == line.From) && !AllTracks.Any(r => r.From == line.From)) &&
                (line.To == -1 || MillAt(line.To)?.TileId == line.To) &&
                (!line.UnderConstruction || !line.Running && !line.Returning && line.Position == 0 && line.Cargo == 0 &&
                    line.Delivered == 0 && line.Value == 0 && line.Dwell == 0) &&
                line.Position >= 0 && line.Position <= line.Tiles.Length - 1 &&
                line.Cargo is >= 0 and <= 200 && line.Speed is >= 0 and <= 5 && (supplies || !line.Returning || line.Cargo == 0) &&
                (supplies || line.Position == 0 || line.Returning || line.Cargo > 0) && line.Dwell is >= 0 and <= 1.5, "rail shuttle");
            CheckpointGuard.Require(!supplies ? line.Supply == null : (line.Supply != null) == line.Cargo > 0 && line.Cargo == (int)line.Cargo &&
                (line.Supply is null or IndustrySupply.ConstructionMaterials || Array.IndexOf(railSupplies, line.Supply.Value) >= 0 ||
                    line.Supply == IndustrySupply.Export && (line.Returning || MillAt(line.To)?.Buys != null)), "rail supply");
            CheckpointGuard.NonNegative(line.Delivered, "rail deliveries");
            CheckpointGuard.NonNegative(line.Value, "rail freight value");
            CheckpointGuard.Require(line.Ledger.Valid, "rail ledger");
            line.Grades.Validate(line.Cargo, line.Value);
            int previous = -1;
            var own = new HashSet<int>();
            foreach (int tile in line.Tiles) {
                int count = previous < 0 ? 0 : terrain.GetTileNeighbours(previous, neighbours);
                CheckpointGuard.Require(terrain.IsValidTileId(tile) && (previous < 0 || Array.IndexOf(neighbours, tile, 0, count) >= 0) &&
                    (!terrain.IsNetworkTile(tile) || terrain.IsRoadTile(tile)) &&
                    !terrain.IsBuildingTile(tile) && StackAt(tile) == null && own.Add(tile), "railway track");
                track.Add(tile);
                previous = tile;
                yield return 1;
            }
            CheckpointGuard.Require((line.From < 0 || Beside(line.Tiles[0], SupplyYard(line.From)?.Footprint ?? [line.From])) &&
                (line.To < 0 || Beside(previous, MillAt(line.To).Footprint)), "rail terminal");
            terrain.RestoreRailBed(line.Tiles);
            (line.UnderConstruction ? UnfinishedTracks : Railways).Add(new RailLine {
                From = line.From, To = line.To, Tiles = line.Tiles.ToArray(), Position = line.Position, Cargo = line.Cargo,
                Running = line.Running, Returning = line.Returning, Value = line.Value, Grades = line.Grades,
                Delivered = line.Delivered, Dwell = line.Dwell, Supply = line.Supply, Ledger = line.Ledger
            });
            if (!line.UnderConstruction) Railways[^1].Motion.Speed = line.Speed;
        }
        foreach (int tile in track.Where(terrain.IsRoadTile))
            CheckpointGuard.Require(terrain.LevelCrossingFits(tile, terrain.GetNetworkEdges(tile), terrain.RailEdges(tile)), "level crossing");
        // Tracks may share tiles, but every tile must stay a plain track, a switch or a diamond crossing.
        foreach (var (tile, ways) in TrackMoves()) {
            CheckpointGuard.Require(JointProblem(tile, ways) == null, "railway switch");
            yield return 1;
        }
        if (track.Count > 0)
            foreach (int unit in terrain.RebuildFlippedDiagonalTilesWork()) yield return unit;
    }

    // For each line, per tile along its route: the block of track it shares with other lines there, or -1.
    private readonly Dictionary<RailLine, int[]> sharedBlocks = new();

    /// <summary>Tiles a train covers either side of its position, with the gap it keeps from a switch.</summary>
    internal const double TrainReach = 1.5;

    private readonly List<int[]> marked = new();

    private void MarkSharedTrack()
    {
        // The tiles of a line never change; only building and demolition bring new ones.
        if (marked.Count == Railways.Count && !Railways.Where((line, i) => marked[i] != line.Tiles || !sharedBlocks.ContainsKey(line)).Any()) return;
        marked.Clear(); marked.AddRange(Railways.Select(line => line.Tiles));
        sharedBlocks.Clear();
        var users = new Dictionary<int, int>();
        foreach (var line in Railways)
            foreach (int tile in line.Tiles) users[tile] = users.GetValueOrDefault(tile) + 1;
        // Shared tiles next to each other on a route form one block: a common trunk, or a lone crossing.
        var root = users.Where(u => u.Value > 1).ToDictionary(u => u.Key, u => u.Key);
        int Find(int t) => root[t] == t ? t : root[t] = Find(root[t]);
        foreach (var line in Railways)
            for (int k = 1; k < line.Tiles.Length; k++)
                if (root.ContainsKey(line.Tiles[k - 1]) && root.ContainsKey(line.Tiles[k]))
                    root[Find(line.Tiles[k])] = Find(line.Tiles[k - 1]);
        // Own track shorter than a train between two shared stretches belongs to them: a train waiting there for the one
        // ahead would still stand on the one behind, and two trains could hold each other up for ever.
        foreach (var line in Railways)
            for (int k = 0, last = -1; k < line.Tiles.Length; k++) {
                if (!root.ContainsKey(line.Tiles[k])) continue;
                if (last >= 0 && k - last - 1 < 2 * TrainReach + 1) root[Find(line.Tiles[k])] = Find(line.Tiles[last]);
                last = k;
            }
        foreach (var line in Railways)
            sharedBlocks[line] = Array.ConvertAll(line.Tiles, t => root.ContainsKey(t) ? Find(t) : -1);
    }

    /// <summary>The blocks of shared track a train holds: those under it and those it could no longer stop before.</summary>
    private IEnumerable<int> BlocksHeld(RailLine line, double ahead)
    {
        if (!sharedBlocks.TryGetValue(line, out var blocks)) yield break;
        int from = (int)Math.Max(0, Math.Ceiling(line.Position - TrainBody - (line.Returning ? ahead : 0)));
        int to = (int)Math.Min(blocks.Length - 1, Math.Floor(line.Position + TrainBody + (line.Returning ? 0 : ahead)));
        for (int k = from; k <= to; k++)
            if (blocks[k] >= 0) yield return blocks[k];
    }

    private const double TrainBody = TrainReach + .5, StopMargin = .01;

    /// <summary>
    /// One train at a time on each block of shared track: another stops before it until it is clear, so trains neither
    /// meet head-on on a single track nor collide on a crossing. Returns the free way to the first block another train holds.
    /// </summary>
    private double FreeTrack(RailLine line)
    {
        if (!sharedBlocks.TryGetValue(line, out var blocks) || Array.TrueForAll(blocks, b => b < 0)) return double.PositiveInfinity;
        var taken = Railways.Where(other => other != line).SelectMany(other =>
            BlocksHeld(other, RouteMotion.StoppingDistance(other.Motion.Speed, TrainBraking(other)))).ToHashSet();
        taken.ExceptWith(BlocksHeld(line, 0));
        return DistanceToFirst(line, k => blocks[k] >= 0 && taken.Contains(blocks[k]));
    }

    /// <summary>Free way ahead of the train to the first tile it may not touch.</summary>
    private static double DistanceToFirst(RailLine line, Func<int, bool> closed)
    {
        int step = line.Returning ? -1 : 1;
        for (int k = step > 0 ? (int)Math.Floor(line.Position + TrainBody) + 1 : (int)Math.Ceiling(line.Position - TrainBody) - 1;
             k >= 0 && k < line.Tiles.Length; k += step)
            if (closed(k)) return Math.Max(0, (k - line.Position) * step - TrainBody - StopMargin);
        return double.PositiveInfinity;
    }

    private readonly HashSet<int> closedCrossings = new();

    /// <summary>Whether road traffic must stop before a level crossing: a train is on it, or will be within moments.</summary>
    internal bool CrossingClosed(int tile) => closedCrossings.Contains(tile) || BarrierClosure(tile) > 0;

    /// <summary>Road traffic stops this far from the middle of a closed level crossing.</summary>
    private const double CrossingStop = .8;
    /// <summary>The barrier goes down so many seconds before a train under way reaches the crossing.</summary>
    private const double CrossingWarning = 5;

    // The arm keeps road traffic stopped until it is fully raised.
    private readonly Dictionary<int, float> barriers = new();

    // The first quarter of the saved cycle is red warning only. Hold the arm up for a committed rig.
    private const float WarningOnly = .25f;
    internal float BarrierClosure(int tile) => Closure(barriers.GetValueOrDefault(tile));
    private readonly Presented<Dictionary<int, float>> shownBarriers = new();
    private static readonly Dictionary<int, float> NoBarriers = new();
    /// <summary>The arm as drawn: between complete ticks.</summary>
    internal float ShownBarrier(int tile, float alpha)
    {
        if (!shownBarriers.Published) return BarrierClosure(tile);
        var (from, to, amount) = shownBarriers.At(alpha);
        return Closure(float.Lerp(from.GetValueOrDefault(tile), to.GetValueOrDefault(tile), amount));
    }
    internal void PublishMotion()
    {
        shownBarriers.Publish(barriers.Count == 0 ? NoBarriers : new(barriers));
        foreach (var line in Railways) line.ShownPosition.Publish(line.Motion.Position);
        foreach (var depot in Depots) depot.ShownMove.Publish(depot.Move);
    }

    private static float Closure(float phase)
    {
        float t = Math.Clamp((phase - WarningOnly) / (1 - WarningOnly), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void SwingBarriers(double seconds)
    {
        foreach (int tile in closedCrossings) barriers.TryAdd(tile, default);
        foreach (int tile in barriers.Keys.ToArray()) {
            float now = barriers[tile];
            bool closing = closedCrossings.Contains(tile);
            float limit = closing && now <= WarningOnly && CrossingTaken(tile) ? WarningOnly : 1;
            float next = Math.Clamp(now + (float)(closing ? seconds : -seconds) / 2, 0, limit);
            if (now == 0 && next == 0) barriers.Remove(tile); else barriers[tile] = next;
        }
    }

    private void CloseCrossings()
    {
        closedCrossings.Clear();
        foreach (var line in Railways) {
            double from = line.Position - TrainBody - (line.Returning ? line.Warning : 0);
            double to = line.Position + TrainBody + (line.Returning ? 0 : line.Warning);
            for (int k = Math.Max(0, (int)Math.Ceiling(from)); k <= Math.Min(line.Tiles.Length - 1, (int)Math.Floor(to)); k++)
                if (terrain.IsRoadTile(line.Tiles[k])) closedCrossings.Add(line.Tiles[k]);
        }
    }

    /// <summary>A truck past the stop line of a crossing, or a machine or service car on it, holds a train back.</summary>
    internal bool CrossingTaken(int tile) => terrain.IsRoadTile(tile) && (Vehicles?.Occupies(tile) == true ||
        Machines.Exists(m => MachineOnCrossing(m, tile)) ||
        ServiceCars().Any(s => Enumerable.Range(s.Car.PathIndex, 2).Any(i => i < s.Car.Path.Length && s.Car.Path[i] == tile &&
            Math.Abs(i - s.Car.Motion.Position) < CrossingStop - StopMargin)));

    private static bool MachineOnCrossing(ForestMachine machine, int tile)
    {
        if (machine.Path is not { Length: > 0 } || machine.InYard) return false;
        // A machine waiting at the previous tile has not entered. Once moving it needs to clear the whole rig.
        double rear = machine.Kind == ForestMachineKind.Forwarder ? ForestMachine.FollowingGap + .5 : 1;
        int first = Math.Max(0, (int)Math.Floor(machine.PathPosition - rear) + 1);
        int last = Math.Min(machine.Path.Length - 1, (int)Math.Ceiling(machine.PathPosition));
        for (int i = first; i <= last; i++)
            if (machine.Path[i] == tile) return true;
        return false;
    }

    /// <summary>What a train can carry: cubic metres of timber, or units of supplies.</summary>
    internal float TrainCapacity(RailLine line) => SupplyYard(line.From) != null ? RailLine.SupplyCapacity : (float)Tuning[Tune.TrainCapacity];
    private double TrainFill(RailLine line) => Math.Clamp(line.Cargo / TrainCapacity(line), 0, 1);
    // The locomotive weighs about as much as a full wagon carries; the wagon brakes along with it.
    private double RailGrip(RailLine line)
    {
        int tile = line.Tiles[Math.Clamp((int)Math.Round(line.Position), 0, line.Tiles.Length - 1)];
        double rain = Math.Clamp((RainIntensity?.Invoke(tile) ?? 0) / 20, 0, 1);
        return Math.Max(.45, WithSnow(tile, 1) * (1 - .22 * rain));
    }
    private double TrainBraking(RailLine line) => Tuning[Tune.TrainBraking] * RailGrip(line) / (1 + .5 * TrainFill(line));

    /// <summary>The speed the track allows here: less uphill, less in a bend, and already less on the way to one.</summary>
    private double TrackSpeed(RailLine line, double target, double braking)
    {
        int step = line.Returning ? -1 : 1, last = line.Tiles.Length - 1;
        int from = Math.Clamp(step > 0 ? (int)Math.Floor(line.Position) : (int)Math.Ceiling(line.Position), 0, last), to = from + step;
        if (to >= 0 && to <= last)
            target /= 1 + uphillDelay * (1 + TrainFill(line)) * Math.Max(0, SegmentGrade(DrivingCentre(line.Tiles[from]), DrivingCentre(line.Tiles[to])));
        const double bend = .7;
        double limit = target;
        for (int k = 1; k < last; k++) {
            if (line.Tiles[k] - line.Tiles[k - 1] == line.Tiles[k + 1] - line.Tiles[k]) continue;
            double away = (k - line.Position) * step - 1;
            if (away > -2) limit = Math.Min(limit, RouteMotion.SpeedFor(target * bend, away, braking));
        }
        return limit;
    }

    private void AdvanceTrain(RailLine line, double dt)
    {
        // The wagon body rides on its springs while the two bogies stay on the rails.
        const double tare = 18000 * VehicleDynamics.Gravity;
        if (dt > 0) line.WagonSpring = VehicleDynamics.Spring(line.WagonSpring, 0, tare, tare * (1 + TrainFill(line)), dt);
        line.Motion.Begin();
        line.Waiting = false;
        line.Warning = 0;
        // A train called off on the way brakes instead of stopping dead.
        if (!line.Running && line.Motion.Speed <= 0) return;
        if (line.Dwell > 0) { line.Dwell = Math.Max(0, line.Dwell - dt); return; }
        var mill = MillAt(line.To);
        bool supplies = SupplyYard(line.From) != null;
        if (supplies && !line.Returning && line.Position == 0 && line.Cargo == 0) {
            LoadSupply(line, mill);
            if (line.Cargo > 0) { line.Dwell = 1.5; return; }
            // With nothing to bring, only a product waiting to be fetched is worth the trip.
            if (SourceAt(line.From) != null || UnsoldProduct(mill) < 1) return;
        } else if (!supplies && !line.Returning && line.Cargo == 0) {
            if (mill?.AcceptsWood != true || mill.Works is { Operational: false }) return;
            var stack = StackAt(line.From);
            if (stack == null || stack.Available(mill.Kind) <= .0001f) return;
            (line.Cargo, line.Value) = stack.Take(TrainCapacity(line), mill.Kind, out line.Grades);
            line.Dwell = 1.5;
            return;
        }
        double end = line.Tiles.Length - 1, old = line.Position, fill = TrainFill(line), braking = TrainBraking(line);
        double cruise = Tuning[Tune.TrainEmptySpeed] + (Tuning[Tune.TrainLoadedSpeed] - Tuning[Tune.TrainEmptySpeed]) * fill;
        double target = line.Running ? TrackSpeed(line, cruise, braking) : 0;
        double way = line.Returning ? old : end - old, track = FreeTrack(line);
        // Even after a stranded vehicle clears the rails, wait for both arms to finish closing.
        double crossing = DistanceToFirst(line, k => terrain.IsRoadTile(line.Tiles[k]) &&
            (BarrierClosure(line.Tiles[k]) < 1 || CrossingTaken(line.Tiles[k])));
        double covered = line.Motion.Step(target, Math.Min(way, Math.Min(track, crossing)), Tuning[Tune.TrainAcceleration] * RailGrip(line) / (1 + fill), braking, dt);
        line.Motion.Position = covered >= way - 1e-9 ? line.Returning ? 0 : end : old + (line.Returning ? -covered : covered);
        line.Waiting = line.Running && line.Motion.Speed == 0 && Math.Min(track, crossing) - covered <= StopMargin && covered < way;
        // At a terminus the previous approach must not close the crossing in the new direction.
        if (covered < way && (line.Running || line.Motion.Speed > 0))
            line.Warning = Math.Min(track, RouteMotion.StoppingDistance(line.Motion.Speed, braking) + CrossingWarning * cruise);
        double fuel = Gameplay.Evaluate("economy.fuelCost", covered * .35, Tuning[Tune.DieselPrice]);
        RunningCosts += fuel;
        line.Ledger.Cost += fuel;
        if (line.Returning && line.Position == 0) {
            if (supplies) SellAtDepot(line, mill);
            line.Returning = false;
        } else if (supplies && !line.Returning && line.Position == end) {
            ExchangeAtPlant(line, mill);
            line.Returning = true;
            line.Dwell = 1.5;
        } else if (!line.Returning && line.Position == end && mill?.AcceptsWood == true && mill.Works is not { Operational: false }) {
            line.Ledger.Earned += Receive(line.To, line.Cargo, line.Value, line.Grades);
            line.Ledger.Moved += line.Cargo;
            line.Delivered += line.Cargo;
            line.Cargo = 0;
            line.Value = 0;
            line.Grades = default;
            line.Returning = true;
            line.Dwell = 1.5;
        }
    }
}
