namespace ForesTycoon.Tests;

public class FireRuleGraphTests
{
    private const int FireTile = 165;

    private static GameWorld Burnt(Action<ForesTycoon.Rules.RuleProject>? edit = null)
    {
        var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Pine);
        if (edit != null) { var p = world.RuleProjectDocument; edit(p); world.QueueRuleProject(p); }
        world.QueueWeather(WeatherPreset.Sunny, 0, 600); world.ExecutePendingCommands();
        Assert.True(world.Disasters.Ignite(FireTile, 1));
        NaturalDisasterTests.Run(world, 60);
        return world;
    }

    private static ForestDeadTree[] Dead(GameWorld world) => world.Forest.IndividualTrees.PatchTiles
        .SelectMany(t => world.Forest.IndividualTrees.TryGet(t, out var p) && p.DeadTrees != null ? p.DeadTrees : new()).ToArray();

    [Trait("Category", "Slow")]
    [Fact]
    public void BurnedForestLeavesCharredStandingSnagsThatSurviveSaveAndLoad()
    {
        using var world = Burnt();
        Assert.True(world.Disasters.BurnedTiles > 0);
        var dead = Dead(world);
        Assert.Contains(dead, d => d.Burned && !d.Windthrown);

        using var stream = new MemoryStream(); world.Save(stream); stream.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(stream);
        Assert.Equal(dead.Count(d => d.Burned), Dead(restored).Count(d => d.Burned));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void EditingTheMortalityGraphSparesTheTrees()
    {
        using var world = Burnt(p => {
            var g = p.Behaviors.Graphs.Single(g => g.Hook == "fire.mortality");
            var result = g.Nodes.Single(n => n.Id == "result");
            result.Operation = BehaviorOperation.Constant; result.Value = 0; result.Key = "";
        });
        Assert.True(world.Disasters.BurnedTiles > 0);
        Assert.DoesNotContain(Dead(world), d => d.Burned);
    }

    [Fact]
    public void FireGraphsMatchTheFormulasTheyReplaced()
    {
        var rules = ForesTycoon.Rules.GameplayProgram.Default;
        Assert.Equal(.03 + .25 * .5 + .08 * .4 + .5, rules.Evaluate("fire.fuelMoisture", .5, .4, 9), 12);
        Assert.Equal(1 - .1 / .35, rules.Evaluate("fire.dryness", .1, .35), 12);
        Assert.Equal(.6 * .8 * (1 - .3) - .12 * 2 - .1, rules.Evaluate("fire.intensityChange", .3, .8, 2, .1, .6, .12), 12);
        Assert.Equal(new[] { 0d, 1, 2, 2 }, new[] { (.5, .2), (-.1, .2), (-.1, .6), (.5, 1) }.Select(c => rules.Evaluate("fire.extinguish", c.Item1, c.Item2)));
        Assert.Equal(1.5 * 60 / 10 * .7 * .5 * Math.Exp(.12 * 4 * .5) * (1 + 5.3 * .04), rules.Evaluate("fire.spreadRate", .7, .5, 4, .5, .2, 10, 1.5, .12, 5.3), 9);
    }

    [Fact]
    public void OlderProjectsGainTheFireGraphs()
    {
        var p = GameWorld.DefaultRuleProject();
        p.Behaviors.Graphs.RemoveAll(g => g.Hook.StartsWith("fire.", StringComparison.Ordinal)); p.Version = 21;
        p = GameWorld.NormalizeRuleProject(p);
        Assert.Equal(8, p.Behaviors.Graphs.Count(g => g.Hook.StartsWith("fire.", StringComparison.Ordinal)));
    }

    [Fact]
    public void CharringDarkensWoodAndKeepsAlpha()
    {
        uint bark = 0xFF305070u, charred = Terrain.Charred(bark);
        Assert.Equal(0xFF000000u, charred & 0xFF000000u);
        Assert.True((charred & 255) < (bark & 255) && ((charred >> 16) & 255) < ((bark >> 16) & 255));
    }
}
