using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon.Rules;

/// <summary>Corner clicks refer to tile centres. Boundary tiles belong to the compartment.</summary>
public static class ForestBoundary
{
    public readonly record struct Span(int Tile, float U0, float V0, float U1, float V1);

    // Commands own whole tiles, including the edge rows. Trace their exterior and lightly bevel
    // exposed corners within the planting margin. Split each bevel at the terrain diagonal.
    public static IEnumerable<Span> Outline(int[] tiles, int rows)
    {
        var interior = tiles.ToHashSet();
        (float X, float Y)[] corners = [(0, 0), (1, 0), (1, 1), (0, 1)];
        var exposed = new bool[4];
        const float bevel = .10f;
        foreach (int tile in tiles) {
            int row = tile % rows;
            exposed[0] = row == 0 || !interior.Contains(tile - 1);
            exposed[1] = !interior.Contains(tile + rows);
            exposed[2] = row == rows - 1 || !interior.Contains(tile + 1);
            exposed[3] = !interior.Contains(tile - rows);
            for (int i = 0; i < 4; i++) {
                if (!exposed[i]) continue;
                int next = (i + 1) % 4;
                var a = corners[i];
                var b = corners[next];
                float dx = b.X - a.X, dy = b.Y - a.Y;
                float trimA = exposed[(i + 3) % 4] ? bevel : 0;
                float trimB = exposed[next] ? bevel : 0;
                float u = b.X - trimB * dx, v = b.Y - trimB * dy;
                yield return new(tile, a.X + trimA * dx, a.Y + trimA * dy, u, v);
                if (!exposed[next]) continue;
                var c = corners[(i + 2) % 4];
                float endU = b.X + bevel * (c.X - b.X), endV = b.Y + bevel * (c.Y - b.Y);
                float midU = (u + endU) / 2, midV = (v + endV) / 2;
                yield return new(tile, u, v, midU, midV);
                yield return new(tile, midU, midV, endU, endV);
            }
        }
    }

    // A compartment's border runs along tile edges, so a road can always follow it. It sits a little inside the
    // compartment: two neighbours draw two parallel lines, each in its own colour, never one over the other.
    public static IEnumerable<Span> TileOutline(int[] tiles, int rows, float inset = .08f)
    {
        var owned = tiles.ToHashSet();
        (int X, int Y)[] corners = [(0,0), (1,0), (1,1), (0,1)];
        (int X, int Y)[] normals = [(0,-1), (1,0), (0,1), (-1,0)];
        bool Has(int x, int y) => x >= 0 && (uint)y < (uint)rows && owned.Contains(x * rows + y);
        foreach (int tile in tiles) {
            int x = tile / rows, y = tile % rows;
            for (int i = 0; i < 4; i++) {
                var n = normals[i];
                if (Has(x+n.X, y+n.Y)) continue;
                var a = corners[i]; var b = corners[(i+1)%4];
                int dx = b.X-a.X, dy = b.Y-a.Y; // along the side; the tile before is -d, the tile after is +d
                float ax = a.X-n.X*inset, ay = a.Y-n.Y*inset, bx = b.X-n.X*inset, by = b.Y-n.Y*inset;
                bool beforeOwned = Has(x-dx, y-dy), afterOwned = Has(x+dx, y+dy);
                float s0 = !beforeOwned ? inset : 0, s1 = !afterOwned ? 1-inset : 1;
                yield return new(tile, ax+dx*s0, ay+dy*s0, ax+dx*s1, ay+dy*s1);
                // At an inner corner the line runs on into the neighbouring tile to meet the other side's line.
                if (beforeOwned && Has(x-dx+n.X, y-dy+n.Y))
                    yield return new(tile-dx*rows-dy, ax+dx*(1-inset), ay+dy*(1-inset), ax+dx, ay+dy);
                if (afterOwned && Has(x+dx+n.X, y+dy+n.Y))
                    yield return new(tile+dx*rows+dy, bx-dx, by-dy, bx-dx+dx*inset, by-dy+dy*inset);
            }
        }
    }

    /// <summary>Corner tiles of the convex hull of the tile centres, counter-clockwise from the lowest column; collinear points dropped.</summary>
    public static int[] ConvexHull(IEnumerable<int> tiles, int rows) =>
        Hull(tiles.Select(t => (t / rows, t % rows))).Select(p => p.X * rows + p.Y).ToArray();

    // Monotone chain over lattice points.
    private static List<(int X, int Y)> Hull(IEnumerable<(int X, int Y)> source)
    {
        var points = source.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (points.Count < 3) return points;
        static long Turn((int X, int Y) a, (int X, int Y) b, (int X, int Y) c) => (long)(b.X - a.X) * (c.Y - a.Y) - (long)(b.Y - a.Y) * (c.X - a.X);
        var hull = new List<(int X, int Y)>();
        foreach (var pass in new[] { points, Enumerable.Reverse(points).ToList() }) {
            int floor = hull.Count;
            foreach (var p in pass) {
                while (hull.Count >= floor + 2 && Turn(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    // A very narrow valid stroke can rasterize to islands or pinch a hole shut.
    // The player-facing outline must have exactly one perimeter.
    public static bool HasSinglePerimeter(HashSet<int> tiles, int rows)
    {
        if (tiles.Count == 0) return false;
        var reached = new HashSet<int>();
        var pending = new Stack<int>();
        int first = tiles.First();
        pending.Push(first); reached.Add(first);
        var vertices = new HashSet<(int X, int Y)>();
        int sharedEdges = 0;
        while (pending.TryPop(out int tile)) {
            int x = tile / rows, y = tile % rows;
            vertices.Add((x,y)); vertices.Add((x+1,y)); vertices.Add((x+1,y+1)); vertices.Add((x,y+1));
            Visit(tile-rows); Visit(tile+rows);
            if (y > 0) Visit(tile-1);
            if (y+1 < rows) Visit(tile+1);
            if (tiles.Contains(tile+rows)) sharedEdges++;
            if (y+1 < rows && tiles.Contains(tile+1)) sharedEdges++;
        }
        // For one edge-connected union of squares, V - E + F = 1 minus the number of holes.
        return reached.Count == tiles.Count && vertices.Count - 3L*tiles.Count + sharedEdges == 1;
        void Visit(int id) { if (tiles.Contains(id) && reached.Add(id)) pending.Push(id); }
    }

    public static bool TryFill(int[] corners, int columns, int rows, out int[] tiles)
    {
        tiles = Array.Empty<int>();
        if (corners == null || corners.Length < 3 || corners.Any(t => (uint)t >= (uint)(columns * rows)) ||
            corners.Distinct().Count() != corners.Length) return false;
        var p = corners.Select(t => (X: t / rows, Y: t % rows)).ToArray();
        long Cross(int a, int b, int x, int y) =>
            (long)(p[b].X - p[a].X) * (y - p[a].Y) - (long)(p[b].Y - p[a].Y) * (x - p[a].X);
        bool On(int a, int b, int x, int y) => Cross(a, b, x, y) == 0 &&
            x >= Math.Min(p[a].X, p[b].X) && x <= Math.Max(p[a].X, p[b].X) &&
            y >= Math.Min(p[a].Y, p[b].Y) && y <= Math.Max(p[a].Y, p[b].Y);
        long area = 0;
        for (int a = 0; a < p.Length; a++) {
            int b = (a + 1) % p.Length;
            area += (long)p[a].X * p[b].Y - (long)p[b].X * p[a].Y;
            for (int c = a + 1; c < p.Length; c++) {
                int d = (c + 1) % p.Length;
                if (c == b || d == a) continue;
                if (On(a,b,p[c].X,p[c].Y) || On(a,b,p[d].X,p[d].Y) || On(c,d,p[a].X,p[a].Y) || On(c,d,p[b].X,p[b].Y) ||
                    Math.Sign(Cross(a,b,p[c].X,p[c].Y)) * Math.Sign(Cross(a,b,p[d].X,p[d].Y)) < 0 &&
                    Math.Sign(Cross(c,d,p[a].X,p[a].Y)) * Math.Sign(Cross(c,d,p[b].X,p[b].Y)) < 0) return false;
            }
        }
        if (area == 0) return false;
        var result = new List<int>();
        int xmax = p.Max(v => v.X), ymin = p.Min(v => v.Y), ymax = p.Max(v => v.Y);
        for (int x = p.Min(v => v.X); x <= xmax; x++)
            for (int y = ymin; y <= ymax; y++) {
                bool inside = false;
                for (int b = 0, a = p.Length - 1; b < p.Length; a = b++) {
                    if (On(a,b,x,y)) { inside = true; break; }
                    if ((p[a].Y > y) != (p[b].Y > y) && (Cross(a,b,x,y) > 0) == (p[b].Y > p[a].Y))
                        inside = !inside;
                }
                if (inside) result.Add(x * rows + y);
            }
        tiles = result.ToArray();
        return true;
    }
}
