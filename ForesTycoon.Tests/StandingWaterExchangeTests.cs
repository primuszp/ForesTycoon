using ForesTycoon.Ecology;

namespace ForesTycoon.Tests;

/// <summary>Lakes keep the rain that reaches them, rise, spill over their lowest sill into lower ground, and dry by evaporation.</summary>
public class StandingWaterExchangeTests
{
    // Two dry hollows above the groundwater line on a level-5 plain: A (bed 2) and B (bed 3), joined by a channel at level 4.
    private static TerrainMap Map() => new(TerrainSettings.Default.WithNodeSize(17, 42), (u, v) =>
    {
        int a = Math.Max(Math.Abs(u - 4), Math.Abs(v - 8)), b = Math.Max(Math.Abs(u - 12), Math.Abs(v - 8));
        if (a <= 2) return 2 + a;
        if (b <= 2) return b <= 1 ? 3 : 4;
        return v == 8 && u > 6 && u < 10 ? 4 : 5;
    });

    private static Tile[] Bottom(TerrainMap map, int u, int v) =>
        new[] { map.GetTile(u - 1, v - 1), map.GetTile(u, v - 1), map.GetTile(u - 1, v), map.GetTile(u, v) };

    private static void Pour(EnvironmentSystem environment, IEnumerable<Tile> tiles, double millimetres)
    {
        foreach (var tile in tiles) environment.SetWater(tile.Id, EnvironmentSystem.WaterStore.Surface, millimetres);
    }

    private static void Settle(TerrainMap map, EnvironmentSystem environment, double hours = 0) =>
        SimulationWork.Complete(map.ExchangeStandingWaterWork(environment, hours));

    private static float Depth(TerrainMap map, int u, int v) => map.Hydrology.StandingDepths[map.GetNode(u, v).Id];

    [Fact]
    public void ADeepPuddleInAHighHollowBecomesAPondAShallowOneDoesNot()
    {
        var map = Map();
        var environment = new EnvironmentSystem(map, null);
        var bottom = Bottom(map, 12, 8);
        Assert.DoesNotContain(bottom, map.ShouldDrawStandingWater);

        Pour(environment, bottom, TerrainMap.PondThresholdMillimetres - 1);
        Settle(map, environment);
        Assert.DoesNotContain(bottom, map.ShouldDrawStandingWater);
        Assert.All(bottom, t => Assert.True(environment.SurfaceDepth(t.Id) > 0));

        Pour(environment, bottom, 600);
        Settle(map, environment);
        Assert.Contains(bottom, map.ShouldDrawStandingWater);
        Assert.All(bottom, t => Assert.Equal(0, environment.SurfaceDepth(t.Id)));
        Assert.Equal((0, 1), (map.FloodsStarted, map.PondsFormed));
    }

    [Fact]
    public void RainRaisesThePondThenSpillsIntoTheLowerHollowAndEvaporationLowersIt()
    {
        var map = Map();
        var environment = new EnvironmentSystem(map, null);
        Pour(environment, Bottom(map, 4, 8), 600);
        Settle(map, environment);
        float pond = Depth(map, 4, 8);
        Assert.True(pond > 0);
        int hollow = map.GetTile(11, 7).Id;
        Assert.False(map.ShouldDrawStandingWater(map.Tiles[hollow]));

        Pour(environment, map.Tiles.Where(map.ShouldDrawStandingWater).ToArray(), 200);
        Settle(map, environment);
        Assert.True(Depth(map, 4, 8) > pond, "the pond rises with the rain that fell on it");
        Assert.All(map.Tiles.Where(map.ShouldDrawStandingWater), t => Assert.Equal(0, environment.SurfaceDepth(t.Id)));
        Assert.False(map.ShouldDrawStandingWater(map.Tiles[hollow]));

        Pour(environment, map.Tiles.Where(map.ShouldDrawStandingWater).ToArray(), 40000);
        Settle(map, environment);
        Assert.True(map.ShouldDrawStandingWater(map.Tiles[hollow]), "the full pond overflows the channel into the hollow");
        Assert.Equal((1, 1), (map.FloodsStarted, map.PondsFormed));

        float flooded = Depth(map, 12, 8);
        Settle(map, environment, 2000);
        Assert.True(Depth(map, 12, 8) < flooded, "evaporation lowers the stored water");
    }

    [Fact]
    public void TheSeaAndGroundwaterLakesStayAtTheGroundwaterLine()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (u, v) => u < 6 ? 0 : 3);
        var environment = new EnvironmentSystem(map, null);
        var sea = map.Tiles.Where(map.ShouldDrawStandingWater).ToArray();
        Assert.NotEmpty(sea);
        float before = Depth(map, 2, 8);
        Pour(environment, sea, 5000);
        Settle(map, environment);
        Assert.Equal(before, Depth(map, 2, 8));
        Assert.All(sea, t => Assert.Equal(0, environment.SurfaceDepth(t.Id)));
    }

    [Fact]
    public void TheBankZoneFadesWithDistanceAndHeightAboveTheWater()
    {
        var map = Map();
        var environment = new EnvironmentSystem(map, null);
        Pour(environment, Bottom(map, 4, 8), 600);
        Settle(map, environment);
        int water = map.Tiles.First(map.ShouldDrawStandingWater).Id;
        Assert.Equal(0, map.BankDistance(water));
        Assert.Equal(TerrainMap.NoBank, map.BankDistance(map.GetTile(15, 15).Id));
        // Walking east from the pond: farther and higher above its surface, until out of reach.
        double previousHeight = -1;
        int first = map.Tiles.Where(map.ShouldDrawStandingWater).Max(t => t.W.U) + 1;
        for (int u = first; u < first + TerrainMap.BankReach; u++)
        {
            var tile = map.GetTile(u, 8);
            Assert.InRange(map.BankDistance(tile.Id), 1, TerrainMap.BankReach);
            Assert.True(map.BankHeight(tile.Id) >= previousHeight);
            previousHeight = map.BankHeight(tile.Id);
        }
        Assert.Equal(TerrainMap.NoBank, map.BankDistance(map.GetTile(first + TerrainMap.BankReach, 8).Id));
    }

    [Fact]
    public void LargeMapsSettleLessOften()
    {
        Assert.Equal(1, new TerrainMap(TerrainSettings.Default.WithNodeSize(65, 42)).SettleEveryHours);
        Assert.Equal(16, new TerrainMap(TerrainSettings.Default.WithNodeSize(257, 42)).SettleEveryHours);
    }

    [Fact]
    public void BankSeepageIsAnEditableStarterRuleThatWetsTheRootZoneNearWater()
    {
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        var rule = Assert.Single(world.RuleProjectDocument.Rules, r => r.Id == "water.bankSeepage");
        Assert.True(rule.Enabled);
        world.QueueWeather(WeatherPreset.Sunny, 0, 60); world.ExecutePendingCommands();
        for (int i = 0; i < 300; i++) world.Update(1d / 30);
        Assert.Null(world.RuleBook.LastError);
        Assert.True(world.RuleBook.FlowTotals.GetValueOrDefault("parti szivárgás") > 0);
        Assert.InRange(Math.Abs(world.Environment.BalanceError), 0, 1e-6 * Math.Max(1, world.Environment.StoredWater));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void HourlyExchangeRunsInsideTheSlicedWorldUpdateAndKeepsTheWaterBalance()
    {
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        world.QueueWeather(WeatherPreset.Rain, 30, 60); world.ExecutePendingCommands();
        double start = world.Environment.Time;
        for (int i = 0; i < 20000 && world.Environment.Time < start + 130; i++) world.Update(1d / 30); // regression: no synchronous work inside slices
        Assert.True(world.Environment.Time >= start + 130);
        Assert.InRange(Math.Abs(world.Environment.BalanceError), 0, 1e-6);
    }
}
