using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class EditorProjectLoaderTests
{
    [Fact]
    public void VersionOneEditorMigrationKeepsTheSameRuleBookAsTheGame()
    {
        var source = RuleProject.CreateDefault(); source.Version = 1; source.Rules.Clear();
        source.Behaviors.Graphs.Clear();
        source.RemovedStarters.Add("traffic.wear");
        var editor = EditorProjectLoader.Prepare(source);
        var runtime = GameWorld.NormalizeRuleProject(source);
        Assert.Equal(runtime.Rules.Select(r => r.Id), editor.Rules.Select(r => r.Id));
        Assert.Equal(runtime.Behaviors.ToJson(), editor.Behaviors.ToJson());
        Assert.Empty(source.Behaviors.Graphs);
        Assert.DoesNotContain(editor.Rules, r => r.Id == "traffic.wear");
    }
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OldWildlifeHooksOpenAsEditableEquationsWithoutChangingTheSource(int version)
    {
        var source = RuleProject.CreateDefault(); source.Version = version;
        source.Rules.RemoveAll(r => r.Schedule == "wildlife");
        foreach (string hook in RuleProjectMigrations.RetiredWildlifeQueries)
            source.Behaviors.Graphs.Add(new() { Id = "default.gameplay." + hook, Name = "Saját " + hook,
                Kind = "gameplay", Hook = hook, Output = "custom", Nodes = new() {
                    new() { Id = "custom", Name = "Saját érték", Operation = BehaviorOperation.Constant, Value = .123 } } });
        string original = source.ToJson();

        var loaded = EditorProjectLoader.Prepare(RuleProject.FromJson(original));

        Assert.Equal(RuleProject.CurrentVersion, loaded.Version);
        Assert.DoesNotContain(loaded.Behaviors.Graphs, g => RuleProjectMigrations.RetiredWildlifeQueries.Contains(g.Hook));
        var computations = loaded.Rules.SelectMany(r => r.Effects).Select(e => e.Computation).OfType<BehaviorGraph>().ToArray();
        foreach (string hook in RuleProjectMigrations.RetiredWildlifeQueries) {
            var graph = Assert.Single(computations, g => g.Id == "default.gameplay." + hook);
            Assert.Equal(.123, graph.Nodes.Single(n => n.Id == "custom").Value);
        }
        Assert.Equal(original, source.ToJson());
        Assert.Equal(loaded.ToJson(), EditorProjectLoader.Prepare(loaded).ToJson());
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
