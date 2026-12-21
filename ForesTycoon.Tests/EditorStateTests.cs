using System.Text.Json;
using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class EditorStateTests
{
    [Fact]
    public void EveryBehaviorEditIncludingALayoutDragAdvancesTheVersion()
    {
        var (state, _) = Equation(); long start = state.Version;
        state.Edit("elrendezés", () => state.Draft.Graphs[0].Nodes[0].X += 5);
        long dragged = state.Version; Assert.True(dragged > start);
        state.LoadDraft(state.Capture()); Assert.True(state.Version > dragged);
    }

    [Fact]
    public void ValidationIsReusedUntilTheDraftChanges()
    {
        var (state, _) = Equation(); state.Validate(); var first = state.Compiled;
        state.Validate(); Assert.Same(first, state.Compiled);
        state.Edit("elrendezés", () => state.Draft.Graphs[0].Nodes[0].X += 5);
        state.Validate(); Assert.NotSame(first, state.Compiled);
    }

    [Fact]
    public void StockAndEquationEditsAdvanceTheDynamicsVersion()
    {
        var state = Dynamics(); long start = state.Version;
        state.EditStock(state.Stocks[0], s => s.Initial = 4); long stock = state.Version; Assert.True(stock > start);
        state.Equation.Edit("teszt", () => { state.Equation.Draft.Graphs[0].Nodes[0].Value = 3; }); Assert.True(state.Version > stock);
    }

    [Fact]
    public void RuleViewsHandOutNoDraftCopies()
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        Assert.Null(typeof(BehaviorEditorView).GetProperty("Document", all));
        Assert.Null(typeof(DynamicsEditorView).GetProperty("Document", all));
    }

    [Fact]
    public void AllPhasesShowsAMatureTree()
    {
        Assert.Equal(TreeLifePhase.Mature, TreeAppearancePresentation.Phase(0));
        Assert.Equal(TreeLifePhase.Seedling, TreeAppearancePresentation.Phase(1)); Assert.Equal(TreeLifePhase.Senescent, TreeAppearancePresentation.Phase(6));
    }

    [Fact]
    public void AuthorsReadHungarianTexts()
    {
        var english = new System.Text.RegularExpressions.Regex(@"\b(the|of|and|from|with|per|over|in|now|yes|no|by|years?|trees?|tile|road|growth|points|linear|step|curve|current|height|diameter|crown)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var shown = new List<(string Key, string? Text)>();
        foreach (var e in GameWorld.RuleObjects.Entities) {
            shown.Add((e.Id, e.Name)); shown.Add((e.Id, e.Help));
            foreach (var f in e.Fields) {
                string key = f.DeclaredBy + "." + f.Name; shown.Add((key, f.Display)); shown.Add((key, f.Help));
                foreach (var o in f.Options) shown.Add((key + "." + o.Name, o.Display));
            }
            foreach (var r in e.Relations) { shown.Add((e.Id + "." + r.Name, r.Display)); shown.Add((e.Id + "." + r.Name, r.Help)); }
            foreach (var a in e.Actions) { shown.Add((e.Id + "." + a.Name, a.Display)); shown.Add((e.Id + "." + a.Name, a.Help)); }
            foreach (var c in e.Collections) { shown.Add((e.Id + "." + c.Name, c.Display)); shown.Add((e.Id + "." + c.Name, c.Help)); }
        }
        foreach (var f in RuleCurve.Families) { shown.Add(("curve." + f.Id, f.Name)); shown.Add(("curve." + f.Id, f.Help)); }
        string left = string.Join("\n", shown.Where(s => s.Text != null && english.IsMatch(s.Text)).Select(s => s.Key + " = " + s.Text).Distinct());
        Assert.True(left.Length == 0, left);
        Assert.DoesNotContain(shown, s => s.Text?.Contains("Típusok ›") == true);
    }

    [Fact]
    public void CapturesAndLoadedModelsAreIndependentAndReadsAnnounceNoChange()
    {
        var buffer = new EditorBuffer<List<int>>(new(), value => JsonSerializer.Serialize(value), json => JsonSerializer.Deserialize<List<int>>(json)!);
        var source = new List<int> { 1 };
        buffer.Load(source); source.Add(2);
        int changes = 0; buffer.Changing += () => changes++;
        var copy = buffer.Capture(); copy.Add(99);
        Assert.Equal(new[] { 1 }, buffer.Value); Assert.Equal(0, changes);
        buffer.Touch(); Assert.Equal(1, changes);
    }

    [Fact]
    public void RepairableGraphsCanBeLoadedEditedAndUndoneWithoutCompilingThem()
    {
        var document = EquationDocument(); var state = document.Behaviors;
        var incomplete = state.Capture(); incomplete.Graphs[0].Output = "missing";
        state.LoadDraft(incomplete); document.History.Reset();
        state.Edit("teszt", () => { state.Draft.Graphs[0].Output = "rate"; });
        Assert.NotNull(document.History.Undo()); Assert.Equal("missing", state.Draft.Graphs[0].Output);
        state.Validate(); Assert.NotNull(state.Error); Assert.Null(state.Compiled);
        Assert.NotNull(document.History.Redo()); state.Validate(); Assert.Null(state.Error); Assert.NotNull(state.Compiled);
    }

    [Fact]
    public void RejectedValidatedLoadPreservesTheWorkingGraphAndItsHistory()
    {
        var document = EquationDocument(); var state = document.Behaviors;
        state.Edit("teszt", () => { state.Draft.Graphs[0].Nodes[0].Value = 3; });
        var invalid = state.Capture(); invalid.Graphs[0].Output = "missing";
        Assert.Throws<InvalidDataException>(() => state.Load(invalid));
        Assert.Equal(3, state.Draft.Graphs[0].Nodes[0].Value);
        Assert.NotNull(document.History.Undo()); Assert.Equal(1, state.Draft.Graphs[0].Nodes[0].Value);
    }

    [Fact]
    public void BehaviorHistoryRestoresControllerTransitionsAndObjectSpecificBindings()
    {
        var document = EquationDocument(); var state = document.Behaviors;
        var source = state.Capture();
        var controller = BehaviorController.TimedPause("truck"); controller.ObjectId = 7;
        source.Controllers.Add(controller); state.LoadDraft(source); document.History.Reset();
        string original = state.Capture().ToJson();
        state.Edit("teszt", () => { state.Draft.Controllers.Clear(); state.Draft.Graphs[0].ObjectId = 42; });
        Assert.NotNull(document.History.Undo()); Assert.Equal(original, state.Capture().ToJson());
        Assert.NotNull(document.History.Redo()); Assert.Empty(state.Draft.Controllers); Assert.Equal(42UL, state.Draft.Graphs[0].ObjectId);
    }

    [Fact]
    public void ValidationReusesCompilationButSwitchingTheValueSourceUsesTheNewReader()
    {
        var (state, hook) = Equation();
        var graph = state.Draft.Graphs[0];
        graph.Nodes[0].Operation = BehaviorOperation.NamedValue; graph.Nodes[0].Key = "stock.test";
        var keys = new HashSet<string> { "stock.test" };
        var hooks = new[] { hook };
        state.Configure(hooks, keys, _ => 4); state.Validate();
        var compiled = Assert.IsType<CompiledBehaviorModel>(state.Compiled);
        Assert.Equal(4, Evaluate(compiled, hook));
        state.Configure(new[] { hook }, new() { "stock.test" }, _ => 8); state.Validate();
        Assert.Same(compiled, state.Compiled); Assert.Equal(8, Evaluate(compiled, hook));
        keys.Clear(); hooks[0] = hook with { Id = "changed" };
        Assert.Contains("stock.test", state.NamedKeys); Assert.Equal(hook.Id, state.Hooks[0].Id);
        state.Configure(new[] { hook }, new(), _ => 8); state.Validate();
        Assert.NotNull(state.Error); Assert.Null(state.Compiled);
    }

    [Fact]
    public void GraphDragsAndEditsBetweenCheckpointsStillInvalidateValidation()
    {
        var (state, _) = Equation(); state.Validate();
        var compiled = state.Compiled;
        // Every editor command announces itself with the change.
        state.Edit("teszt", () => { state.Draft.Graphs[0].Output = "missing"; });
        state.Validate(); Assert.NotNull(state.Error); Assert.Null(state.Compiled);
        state.Edit("teszt", () => { state.Draft.Graphs[0].Output = "rate"; });
        state.Validate(); Assert.Null(state.Error); Assert.NotSame(compiled, state.Compiled);
    }

    [Fact]
    public void FlowEquationEditsImmediatelyBelongToTheDocumentAndCaptureIsPure()
    {
        var document = FlowDocument(); var state = document.Dynamics;
        state.Equation.Edit("teszt", () => { state.Equation.Draft.Graphs[0].Nodes[0].Value = 3; });
        Assert.Same(state.Draft.Flows[0].Rate, state.Equation.Draft.Graphs[0]);
        int changes = 0; state.Changing += () => changes++;
        for (int i = 0; i < 5; i++) Assert.Equal(3, state.Capture().Flows[0].Rate.Nodes[0].Value);
        Assert.Equal(0, changes);
        Assert.NotNull(document.History.Undo()); Assert.Equal(1, state.Draft.Flows[0].Rate.Nodes[0].Value);
        Assert.NotNull(document.History.Redo()); Assert.Equal(3, state.Draft.Flows[0].Rate.Nodes[0].Value);
        Assert.Same(state.Draft.Flows[0].Rate, state.Equation.Draft.Graphs[0]);
    }

    [Fact]
    public void SwitchingFlowsKeepsTheirEditsSeparateAndDeletingTheBoundFlowCanBeUndone()
    {
        var document = FlowDocument(); var state = document.Dynamics;
        string first = state.BoundFlow!;
        state.Equation.Edit("teszt", () => { state.Equation.Draft.Graphs[0].Nodes[0].Value = 3; });
        string second = state.CreateFlow(state.Draft.Stocks[0].Id);
        Assert.Equal(1, state.Equation.Draft.Graphs[0].Nodes[0].Value);
        state.BindFlow(first); Assert.Equal(3, state.Equation.Draft.Graphs[0].Nodes[0].Value);
        state.DeleteFlow(first); Assert.Null(state.BoundFlow); Assert.Empty(state.Equation.Draft.Graphs);
        Assert.NotNull(document.History.Undo()); Assert.Contains(state.Draft.Flows, f => f.Id == first);
        state.BindFlow(first); Assert.Equal(3, state.Equation.Draft.Graphs[0].Nodes[0].Value);
        state.BindFlow(second); Assert.Equal(1, state.Equation.Draft.Graphs[0].Nodes[0].Value);
    }

    [Fact]
    public void ReloadingTheSameFlowIdCannotOverwriteTheNewDocumentWithAnOldEquation()
    {
        var state = Dynamics();
        state.Equation.Edit("teszt", () => { state.Equation.Draft.Graphs[0].Nodes[0].Value = 3; });
        var replacement = state.Capture(); replacement.Flows[0].Rate.Nodes[0].Value = 9;
        state.Load(replacement);
        Assert.Equal(9, state.Equation.Draft.Graphs[0].Nodes[0].Value);
        Assert.Equal(9, state.Capture().Flows[0].Rate.Nodes[0].Value);
    }

    [Fact]
    public void BehaviorAndAuthoringUndoAutomaticallyInvalidateTheDocumentRevision()
    {
        var document = EquationDocument();
        string Revision() => document.Revision();
        string original = Revision();
        document.Behaviors.Edit("teszt", () => { document.Behaviors.Draft.Graphs[0].Nodes[0].Value = 3; });
        Assert.NotEqual(original, Revision());
        Assert.NotNull(document.History.Undo()); Assert.Equal(original, Revision());
        document.EditAuthoring(a => a.Entries["test"] = new() { Notes = "changed" });
        Assert.NotEqual(original, Revision());
        Assert.NotNull(document.History.Undo()); Assert.Equal(original, Revision());
        Assert.NotNull(document.History.Redo()); Assert.NotEqual(original, Revision());
    }

    [Fact]
    public void DynamicsEquationEditsInvalidateTheDocumentWithoutReadingTheView()
    {
        var document = FlowDocument();
        string Revision() => document.Revision();
        string original = Revision();
        document.Dynamics.Equation.Edit("teszt", () => { document.Dynamics.Equation.Draft.Graphs[0].Nodes[0].Value = 3; });
        Assert.NotEqual(original, Revision());
        Assert.NotNull(document.History.Undo()); Assert.Equal(original, Revision());
    }

    [Fact]
    public void LoadingAProjectResetsTheHistoryAndCapturesTheOwnedModels()
    {
        var document = FlowDocument();
        document.EditAuthoring(a => a.Entries["test"] = new());
        document.Dynamics.Equation.Edit("teszt", () => { document.Dynamics.Equation.Draft.Graphs[0].Nodes[0].Value = 3; });
        var replacement = document.Capture(); document.Load(replacement);
        Assert.Null(document.History.Undo());
        replacement.Dynamics.Flows[0].Rate.Nodes[0].Value = 99;
        Assert.Equal(3, document.Capture().Dynamics.Flows[0].Rate.Nodes[0].Value);
    }

    [Fact]
    public void ViewsEditTheDocumentOwnedModelsAndTheirReadsDoNotChangeTheDocument()
    {
        var document = FlowDocument();
        var view = new DynamicsEditorView(document.Dynamics);
        view.EquationEditor.SelectGraph(document.Dynamics.Equation.Draft.Graphs[0].Id);
        view.EquationEditor.AddOutputMultiplier();
        Assert.Equal(3, document.Dynamics.Draft.Flows[0].Rate.Nodes.Count);
        long version = document.Version;
        Assert.Equal(3, view.Flows[0].Rate.Nodes.Count); Assert.Equal(version, document.Version);
        Assert.NotNull(document.History.Undo()); Assert.Single(document.Dynamics.Draft.Flows[0].Rate.Nodes);
    }

    [Fact]
    public void PausedSandboxStillProcessesCommandsWithoutAdvancingSimulationTime()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var sandbox = new SandboxSession(); ulong tick = world.SimulationTick;
        world.QueueWeather(WeatherPreset.Rain, 5, 20);
        for (int i = 0; i < 1000 && world.CommandPending; i++) sandbox.Advance(world, 0);
        Assert.False(world.CommandPending); Assert.Equal(tick, world.SimulationTick); Assert.True(sandbox.IsPaused);
    }

    [Fact]
    public void SandboxCanStepWhilePausedAndItsPauseStateIsIndependentOfOtherSessions()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var sandbox = new SandboxSession(); sandbox.Advance(world, 0);
        ulong tick = world.SimulationTick;
        sandbox.RequestTime(1d / 30);
        for (int i = 0; i < 2000 && world.SimulationTick == tick; i++) sandbox.Advance(world, 0);
        Assert.Equal(tick + 1, world.SimulationTick); Assert.True(sandbox.IsPaused);
        var other = new SandboxSession(); other.TogglePause();
        Assert.False(other.IsPaused); Assert.True(sandbox.IsPaused);
    }

    private static EditorDocument FlowDocument()
    {
        var document = new EditorDocument(); document.Dynamics.Load(Dynamics().Capture()); document.History.Reset(); return document;
    }
    private static EditorDocument EquationDocument()
    {
        var (equation, hook) = Equation(); var document = new EditorDocument();
        document.Behaviors.Configure(new[] { hook }, equation.NamedKeys, _ => 0);
        document.Behaviors.LoadDraft(equation.Capture()); document.History.Reset(); return document;
    }
    private static DynamicsEditorState Dynamics()
    {
        var state = new DynamicsEditorState();
        string stock = state.CreateStock(); state.CreateFlow(stock);
        state.Load(state.Capture()); return state;
    }
    private static (BehaviorEditorState State, BehaviorHook Hook) Equation()
    {
        var dynamics = Dynamics();
        return (dynamics.Equation, DynamicsRuntime.FlowHook(dynamics.Draft.Flows[0]));
    }
    private static double Evaluate(CompiledBehaviorModel compiled, BehaviorHook hook)
        => compiled.Evaluate(hook.Id, hook.Kind, 1, new(0, 0, 0, 0, 0));
}
