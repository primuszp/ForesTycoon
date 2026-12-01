using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Interpolating bicubic Hermite height field over one logical tile. Every node has one height and
/// one pair of derivatives that all four tiles around it share, so neighbouring patches meet without a gap
/// and without a crease (C1). The only exception is a node where two road edges of different grade meet.</summary>
internal readonly struct RoundedLandPatch
{
    internal enum Profile { General, X, Y }
    internal readonly Profile Direction;
    private readonly Vector3 w, s, e, n;

    /// <param name="network">Road or trail tiles in the 3×3 block around this tile: bit (dx+1)*3+(dy+1).</param>
    internal RoundedLandPatch(int[,] heights, int x, int y, int network)
    {
        w = Corner(x + 1, y + 1); s = Corner(x + 2, y + 1);
        n = Corner(x + 1, y + 2); e = Corner(x + 2, y + 2);

        // A Hermite edge is exactly linear when both end tangents equal its secant. Corner() already gives
        // a node on a land/network boundary edge that secant; this only differs where a road changes grade.
        if (XFixed(x + 1, y + 1)) w.Y = s.Y = s.X-w.X;
        if (XFixed(x + 1, y + 2)) n.Y = e.Y = e.X-n.X;
        if (YFixed(x + 1, y + 1)) w.Z = n.Z = n.X-w.X;
        if (YFixed(x + 2, y + 1)) s.Z = e.Z = e.X-s.X;

        // A straight ridge is an extrusion of one cross-section; its boundary curves equal the general patch.
        Direction = Profile.General;
        if (w == n && s == e && w.Z == 0 && s.Z == 0) Direction = Profile.X;
        else if (w == s && n == e && w.Y == 0 && n.Y == 0) Direction = Profile.Y;

        bool Net(int dx, int dy) => (network >> ((dx + 1) * 3 + dy + 1) & 1) != 0;
        // Edge (a,b)–(a+1,b), and (a,b)–(a,b+1): fixed where it separates network from land.
        bool XFixed(int a, int b) => Net(a - x - 1, b - y - 2) != Net(a - x - 1, b - y - 1);
        bool YFixed(int a, int b) => Net(a - x - 2, b - y - 1) != Net(a - x - 1, b - y - 1);

        Vector3 Corner(int i, int j)
        {
            int z = heights[i, j];
            return new(z, Tangent(z - heights[i - 1, j], heights[i + 1, j] - z, XFixed(i - 1, j), XFixed(i, j)),
                Tangent(z - heights[i, j - 1], heights[i, j + 1] - z, YFixed(i, j - 1), YFixed(i, j)));
        }
    }

    // A fixed side's secant wins so the road edge stays straight; two fixed sides fall back to the limiter.
    private static float Tangent(int before, int after, bool fixedBefore, bool fixedAfter) =>
        fixedBefore == fixedAfter ? Slope(before, after) : fixedBefore ? before : after;
    private static float Slope(int a, int b) => Math.Sign(a) == Math.Sign(b) ? Math.Sign(a) * Math.Min(Math.Abs(a), Math.Abs(b)) : 0;

    /// <returns>Height and its two derivatives in tile coordinates.</returns>
    internal Vector3 Evaluate(float u, float v)
    {
        // Tensor Hermite interpolation with zero mixed derivatives at the nodes.
        // This is symmetric in the two axes and has no preferred tile diagonal.
        var south = Hermite(w.X, s.X, w.Y, s.Y, u);
        var north = Hermite(n.X, e.X, n.Y, e.Y, u);
        var southDy = Hermite(w.Z, s.Z, 0, 0, u);
        var northDy = Hermite(n.Z, e.Z, 0, 0, u);
        var height = Hermite(south.X, north.X, southDy.X, northDy.X, v);
        float dx = Hermite(south.Y, north.Y, southDy.Y, northDy.Y, v).X;
        return new(height.X, dx, height.Y);
    }

    private static Vector2 Hermite(float a, float b, float da, float db, float t)
    {
        float h = b - a, c = 3*h - 2*da - db, d = da + db - 2*h;
        return new(a + t*(da + t*(c + t*d)), da + t*(2*c + t*3*d));
    }
}
