using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal sealed partial class ForestryLogistics
{
    private bool FreeRailTile(int tile, HashSet<int> replacing = null, bool crossing = false) =>
        (crossing || !terrain.IsNetworkTile(tile)) && !terrain.IsBuildingTile(tile) &&
        (!terrain.HasGroundReservation(tile) || replacing?.Contains(tile) == true) && !terrain.HasMobileObject(tile) &&
        CompartmentAt(tile) == null && !forest.HasPhysicalObjects(tile) && terrain.IsDryForestFloor(tile);

    private bool RailGradeAllowed(int from, int to)
    {
        terrain.TryGetTileCenter(from, out var a);
        terrain.TryGetTileCenter(to, out var b);
        return Math.Abs(a.Z - b.Z) <= .12 * (b - a).Length;
    }

    private double RailCost(int tiles, int stations) => Tuning[Tune.MacadamBuild] * (tiles * 1.5 + stations * 3);

    internal RailPlan PlanTrack(int start, int end, RoadBend bend = RoadBend.Natural)
    {
        int[] stroke = [];
        RailPlan Reject(string message, int tile = -1) => new RailPlan(-1, -1, stroke, 0, message) { Obstacle = tile };
        if (!terrain.IsValidTileId(start) || !terrain.IsValidTileId(end) || start == end)
            return Reject("Húzd a pályát legalább két csempén át.");
        var steps = terrain.BuildRoadPlan(terrain.Tiles[start], terrain.Tiles[end], bend: bend);
        stroke = steps.Select(s => s.TileId).ToArray();
        var left = FreeEnd(start);
        var right = FreeEnd(end);
        // An end on the middle of a track becomes a switch there.
        bool switchStart = left == null && IsRail(start), switchEnd = right == null && IsRail(end);
        if ((left != null || switchStart) && (right != null || switchEnd) && RailConnected(start, end))
            return Reject("A pálya nem zárható hurokká.");
        if (left == null && right == null && Tracks.Count >= 32)
            return Reject("Elérted a 32 pályaszakaszos határt.");
        int added = 0;
        var junctions = new List<(int, bool)>();
        var crossings = new List<int>();
        for (int i = 0; i < stroke.Length; i++) {
            int tile = stroke[i];
            if (tile == start && left != null || tile == end && right != null) continue;
            added++;
            if (IsRail(tile)) {
                bool diamond = tile != start && tile != end;
                if (!terrain.CanJoinRail(tile, steps[i].Edges))
                    return Reject(diamond ? "Vágánykeresztezés csak egyenes, sík pályán, derékszögben épülhet."
                        : "Kitérő csak egyenes, sík pályaszakaszra köthető, állomásra nem.", tile);
                if (NearRail(tile, StationEnd)) return Reject(NearStationMessage, tile);
                junctions.Add((tile, diamond));
                continue;
            }
            bool crossing = terrain.IsNetworkTile(tile);
            if (crossing && !terrain.CanCrossRoad(tile, steps[i].Edges))
                return Reject("Utat csak egyenes, sík szakaszon, derékszögben keresztezhet a sín.", tile);
            if (!FreeRailTile(tile, crossing: crossing)) return Reject("Szabad, száraz terület kell a sínhez.", tile);
            if (crossing) crossings.Add(tile);
        }

        // Join only at free ends. Keep the loading end first even when drawn backwards.
        var tiles = new List<int>();
        if (left != null) tiles.AddRange(left.Tiles[^1] == start ? left.Tiles : left.Tiles.Reverse());
        tiles.AddRange(stroke.AsSpan(left == null ? 0 : 1, added));
        if (right != null) tiles.AddRange(right.Tiles[0] == end ? right.Tiles : right.Tiles.Reverse());
        if (left is { From: >= 0 } && right is { From: >= 0 } || left is { To: >= 0 } && right is { To: >= 0 })
            return Reject("Két azonos típusú állomás nem köthető össze.");
        if (left is { To: >= 0 } || right is { From: >= 0 }) tiles.Reverse();
        int from = Math.Max(left?.From ?? -1, right?.From ?? -1), to = Math.Max(left?.To ?? -1, right?.To ?? -1);
        foreach (int tile in crossings) {
            int k = tiles.IndexOf(tile);
            if (from >= 0 && k <= 2 || to >= 0 && k >= tiles.Count - 3) return Reject(CrossingNearStationMessage, tile);
        }
        var heights = new Dictionary<int, int>();
        int obstacle = terrain.FirstInvalidRailTile(tiles, heights);
        if (obstacle >= 0) return Reject("Ide nem építhető töltés. Válassz másik nyomvonalat.", obstacle);
        return new(from, to, tiles.ToArray(), RailCost(added,0), Edit: new(start,end,false,bend)) { BedHeights = heights, Junctions = junctions.ToArray() };
    }

    internal double StationCost => RailCost(0,1);

    // A train standing at a station is drawn two tiles along the track; a switch or diamond there would be under it.
    private const string NearStationMessage = "Kitérő és vágánykeresztezés nem lehet két csempén belül az állomástól.";

    // A train waiting at a station stands over the first tiles; a level crossing there would stay closed all that time.
    private const string CrossingNearStationMessage = "Vasúti átjáró nem lehet két csempén belül az állomástól.";

    private bool StationEnd(int tile) => Tracks.Exists(p => p.From >= 0 && p.Tiles[0] == tile || p.To >= 0 && p.Tiles[^1] == tile);

    /// <summary>Why a road may not cross the track on <paramref name="tile"/>, or null.</summary>
    internal string CrossingProblem(int tile) => terrain.IsRail(tile) && NearRail(tile, StationEnd) ? CrossingNearStationMessage : null;

    private bool NearRail(int tile, Func<int, bool> hit, int from = -1, int depth = 2)
    {
        if (hit(tile)) return true;
        if (depth == 0) return false;
        var next = new int[4];
        int n = terrain.GetRailNeighbours(tile, next);
        for (int i = 0; i < n; i++)
            if (next[i] != from && NearRail(next[i], hit, tile, depth - 1)) return true;
        return false;
    }

    // Use the same adjacent facilities for the drag hint, station picker and command validation.
    internal int StationTargets(int endpoint, int from, int to, Span<int> targets)
    {
        int n = terrain.GetTileNeighbours(endpoint, targets), count = 0;
        for (int i = 0; i < n; i++) {
            int tile = targets[i];
            if (from < 0 && StackAt(tile) != null && RailGradeAllowed(endpoint,tile) && !Tracks.Exists(p => p.From == tile))
                targets[count++] = tile;
            else if (from < 0 && DepotAt(tile) is { } depot && RailGradeAllowed(endpoint, tile) && !Tracks.Exists(p => p.From == depot.TileId) && !targets[..count].Contains(depot.TileId))
                targets[count++] = depot.TileId;
            else if (from < 0 && StackAt(tile) == null && CompartmentAt(tile) != null && RailGradeAllowed(endpoint, tile) && CanPlaceStack(tile, true))
                targets[count++] = tile;
            else if (to < 0 && MillAt(tile) is { } mill && (mill.AcceptsWood || mill.Recipe.Exportable || Array.Exists(RailSupplies, mill.Accepts)) && !targets[..count].Contains(mill.TileId))
                targets[count++] = mill.TileId;
        }
        return count;
    }

    // Supplies a train may bring a plant: never Food, and Export leaves by its own recipe flag.
    private static readonly IndustrySupply[] RailSupplies = [IndustrySupply.Labour, IndustrySupply.Kaolin, IndustrySupply.Chemicals, IndustrySupply.Coal, IndustrySupply.ConstructionMaterials];

    internal RailPlan PlanStation(int endpoint, int facility)
    {
        RailPlan Reject(string message) => new(-1,-1,[],0,message);
        var line = FreeEnd(endpoint);
        if (line == null) return Reject("Válassz szabad pályavéget.");
        Span<int> options = stackalloc int[4];
        int n = StationTargets(endpoint, line.From, line.To, options);
        facility = MillAt(facility)?.TileId ?? DepotAt(facility)?.TileId ?? facility;
        if (!options[..n].Contains(facility)) return Reject("A pályavég mellé rakodó, telephely, erdőrészlet vagy ipari üzem kell.");
        if (NearRail(endpoint, terrain.IsRailJunction)) return Reject(NearStationMessage);
        if (NearRail(endpoint, terrain.IsLevelCrossing)) return Reject(CrossingNearStationMessage);
        bool loading = MillAt(facility) == null;
        var tiles = (endpoint == line.Tiles[0]) == loading ? line.Tiles.ToArray() : line.Tiles.Reverse().ToArray();
        return new(loading ? facility : line.From, loading ? line.To : facility, tiles, StationCost,
            Edit: new(endpoint,facility,true));
    }
}
