using System.Reflection;
using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class EditorCoreArchitectureTests
{
    [Fact]
    public void EditorCoreIsASeparateAssemblyWithNoTransitiveHostGraphicsOrUiDependency()
    {
        var core = typeof(EditorDocument).Assembly;
        Assert.Equal("ForesTycoon.Editor.Core", core.GetName().Name);
        Assert.NotEqual(typeof(RuleEditorView).Assembly, core);
        var visited = new HashSet<string>();
        void Visit(Assembly assembly)
        {
            if (!visited.Add(assembly.GetName().Name!)) return;
            foreach (var reference in assembly.GetReferencedAssemblies()) {
                Assert.DoesNotContain(reference.Name, new[] { "ForesTycoon", "ForesTycoon.Desktop", "ForesTycoon.Editor", "ImGui.NET", "ForesTycoon.Rendering", "ForesTycoon.Models", "ForesTycoon.Effects", "OpenTK.Graphics", "OpenTK.Windowing.Common", "OpenTK.Windowing.Desktop", "OpenTK.Audio.OpenAL" });
                if (reference.Name!.StartsWith("ForesTycoon.")) Visit(Assembly.Load(reference));
            }
        }
        Visit(core);
    }

    [Fact]
    public void EditingPersistenceAndWorkflowServicesAreOwnedByTheCoreAssembly()
    {
        var core = typeof(EditorDocument).Assembly;
        foreach (var type in new[] { typeof(EditorBuffer<>), typeof(EditorHistoryService<>), typeof(EditorDocumentHistory),
                     typeof(BehaviorEditorState), typeof(BehaviorGraphEditor), typeof(BehaviorControllerEditor), typeof(DynamicsEditorState),
                     typeof(RuleBookEditor), typeof(RuleInfluenceEditor), typeof(EditorSceneCommands), typeof(EditorAuthoringCommands),
                     typeof(EditorTuning), typeof(PresentationSession), typeof(ProjectPersistence), typeof(ProjectWorkflow), typeof(EditorProjectLoader), typeof(SandboxSession),
                     typeof(TrialService), typeof(WorldTrialResult), typeof(RuleBookSession), typeof(SceneSession), typeof(RuleLibrarySession),
                     typeof(RuleFieldAnalysis), typeof(RuleFieldCatalog) })
            Assert.Equal(core, type.Assembly);
    }

    [Fact]
    public void PageContractsExposeCommandsAndQueriesWithoutTheCompositionHostOrDocument()
    {
        foreach (var context in new[] { typeof(EditorPageContext), typeof(RuleWorkspaceContext), typeof(VehicleGeometryContext) })
            Assert.DoesNotContain(context.GetProperties(), property => property.PropertyType == typeof(EditorDocument)
                || property.PropertyType == typeof(RuleEditorView));
        Assert.IsAssignableFrom<IReadOnlyList<WorldRule>>(new EditorDocument().RuleBook.Entries);
        Assert.True(((ICollection<WorldRule>)new EditorDocument().RuleBook.Entries).IsReadOnly);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void EditorSimulationReportsTheSameTrialFieldsAsTheGame()
    {
        var folder = Directory.CreateTempSubdirectory();
        try {
            string input = Path.Combine(folder.FullName, "scene.json"), output = Path.Combine(folder.FullName, "trace.json");
            var project = RuleProject.CreateDefault();
            project.World = SimulationWorld.DefaultScenario(42, 16);
            project.Dynamics.Stocks.Add(new() { Id = "water", Initial = 5 });
            File.WriteAllText(input, project.ToJson());
            Assert.True(RuleProjectCli.Run(new[] { "--simulate-project", input, "1", output }));
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(output));
            var trace = json.RootElement.GetProperty("trace");
            Assert.Equal(2, trace.GetArrayLength());
            Assert.Equal(5, trace[1].GetProperty("stocks").GetProperty("water").GetDouble());
            var fields = trace[1].GetProperty("fields");
            Assert.Equal(5, fields.GetProperty("stock.water").GetDouble());
            Assert.True(fields.TryGetProperty("world.time", out _));
        } finally { folder.Delete(true); }
    }

    [Fact]
    public void CliAndGuiPublishThroughTheSameCoreWorkflowAndProtectExpectedRevisions()
    {
        string root = Path.Combine(Path.GetTempPath(), "editor-core-cli-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try {
            string source = Path.Combine(root, "source.json"), destination = Path.Combine(root, "published.json");
            var project = SimulationWorld.DefaultRuleProject(); project.Algorithms = null;
            File.WriteAllText(source, project.ToJson());
            Assert.True(RuleProjectCli.Run(new[] { "--publish-project", source, destination, "--expected", "missing" }));
            Assert.Equal(SimulationWorld.NormalizeRuleProject(project).ContentRevision(), RuleProject.FromJson(File.ReadAllText(destination)).ContentRevision());
            string saved = File.ReadAllText(destination);
            Assert.Throws<IOException>(() => RuleProjectCli.Run(new[] { "--publish-project", source, destination, "--expected", "missing" }));
            Assert.Equal(saved, File.ReadAllText(destination)); Assert.False(File.Exists(destination + ".scene.json"));
        } finally { Directory.Delete(root, true); }
    }
}
