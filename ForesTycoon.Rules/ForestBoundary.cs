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
    // compartment, so two neighbours draw two parallel lines in their own colours, and every corner turns in a
    // short arc. The world-space path is cut at tile edges into per-tile spans.
    public static IEnumerable<Span> TileOutline(int[] tiles, int rows, float inset = .1f, float radius = .3f)
    {
        var owned = tiles.ToHashSet();
        (int X, int Y)[] corners = [(0,0), (1,0), (1,1), (0,1)];
        (int X, int Y)[] normals = [(0,-1), (1,0), (0,1), (-1,0)];
        bool Has(int x, int y) => x >= 0 && (uint)y < (uint)rows && owned.Contains(x * rows + y);
        var spans = new List<Span>();
        foreach (int tile in tiles) {
            int x = tile / rows, y = tile % rows;
            for (int i = 0; i < 4; i++) {
                var n = normals[i];
                if (Has(x+n.X, y+n.Y)) continue;
                var a = corners[i]; var b = corners[(i+1)%4];
                int dx = b.X-a.X, dy = b.Y-a.Y; // along the side: the tile before is -d, the tile after is +d
                // The corner point at each end, measured along the side from the tile corner: inside (convex), beyond (inner corner) or none.
                float Turn(int sx, int sy) => !Has(x+sx, y+sy) ? inset : Has(x+sx+n.X, y+sy+n.Y) ? -inset : float.NaN;
                float start = Turn(-dx, -dy), end = Turn(dx, dy);
                float ax = x+a.X-n.X*inset, ay = y+a.Y-n.Y*inset, bx = x+b.X-n.X*inset, by = y+b.Y-n.Y*inset;
                float s0 = float.IsNaN(start) ? 0 : start + radius, s1 = float.IsNaN(end) ? 1 : 1 - end - radius;
                Cut(spans, rows, ax+dx*s0, ay+dy*s0, ax+dx*s1, ay+dy*s1);
                if (float.IsNaN(end)) continue;
                // The arc to the next side: inward at a convex corner, outward at an inner one.
                float qx = bx-dx*end, qy = by-dy*end, turn = end > 0 ? -1 : 1;
                float px = qx-dx*radius, py = qy-dy*radius;
                for (int k = 1; k <= 6; k++) {
                    float t = k/6f, u = 1-t;
                    float nx = u*u*(qx-dx*radius) + 2*u*t*qx + t*t*(qx+turn*n.X*radius);
                    float ny = u*u*(qy-dy*radius) + 2*u*t*qy + t*t*(qy+turn*n.Y*radius);
                    Cut(spans, rows, px, py, nx, ny);
                    px = nx; py = ny;
                }
            }
        }
        return spans;
    }

    // One world-space segment, in tile units, cut where it crosses a tile edge.
    private static void Cut(List<Span> spans, int rows, float ax, float ay, float bx, float by)
    {
        if (ax == bx && ay == by) return;
        Span<float> breaks = stackalloc float[8];
        int count = 0;
        breaks[count++] = 0; breaks[count++] = 1;
        for (int g = (int)MathF.Floor(Math.Min(ax, bx)) + 1; g < Math.Max(ax, bx) && count < 8; g++) breaks[count++] = (g - ax) / (bx - ax);
        for (int g = (int)MathF.Floor(Math.Min(ay, by)) + 1; g < Math.Max(ay, by) && count < 8; g++) breaks[count++] = (g - ay) / (by - ay);
        breaks[..count].Sort();
        for (int k = 1; k < count; k++) {
            float t0 = breaks[k-1], t1 = breaks[k];
            if (t1 <= t0) continue;
            float mx = ax + (bx-ax)*(t0+t1)/2, my = ay + (by-ay)*(t0+t1)/2;
            int x = (int)MathF.Floor(mx), y = (int)MathF.Floor(my);
            spans.Add(new(x * rows + y, ax + (bx-ax)*t0 - x, ay + (by-ay)*t0 - y, ax + (bx-ax)*t1 - x, ay + (by-ay)*t1 - y));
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
