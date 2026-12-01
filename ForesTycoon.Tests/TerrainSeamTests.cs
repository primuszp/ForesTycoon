namespace ForesTycoon.Tests;

/// <summary>The curved estate is one smooth surface: neighbouring tile patches share height (C0) and slope (C1)
/// on every edge. Checked on generated maps, both relief styles, with and without crossing roads.</summary>
public class TerrainSeamTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NeighbouringPatchesMeetWithoutGapOrCrease(bool rolling, bool roads)
    {
        foreach (int seed in new[] { 42, 7, 99 })
        {
            const int N = 33, T = N - 1;
            var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(N, seed).WithMaxHeight(12).WithRollingRelief(rolling));
            var h = new int[N + 2, N + 2];
            for (int i = 0; i < N + 2; i++) for (int j = 0; j < N + 2; j++)
                h[i, j] = map.NodeHeight(map.GetNode(Math.Clamp(i - 1, 0, N - 1), Math.Clamp(j - 1, 0, N - 1)).Id);
            // Roads on one plane (grade 1 along x): no road changes grade at a node, the one place a crease is allowed.
            var road = new bool[T, T];
            if (roads) { for (int k = 4; k < T - 5; k++) road[k, T / 2] = true; for (int k = 3; k <= T / 2; k++) road[T / 3, k] = true; for (int k = T / 3; k < T / 3 + 6; k++) road[k, 3] = true; } // ends, a T junction and a bend inside the map
            for (int u = 0; u < T; u++) for (int v = 0; v < T; v++)
                if (road[u, v]) { h[u + 1, v + 1] = h[u + 1, v + 2] = 5 + u; h[u + 2, v + 1] = h[u + 2, v + 2] = 6 + u; }
            bool R(int a, int b) => a >= 0 && b >= 0 && a < T && b < T && road[a, b];
            int Mask(int x, int y) { int m = 0; for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) if (R(x + dx, y + dy)) m |= 1 << ((dx + 1) * 3 + dy + 1); return m; }
            for (int x = 1; x < T - 2; x++) for (int y = 1; y < T - 2; y++)
            {
                if (road[x, y]) continue;
                var a = new RoundedLandPatch(h, x, y, Mask(x, y));
                foreach (bool alongX in new[] { true, false })
                {
                    int bx = alongX ? x + 1 : x, by = alongX ? y : y + 1;
                    if (road[bx, by]) continue;
                    var b = new RoundedLandPatch(h, bx, by, Mask(bx, by));
                    for (int s = 0; s <= 8; s++)
                    {
                        float t = s / 8f;
                        var pa = alongX ? a.Evaluate(1, t) : a.Evaluate(t, 1);
                        var pb = alongX ? b.Evaluate(0, t) : b.Evaluate(t, 0);
                        Assert.True(Math.Abs(pa.X - pb.X) < 1e-4f, $"gap seed {seed} tile ({x},{y})");
                        float jump = alongX ? Math.Abs(pa.Y - pb.Y) : Math.Abs(pa.Z - pb.Z);
                        Assert.True(jump < 1e-4f, $"crease {jump} seed {seed} tile ({x},{y}) {(alongX ? "x" : "y")}");
                    }
                }
            }
        }
    }
}
