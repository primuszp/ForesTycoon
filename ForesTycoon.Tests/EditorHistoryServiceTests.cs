using System.Reflection;
using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class EditorHistoryServiceTests
{
    [Fact]
    public void LookChangesAreNoticedWithoutRequiringARebuild()
    {
        var changes = new Action<WorldScenario>[] {
            w => w.GroundMaterials[0].Color = "#123456", w => w.ProfileScale = 9, w => w.Springs[3] = 50,
            w => w.Missions.Add(new() { Id = "m" }), w => w.ElevationZones[0].Color = "#123456",
            w => w.Biomes[0].DryGround = w.GroundMaterials[^1].Id + "x", w => w.SoilTypes[0].Horizons.Add(new() { Name = "A", Depth = 1 }) };
        foreach (var change in changes) {
            var document = new EditorDocument { World = SimulationWorld.DefaultScenario(42, 16) };
            string map = document.PreviewMapKey(), look = document.PreviewLookKey();
            document.History.Reset(); document.History.Edit("külső", () => change(document.World!));
            Assert.Equal(map, document.PreviewMapKey()); Assert.NotEqual(look, document.PreviewLookKey());
        }
    }

    [Fact]
    public void AnUnnamedGestureIsNamedAfterItsFirstCommandOrItsContent()
    {
        var document = Document(); document.History.BeginEdit("");
        document.History.Execute("első", () => document.World!.SoilPaint[1] = "soil");
        document.History.Execute("második", () => document.World!.SoilPaint[2] = "soil");
        document.History.CommitEdit(); Assert.Equal("első", document.History.UndoSummary);
        using (var edit = document.History.BeginEdit("")) { edit.Apply(() => document.World!.SoilPaint[3] = "soil"); edit.Commit(); }
        Assert.Equal("talajfestés", document.History.UndoSummary);
    }

    [Fact]
    public void OnlyTheDocumentKeepsAHistory()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var owners = typeof(EditorDocument).Assembly.GetTypes().Concat(typeof(RuleEditorView).Assembly.GetTypes())
            .Where(type => type.GetFields(all).Any(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(EditorHistoryService<>)))
            .Where(type => !type.IsNested).Select(type => type.Name);
        Assert.Equal(new[] { nameof(EditorDocumentHistory) }, owners);
    }

    [Fact]
    public void ANodeDragIsOneDocumentStep()
    {
        var document = Document(); var graph = document.Behaviors.Draft.Graphs[0]; float start = graph.Nodes[0].X;
        document.History.BeginEdit("");   // the mouse gesture of the page
        for (int i = 1; i <= 30; i++) document.Behaviors.Graphs.EditNode(graph, graph.Nodes[0], n => n.X++);
        document.History.CommitEdit(); Assert.Equal(2, document.History.Count);
        Assert.NotNull(document.History.Undo()); Assert.Equal(start, document.Behaviors.Draft.Graphs[0].Nodes[0].X);
        Assert.NotNull(document.History.Redo()); Assert.Equal(start + 30, document.Behaviors.Draft.Graphs[0].Nodes[0].X);
    }

    [Fact]
    public void AFailedFlowEditLeavesTheModelUntouched()
    {
        var document = Document(); document.Dynamics.CreateStock(); document.Dynamics.CreateFlow(null); document.History.Checkpoint();
        string before = document.Capture().ToJson(); int steps = document.History.Count;
        Assert.Throws<InvalidOperationException>(() => document.Dynamics.EditFlow(document.Dynamics.Flows[0], flow => { flow.Name = "half"; throw new InvalidOperationException(); }));
        Assert.Equal(before, document.Capture().ToJson()); Assert.Equal(steps, document.History.Count); Assert.False(document.History.IsEditing);
    }

    [Fact]
    public void AFailureInsideAGestureRollsTheWholeGestureBack()
    {
        var document = Document(); document.Dynamics.CreateStock(); document.Dynamics.CreateFlow(null);
        string before = document.Capture().ToJson(); int steps = document.History.Count;
        document.History.BeginEdit(""); document.Dynamics.EditStock(document.Dynamics.Stocks[0], stock => stock.Name = "first");
        Assert.Throws<InvalidOperationException>(() => document.Dynamics.EditFlow(document.Dynamics.Flows[0], flow => { flow.Name = "half"; throw new InvalidOperationException(); }));
        Assert.Equal(before, document.Capture().ToJson()); Assert.Equal(steps, document.History.Count); Assert.False(document.History.IsEditing);
    }

    [Fact]
    public void UndoingAnEquationEditKeepsTheBoundGraph()
    {
        var document = Document(); var dynamics = document.Dynamics; dynamics.CreateStock(); dynamics.CreateFlow(null);
        string flow = dynamics.CreateFlow(null); document.History.Checkpoint();
        var graph = dynamics.Equation.Draft.Graphs[0]; dynamics.Equation.Graphs.EditNode(graph, graph.Nodes[0], n => n.Value = 3);
        Assert.NotNull(document.History.Undo()); Assert.Equal(flow, dynamics.BoundFlow);
        Assert.Equal(1, dynamics.Draft.Flows[1].Rate.Nodes[0].Value); Assert.Same(dynamics.Draft.Flows[1].Rate, dynamics.Equation.Draft.Graphs[0]);
        Assert.NotNull(document.History.Redo());
        Assert.Equal(3, dynamics.Draft.Flows[1].Rate.Nodes[0].Value); Assert.Same(dynamics.Draft.Flows[1].Rate, dynamics.Equation.Draft.Graphs[0]);
    }

    [Fact]
    public void ManyUpdatesFormOneStepAndUndoClosesAnUnfinishedGesture()
    {
        int value = 0;
        var history = new EditorHistoryService<int>(() => value, v => value = v); history.Reset();
        using var edit = history.BeginEdit("drag");
        for (int i = 1; i <= 50; i++) { int next = i; edit.Apply(() => value = next); Assert.False(history.Checkpoint()); }
        Assert.Equal(1, history.Count); Assert.True(history.Undo()); Assert.Equal(0, value);
        Assert.False(edit.IsActive); Assert.False(edit.Commit()); Assert.Equal(2, history.Count);
        Assert.True(history.Redo()); Assert.Equal(50, value); Assert.Equal("drag", history.UndoSummary);
    }

    [Fact]
    public void CancellationAndNoOpGesturesKeepTheRedoBranch()
    {
        int value = 0;
        var history = new EditorHistoryService<int>(() => value, v => value = v); history.Reset();
        history.Edit("first", () => value = 1); history.Edit("second", () => value = 2);
        Assert.True(history.Undo());
        using (var edit = history.BeginEdit("cancelled")) { edit.Apply(() => value = 9); Assert.True(edit.Cancel()); }
        Assert.Equal(1, value); Assert.True(history.CanRedo); Assert.Equal(3, history.Count);
        using (var edit = history.BeginEdit("unchanged")) { edit.Apply(() => value = 8); edit.Apply(() => value = 1); Assert.False(edit.Commit()); }
        Assert.True(history.Redo()); Assert.Equal(2, value); Assert.Equal(3, history.Count);
    }

    [Fact]
    public void AFailedEditRollsBackAndDoesNotBecomeAnUndoEntry()
    {
        int value = 1;
        var history = new EditorHistoryService<int>(() => value, v => value = v); history.Reset();
        Assert.Throws<InvalidOperationException>(() => history.Edit("failed", () => { value = 9; throw new InvalidOperationException("failed"); }));
        Assert.Equal(1, value); Assert.Equal(1, history.Count); Assert.False(history.IsEditing);
        Assert.True(history.Edit("next", () => value = 2)); Assert.True(history.Undo()); Assert.Equal(1, value);
    }

    [Fact]
    public void NestedTransactionsAreRejectedWithoutEndingTheOuterTransaction()
    {
        int value = 1;
        var history = new EditorHistoryService<int>(() => value, v => value = v); history.Reset();
        using var edit = history.BeginEdit("outer");
        Assert.Throws<InvalidOperationException>(() => history.BeginEdit("nested"));
        Assert.True(edit.IsActive); edit.Apply(() => value = 2); Assert.True(edit.Commit());
        Assert.True(history.Undo()); Assert.Equal(1, value);
    }

    [Fact]
    public void ReloadAbandonsStaleHandlesAndKeepsTheNewDocumentsValue()
    {
        int value = 0; var history = new EditorHistoryService<int>(() => value, v => value = v); history.Reset();
        using var old = history.BeginEdit("old"); old.Apply(() => value = 1);
        value = 9; history.Reset();
        Assert.False(old.IsActive); Assert.False(old.Cancel()); Assert.False(old.Commit());
        Assert.Throws<InvalidOperationException>(() => old.Apply(() => value = 2));
        Assert.Equal(9, value); Assert.False(history.Undo()); Assert.False(history.Redo());
    }

    [Fact]
    public void TransactionsRetainHistoryBoundsAndDiscardRedoOnlyAfterActualChanges()
    {
        int value = 0;
        var history = new EditorHistoryService<int>(() => value, v => value = v, limit: 3); history.Reset();
        for (int i = 1; i <= 5; i++) { int next = i; history.Edit("edit", () => value = next); }
        Assert.Equal(3, history.Count); Assert.True(history.Undo()); Assert.Equal(4, value);
        Assert.True(history.Undo()); Assert.Equal(3, value); Assert.False(history.Undo());
        using (history.BeginEdit("selection")) { }
        Assert.True(history.CanRedo);
        history.Edit("branch", () => value = 8); Assert.False(history.Redo()); Assert.Equal(8, value);
    }

    [Fact]
    public void MapSnapshotsArePureAndDoNotRetainOrRestoreTheLargeInitialState()
    {
        var document = Document(); var original = document.World!;
        string initial = "world-gzip-v1:" + new string('a', 1_000_000); original.InitialState = initial;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        document.History.Reset(); Assert.Same(initial, original.InitialState);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < initial.Length, "Scene history must omit the large initial-state payload.");
        document.History.Edit("paint", () => document.World!.SoilPaint[1] = "soil");
        Assert.Same(initial, original.InitialState);
        string replacement = "world-gzip-v1:new-runtime-state"; document.World!.InitialState = replacement;
        Assert.True(document.History.Undo()!.RebuildWorld);
        Assert.Same(replacement, document.World!.InitialState); Assert.Empty(document.World.SoilPaint);
        Assert.Same(replacement, original.InitialState);
    }

    [Fact]
    public void DocumentTransactionsRestoreSceneDataAndAuthoringButLeaveAlgorithmsInTheirOwnScope()
    {
        var document = Document(); var history = document.History;
        history.Edit("mixed", () => {
            document.World!.SoilPaint[1] = "soil"; document.Tuning.Set("DieselPrice", 1.21);
            document.Rules.Add(new() { Id = "rule" }); document.Behaviors.Draft.Graphs[0].Nodes[0].Value = 2;
            document.Dynamics.Draft.Stocks.Add(new() { Id = "stock" });
        });
        document.EditAuthoring(authoring => authoring.Entries["notes"] = new() { Notes = "keep" });
        document.Algorithms = new() { Revision = "keep" };
        // Undo records the pending library edit first, so the first step only takes back the note.
        var note = history.Undo(); Assert.NotNull(note); Assert.False(note.RebuildWorld);
        Assert.False(document.Authoring.Entries.ContainsKey("notes")); Assert.Single(document.Rules);
        var restored = history.Undo(); Assert.NotNull(restored); Assert.True(restored.RebuildWorld);
        Assert.Empty(document.World!.SoilPaint); Assert.Empty(document.Tuning.Capture()); Assert.Empty(document.Rules);
        Assert.Equal(1, document.Behaviors.Draft.Graphs[0].Nodes[0].Value); Assert.Empty(document.Dynamics.Draft.Stocks);
        Assert.Equal("keep", document.Algorithms.Revision);
        Assert.NotNull(history.Redo()); Assert.Equal(2, document.Behaviors.Draft.Graphs[0].Nodes[0].Value);
        Assert.NotNull(history.Redo()); Assert.Equal("keep", document.Authoring.Entries["notes"].Notes);
        Assert.Equal(1.21, document.Tuning.Get("DieselPrice")); Assert.Single(document.Dynamics.Draft.Stocks);
    }

    [Fact]
    public void CancellingOrUndoingMapEditsKeepsTheUnchangedGraphObject()
    {
        var document = Document(); var graph = document.Behaviors.Draft.Graphs[0];
        using (var edit = document.History.BeginEdit("cancel")) { edit.Apply(() => document.World!.SoilPaint[1] = "soil"); edit.Cancel(); }
        document.History.Edit("paint", () => document.World!.SoilPaint[2] = "soil");
        Assert.NotNull(document.History.Undo()); Assert.Same(graph, document.Behaviors.Draft.Graphs[0]);
    }

    [Fact]
    public void NonStructuralSceneChangesDoNotRequireRebuildingThePreview()
    {
        var document = Document();
        document.History.Edit("profile", () => document.World!.ProfileScale += .1f);
        Assert.False(document.History.Undo()!.RebuildWorld);
        document.History.Edit("height", () => document.World!.HeightPaint[0] = 4);
        Assert.True(document.History.Undo()!.RebuildWorld);
    }

    [Fact]
    public void IdleHistoryChecksDoNotSerializeTheSceneOnEveryFrame()
    {
        var document = Document(); long version = document.Version;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Assert.False(document.History.Checkpoint());
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < 64 * 1024);
        Assert.Equal(version, document.Version); Assert.Equal(1, document.History.Count);
    }

    [Fact]
    public void CancellingAnEquationGesturePreservesRedoAndTheLiveBinding()
    {
        var document = Document(); var dynamics = document.Dynamics; dynamics.CreateStock(); dynamics.CreateFlow(null);
        void Set(double value) => dynamics.Equation.Graphs.EditNode(dynamics.Equation.Draft.Graphs[0], dynamics.Equation.Draft.Graphs[0].Nodes[0], n => n.Value = value);
        Set(2); Assert.Equal("csomópont módosítása", document.History.UndoSummary); Assert.NotNull(document.History.Undo());
        using (var edit = document.History.BeginEdit("cancel")) { Set(9); edit.Cancel(); }
        Assert.Equal(1, dynamics.Draft.Flows[0].Rate.Nodes[0].Value);
        Assert.NotNull(document.History.Redo()); Assert.Equal(2, dynamics.Draft.Flows[0].Rate.Nodes[0].Value);
        Assert.Same(dynamics.Draft.Flows[0].Rate, dynamics.Equation.Draft.Graphs[0]);
    }

    [Fact]
    public void TwoBrushStrokesWithoutAnyRenderedFramesAreTwoUndoSteps()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var view = new RuleEditorView(); Invoke(view, "EnsureProject", world);
        var document = Field<EditorDocument>(view, "document"); var stroke = Field<HashSet<int>>(view, "stroke");
        var map = Field<MapEditorView>(view, "mapEditor");
        stroke.Add(1); map.CommitStroke(world); stroke.Clear();
        stroke.Add(2); map.CommitStroke(world); stroke.Clear();
        Assert.Equal(3, document.History.Count); Assert.True(document.World!.SoilPaint.ContainsKey(1)); Assert.True(document.World.SoilPaint.ContainsKey(2));
        Assert.NotNull(document.History.Undo()); Assert.True(document.World.SoilPaint.ContainsKey(1)); Assert.False(document.World.SoilPaint.ContainsKey(2));
        Assert.NotNull(document.History.Undo()); Assert.Empty(document.World.SoilPaint);
        Assert.NotNull(document.History.Redo()); Assert.Single(document.World.SoilPaint);
    }

    [Fact]
    public void CancellingAnUncommittedBrushDoesNotUndoThePreviousEdit()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var view = new RuleEditorView(); Invoke(view, "EnsureProject", world); view.SetTuningForTest("DieselPrice", 1.21);
        var document = Field<EditorDocument>(view, "document"); var stroke = Field<HashSet<int>>(view, "stroke");
        int count = document.History.Count; stroke.Add(1); view.Undo(world);
        Assert.Empty(stroke); Assert.Empty(document.World!.SoilPaint); Assert.Equal(count, document.History.Count);
        Assert.Equal(1.21, document.Tuning.Get("DieselPrice")); Assert.True(view.CanUndo);
    }

    private static EditorDocument Document()
    {
        var document = new EditorDocument();
        document.Load(new RuleProject { World = GameWorld.DefaultScenario(42, 16), Behaviors = new() { Graphs = new() { new() {
            Id = "graph", Hook = "formula", Kind = "world", Output = "value", Nodes = new() { new() { Id = "value", Operation = BehaviorOperation.Constant, Value = 1 } } } } } });
        return document;
    }
    private static object? Invoke(object target, string name, params object[] args) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    private static T Field<T>(object target, string name) {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        return (T)(target.GetType().GetField(name, flags) is { } field ? field.GetValue(target) : target.GetType().GetProperty(name, flags)!.GetValue(target))!;
    }
}
