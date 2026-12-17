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

    // The selection follows the exterior of the owned cells. Round both promontories and
    // inlets within a fraction of a tile. The physical fence keeps its own surveyed outline.
    public static IEnumerable<Span> SelectionOutline(int[] tiles, int rows)
    {
        var owned = tiles.ToHashSet();
        (int X, int Y)[] corners = [(0,0), (1,0), (1,1), (0,1)];
        (int X, int Y)[] normals = [(0,-1), (1,0), (0,1), (-1,0)];
        bool Has(int x, int y) => x >= 0 && (uint)y < (uint)rows && owned.Contains(x * rows + y);
        const float radius = .38f;
        foreach (int tile in tiles) {
            int x = tile / rows, y = tile % rows;
            for (int i = 0; i < 4; i++) {
                var n = normals[i];
                if (Has(x+n.X,y+n.Y)) continue;
                var before = normals[(i+3)%4]; var after = normals[(i+1)%4];
                bool convexEnd = !Has(x+after.X,y+after.Y);
                bool turnEnd = convexEnd || Has(x+n.X+after.X,y+n.Y+after.Y);
                bool turnStart = !Has(x+before.X,y+before.Y) || Has(x+n.X+before.X,y+n.Y+before.Y);
                var a = corners[i]; var b = corners[(i+1)%4];
                int dx = b.X-a.X, dy = b.Y-a.Y;
                float end = turnEnd ? radius : 0, start = turnStart ? radius : 0;
                yield return new(tile,a.X+dx*start,a.Y+dy*start,b.X-dx*end,b.Y-dy*end);
                if (!turnEnd) continue;
                // A re-entrant turn lies on the neighbouring ground triangle across this edge.
                int ox = convexEnd ? 0 : n.X, oy = convexEnd ? 0 : n.Y;
                int curveTile = tile + ox * rows + oy;
                float bx = b.X-ox, by = b.Y-oy;
                int sign = convexEnd ? -1 : 1;
                float u = bx-dx*radius, v = by-dy*radius;
                for (int sample = 1; sample <= 6; sample++) {
                    float t = sample/6f, s = 1-t;
                    float nextU = bx + radius*(-dx*s*s + sign*n.X*t*t);
                    float nextV = by + radius*(-dy*s*s + sign*n.Y*t*t);
                    yield return new(curveTile,u,v,nextU,nextV);
                    u=nextU; v=nextV;
                }
            }
        }
    }

    // A convex compartment shows as straight sides with rounded corners: the hull of its corner tiles' squares holds every owned tile.
    public static IEnumerable<Span> ConvexOutline(IEnumerable<int> corners, int columns, int rows)
    {
        var hull = Hull(corners.SelectMany(t => new[] { (t / rows, t % rows), (t / rows + 1, t % rows), (t / rows, t % rows + 1), (t / rows + 1, t % rows + 1) }));
        var path = new List<(float X, float Y)>();
        const float radius = .8f;
        for (int i = 0; i < hull.Count; i++) {
            var prev = hull[(i + hull.Count - 1) % hull.Count]; var at = hull[i]; var next = hull[(i + 1) % hull.Count];
            float lenIn = MathF.Sqrt((at.X - prev.X) * (at.X - prev.X) + (at.Y - prev.Y) * (at.Y - prev.Y));
            float lenOut = MathF.Sqrt((next.X - at.X) * (next.X - at.X) + (next.Y - at.Y) * (next.Y - at.Y));
            // Half of the shorter side at most, so neighbouring corners never overlap.
            float r = Math.Min(radius, Math.Min(lenIn, lenOut) / 2);
            (float X, float Y) from = (at.X - (at.X - prev.X) * r / lenIn, at.Y - (at.Y - prev.Y) * r / lenIn);
            (float X, float Y) to = (at.X + (next.X - at.X) * r / lenOut, at.Y + (next.Y - at.Y) * r / lenOut);
            for (int s = 0; s <= 6; s++) {
                float t = s / 6f, u = 1 - t;
                path.Add((u * u * from.X + 2 * u * t * at.X + t * t * to.X, u * u * from.Y + 2 * u * t * at.Y + t * t * to.Y));
            }
        }
        var breaks = new List<float>();
        for (int i = 0; i < path.Count; i++) {
            var a = path[i]; var b = path[(i + 1) % path.Count];
            if (a == b) continue;
            breaks.Clear(); breaks.Add(0); breaks.Add(1);
            for (int n = (int)MathF.Floor(Math.Min(a.X, b.X)) + 1; n < Math.Max(a.X, b.X); n++) breaks.Add((n - a.X) / (b.X - a.X));
            for (int n = (int)MathF.Floor(Math.Min(a.Y, b.Y)) + 1; n < Math.Max(a.Y, b.Y); n++) breaks.Add((n - a.Y) / (b.Y - a.Y));
            breaks.Sort();
            for (int k = 1; k < breaks.Count; k++) {
                float t0 = breaks[k - 1], t1 = breaks[k];
                if (t1 <= t0) continue;
                float X(float t) => a.X + (b.X - a.X) * t;
                float Y(float t) => a.Y + (b.Y - a.Y) * t;
                int x = Math.Clamp((int)MathF.Floor(X((t0 + t1) / 2)), 0, columns - 1), y = Math.Clamp((int)MathF.Floor(Y((t0 + t1) / 2)), 0, rows - 1);
                yield return new(x * rows + y, X(t0) - x, Y(t0) - y, X(t1) - x, Y(t1) - y);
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
