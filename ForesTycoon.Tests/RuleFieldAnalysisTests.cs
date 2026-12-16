using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class RuleFieldAnalysisTests
{
    [Fact]
    public void FieldAnalysisIncludesFlowDestinationsAndConditionsWithoutCountingOneRuleTwice()
    {
        var rule = new WorldRule { Scope = "tile", ConditionGraph = new() {
            Nodes = new() { new() { Operation = BehaviorOperation.Input, Key = "moisture" } } },
            Effects = new() {
                new() { Mode = "flow", To = "surfaceWater", Influence = new() },
                new() { Mode = "add", Target = "surfaceWater", Formula = "surfaceWater # moisture" }
            } };
        var uses = RuleEditorView.FieldUses(new[] { rule });
        Assert.Single(uses.Single(u => u.Key == "tile.moisture").Readers);
        var water = uses.Single(u => u.Key == "tile.surfaceWater");
        Assert.Equal(2, water.Writers.Count);
        Assert.False(water.Shared);
        Assert.Single(water.Readers);
    }

    [Fact]
    public void FieldAnalysisResultsAreFrozenAndRefreshAfterAnEdit()
    {
        var (document, session, rule) = Open(); session.Edit(rule, value => value.Enabled = true); var first = session.FieldUses();
        Assert.Same(first, session.FieldUses());
        var target = first.Single(use => use.Key == "road.condition"); Assert.Single(target.Writers);
        Assert.Throws<NotSupportedException>(() => ((ICollection<RuleFieldWrite>)target.Writers).Clear());
        session.Edit(rule, value => value.Enabled = false); var changed = session.FieldUses(); Assert.NotSame(first, changed);
        Assert.True(target.Writers[0].Enabled); Assert.False(changed.Single(use => use.Key == "road.condition").Writers[0].Enabled);
    }

    private static (EditorDocument Document, RuleBookSession Session, WorldRule Rule) Open()
    {
        var document = new EditorDocument(); var session = new RuleBookSession(document);
        var rule = session.CreateForTarget("road", "condition", "add", "Road"); return (document, session, rule);
    }
}
