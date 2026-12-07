using OpenTK.Mathematics;
namespace ForesTycoon.Tests;

public class ParticleSourceCollectorTests
{
    private static readonly (int, float)[] NoFalls = [];
    private static (Vector3, float)? Tile(int id) => (new Vector3(id, 0, 0), 1);

    [Fact]
    public void CollectsFlameSmokeEmberPerBurningTile()
    {
        var list = new List<ParticleSource>();
        ParticleSourceCollector.Collect(new Dictionary<int, FireCell> { [3] = new(.5f, 0) }, NoFalls, Tile, Vector3.Zero, list);
        Assert.Equal(3, list.Count);
        Assert.Contains(list, s => s.Kind == (float)ParticleKind.Smoke);
    }

    [Fact]
    public void CapsAtMaxSourcesKeepingNearest()
    {
        var fires = Enumerable.Range(0, 3000).ToDictionary(i => i, _ => new FireCell(1, 0));
        var list = new List<ParticleSource>();
        ParticleSourceCollector.Collect(fires, NoFalls, Tile, Vector3.Zero, list);
        Assert.Equal(ParticleSourceCollector.MaxSources, list.Count);
        Assert.Contains(list, s => s.Position.X == 0);
        Assert.DoesNotContain(list, s => s.Position.X == 2999);
    }

    [Fact]
    public void NoDisturbancesNoSources()
    {
        var list = new List<ParticleSource> { default };
        ParticleSourceCollector.Collect(new Dictionary<int, FireCell>(), NoFalls, Tile, Vector3.Zero, list);
        Assert.Empty(list);
    }

    [Fact]
    public void OldFallsLeaveNoDust()
    {
        var list = new List<ParticleSource>();
        ParticleSourceCollector.Collect(new Dictionary<int, FireCell>(), [(1, 0.5f), (2, 9f)], Tile, Vector3.Zero, list);
        Assert.Single(list);
    }
}
