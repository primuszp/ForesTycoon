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
/// Proposes compartments from site and stand data. Tiles are grouped by site class (fertility × moisture) and stand
/// (main species, 20-year age class) with 4-neighbour region growing; patches below the minimum size join the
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
        for (int id = 0; id < count; id++) {
            if (l.CompartmentAt(id) != null || world.IsRoadTile(id) || world.IsWaterTile(id) || l.IsRail(id) ||
                world.Map.IsBuildingTile(id) || !habitat.CanSupportForest(id)) continue;
            float fertility = habitat.GetSoilProperties(id).Fertility, moisture = habitat.GetMoisture(id);
            int site = (fertility < .35f ? 0 : fertility < .65f ? 1 : 2) * 3 + (moisture < .3f ? 0 : moisture < .6f ? 1 : 2);
            var species = ForestSpecies.None; int ageClass = 0;
            if (forest.IndividualTrees.TryGet(id, out var patch) && patch.Count > 0) {
                Span<int> counts = stackalloc int[256];
                double age = 0;
                for (int i = 0; i < patch.Count; i++) { counts[(byte)patch.Trees[i].Species]++; age += patch.Trees[i].Age(year); }
                int main = 0;
                for (int i = 1; i < 256; i++) if (counts[i] > counts[main]) main = i;
                species = (ForestSpecies)main;
                ageClass = Math.Min(5, (int)(age / patch.Count / 20));
            }
            keys[id] = new(site, species, ageClass);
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
            if (tiles.Count < minTiles) continue;
            var corners = Trace(tiles, columns, rows);
            if (corners == null || !ForestBoundary.TryFill(corners, columns, rows, out var filled) || !filled.ToHashSet().SetEquals(tiles)) continue;
            var parcel = new ForestCompartment(0, corners, filled, Array.Empty<ForestBoundary.Span>());
            var key = groupKeys[g];
            result.Add(new(filled, corners, key.Site, key.Species, key.Age, l.ProbeAccess(parcel)));
        }
        return result;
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

    /// <summary>The boundary through the centres of the edge tiles, traced clockwise (Moore neighbourhood), collinear points dropped.</summary>
    internal static int[] Trace(HashSet<int> tiles, int columns, int rows)
    {
        if (tiles.Count < 3) return null;
        int start = tiles.Min();   // left-most column, lowest row
        (int X, int Y)[] dirs = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];
        bool Has(int x, int y) => x >= 0 && x < columns && y >= 0 && y < rows && tiles.Contains(x * rows + y);
        var path = new List<(int X, int Y)>();
        int cx = start / rows, cy = start % rows, back = 6;   // we entered from the left
        int limit = tiles.Count * 8 + 8;
        do {
            path.Add((cx, cy));
            int found = -1;
            for (int i = 1; i <= 8; i++) {
                int d = (back + i) % 8;
                if (Has(cx + dirs[d].X, cy + dirs[d].Y)) { found = d; break; }
            }
            if (found < 0) return null;
            cx += dirs[found].X; cy += dirs[found].Y;
            back = (found + 4) % 8;
            if (--limit < 0) return null;
        } while (cx != start / rows || cy != start % rows);
        var corners = new List<(int X, int Y)>();
        for (int i = 0; i < path.Count; i++) {
            var a = path[(i + path.Count - 1) % path.Count]; var b = path[i]; var c = path[(i + 1) % path.Count];
            if ((b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X) != 0 || (b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y) < 0)
                corners.Add(b);
        }
        if (corners.Count < 3 || corners.Distinct().Count() != corners.Count) return null;
        return corners.Select(p => p.X * rows + p.Y).ToArray();
    }
}
