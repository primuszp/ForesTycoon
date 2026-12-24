using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class FullRuleEditorTests
{
    [Fact]
    public void TemplatesReplaceOnlyTheChosenBindingAndNeverShareActiveMutableNodes()
    {
        var model = new BehaviorModel { Graphs = new() {
            new() { Id = "type", Hook = "machine.pace", Kind = "logisticsForwarder", Output = "value", Nodes = new() { new() { Id = "value", Name = "Tempó", Operation = BehaviorOperation.Constant, Value = 2 } } }, new() { Id = "local", Hook = "machine.pace", Kind = "logisticsForwarder", Output = "value", Nodes = new() { new() { Id = "value", Name = "Tempó", Operation = BehaviorOperation.Constant, Value = 2 } }, ObjectId = 42 } } };
        var template = AuthoringOperations.Template(model.Graphs[0]); template.Graph!.Nodes[0].Name = "Copied";
        Assert.NotEqual("Copied", model.Graphs[0].Nodes[0].Name);
        AuthoringOperations.InstallInstance(model, AuthoringOperations.PrepareInstance(template, 42));
        Assert.Equal(2, model.Graphs.Count); Assert.Contains(model.Graphs, g => g.Id == "type");
        var instance = model.Graphs.Single(g => g.ObjectId == 42); Assert.NotEqual(template.Graph.Id, instance.Id);
        instance.Nodes[0].Name = "User edited"; Assert.Equal("Copied", template.Graph.Nodes[0].Name);
        Assert.Equal(2, new CompiledBehaviorModel(model, WorldBehaviorPolicy.Hooks).Evaluate("machine.pace", "logisticsForwarder", 42, new(2, 0, 0, 0, 0)));
    }
    [Fact]
    public void ExternalAgentEditsAreDetectedAndArchivedVersionsRemainImmutable()
    {
        string folder = Path.Combine(Path.GetTempPath(), "full-editor-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        try {
            string file = Path.Combine(folder, "project.json");
            var persistence = new ProjectPersistence();
            persistence.Observe(file);
            File.WriteAllText(file, "initial");
            Assert.Throws<IOException>(() => persistence.Save(file, new RuleProject()));
            Assert.Equal("initial", persistence.Read(file, text => text));
            persistence.Save(file, new RuleProject());
            File.WriteAllText(file, "agent edit");
            Assert.Throws<IOException>(() => persistence.Save(file, new RuleProject()));
            Assert.Equal("initial", File.ReadAllText(Directory.GetFiles(file + ".history").Single()));
            Assert.Equal("agent edit", persistence.Read(file, text => text));
        } finally { Directory.Delete(folder, true); }
    }
    [Fact]
    public void SharedAuthoringMetadataRoundTripsWithoutChangingRuntimeIdentity()
    {
        var project = GameWorld.DefaultRuleProject(); string runtime = project.ContentRevision();
        project.Authoring.Entries["forest.growth"] = new() { Topic = 1, Notes = "AI és felhasználó közös jegyzete" };
        project.Authoring.Templates.Add(AuthoringOperations.Template(project.Behaviors.Graphs[0]));
        var copy = RuleProject.FromJson(project.ToJson()); Assert.Equal(1, copy.Authoring.Entries["forest.growth"].Topic);
        Assert.Equal(runtime, copy.ContentRevision());
        copy.Rules.Add(TrafficWearRule.Default()); Assert.NotEqual(runtime, copy.ContentRevision());
    }
    [Fact]
    public void StockDependencyListingFindsFlowsAndActualRuleConsumers()
    {
        var project = GameWorld.DefaultRuleProject(); project.Dynamics.Stocks.Add(new() { Id = "water" });
        project.Dynamics.Flows.Add(new() { Id = "rain", Name = "Rain", To = "water" });
        var graph = project.Behaviors.Graphs.First(); graph.Nodes.Add(new() { Id = "feedback", Name = "Feedback", Operation = BehaviorOperation.NamedValue, Key = "stock.water" });
        var uses = AuthoringOperations.StockConsumers(project, "water"); Assert.Contains("Rain", uses); Assert.Contains(graph.Name, uses);
    }
    [Fact]
    public void RemovingAnOverrideStillPublishesTheExactRuntimeIdentity()
    {
        var project = GameWorld.DefaultRuleProject(); project.Behaviors.Graphs.RemoveAt(0);
        project.Tuning[GameTuning.Specs[0].Id] = GameTuning.Specs[0].Default;
        var normalized = GameWorld.NormalizeRuleProject(project);
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 42), enableRendering: false);
        world.QueueRuleProject(normalized); world.ExecutePendingCommands();
        Assert.Equal(normalized.ContentRevision(), world.ExportRuleWorld("test").ProjectRevision);
        Assert.Equal(WorldBehaviorPolicy.Hooks.Length, normalized.Behaviors.Graphs.Count);
        Assert.Equal(WorldBehaviorPolicy.Hooks.Length - 1, project.Behaviors.Graphs.Count);
    }
}
