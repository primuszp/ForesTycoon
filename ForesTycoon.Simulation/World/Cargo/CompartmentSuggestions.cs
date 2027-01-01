using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Ecology;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>A compartment the forester proposes: its tiles, the corner polygon that registers it, and why it belongs together.</summary>
internal sealed record CompartmentSuggestion(int[] Tiles, int[] Corners, int SiteClass, ForestSpecies Species, int AgeClass, CompartmentLink Link)
{
    internal static readonly string[] Fertility = ["sovány", "közepes", "jó"];
    internal static readonly string[] Moisture = ["száraz", "üde", "nedves"];
    internal string SiteText => $"{Fertility[SiteClass / 3]} talaj, {Moisture[SiteClass % 3]}";
    internal string StandText => Species == ForestSpecies.None ? "üres terület" :
        $"{ForestSpeciesTraits.For(Species).Name}, {(AgeClass >= 5 ? "100+ " : $"{AgeClass * 20}–{AgeClass * 20 + 20} ")}éves";
}

/// <summary>
/// Proposes compartments the strip around a road or landing reaches, from stand and site data. Wooded tiles are grouped by their stand (main species, 20-year age
/// class) whatever the site under them; open ground by site class (fertility × moisture). 4-neighbour region growing; patches below the minimum size join the
/// neighbour they share most border with; spurs are trimmed and holes filled, so every proposal has one simple
/// boundary that registers through the ordinary corner polygon.
/// </summary>
internal static class CompartmentSuggester
{
    internal const int DefaultMinTiles = 6, MaxTiles = 120;

    private readonly record struct Key(int Site, ForestSpecies Species, int Age);

    internal static List<CompartmentSuggestion> Suggest(SimulationWorld world, int minTiles = DefaultMinTiles)
    {
        var l = world.Logistics;
        var forest = world.Forest;
        var habitat = forest.Habitat;
        int columns = world.Map.Settings.TileColumns, rows = world.Map.Settings.TileRows, count = columns * rows;
        double year = forest.ForestYear;
        var keys = new Key?[count];
        var siteOf = new int[count];
        Span<int> counts = stackalloc int[256];   // one buffer: a stackalloc per tile overflows the stack on large maps
        for (int id = 0; id < count; id++) {
            if (!l.OwnLand(id) || l.CompartmentAt(id) != null || world.IsRoadTile(id) || world.IsWaterTile(id) || l.IsRail(id) ||
                world.Map.IsBuildingTile(id) || !habitat.CanSupportForest(id)) continue;
            float fertility = habitat.GetSoilProperties(id).Fertility, moisture = habitat.GetMoisture(id);
            int site = siteOf[id] = (fertility < .35f ? 0 : fertility < .65f ? 1 : 2) * 3 + (moisture < .3f ? 0 : moisture < .6f ? 1 : 2);
            var species = ForestSpecies.None; int ageClass = 0;
            if (forest.IndividualTrees.TryGet(id, out var patch) && patch.Count > 0) {
                counts.Clear();
                double age = 0;
                for (int i = 0; i < patch.Count; i++) { counts[(byte)patch.Trees[i].Species]++; age += patch.Trees[i].Age(year); }
                int main = 0;
                for (int i = 1; i < 256; i++) if (counts[i] > counts[main]) main = i;
                species = (ForestSpecies)main;
                ageClass = Math.Min(5, (int)(age / patch.Count / 20));
            }
            // A stand is one compartment even where part of it stands on the wrong site.
            keys[id] = species == ForestSpecies.None ? new(site, species, 0) : new(-1, species, ageClass);
        }

        // Region growing over equal keys.
        var region = new int[count];
        Array.Fill(region, -1);
        var groups = new List<List<int>>();
        var groupKeys = new List<Key>();
        var stack = new Stack<int>();
        for (int id = 0; id < count; id++) {
            if (keys[id] is not { } key || region[id] >= 0) continue;
            var tiles = new List<int>();
            region[id] = groups.Count; stack.Push(id);
            while (stack.Count > 0) {
                int t = stack.Pop(); tiles.Add(t);
                foreach (int n in Neighbours(t, columns, rows))
                    if (region[n] < 0 && keys[n] == key && tiles.Count + stack.Count < MaxTiles) { region[n] = groups.Count; stack.Push(n); }
            }
            groups.Add(tiles); groupKeys.Add(key);
        }

        // Small patches join the neighbour they share the longest border with.
        for (bool merged = true; merged;) {
            merged = false;
            for (int g = 0; g < groups.Count; g++) {
                if (groups[g].Count == 0 || groups[g].Count >= minTiles) continue;
                var shared = new Dictionary<int, int>();
                foreach (int t in groups[g])
                    foreach (int n in Neighbours(t, columns, rows))
                        if (region[n] >= 0 && region[n] != g && groups[region[n]].Count + groups[g].Count <= MaxTiles)
                            shared[region[n]] = shared.GetValueOrDefault(region[n]) + 1;
                if (shared.Count == 0) continue;
                int into = shared.OrderByDescending(p => p.Value).ThenBy(p => p.Key).First().Key;
                if (groups[into].Count < groups[g].Count) groupKeys[into] = groupKeys[g];
                foreach (int t in groups[g]) region[t] = into;
                groups[into].AddRange(groups[g]); groups[g].Clear();
                merged = true;
            }
        }

        var result = new List<CompartmentSuggestion>();
        for (int g = 0; g < groups.Count; g++) {
            if (groups[g].Count < minTiles) continue;
            var tiles = Clean(groups[g].ToHashSet(), columns, rows, region, g);
            var key = groupKeys[g];
            foreach (var piece in ConvexPieces(tiles, columns, rows, minTiles)) {
                // Only a compartment the transport network opens up can be worked: one reaching the strip around a road or landing.
                if (!piece.Any(l.InOverland)) continue;
                var corners = ForestBoundary.ConvexHull(piece, rows);
                var filled = piece.Order().ToArray();
                var parcel = new ForestCompartment(0, corners, filled, Array.Empty<ForestBoundary.Span>());
                // A stand reports the site most of it grows on.
                int site = key.Site >= 0 ? key.Site : filled.GroupBy(t => siteOf[t]).MaxBy(s => s.Count()).Key;
                result.Add(new(filled, corners, site, key.Species, key.Age, l.ProbeAccess(parcel)));
            }
        }
        return result;
    }

    /// <summary>
    /// Compartments are convex, so a site patch is cut into convex pieces: each grows from its lowest free tile and takes a
    /// neighbour only while the hull of its tile centres still covers exactly its own tiles. Leftovers below the minimum stay free.
    /// </summary>
    internal static List<HashSet<int>> ConvexPieces(HashSet<int> tiles, int columns, int rows, int minTiles)
    {
        var pieces = new List<HashSet<int>>();
        var free = new HashSet<int>(tiles);
        while (free.Count > 0) {
            int seed = free.Min();
            var piece = new HashSet<int> { seed };
            free.Remove(seed);
            for (bool grew = true; grew && piece.Count < MaxTiles;) {
                grew = false;
                foreach (int t in piece.SelectMany(p => Neighbours(p, columns, rows)).Where(free.Contains).Distinct().Order().ToList()) {
                    if (piece.Count >= MaxTiles) break;
                    piece.Add(t);
                    if (Exact(piece, columns, rows)) { free.Remove(t); grew = true; }
                    else piece.Remove(t);
                }
            }
            pieces.Add(piece);
        }
        // Scraps too small to stand alone join a neighbouring piece tile by tile, where it stays convex.
        bool Small(HashSet<int> p) => p.Count < minTiles || ForestBoundary.ConvexHull(p, rows).Length < 3;
        foreach (var scrap in pieces.Where(Small).ToList())
            foreach (int t in scrap.ToList())
                foreach (var host in pieces.Where(p => p != scrap && !Small(p) && p.Count < MaxTiles &&
                             Neighbours(t, columns, rows).Any(p.Contains))) {
                    host.Add(t);
                    if (Exact(host, columns, rows)) { scrap.Remove(t); break; }
                    host.Remove(t);
                }
        return pieces.Where(p => !Small(p)).ToList();
    }

    // The tiles are convex when filling their hull gives back the same tiles (a straight line counts too).
    private static bool Exact(HashSet<int> piece, int columns, int rows)
    {
        var hull = ForestBoundary.ConvexHull(piece, rows);
        if (hull.Length < 3) return true;
        return ForestBoundary.TryFill(hull, columns, rows, out var filled) && filled.Length == piece.Count && filled.All(piece.Contains);
    }

    private static IEnumerable<int> Neighbours(int t, int columns, int rows)
    {
        int x = t / rows, y = t % rows;
        if (x > 0) yield return t - rows;
        if (x < columns - 1) yield return t + rows;
        if (y > 0) yield return t - 1;
        if (y < rows - 1) yield return t + 1;
    }

    /// <summary>Trims one-tile spurs and diagonal pinches, keeps the largest 4-connected part and fills holes of the group's own tiles.</summary>
    private static HashSet<int> Clean(HashSet<int> tiles, int columns, int rows, int[] region, int group)
    {
        for (bool changed = true; changed;) {
            changed = false;
            foreach (int t in tiles.ToArray()) {
                int n = Neighbours(t, columns, rows).Count(tiles.Contains);
                if (n <= 1 || Pinched(t, tiles, columns, rows)) { tiles.Remove(t); region[t] = -1; changed = true; }
            }
        }
        // Largest 4-connected part.
        var best = new HashSet<int>();
        var seen = new HashSet<int>();
        foreach (int start in tiles) {
            if (!seen.Add(start)) continue;
            var part = new HashSet<int> { start };
            var stack = new Stack<int>(); stack.Push(start);
            while (stack.Count > 0)
                foreach (int n in Neighbours(stack.Pop(), columns, rows))
                    if (tiles.Contains(n) && seen.Add(n)) { part.Add(n); stack.Push(n); }
            if (part.Count > best.Count) best = part;
        }
        return best;
    }

    // A tile touching the group only across a corner on one side and an edge on the other makes the boundary cross itself.
    private static bool Pinched(int t, HashSet<int> tiles, int columns, int rows)
    {
        int x = t / rows, y = t % rows;
        bool Has(int dx, int dy) => x + dx >= 0 && x + dx < columns && y + dy >= 0 && y + dy < rows && tiles.Contains((x + dx) * rows + y + dy);
        foreach (var (dx, dy) in new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) })
            if (Has(dx, dy) && !Has(dx, 0) && !Has(0, dy)) return true;
        return false;
    }
}
