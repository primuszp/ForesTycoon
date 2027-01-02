using System.Text;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public sealed class LandTests
{
    private const int Rows = 32;
    private static int At(int u, int v) => u * Rows + v;

    /// <summary>Four by four parcels, the corner one (tiles 0–7) the player's, a road out of it along v = 4, spruce on every tile from u = 6 on.</summary>
    private static GameWorld Estate(out ForestryLogistics l)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Rows + 1, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueRoadPath(At(1, 4), At(5, 4), false);
        world.ExecutePendingCommands();
        world.StartCareer(20000);
        world.Forest.PaintInitialForest((from u in Enumerable.Range(6, 6) from v in Enumerable.Range(0, 12) select At(u, v)).ToDictionary(t => t, _ => ForestSpecies.Spruce));
        l = world.Logistics;
        l.Land = new LandRegister(Rows, Rows);
        l.Land.Owners[0] = 0;
        return world;
    }

    [Fact]
    public void LandIsBoughtBesideOnesOwnAndPaidOnce()
    {
        using var world = Estate(out var l);
        int beside = l.Land.ParcelOf(At(9, 4)), corner = l.Land.ParcelOf(At(9, 9)), empty = l.Land.ParcelOf(At(3, 20));
        Assert.Equal(500, world.LandPrice(empty));
        double wood = l.Land.Tiles(beside).Sum(t => (double)world.Forest.AvailableTimber(t)) * ForestryLogistics.TimberPrice(ForestSpecies.Spruce);
        Assert.InRange(world.LandPrice(beside), wood - 6, wood + 6);
        Assert.Contains("határos", world.LandProblem(corner));
        double before = world.Balance, price = world.LandPrice(beside);
        world.QueueBuyLand(corner); world.QueueBuyLand(beside); world.QueueBuyLand(beside);
        world.ExecutePendingCommands();
        Assert.Equal(before - price, world.Balance, 6);
        Assert.Equal((0, LandRegister.State), (l.Land.Owner(At(15, 7)), l.Land.Owner(At(9, 9))));
        Assert.Null(world.LandProblem(corner));
        world.Logistics.Income -= 100000;
        Assert.Equal(Economy.NoFunds, world.LandProblem(corner));
    }

    [Fact]
    public void WorkStopsAtTheBorder()
    {
        using var world = Estate(out var l);
        world.QueueHarvestForestArea(At(6, 2), At(9, 9));
        world.ExecutePendingCommands();
        Assert.Equal(12, Assert.Single(l.Sites).Tiles.Length);
        Assert.All(l.Sites[0].Tiles, t => Assert.True(t / Rows < 8 && t % Rows < 8));
        world.QueueHarvestForestArea(At(9, 2), At(10, 3));
        world.ExecutePendingCommands();
        Assert.Single(l.Sites);
        Assert.Equal(ForestryActionResult.NotOwnLand, world.LastForestryAction);
        Assert.Contains("állami", l.Status);
    }

    [Fact]
    public void OnlyRoadsAndLandingsLeaveTheEstate()
    {
        using var world = Estate(out var l);
        double before = world.Balance;
        // One row of the hall lies over the border.
        world.QueuePlaceDepot(At(2, 6)); world.QueuePlantForest(At(2, 9), ForestSpecies.Oak); world.QueueBulldoze(At(5, 6), At(9, 7), BulldozeFilter.Trees);
        world.QueueGameFixture(At(2, 12), GameFixture.SaltLick, 0);
        world.ExecutePendingCommands();
        Assert.Equal((before, 0), (world.Balance, l.Depots.Count));
        Assert.Empty(l.GameFixtures);
        world.QueuePlaceDepot(At(2, 5));
        world.ExecutePendingCommands();
        Assert.True(l.Depots.Count == 1, l.Status);
        world.QueueRoadPath(At(5, 4), At(5, 14), false, RoadPaving.Dirt); world.QueueStackSite(At(4, 12), false);
        world.ExecutePendingCommands();
        Assert.True(world.Map.IsRoadTile(At(5, 14)));
        Assert.NotNull(l.StackAt(At(4, 12)));
        // Another estate's land is closed for roads as well.
        l.Estates.Add(new(1, "Hegyaljai Erdészet"));
        l.Land.Owners[l.Land.ParcelOf(At(5, 20))] = 1;
        world.QueueRoadPath(At(5, 14), At(5, 20), false, RoadPaving.Dirt); world.QueueSkidTrailPath(At(5, 14), At(3, 20), false);
        world.ExecutePendingCommands();
        Assert.False(world.Map.IsRoadTile(At(5, 15)));
        Assert.False(world.Map.IsNetworkTile(At(3, 20)));
        Assert.Contains("másik erdészeté", world.TrailRefusal);
    }

    [Fact]
    public void ARivalsRoadsAndTrailsStay()
    {
        using var world = Estate(out var l);
        world.QueueRoadPath(At(5, 4), At(5, 20), false, RoadPaving.Dirt); world.QueueSkidTrailPath(At(5, 20), At(2, 20), false);
        world.ExecutePendingCommands();
        l.Estates.Add(new(1, "Hegyaljai Erdészet"));
        l.Land.Owners[l.Land.ParcelOf(At(5, 20))] = 1;
        // Begun on the state's land, the stroke ends on the rival's: none of it is taken up.
        world.QueueRoadPath(At(5, 14), At(5, 20), true); world.QueueSkidTrailPath(At(4, 20), At(2, 20), true);
        world.ExecutePendingCommands();
        Assert.Contains("másik erdészeté", l.Status);
        Assert.All([At(5, 14), At(5, 17), At(5, 20)], t => Assert.True(world.Map.IsRoadTile(t)));
        Assert.All([At(4, 20), At(2, 20)], t => Assert.True(world.Map.IsSkidTrail(t)));
        world.QueuePassingPlace(At(5, 17), At(5, 20), true);
        l.Status = ""; world.ExecutePendingCommands();
        Assert.Contains("másik erdészeté", l.Status);
        // The state's and one's own may go.
        world.QueueRoadPath(At(5, 6), At(5, 14), true);
        world.ExecutePendingCommands();
        Assert.All([At(5, 7), At(5, 13)], t => Assert.False(world.Map.IsRoadTile(t)));
        Assert.True(world.Map.IsRoadTile(At(5, 14))); // the end of the road that goes on
    }

    [Fact]
    public void TheStateKeepsTheWoodOfItsRoadsides()
    {
        using var world = Estate(out var l);
        float own = world.Forest.AvailableTimber(At(6, 4)) + world.Forest.AvailableTimber(At(7, 4));
        world.QueueRoadPath(At(5, 4), At(11, 4), false, RoadPaving.Dirt);
        world.ExecutePendingCommands();
        Assert.True(world.Map.IsRoadTile(At(11, 4)));
        // The wood of the landing itself may be added to what stood on the two own tiles.
        Assert.InRange(l.Stacks.Sum(s => s.Volume), own - .01, own * 1.6);
    }

    [Fact]
    public void TheCompetitionStartsOnAPartOfTheMap()
    {
        using var world = WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes/verseny.project.json"), enableRendering: false);
        var l = world.Logistics;
        Assert.Empty(world.SceneProblems);
        int[] Land(int estate) => [.. Enumerable.Range(0, l.Land.Owners.Length).Where(p => l.Land.Owners[p] == estate)];
        Assert.Equal([20, 28, 35, 36], Land(0));
        Assert.Equal([44, 45, 52, 60], Land(1));
        Assert.All(l.Depots, d => Assert.All(d.Footprint, t => Assert.Equal(d.Estate, l.Land.Owner(t))));
        Assert.All(l.Stacks, s => Assert.Equal(s.Estate, l.Land.Owner(s.Tile)));
        // Both begin with the same wood, machines, landing and money.
        double Wood(int estate) => Land(estate).SelectMany(l.Land.Tiles).Sum(t => (double)world.Forest.AvailableTimber(t));
        Assert.InRange(Wood(0) / Wood(1), .9, 1.1);
        string Things(int estate) => string.Join(' ', l.Machines.Where(m => m.Estate == estate).Select(m => m.Name).Concat(l.Trucks.Where(t => t.Estate == estate).Select(t => t.Name))
            .Concat(l.Stacks.Where(s => s.Estate == estate).Select(s => $"{s.Loader} {s.Volume}"))) + $" {l.Estates[estate].Career.Funds}";
        Assert.Equal(Things(0), Things(1));
        Assert.NotNull(l.Estates[1].Forester);
    }

    // Without wood nothing more is earned: then even one that is short of money buys land, on credit.
    [Theory] [InlineData(false)] [InlineData(true)]
    public void TheForesterBuysLandWhenItsOwnIsFelled(bool broke)
    {
        using var world = Estate(out var l);
        world.QueuePlaceDepot(At(2, 5)); world.QueueSkidTrailPath(At(5, 4), At(7, 4), false);
        world.ExecutePendingCommands();
        world.Forest.ClearTerrainTiles([.. l.Land.Tiles(0)]);
        if (broke) l.RunningCosts += world.Balance - 700;
        var forester = new ComputerForester(world);
        for (int i = 0; i < 30 * 900 && l.Land.Owners.Count(o => o == 0) == 1; i++) { world.Update(1d / 30); forester.Update(); }
        Assert.Equal(2, l.Land.Owners.Count(o => o == 0));
        Assert.True(l.OwnLand(At(9, 4)), l.Status);
    }

    [Theory] [InlineData(nameof(RivalLevel.Beginner), 1)] [InlineData(nameof(RivalLevel.Skilled), 2)] [InlineData(nameof(RivalLevel.Hard), 3)]
    public void HowMuchLandARichForesterBuysDependsOnItsLevel(string name, int parcels)
    {
        using var world = Estate(out var l);
        world.QueuePlaceDepot(At(2, 5)); world.QueueSkidTrailPath(At(5, 4), At(7, 4), false);
        world.ExecutePendingCommands();
        l.Income += 90000;
        var level = Enum.Parse<RivalLevel>(name);
        var forester = new ComputerForester(world) { Level = level };
        int Owned() => l.Land.Owners.Count(o => o == 0);
        double end = world.Forest.ForestYear + .5;
        while (world.Forest.ForestYear < end && Owned() < parcels + (level == RivalLevel.Hard ? 0 : 1)) { world.Update(1d / 30); forester.Update(); }
        Assert.InRange(Owned(), parcels, level == RivalLevel.Hard ? 16 : parcels);
    }

    [Fact]
    public void LandSurvivesASaveAndAnOldOneHasNone()
    {
        using var world = Estate(out var l);
        world.QueueBuyLand(1); world.ExecutePendingCommands();
        var owners = l.Land.Owners.ToArray();
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        Assert.Equal(owners, world.Logistics.Land.Owners);
        world.Logistics.Land = null;
        Assert.NotNull(world.LandProblem(0));
        using var old = new MemoryStream();
        world.Save(old);
        Assert.DoesNotContain("\"Land\"", Encoding.UTF8.GetString(old.ToArray()));
        old.Position = 0; world.Load(old);
        Assert.Null(world.Logistics.Land);
    }
}
