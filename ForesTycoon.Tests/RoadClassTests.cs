namespace ForesTycoon.Tests;

public sealed class RoadClassTests
{
    private const int Rows = 24;
    private static int Tile(int u, int v) => u * Rows + v;

    /// <summary>Metres by which a point misses the drawn road, shoulders included; 0 on it.</summary>
    private static double Off(TerrainMap map, PlanPoint point)
    {
        double tile = map.TileWidth / WorldScale.MetresToWorld, half = tile / 2, best = double.PositiveInfinity;
        foreach (int id in map.RoadTiles) {
            Assert.True(map.TryGetRoadTileCenter(id, out var at));
            double x = (point.X - at.X) / WorldScale.MetresToWorld, y = (point.Y - at.Y) / WorldScale.MetresToWorld;
            if (Math.Abs(x) > half || Math.Abs(y) > half) continue;
            double verge = map.RoadWidth(id) / WorldScale.MetresToWorld / 2;
            bool[] arm = new bool[4]; // +x, +y, -x, -y
            foreach (int next in new[] { id - 1, id + 1, id - Rows, id + Rows })
                if (map.IsValidTileId(next) && map.AreNetworkNeighbours(id, next) && map.TryGetRoadTileCenter(next, out var to))
                    arm[Math.Abs(to.X - at.X) > Math.Abs(to.Y - at.Y) ? to.X > at.X ? 0 : 2 : to.Y > at.Y ? 1 : 3] = true;
            int count = arm.Count(a => a);
            bool bend = count == 2 && arm[0] != arm[2];
            for (int i = 0; i < 4; i++) {
                double along = i switch { 0 => x, 1 => y, 2 => -x, _ => -y }, across = i % 2 == 0 ? y : x;
                if (arm[i] && !bend) best = Math.Min(best, Math.Max(0, Math.Max(Math.Abs(across) - verge, -along - (count == 1 ? verge : 0))));
                int j = (i + 1) % 4;
                if (!arm[i] || !arm[j] || count < 3 && !bend) continue;
                double cx = i is 0 or 3 ? half : -half, cy = i is 0 or 1 ? half : -half, r = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                bool quarter = x * cx >= 0 && y * cy >= 0;
                if (bend) best = Math.Min(best, Math.Max(0, Math.Abs(r - half) - verge));
                else if (quarter) best = Math.Min(best, Math.Max(0, half - verge - r));
            }
        }
        return best;
    }

    private static double Off(TerrainMap map, Vehicle truck, Span<RigBox> boxes)
    {
        double worst = 0;
        foreach (var box in boxes[..truck.RoadBoxes(boxes)])
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y += 2) {
                var p = box.Centre + box.Forward * (x * box.Half.X) + box.Left * (y * box.Half.Y);
                worst = Math.Max(worst, Off(map, new(p.X, p.Y)));
            }
        return worst;
    }

    private static VehicleSystem Fleet(TerrainMap map) => new(null, r => VehicleRoadRoute.Create(map, r)) {
        Terrain = map, Spec = GameTuning.Default.Truck, TimeScale = 4, TruckModel = TruckGeometry.Standard
    };

    [Theory]
    [InlineData(RoadPaving.Dirt)]
    [InlineData(RoadPaving.Macadam)]
    [InlineData(RoadPaving.NarrowAsphalt)]
    [InlineData(RoadPaving.Asphalt)]
    [InlineData(RoadPaving.Public)]
    internal void TwoTrucksMeetWithoutLeavingTheDrawnRoad(RoadPaving paving)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 42), (_, _) => 4);
        int[] route = Enumerable.Range(2, 20).Select(u => Tile(u, 12)).ToArray();
        map.BuildRoadTilePath(route[0], route[^1], paving);
        var fleet = Fleet(map);
        var trucks = new[] { fleet.SpawnTransit(route), fleet.SpawnTransit(route.Reverse().ToArray()) };
        Span<RigBox> boxes = stackalloc RigBox[5];
        double worst = 0;
        for (int i = 0; i < 6000 && trucks.Any(t => t.RoutePosition < 16); i++) {
            fleet.Update(1d / 30);
            foreach (var truck in trucks) if (truck.RoutePosition is > 3 and < 16) worst = Math.Max(worst, Off(map, truck, boxes));
        }
        Assert.All(trucks, t => Assert.True(t.RoutePosition >= 16, $"OFF {paving} stuck at {t.RoutePosition:0.0}"));
        Assert.True(worst < .05, $"OFF {paving} meeting: {worst:0.00} m");
    }

    public static IEnumerable<object[]> Roads() =>
        from paving in Enum.GetValues<RoadPaving>() from turn in new[] { -1, 1 } from junction in new[] { false, true }
        select new object[] { (int)paving, turn, junction };

    [Theory, MemberData(nameof(Roads))]
    public void ATruckKeepsItsWholeBodyOnTheDrawnRoad(int paving, int turn, bool junction)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 42), (_, _) => 4);
        map.BuildRoadTilePath(Tile(3, 12), Tile(junction ? 19 : 11, 12), (RoadPaving)paving);
        map.BuildRoadTilePath(Tile(11, 12), Tile(11, 12 + 9 * turn), (RoadPaving)paving);
        int[] route = [.. Enumerable.Range(3, 9).Select(u => Tile(u, 12)), .. Enumerable.Range(1, 9).Select(i => Tile(11, 12 + i * turn))];
        var fleet = Fleet(map);
        var truck = fleet.SpawnTransit(route);
        Span<RigBox> boxes = stackalloc RigBox[5];
        double worst = 0, where = 0;
        for (int i = 0; i < 3000 && truck.RoutePosition < 14; i++) {
            fleet.Update(1d / 30);
            if (truck.RoutePosition < 3) continue;
            double off = Off(map, truck, boxes);
            if (off > worst) (worst, where) = (off, truck.RoutePosition);
        }
        Assert.True(truck.RoutePosition >= 14, truck.SteeringBlockedReason);
        Assert.True(worst < .05, $"OFF {(RoadPaving)paving} {turn} {junction}: {worst:0.00} m at {where:0.0}");
    }

    [Fact]
    public void ANarrowRoadThatJoinsAWideOneLeavesTheJunctionWide()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 42), (_, _) => 4);
        map.BuildRoadTilePath(Tile(3, 12), Tile(19, 12), RoadPaving.Asphalt);
        map.BuildRoadTilePath(Tile(11, 12), Tile(11, 20), RoadPaving.Dirt);
        Assert.Equal(RoadPaving.Asphalt, map.GetRoadPaving(Tile(11, 12)));
        Assert.Equal(RoadPaving.Dirt, map.GetRoadPaving(Tile(11, 13)));
        map.BuildRoadTilePath(Tile(3, 12), Tile(19, 12), RoadPaving.NarrowAsphalt);
        Assert.Equal(RoadPaving.NarrowAsphalt, map.GetRoadPaving(Tile(11, 12)));
    }

    [Fact]
    public void ClassDecidesTheWidthAndTheLanesAndTheSurfaceOnlyTheWheels()
    {
        Assert.Equal(TerrainMap.CrownWidth(RoadPaving.Dirt), TerrainMap.CrownWidth(RoadPaving.NarrowAsphalt));
        Assert.Equal(TerrainMap.SurfaceWidth(RoadPaving.Macadam), TerrainMap.SurfaceWidth(RoadPaving.NarrowAsphalt));
        double[] prices = [.. new[] { RoadPaving.Dirt, RoadPaving.Macadam, RoadPaving.NarrowAsphalt, RoadPaving.Asphalt, RoadPaving.Public }.Select(p => RoadCosts.Build(p))];
        Assert.Equal(prices.Order(), prices);
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 42), (_, _) => 4);
        map.BuildRoadTilePath(Tile(3, 12), Tile(9, 12), RoadPaving.Public);
        map.BuildRoadTilePath(Tile(3, 16), Tile(9, 16), RoadPaving.NarrowAsphalt);
        Assert.Equal(1, map.RouteSurface(Tile(5, 12))); Assert.Equal(1, map.RouteSurface(Tile(5, 16)));
        Assert.False(map.SetPassingPlace(Tile(5, 12), true)); Assert.True(map.SetPassingPlace(Tile(5, 16), true));
        var copy = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 42), (_, _) => 4);
        copy.Restore(map.Capture());
        Assert.Equal(RoadPaving.Public, copy.GetRoadPaving(Tile(5, 12))); Assert.Equal(RoadPaving.NarrowAsphalt, copy.GetRoadPaving(Tile(5, 16)));
    }
}
