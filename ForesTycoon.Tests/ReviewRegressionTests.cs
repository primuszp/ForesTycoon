namespace ForesTycoon.Tests;

public class ReviewRegressionTests
{
    [Fact]
    public void FlowPreviewMatchesCapacityLimitedExecution()
    {
        using var w = new SimulationWorld(TerrainSettings.Default.WithNodeSize(9, 42));
        double a = 10, b = 9;
        var scope = new RuleScope("probe", "Probe", "row", _ => new[] { 0 }, _ => 1, new[] { new RuleScopeField("a", "", (_, _) => a, (_, _, v) => a = v) { Min = 0, Max = 100 }, new RuleScopeField("b", "", (_, _) => b, (_, _, v) => b = v) { Min = 0, Max = 10 }, new RuleScopeField("unrelated", "", (_, _) => throw new InvalidOperationException("Unused fields must not be read.")) }, Array.Empty<RuleScopeAction>());
        var rules = new List<WorldRule> { new() { Id = "probe", Name = "Probe", Scope = "probe", Effects = { new() { Mode = "flow", Target = "a", To = "b", Formula = "5" } } } };
        var e = new RuleEngine(rules, new(), Array.Empty<string>(), _ => 0, scopes: new[] { scope });
        Assert.Equal(9, Assert.Single(e.PreviewInfluences(w, "probe", 0, 0)).After);
        e.Run(w, 0, 0); Assert.Equal(9, a); Assert.Equal(10, b);
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(999)]
    public void InvalidSavedElementIsRejected(int element)
    {
        using var w = new SimulationWorld(TerrainSettings.Default.WithNodeSize(9, 42)); double amount = 0;
        var scope = new RuleScope("probe", "Probe", "row", _ => new[] { 0, 1 }, _ => 2, new[] { new RuleScopeField("amount", "", (_, _) => amount, (_, _, v) => amount = v) }, Array.Empty<RuleScopeAction>());
        var rules = new List<WorldRule> { new() { Id = "probe", Name = "Probe", Scope = "probe", Effects = { new() { Mode = "set", Target = "amount", Formula = "17" } } } };
        var e = new RuleEngine(rules, new(), Array.Empty<string>(), _ => 0, scopes: new[] { scope });
        Assert.Throws<InvalidDataException>(() => e.RestoreStep(w, new RuleStepCheckpoint(0, 0, 0, element, new())));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ValidSavedCursorBoundariesResume(int element)
    {
        using var w = new SimulationWorld(TerrainSettings.Default.WithNodeSize(9, 42)); double amount = 0;
        var scope = new RuleScope("probe", "Probe", "row", _ => new[] { 0, 1 }, _ => 2, new[] { new RuleScopeField("amount", "", (_, _) => amount, (_, _, v) => amount = v) }, Array.Empty<RuleScopeAction>());
        var rules = new List<WorldRule> { new() { Id = "probe", Name = "Probe", Scope = "probe", Effects = { new() { Mode = "set", Target = "amount", Formula = "17" } } } };
        var e = new RuleEngine(rules, new(), Array.Empty<string>(), _ => 0, scopes: new[] { scope });
        e.RestoreStep(w, new RuleStepCheckpoint(0, 0, 0, element, new()));
        while (e.StepPending) e.Continue(w, 7);
        Assert.Equal(element == 2 ? 0 : 17, amount);
    }
    [Fact]
    public void SequentialFlowPreviewUpdatesTheReceiversDetachedStock()
    {
        using var w = new SimulationWorld(TerrainSettings.Default.WithNodeSize(9, 42)); double a = 10, b = 9;
        var scope = new RuleScope("probe", "Probe", "row", _ => new[] { 0 }, _ => 1, new[] { new RuleScopeField("a", "", (_, _) => a, (_, _, v) => a = v) { Min = 0, Max = 100 }, new RuleScopeField("b", "", (_, _) => b, (_, _, v) => b = v) { Min = 0, Max = 10 } }, Array.Empty<RuleScopeAction>());
        var rules = new List<WorldRule> { new() { Id = "probe", Name = "Probe", Scope = "probe", Effects = { new() { Mode = "flow", Target = "a", To = "b", Formula = "5" }, new() { Mode = "flow", Target = "b", To = "", Formula = "2" } } } };
        var e = new RuleEngine(rules, new(), Array.Empty<string>(), _ => 0, scopes: new[] { scope });
        var rows = e.PreviewInfluences(w, "probe", 0, 0); Assert.Equal(9, rows[0].After); Assert.Equal(8, rows[1].After);
        Assert.Equal(10, a); Assert.Equal(9, b); Assert.Empty(e.FlowTotals);
        e.Run(w, 0, 0); Assert.Equal(9, a); Assert.Equal(8, b);
    }
    [Fact]
    public void DownhillPreviewHonorsReceiverCapacityWithoutWritingToNeighbours()
    {
        using var w = new SimulationWorld(TerrainSettings.Default.WithNodeSize(9, 42)); double source = 10; var received = new double[] { 9, 0 };
        var neighbours = new RuleScope("neighbor", "Neighbor", "row", _ => new[] { 0, 1 }, _ => 2, new[] { new RuleScopeField("b", "", (_, id) => received[id], (_, id, v) => received[id] = v) { Min = 0, Max = 10 }, new RuleScopeField("level", "", (_, id) => id == 0 ? 0 : 10) }, Array.Empty<RuleScopeAction>());
        var scope = new RuleScope("probe", "Probe", "row", _ => new[] { 0 }, _ => 1, new[] { new RuleScopeField("a", "", (_, _) => source, (_, _, v) => source = v) { Min = 0, Max = 100 }, new RuleScopeField("level", "", (_, _) => 5) }, Array.Empty<RuleScopeAction>()) { Collections = new[] { new RuleScopeCollection("neighbors", "neighbor", (_, _) => new[] { 0, 1 }) } };
        var rules = new List<WorldRule> { new() { Id = "probe", Name = "Probe", Scope = "probe", Effects = { new() { Mode = "flow", Target = "a", To = "neighbors.b", Formula = "5", Spread = "downhill", Level = "level" } } } };
        var e = new RuleEngine(rules, new(), Array.Empty<string>(), _ => 0, scopes: new[] { scope, neighbours });
        Assert.Equal(9, Assert.Single(e.PreviewInfluences(w, "probe", 0, 0)).After);
        Assert.Equal(10, source); Assert.Equal(new double[] { 9, 0 }, received);
        e.Run(w, 0, 0); Assert.Equal(9, source); Assert.Equal(new double[] { 10, 0 }, received);
    }
}
