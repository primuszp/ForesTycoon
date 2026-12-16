using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class NativeProcessHookTests
{

    [Fact]
    public void DefaultGraphsDoNotOverrideAndNewHooksExist()
    {
        var model = new CompiledBehaviorModel(WorldBehaviorPolicy.DefaultDocument(), WorldBehaviorPolicy.Hooks);
        foreach (var hook in WorldBehaviorPolicy.Hooks) Assert.Equal(EcologyResponseProgram.IsPureKind(hook.Kind), model.Overrides(hook.Id, hook.Kind));
        Assert.DoesNotContain(WorldBehaviorPolicy.Hooks, h => h.Id == "road.weather");
    }

}

public sealed class LayeredModelTests
{
    [Fact]
    public void EveryPerTileQuantityHasALayerAndSoilAndGroundwaterReachTheTracks()
    {
        var model = new SystemModelAnalysis(CurrentGameRules.Build());
        Assert.Equal(new[] { "atmosphere", "vegetation", "surface", "terrain", "soil", "groundwater", "management" }, model.Vocabulary.Layers.Select(l => l.Id));
        Assert.All(model.Variables.Where(v => SystemVocabulary.Endogenous(v.Kind)), v => Assert.NotEqual("", v.Layer));
        // Soil bearing and root-zone water decide how passable an unpaved track is, and that slows the vehicles.
        var rule = model.Process("trail.trafficability")!;
        Assert.Contains("soil.bearing", rule.Reads); Assert.Contains("water.root", rule.Reads);
        Assert.Contains("trail.trafficability", model.Process("vehicle.resistance")!.Reads);
        var cross = model.CrossLayerRules().ToArray();
        Assert.Contains(cross, c => c.From == "soil" && c.To == "surface" && c.Processes.Any(p => p.Id == "trail.trafficability"));
        Assert.Contains(cross, c => c.From == "soil" && c.To == "vegetation");
        Assert.Contains(cross, c => c.From == "groundwater" && c.To == "vegetation");
    }

    [Fact]
    public void AddedInfluenceCompilesAndScalesTheResultByTheQuantity()
    {
        var document = WorldBehaviorPolicy.DefaultDocument();
        AuthoringOperations.AddInfluence(document.Graphs.Single(g => g.Hook == "mill.process"), "world.rain", "Csapadék", 1, 0.5);
        var compiled = new CompiledBehaviorModel(document, WorldBehaviorPolicy.Hooks, new HashSet<string>(GameWorld.RuleWorldFields), _ => 3);
        // rain 3, reference 1: factor 1 + 0.5 × 2 = 2.
        Assert.Equal(1.0, compiled.Evaluate("mill.process", "logisticsMill", 7, new BehaviorInputs(), LogisticsRules.Hooks.Single(h => h.Id == "mill.process").Inputs.Select(k => k == "step.seconds" ? 2d : 10d).ToArray()), 9);
        Assert.True(compiled.Overrides("mill.process", "logisticsMill"));
    }
}
