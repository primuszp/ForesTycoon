using System.Drawing;

namespace ForesTycoon.Tests;

public sealed class CurvedRoadTests
{
    [Fact]
    public void ARoadLeavesTheRoundedLandAsItIsAndLiesOnIt()
    {
        TerrainMap Land() => new(TerrainSettings.Default.WithNodeSize(14, 42), (u, _) => 2 + u / 2);
        var bare = Land(); var map = Land();
        Assert.NotEmpty(map.BuildRoadTilePath(map.GetTile(2, 5), map.GetTile(9, 5)));
        using var before = new Terrain(bare, deferGeometry: true); before.SetCurvedEstate(true);
        using var terrain = new Terrain(map, deferGeometry: true); terrain.SetCurvedEstate(true);
        float bend = 0;
        for (int u = 3; u < 9; u++) {
            var tile = map.GetTile(u, 5);
            var road = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
                () => terrain.RoadSurface(tile, map.GetVisibleArms(tile.Id), .5f, Color.Gray));
            Assert.NotEmpty(road);
            foreach (var corner in road) {
                var p = corner.Position;
                Assert.True(before.TryGetVisualGround(p.X, p.Y, out float land));
                Assert.InRange(p.Z - land, 0, .1f);
                Assert.True(terrain.TryGetVisualDrivingSurface(p.X, p.Y, out float wheels));
                Assert.InRange(wheels - p.Z, -.06f, .06f);
                Assert.True(map.TryGetSurfaceZ(p.X, p.Y, out float flat));
                bend = Math.Max(bend, Math.Abs(p.Z - flat));
            }
        }
        Assert.True(bend > .15f, $"The road is flat between the tile corners ({bend:F2}).");
    }
}
