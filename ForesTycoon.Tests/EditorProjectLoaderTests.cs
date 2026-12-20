using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class EditorProjectLoaderTests
{
    [Fact]
    public void AnOldBindingToObjectZeroReopensUnchanged()
    {
        var source = RuleProject.CreateDefault(); source.Behaviors.Controllers.Add(BehaviorController.TimedPause("truck"));
        source.Behaviors.Controllers[0].ObjectId = 0;
        Assert.Equal(0UL, Assert.Single(EditorProjectLoader.Prepare(source).Behaviors.Controllers).ObjectId);
    }

    [Fact]
    public void ModernDraftKeepsDeletedRulesAndIncompleteExpressions()
    {
        var source = RuleProject.CreateDefault();
        source.Rules.Clear(); source.Behaviors.Graphs.Clear();
        source.Behaviors.Graphs.Add(new() { Id = "unfinished", Name = "Félkész", Kind = "gameplay", Hook = "wildlife.walkable",
            Output = "missing", Nodes = new() { new() { Id = "sum", Name = "Összeg", Operation = BehaviorOperation.Add, A = "missing" } } });
        string original = source.ToJson();
        Assert.Equal(original, EditorProjectLoader.Prepare(source).ToJson());
    }

    [Fact]
    public void SceneDefaultsAreRestoredOnTheCopyWithoutRejectingUnfinishedSoilEdits()
    {
        var source = new RuleProject { World = SimulationWorld.DefaultScenario(42, 16) };
        source.World.Species = null!;
        source.World.SoilTypes[0].Saturation = 0;
        var draft = EditorProjectLoader.Prepare(source);
        Assert.Null(source.World.Species);
        Assert.Empty(draft.World.Species);
        Assert.Equal(0, draft.World.SoilTypes[0].Saturation);
        Assert.Throws<InvalidDataException>(() => SimulationWorld.ValidateRuleProject(draft));
    }

    [Fact]
    public void InvalidNestedDraftObjectsAreRejectedBeforeOpening()
    {
        var source = new RuleProject();
        var controller = BehaviorController.TimedPause("truck");
        source.Behaviors.Controllers.Add(controller);
        controller.States[0].Transitions[0].Conditions.Add(null!);
        Assert.Throws<InvalidDataException>(() => EditorProjectLoader.Prepare(source));
        source.Behaviors.Controllers.Clear();
        source.Rules.Add(new() { Effects = new() { null! } });
        Assert.Throws<InvalidDataException>(() => EditorProjectLoader.Prepare(source));
    }

    [Fact]
    public void UnknownHooksStillReportTheOffendingGraph()
    {
        var source = RuleProject.CreateDefault();
        source.Behaviors.Graphs.Add(new() { Id = "unknown", Name = "Ismeretlen", Kind = "gameplay", Hook = "unknown.hook" });
        var error = Assert.Throws<InvalidDataException>(() => EditorProjectLoader.Prepare(source));
        Assert.Contains("unknown.hook", error.Message);
        Assert.Contains("[unknown]", error.Message);
    }
}
