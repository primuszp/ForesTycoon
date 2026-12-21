using System.Diagnostics;
using System.Reflection;
using ForesTycoon.Editor;
using ForesTycoon.Editor.Core;
using ForesTycoon.RuleCompiler;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class EditorMaintenanceTests
{
    private static RuleEditorView BuiltEditor(GameWorld world)
    {
        var editor = new RuleEditorView(); Invoke(editor, "EnsureProject", world);
        var project = editor.CollectProject(); project.World = GameWorld.DefaultScenario(71, 16);
        Invoke(editor, "LoadProject", world, project); Invoke(editor, "ApplyScenario", world, ""); Build(world, editor);
        return editor;
    }
    private static void Build(GameWorld world, RuleEditorView editor)
    {
        while (world.GenerationPending) world.ContinueGeneration(256);
        Invoke(editor, "RefreshPreviewBuild", world);
    }
    private static void Recolour(RuleEditorView editor, string colour)
    {
        var document = Field<EditorDocument>(editor, "document");
        document.History.Edit("szín", () => document.World!.GroundMaterials[0].Color = colour);
    }

    [Fact]
    public void EveryListAndDetailPageDrawsEvenWhenTheDetailStopsEarly()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend()); bool open = true;
        var state = Field<EditorUiState>(editor, "ui");
        // Species tabs 1 and 2 and the ground materials tab leave the detail early.
        foreach (var (page, setup) in new (EditorPage, Action<EditorUiState>)[] {
            (EditorPage.Soils, _ => { }), (EditorPage.Biomes, s => s.Biomes.Tab = 1), (EditorPage.Biomes, s => s.Biomes.Tab = 0),
            (EditorPage.Species, s => s.Species.Tab = 1), (EditorPage.Species, s => s.Species.Tab = 2), (EditorPage.Species, s => s.Species.Tab = 0),
            (EditorPage.Missions, _ => { }) }) {
            Invoke(editor, "ShowPage", page); setup(state);
            for (int frame = 0; frame < 2; frame++) {
                ui.Update(1360, 960, 1360, 960, System.Numerics.Vector2.One, 1f / 60f);
                editor.Draw(world, ref open); ui.Render();
            }
            Assert.Equal(page, state.Page);
        }
    }

    private static void Frames(RuleEditorView editor, GameWorld world, ImGuiController ui, int count = 2)
    {
        bool open = true;
        for (int frame = 0; frame < count; frame++) {
            ui.Update(1360, 960, 1360, 960, System.Numerics.Vector2.One, 1f / 60f);
            editor.Draw(world, ref open); ui.Render();
        }
    }

    [Fact]
    public void OneRulesPageListsEveryKind()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        Field<DynamicsEditorView>(editor, "dynamicsEditor").CreateStock();
        Invoke(editor, "ShowPage", EditorPage.Rules); Frames(editor, world, ui);
        var items = RuleIndex.Build(document, _ => 0);
        foreach (var kind in Enum.GetValues<RuleKind>()) Assert.Contains(items, i => i.Kind == kind);
        Assert.False(Enum.IsDefined(typeof(EditorPage), "Responses"));
        Assert.Equal(EditorPage.Rules, Field<EditorUiState>(editor, "ui").Page);
    }

    [Fact]
    public void ChangedOnlyKeepsOnlyTheEditedRuleSelectable()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        var state = Field<EditorUiState>(editor, "ui").Rules;
        var rule = document.Rules.First(r => !RuleDefaults.Modified(document, "rule:" + r.Id));
        document.RuleBook.Edit(rule, r => r.Description += " (próba)");
        Invoke(editor, "ShowPage", EditorPage.Rules);
        state.CommonSelection = "stock:nincs-ilyen"; state.ChangedOnly = true;
        Frames(editor, world, ui);
        Assert.True(RuleDefaults.Modified(document, state.CommonSelection!));
    }

    [Fact]
    public void OpeningAnUntouchedRuleClearsChangedOnly()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        var state = Field<EditorUiState>(editor, "ui").Rules; state.ChangedOnly = true;
        int index = document.Rules.ToList().FindIndex(r => !RuleDefaults.Modified(document, "rule:" + r.Id));
        editor.ShowRuleBook(index); Frames(editor, world, ui);
        Assert.False(state.ChangedOnly);
    }

    [Fact]
    public void AModifiedRuleOffersAlapInItsCard()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        int index = document.Rules.ToList().FindIndex(r => RuleDefaults.ShippedRule(r.Id) != null);
        document.RuleBook.Edit(document.Rules[index], r => r.Description += " (próba)");
        editor.ShowRuleBook(index); Frames(editor, world, ui);
        Assert.Contains("alap", editor.RuleCardAnchors.Keys);
    }

    [Fact]
    public void TheOverviewShowsNumbersWithoutOpeningTheGraph()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        int index = document.Rules.ToList().FindIndex(r => r.Effects.Any(e => e.Influence?.Terms.Any(t => t.AmountField.Length == 0) == true));
        editor.ShowRuleBook(index);
        Field<EditorUiState>(editor, "ui").Rules.RuleCardTab = (int)RuleCardTab.Overview;
        Frames(editor, world, ui);
        var n = RuleNumbers.For(document, "rule:" + document.Rules[index].Id, Array.Empty<string>()).First();
        Assert.Contains("number:" + n.Id, editor.RuleCardAnchors.Keys);
    }

    [Fact]
    public void AnEmptySearchDoesNotRebuildTheUsageOnANumberDrag()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        editor.Show(EditorPage.Map); Frames(editor, world, ui);
        var spec = GameTuning.Specs.First(s => !s.Presentation);
        document.Scene.SetTuning(spec.Id, spec.Default == spec.Max ? spec.Min : spec.Max); Frames(editor, world, ui);
        Assert.NotEqual(document.Version, Field<(long Version, RuleUsage Usage)>(editor, "usage").Version);
    }

    [Fact]
    public void AMachineNumberOpensItsOwnVehicle()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui");
        var spec = GameTuning.Specs.First(s => s.Rule == "machine.processor");
        Invoke(editor, "OpenNumber", spec.Id); Frames(editor, world, ui);
        Assert.Equal((EditorPage.Vehicles, 2, VehicleGeometryView.GeometryOperatingTab), (state.Page, state.Vehicles.Kind, state.Vehicles.Tab));
        state.Vehicles.Kind = 3; state.Vehicles.Tab = VehicleGeometryView.GeometryLayoutTab; Frames(editor, world, ui);   // the fire truck has only operating data
        Assert.Equal(VehicleGeometryView.GeometryOperatingTab, state.Vehicles.Tab);
    }

    [Fact]
    public void LoadingAVehicleTemplateIsOneUndoStep()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        editor.Show(EditorPage.Vehicles); Frames(editor, world, ui);
        var vehicles = Field<CurrentRulesView>(editor, "currentRules").Vehicles;
        var before = document.Tuning.Capture();
        int steps = document.History.Count;
        vehicles.ApplyTemplate(VehicleGeometryView.TemplateCount(0) - 1);
        Assert.NotEqual(before, document.Tuning.Capture());
        Assert.Equal(steps + 1, document.History.Count);
        document.History.Undo();
        Assert.Equal(before, document.Tuning.Capture());
    }

    [Fact]
    public void PickingTheFireTruckLeavesTheShapeTabsAtOnce()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var state = Field<EditorUiState>(editor, "ui");
        state.Vehicles.Tab = VehicleGeometryView.GeometryLayoutTab;
        Field<CurrentRulesView>(editor, "currentRules").Vehicles.SelectKind(VehicleGeometryView.FireTruckKind);
        Assert.Equal((3, VehicleGeometryView.GeometryOperatingTab), (state.Vehicles.Kind, state.Vehicles.Tab));
    }

    [Fact]
    public void ARoadNumberOpensTheMatrixWithoutEmptyingTheList()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        editor.Show(EditorPage.Parameters); Frames(editor, world, ui);
        string road = TuningEditorView.SurfaceKeys.First();
        Invoke(editor, "OpenNumber", road); Frames(editor, world, ui);
        var tuning = Field<RuleTuningView>(Field<CurrentRulesView>(editor, "currentRules"), "tuningView");
        Assert.Equal("", Field<string>(tuning, "tuningSearch"));
        var spec = GameTuning.Spec(road);
        document.Scene.SetTuning(road, spec.Default == spec.Max ? spec.Min : spec.Max);
        Assert.Equal(0, tuning.ChangedInList(rule => NumberPlaces.Page(rule, "") == EditorPage.Parameters));
    }

    [Fact]
    public void LeavingTheFireTruckRestoresTheTabYouWereOn()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var state = Field<EditorUiState>(editor, "ui");
        var vehicles = Field<CurrentRulesView>(editor, "currentRules").Vehicles;
        state.Vehicles.Tab = VehicleGeometryView.GeometryBindingTab;
        vehicles.SelectKind(VehicleGeometryView.FireTruckKind);
        vehicles.SelectKind(1);
        Assert.Equal(VehicleGeometryView.GeometryBindingTab, state.Vehicles.Tab);
    }

    [Fact]
    public void ALinkToAGoneRuleOpensNothing()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var state = Field<EditorUiState>(editor, "ui");
        editor.Show(EditorPage.Parameters);
        Invoke(editor, "OpenUser", "rule:nincs-ilyen");
        Assert.Equal(EditorPage.Parameters, state.Page);
    }

    [Fact]
    public void AMissingSoundJumpsToTheSoundPage()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var state = Field<EditorUiState>(editor, "ui");
        Invoke(editor, "ShowPresentationProblem");
        Assert.Equal(EditorPage.Presentation, state.Page);
    }

    [Fact]
    public void AVehicleNumberOpensOnTheVehiclesPage()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui");
        var machine = GameTuning.Specs.First(s => !s.Presentation && s.Rule.StartsWith("machine.", StringComparison.Ordinal));
        Invoke(editor, "OpenNumber", machine.Id); Frames(editor, world, ui);
        Assert.Equal(EditorPage.Vehicles, state.Page);
        // A road number of a vehicle rule (rolling resistance) lives in the road matrix on Számok.
        Invoke(editor, "OpenNumber", TuningEditorView.SurfaceKeys.First(k => GameTuning.Spec(k).Rule.StartsWith("vehicle.", StringComparison.Ordinal)));
        Frames(editor, world, ui);
        Assert.Equal(EditorPage.Parameters, state.Page);
    }

    [Fact]
    public void TheRunOrderLinkShowsAllSharedFields()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui");
        editor.ShowObject("truck"); Frames(editor, world, ui);
        Invoke(Field<RuleWorkspaceView>(editor, "ruleWorkspace"), "ShowRunOrder"); Frames(editor, world, ui);
        Assert.Null(state.Rules.FieldsOfObject);
        Assert.True(state.Rules.OverviewOnlyShared);
        Assert.Equal((EditorPage.Relations, RelationsTab.Fields), (state.Page, state.Relations.Tab));
    }

    [Fact]
    public void TheHitListHidesWhenTheFieldIsNotFocused()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        editor.SearchForTest("fa", focus: false); Frames(editor, world, ui);
        Assert.False(Field<bool>(editor, "searchShown"));
        editor.SearchForTest("fa"); Frames(editor, world, ui);
        Assert.True(Field<bool>(editor, "searchShown"));
    }

    [Fact]
    public void TheFieldSearchNarrowsTheTable()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui");
        editor.ShowRuleOverview(); state.Rules.FieldsOfObject = null; state.Rules.FieldSearch = "ho"; Frames(editor, world, ui);
        var visible = Field<RuleWorkspaceView>(editor, "ruleWorkspace").VisibleFields;
        Assert.NotEmpty(visible);
        Assert.All(visible, f => Assert.Contains("ho", EditorSearch.Plain(RuleFieldCatalog.KeyDisplay(f.Field) + " " + f.Field)));
    }

    [Fact]
    public void SearchingChangesNothingUntilAHitIsOpened()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        var state = Field<EditorUiState>(editor, "ui");
        Frames(editor, world, ui);
        long version = document.Version; var page = state.Page;
        editor.SearchForTest("nincs-ilyen-szo"); Frames(editor, world, ui);
        editor.SearchKeyForTest(ImGuiNET.ImGuiKey.Enter); Frames(editor, world, ui);
        Assert.Equal(version, document.Version); Assert.Equal(page, state.Page);
        editor.SearchForTest("ronkszallito"); Frames(editor, world, ui);   // the truck object is called Rönkszállító
        editor.SearchKeyForTest(ImGuiNET.ImGuiKey.Enter); Frames(editor, world, ui);
        Assert.Equal(EditorPage.Relations, state.Page);
        Assert.Equal("truck", state.Rules.SelectedObject);
        Assert.Equal(version, document.Version);
    }

    [Fact]
    public void TheOldRelationEntriesOpenTheirTab()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui");
        editor.ShowSystemMap(); Frames(editor, world, ui);
        Assert.Equal((EditorPage.Relations, RelationsTab.Map), (state.Page, state.Relations.Tab));
        editor.ShowObject("truck"); Frames(editor, world, ui);
        Assert.Equal((EditorPage.Relations, RelationsTab.Objects), (state.Page, state.Relations.Tab));
        Assert.Equal("truck", state.Rules.SelectedObject);
        editor.ShowRuleOverview(); Frames(editor, world, ui);
        Assert.Equal((EditorPage.Relations, RelationsTab.Fields), (state.Page, state.Relations.Tab));
    }

    [Fact]
    public void AnObjectChosenOnOneTabFiltersTheFields()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        editor.ShowObject("truck"); Frames(editor, world, ui);
        editor.ShowRelations(RelationsTab.Fields); Frames(editor, world, ui);
        var visible = Field<RuleWorkspaceView>(editor, "ruleWorkspace").VisibleFields;
        Assert.NotEmpty(visible);
        Assert.All(visible, f => Assert.Equal("truck", f.Entity));
    }

    [Fact]
    public void RestoringARuleFromTheListForgetsItsOldSelection()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        var workspace = Field<RuleWorkspaceView>(editor, "ruleWorkspace");
        var state = Field<EditorUiState>(editor, "ui");
        var rule = document.Rules.First(r => r.Scope == "stump");
        rule.Name += " (átírva)";
        editor.ShowRuleBook(document.Rules.IndexOf(rule));
        state.Rules.SelectedInfluence = 2; state.Rules.SelectedTerm = 1;
        var book = Field<RuleBookView>(workspace, "book");
        typeof(RuleBookView).GetField("stumpTrialError", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(book, "régi");
        Invoke(workspace, "RestoreItem", world, "rule:" + rule.Id);
        Assert.Equal((0, 0), (state.Rules.SelectedInfluence, state.Rules.SelectedTerm));
        Assert.Null(Field<string>(book, "stumpTrialError"));
    }

    [Fact]
    public void ARulesSavedFormIsMadeOncePerDocumentVersion()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        var book = Field<RuleBookView>(Field<RuleWorkspaceView>(editor, "ruleWorkspace"), "book");
        var rule = document.Rules[0];
        string Revision() => (string)Invoke(book, "Revision", rule.Id, (Func<object>)(() => rule))!;
        string first = Revision();
        Assert.Same(first, Revision());
        document.RuleBook.Edit(rule, r => r.Name += " (átírva)");
        Assert.NotEqual(first, Revision());
    }

    [Fact]
    public void AlapAlsoResetsTheRulesGameNumbers()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        var workspace = Field<RuleWorkspaceView>(editor, "ruleWorkspace");
        var graph = document.Behaviors.Draft.Graphs.First(g => RuleIndex.Listed(g)
            && GameTuning.Specs.Any(s => !s.Presentation && RuleWorkshopModel.CatalogRules(g).Contains(s.Rule)));
        var spec = GameTuning.Specs.First(s => !s.Presentation && RuleWorkshopModel.CatalogRules(graph).Contains(s.Rule));
        string key = "behavior:" + graph.Id;
        editor.ShowCommonRule(key); Frames(editor, world, ui);
        document.Scene.SetTuning(spec.Id, spec.Default == spec.Max ? spec.Min : spec.Max); Frames(editor, world, ui);
        Assert.True(workspace.Items.Single(i => i.Key == key).Modified);
        Invoke(workspace, "RestoreItem", world, key); Frames(editor, world, ui);
        Assert.Equal(spec.Default, document.Tuning.Get(spec.Id));
        Assert.False(workspace.Items.Single(i => i.Key == key).Modified);
    }

    [Fact]
    public void AnObjectCopyLeavesTheTypeRuleUntouched()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        var workspace = Field<RuleWorkspaceView>(editor, "ruleWorkspace");
        var state = Field<EditorUiState>(editor, "ui").Rules;
        var type = document.Behaviors.Draft.Graphs.First(g => g.ObjectId == null && RuleIndex.Listed(g)
            && WorldBehaviorPolicy.Hooks.Any(h => h.Id == g.Hook && h.Kind == g.Kind && h.SupportsObjects));
        string before = System.Text.Json.JsonSerializer.Serialize(type);
        editor.ShowCommonRule("behavior:" + type.Id); Frames(editor, world, ui);
        Invoke(workspace, "CopyForObject", world, "behavior:" + type.Id, 4242UL); Frames(editor, world, ui);
        var copy = document.Behaviors.Draft.Graphs.Single(g => g.ObjectId == 4242UL);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(document.Behaviors.Draft.Graphs.Single(g => g.Id == type.Id)));
        Assert.Equal("behavior:" + copy.Id, state.CommonSelection);
        Invoke(workspace, "RestoreItem", world, "behavior:" + copy.Id); Frames(editor, world, ui);
        Assert.DoesNotContain(document.Behaviors.Draft.Graphs, g => g.ObjectId == 4242UL);
        Assert.Equal("behavior:" + type.Id, state.CommonSelection);
    }

    [Fact]
    public void StockFlowsSplitIntoInAndOut()
    {
        var model = new ForesTycoon.Rules.DynamicsModel {
            Stocks = { new() { Id = "s", Name = "S" }, new() { Id = "t", Name = "T" } },
            Flows = { new() { Id = "a", Name = "Be", From = "", To = "s" }, new() { Id = "b", Name = "Ki", From = "s", To = "t" } } };
        var (into, outOf) = DynamicsEditorView.StockFlows(model, "s");
        Assert.Equal(new[] { ("a", "Környezet: Be") }, into);
        Assert.Equal(new[] { ("b", "T: Ki") }, outOf);
    }

    [Fact]
    public void AGraphOutsideTheListStaysOpen()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var document = Field<EditorDocument>(editor, "document");
        string key = "behavior:" + document.Behaviors.Draft.Graphs.First(g => !RuleIndex.Listed(g)).Id;
        editor.ShowCommonRule(key); Frames(editor, world, ui);
        Assert.Equal(key, Field<EditorUiState>(editor, "ui").Rules.CommonSelection);
    }

    [Fact]
    public void OpeningARuleFromElsewhereShowsItEvenWhenTheFilterHidesIt()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var state = Field<EditorUiState>(editor, "ui"); var document = Field<EditorDocument>(editor, "document");
        string key = "behavior:" + document.Behaviors.Draft.Graphs[0].Id;
        state.Rules.KindFilter = RuleKind.Stock; state.Rules.CommonFilter = "nincs ilyen";
        Invoke(editor, "ShowPage", EditorPage.Soils);
        editor.ShowCommonRule(key);
        Assert.Equal(EditorPage.Rules, state.Page); Assert.Null(state.Rules.KindFilter); Assert.Equal("", state.Rules.CommonFilter);
        Assert.Equal(key, state.Rules.CommonSelection);
    }

    [Fact]
    public void RemovingTheSelectedItemFallsBackToTheFirstVisibleOne()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui"); var dynamics = Field<DynamicsEditorView>(editor, "dynamicsEditor");
        string id = dynamics.CreateStock();
        editor.ShowCommonRule("stock:" + id); Frames(editor, world, ui);
        Field<EditorDocument>(editor, "document").Dynamics.DeleteStock(dynamics.Stocks.Single(s => s.Id == id)); Frames(editor, world, ui);
        Assert.NotNull(state.Rules.CommonSelection); Assert.NotEqual("stock:" + id, state.Rules.CommonSelection);
    }

    [Fact]
    public void TheRuleBookOpensThroughTheSameSelection()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var state = Field<EditorUiState>(editor, "ui"); var document = Field<EditorDocument>(editor, "document");
        editor.ShowRuleBook(1);
        Assert.Equal(EditorPage.Rules, state.Page); Assert.Equal("rule:" + document.Rules[1].Id, state.Rules.CommonSelection);
    }

    [Fact]
    public void EveryRuleKindDrawsInTheCommonCard()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
        var state = Field<EditorUiState>(editor, "ui"); var document = Field<EditorDocument>(editor, "document");
        Field<DynamicsEditorView>(editor, "dynamicsEditor").CreateStock();
        var items = RuleIndex.Build(document, _ => 0);
        var picks = Enum.GetValues<RuleKind>().Select(kind => items.First(i => i.Kind == kind))
            .Append(items.First(i => i.Key.StartsWith("controller:"))).ToList();
        foreach (var item in picks)
            foreach (var tab in Enum.GetValues<RuleCardTab>()) {
                editor.ShowCommonRule(item.Key); state.Rules.RuleCardTab = (int)tab;
                Frames(editor, world, ui);
                Assert.Equal(item.Key, state.Rules.CommonSelection);
            }
    }

    [Fact]
    public void TheSettingsFormRejectsAnEmptyName()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        var book = Field<RuleBookView>(Field<RuleWorkspaceView>(editor, "ruleWorkspace"), "book");
        var rule = document.Rules[0]; string before = rule.Name;
        Assert.False((bool)Invoke(book, "TryRename", rule, "   ")!);
        Assert.Equal(before, document.Rules[0].Name);
        Assert.True((bool)Invoke(book, "TryRename", rule, "Új név")!);
        Assert.Equal("Új név", document.Rules[0].Name);
    }

    [Fact]
    public void TheNewMenuOffersEveryKindOnce() =>
        Assert.Equal(new[] { "Üres szabály", "Szabály mintából", "Folyamatkapcsolat", "Munkaciklus", "Készlet", "Áramlás",
            "Sablontár és sablon importálása…" }, RuleListView.NewMenuItems);

    [Fact]
    public void TheRuleBookTabsAreTheCardTabs() =>
        Assert.Equal(new[] { "Overview", "Graph", "Trial" }, Enum.GetNames<RuleCardTab>());

    [Fact]
    public void TheBannerAppearsOnEveryPageOnlyWhenTheTestWorldNeedsSomething()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend()); bool open = true;
        var document = Field<EditorDocument>(editor, "document");
        string Banner(EditorPage page) {
            Invoke(editor, "ShowPage", page);
            for (int frame = 0; frame < 2; frame++) {
                ui.Update(1360, 960, 1360, 960, System.Numerics.Vector2.One, 1f / 60f);
                editor.Draw(world, ref open); ui.Render();
            }
            return Field<string>(editor, "lastBanner") ?? "";
        }
        Assert.DoesNotContain("régebbi a pályánál", Banner(EditorPage.Soils));
        Assert.DoesNotContain("régebbi a pályánál", Banner(EditorPage.Rules));
        document.Scene.EditWorld(s => s.Seed++);
        Assert.Contains("régebbi a pályánál", Banner(EditorPage.Soils));
        Assert.Contains("régebbi a pályánál", Banner(EditorPage.Rules));
    }

    [Fact]
    public void AnOpenColourPickerIsNotInterruptedByTheLookRefresh()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend()); bool open = true, picker = true;
        void Frame() {
            ui.Update(1360, 960, 1360, 960, System.Numerics.Vector2.One, 1f / 60f);
            editor.Draw(world, ref open);
            ImGuiNET.ImGui.Begin("picker owner");
            if (picker) ImGuiNET.ImGui.OpenPopup("picker");
            if (ImGuiNET.ImGui.BeginPopup("picker")) { if (!picker) ImGuiNET.ImGui.CloseCurrentPopup(); ImGuiNET.ImGui.Text("colour"); ImGuiNET.ImGui.EndPopup(); }
            ImGuiNET.ImGui.End(); ui.Render();
        }
        Frame(); Frame(); Frame(); world.ExecutePendingCommands(); Recolour(editor, "#123456");
        Frame(); Frame(); Assert.False(world.HasQueuedOrRunningCommands);
        picker = false; Frame(); Frame(); Frame(); world.ExecutePendingCommands();
        Assert.Equal("#123456", world.RuleProjectDocument.World.GroundMaterials[0].Color);
    }


    [Fact]
    public void AnObjectVariantIsToldApartFromItsTypeRule()
    {
        Assert.Equal("Haladás", RuleIndex.BoundName("Haladás", null));
        Assert.Equal("Haladás · #7", RuleIndex.BoundName("Haladás", 7));
    }


    [Fact]
    public void AColourReachesTheTestWorldWithoutARebuild()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world); var map = world.Map;
        Invoke(editor, "SyncPreview", world); Assert.False(world.HasQueuedOrRunningCommands);
        Recolour(editor, "#123456"); Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.Equal("#123456", world.RuleProjectDocument.World.GroundMaterials[0].Color); Assert.Same(map, world.Map);
        Invoke(editor, "SyncPreview", world); Assert.False(world.HasQueuedOrRunningCommands);
    }

    [Fact]
    public void UndoingBackToWhatTheTestWorldRunsAppliesNothing()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        Recolour(editor, "#111111"); Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Recolour(editor, "#222222");
        editor.Undo(world);
        Assert.False(world.HasQueuedOrRunningCommands);
        Assert.Contains("Visszavonva", Field<string>(editor, "message"));
    }

    [Fact]
    public void AnAutomaticApplyNamesEachEditOnce()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        Recolour(editor, "#111111"); Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.StartsWith("szín", Field<string>(editor, "message"));
        Set(editor, "message", "");
        document.Invalidate(); Invoke(Field<PreviewSync>(editor, "preview"), "Reset");   // the same step reaches the world again, e.g. after a rebuild
        Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.DoesNotContain("szín", Field<string>(editor, "message"));
    }

    [Fact]
    public void GoThereOpensThePageOfTheBrokenEditNotTheCurrentOne()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        editor.Show(EditorPage.Rules);
        document.Behaviors.Graphs.Edit(document.Behaviors.Draft.Graphs[0], g => g.Output = "missing");
        Invoke(editor, "NoteStepPage");
        editor.Show(EditorPage.Map);
        Invoke(editor, "SyncPreview", world);
        Assert.Equal(EditorPage.Rules, Field<EditorPage?>(editor, "failedPage"));
    }

    [Fact]
    public void AFixedMissingFileClearsItsWarning()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        Set(editor, "assetError", "hiányzik: valami.glb");
        Invoke(editor, "RecheckAssets");
        Assert.Null(Field<string>(editor, "assetError"));
    }

    [Fact]
    public void ANewMapsSpringsWaitForItsBuild()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        int tile = Enumerable.Range(1, 50).First(t => !document.World!.Springs.ContainsKey(t));
        document.History.Edit("pálya", () => document.World!.Seed++);   // a new map, not built
        document.History.Edit("forrás", () => document.World!.Springs[tile] = 3);
        Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.False(world.RuleProjectDocument.World!.Springs.ContainsKey(tile));
    }

    [Fact]
    public void AColourChangedDuringABuildIsAppliedAfterwards()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        Invoke(editor, "ApplyScenario", world, ""); Recolour(editor, "#654321"); Invoke(editor, "SyncPreview", world);
        Build(world, editor); Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.Equal("#654321", world.RuleProjectDocument.World.GroundMaterials[0].Color);
    }

    [Fact]
    public void ARejectedChangeWaitsUntilItIsRepaired()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document"); var sync = Field<PreviewSync>(editor, "preview");
        var graph = document.Behaviors.Draft.Graphs[0]; string output = graph.Output;
        document.Behaviors.Graphs.Edit(graph, g => g.Output = "missing");
        Invoke(editor, "SyncPreview", world); Assert.NotNull(sync.Error);
        Set(editor, "message", "más üzenet"); Invoke(editor, "SyncPreview", world); Assert.Equal("más üzenet", Field<string>(editor, "message"));
        document.Behaviors.Graphs.Edit(graph, g => { g.Output = output; g.Name = "Javítva"; });
        Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.Null(sync.Error);
        Assert.Contains(world.RuleProjectDocument.Behaviors.Graphs, g => g.Name == "Javítva");
    }

    [Fact]
    public void AnEditedNumberReachesTheTestWorldWithoutAnApplyButton()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        document.History.Edit("szám", () => document.Tuning.Set("DieselPrice", 0.95));
        Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.Equal(0.95, world.Tuning[Tune.DieselPrice]);
        Invoke(editor, "SyncPreview", world); Assert.False(world.HasQueuedOrRunningCommands);
    }

    [Fact]
    public void ARuleEditReachesTheTestWorldBeforeTheMapIsRebuilt()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document");
        document.Scene.EditWorld(s => s.Seed++);
        document.History.Edit("szám", () => document.Tuning.Set("DieselPrice", 0.95));
        Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
        Assert.Equal(0.95, world.Tuning[Tune.DieselPrice]);
    }

    [Fact]
    public void OnlyAPublishThatReachedTheTestWorldMakesItCurrent()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document"); var sync = Field<PreviewSync>(editor, "preview");
        var graph = document.Behaviors.Draft.Graphs[0];
        document.Behaviors.Graphs.Edit(graph, g => g.Output = "missing"); Invoke(editor, "SyncPreview", world);
        Invoke(editor, "ApplyWorkflowResult", new ProjectOperation(ProjectOperationKind.Published, DocumentRevision: document.Revision()));
        Assert.Equal(PreviewNeed.Failed, sync.Need(false, true, true, document.Version, document.Revision));
        Invoke(editor, "ApplyWorkflowResult", new ProjectOperation(ProjectOperationKind.Published, DocumentRevision: document.Revision(), SandboxApplied: true));
        Assert.Equal(PreviewNeed.None, sync.Need(false, true, true, document.Version, document.Revision));
    }

    [Fact]
    public void APublishWhoseTestWorldFailedIsNotCurrent()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
        var document = Field<EditorDocument>(editor, "document"); var sync = Field<PreviewSync>(editor, "preview");
        Invoke(editor, "ApplyWorkflowResult", new ProjectOperation(ProjectOperationKind.Published, DocumentRevision: document.Revision(), PreviewError: new InvalidOperationException("x")));
        Assert.Equal(PreviewNeed.Failed, sync.Need(false, true, true, document.Version, document.Revision));
        Assert.Equal("x", sync.Error);
    }

    [Fact]
    public void AMissingSoundBlocksPublishingButNotTheTestWorld()
    {
        using var world = FoundationPersistenceTests.FlatWorld(); var editor = new RuleEditorView(); Invoke(editor, "EnsureProject", world);
        var document = Field<EditorDocument>(editor, "document"); string id = document.Presentation.Sounds.Keys.First();
        document.Presentation.Sounds[id] = document.Presentation.Sounds[id] with { Enabled = true, File = "nincs-ilyen.wav" };
        Invoke(editor, "ApplyProject", world, false); Assert.True(world.HasQueuedOrRunningCommands);
        Assert.Contains("nincs-ilyen.wav", Field<string>(editor, "message"));
        var error = Assert.Throws<TargetInvocationException>(() => Invoke(editor, "ApplyProject", world, true));
        Assert.Contains("nincs-ilyen.wav", error.InnerException!.Message);
    }

    [Fact]
    public void PreviewBecomesCurrentOnlyAfterItsMapIsPublished()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var editor = new RuleEditorView();
        Invoke(editor, "EnsureProject", world);
        var project = editor.CollectProject();
        project.World = GameWorld.DefaultScenario(71, 16);
        Invoke(editor, "LoadProject", world, project);

        Invoke(editor, "ApplyScenario", world, "");
        Assert.False((bool)Invoke(editor, "PreviewCurrent")!);
        world.CancelGeneration();
        Invoke(editor, "RefreshPreviewBuild", world);
        Assert.False((bool)Invoke(editor, "PreviewCurrent")!);

        var invalid = editor.CollectProject();
        invalid.Tuning["missing tuning key"] = 1;
        Invoke(editor, "RequestPreviewBuild", world, invalid);
        while (world.GenerationPending) world.ContinueGeneration(256);
        Invoke(editor, "RefreshPreviewBuild", world);
        Assert.NotNull(world.GenerationError);
        Assert.False((bool)Invoke(editor, "PreviewCurrent")!);

        Invoke(editor, "ApplyScenario", world, "");
        while (world.GenerationPending) world.ContinueGeneration(256);
        Invoke(editor, "RefreshPreviewBuild", world);
        Assert.True((bool)Invoke(editor, "PreviewCurrent")!);

        world.Regenerate(TerrainSettings.Default.WithNodeSize(17, 72));
        Invoke(editor, "RefreshPreviewBuild", world);
        Assert.False((bool)Invoke(editor, "PreviewCurrent")!);
    }

    [Fact]
    public void SharedWriteLockPreventsASecondWriterAndStaleRevisionCannotReplaceTheWinner()
    {
        using var files = new TemporaryFiles();
        string path = files.PathFor("project.json");
        var winner = new ProjectPersistence();
        var contender = new ProjectPersistence();
        File.WriteAllText(path, "original");
        winner.Observe(path);
        contender.Observe(path);

        using (var gate = new FileStream(path + ".write.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {
            Assert.Throws<IOException>(() => contender.Save(path, new RuleProject { Name = "second" }));
            Assert.Equal("original", File.ReadAllText(path));
            Assert.False(Directory.Exists(path + ".history"));
        }

        winner.Save(path, new RuleProject { Name = "first" });
        Assert.Throws<IOException>(() => contender.Save(path, new RuleProject { Name = "second" }));
        Assert.Equal("first", RuleProject.FromJson(File.ReadAllText(path)).Name);
        Assert.Equal("original", File.ReadAllText(Assert.Single(Directory.GetFiles(path + ".history"))));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public async Task SceneSaveRejectsAnExternalEditMadeDuringValidation()
    {
        using var files = new TemporaryFiles();
        string file = files.PathFor("scene.json");
        File.WriteAllText(file, "original");
        var persistence = new ProjectPersistence(); persistence.Observe(file);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        try {
            persistence.BeginSceneSave(file, new RuleProject(), _ => {
                started.SetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            });
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            File.WriteAllText(file, "external edit");
            release.Set();
            await Assert.ThrowsAsync<IOException>(async () => await persistence.SceneSave!);
            Assert.Throws<IOException>(() => persistence.CompleteSceneSave());
            Assert.Null(persistence.SceneSave);
            Assert.Equal("external edit", File.ReadAllText(file));
        } finally { release.Set(); }
    }

    [Theory]
    [InlineData("project.json")]
    [InlineData("project.json.draft.json")]
    [InlineData("scene.json")]
    public void AllDocumentWritesProtectExternalChangesAndArchiveThePreviousContent(string name)
    {
        using var files = new TemporaryFiles();
        string file = files.PathFor(name);
        var persistence = new ProjectPersistence(); persistence.Observe(file);
        var project = new RuleProject { Name = "first", Algorithms = new() { Revision = new string('a', 64), BundlePath = files.PathFor("bundle.json"), WorkspaceRoot = Path.GetTempPath() } };
        persistence.Save(file, project);
        string original = File.ReadAllText(file);
        project.Name = "second"; persistence.Save(file, project);
        Assert.Equal(original, File.ReadAllText(Assert.Single(Directory.GetFiles(file + ".history"))));
        Assert.Equal(project.Algorithms.Revision, RuleProject.FromJson(File.ReadAllText(file)).Algorithms.Revision);
        File.WriteAllText(file, "external");
        Assert.Throws<IOException>(() => persistence.Save(file, project));
        Assert.Equal("external", File.ReadAllText(file));
    }

    [Fact]
    public async Task BusySceneSaveRejectsASecondDestinationAndCapturesTheAcceptedDocument()
    {
        using var files = new TemporaryFiles();
        var persistence = new ProjectPersistence();
        var project = new RuleProject { Name = "captured" };
        using var release = new ManualResetEventSlim();
        string first = files.PathFor("first.json"), second = files.PathFor("second.json");
        try {
            persistence.BeginSceneSave(first, project, _ => {
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            });
            project.Name = "newer edit";
            Assert.Throws<InvalidOperationException>(() => persistence.BeginSceneSave(second, project, _ => { }));
            Assert.False(File.Exists(second));
            release.Set(); await persistence.SceneSave!;
            Assert.Equal(first, persistence.CompleteSceneSave());
            Assert.Equal("captured", RuleProject.FromJson(File.ReadAllText(first)).Name);
            persistence.BeginSceneSave(second, project, _ => { }); await persistence.SceneSave!;
            Assert.Equal(second, persistence.CompleteSceneSave());
            Assert.Equal("newer edit", RuleProject.FromJson(File.ReadAllText(second)).Name);
        } finally { release.Set(); }
    }

    [Fact]
    public void FailedProjectApplicationKeepsTheErrorInsteadOfReportingSuccess()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var editor = new RuleEditorView(); Invoke(editor, "EnsureProject", world);
        var project = editor.CollectProject();
        project.Behaviors.Graphs[0].Output = "missing-output";
        Invoke(editor, "LoadProject", world, project);
        var workspace = Field<RuleWorkspaceView>(editor, "ruleWorkspace");
        Invoke(Field<RuleBookView>(workspace, "book"), "ApplyRuleBook", world, "should-not-be-success");
        string message = Field<string>(editor, "message");
        Assert.NotEmpty(message);
        Assert.DoesNotContain("should-not-be-success", message);
        Assert.False(world.CommandPending);
    }

    [Fact]
    public async Task PublishAndSaveAsPreserveAlgorithmsAndChangeTheActivePathOnlyAfterSuccess()
    {
        using var files = new TemporaryFiles();
        using var world = FoundationPersistenceTests.FlatWorld();
        var editor = new RuleEditorView();
        Set(editor, "projectPath", files.PathFor("published.json"));
        Set(editor, "scenePath", files.PathFor("original-scene.json"));
        Invoke(editor, "EnsureProject", world);
        Invoke(editor, "LoadProject", world, editor.CollectProject());
        Invoke(editor, "ApplyProject", world, true);
        var workflow = Field<ProjectWorkflow>(editor, "workflow");
        await workflow.SceneSave!; Invoke(editor, "RefreshProjectOperations", world);
        Assert.Equal(AlgorithmBuild.CurrentReference?.Revision,
            RuleProject.FromJson(File.ReadAllText(files.PathFor("published.json"))).Algorithms?.Revision);
        Assert.Equal(AlgorithmBuild.CurrentReference?.Revision,
            RuleProject.FromJson(File.ReadAllText(files.PathFor("original-scene.json"))).Algorithms?.Revision);

        string next = files.PathFor("save-as.json");
        var custom = editor.CollectProject();
        custom.Algorithms = new() { Revision = new string('a', 64), BundlePath = files.PathFor("bundle.json"), WorkspaceRoot = Path.GetTempPath() };
        Invoke(editor, "SaveScene", world, next, custom);
        Assert.Equal(files.PathFor("original-scene.json"), Field<string>(editor, "scenePath"));
        await workflow.SceneSave!; Invoke(editor, "RefreshProjectOperations", world);
        Assert.Equal(next, Field<string>(editor, "scenePath"));
        Assert.Equal(custom.Algorithms.Revision, RuleProject.FromJson(File.ReadAllText(next)).Algorithms.Revision);

        string rejected = files.PathFor("rejected.json");
        var invalid = editor.CollectProject(); invalid.Behaviors.Graphs[0].Output = "missing-output";
        Invoke(editor, "SaveScene", world, rejected, invalid);
        await Assert.ThrowsAnyAsync<Exception>(async () => await workflow.SceneSave!);
        Invoke(editor, "RefreshProjectOperations", world);
        Assert.Equal(next, Field<string>(editor, "scenePath")); Assert.False(File.Exists(rejected));
    }

    [Fact]
    public async Task ACustomAlgorithmBundleMustCompileBeforePublication()
    {
        using var files = new TemporaryFiles();
        using var world = FoundationPersistenceTests.FlatWorld();
        var editor = new RuleEditorView();
        string published = files.PathFor("published.json");
        Set(editor, "projectPath", published);
        Invoke(editor, "EnsureProject", world);
        var project = editor.CollectProject();
        project.Algorithms = new() { Revision = new string('a', 64), BundlePath = files.PathFor("missing-bundle.json"), WorkspaceRoot = Path.GetTempPath() };
        Invoke(editor, "LoadProject", world, project);
        Invoke(editor, "ApplyProject", world, true);
        var build = Field<ProjectWorkflow>(editor, "workflow").Compilation!;
        Assert.NotNull(build);
        await Assert.ThrowsAsync<FileNotFoundException>(async () => await build);
        Invoke(editor, "RefreshProjectOperations", world);
        Assert.False(File.Exists(published));
        Assert.Equal(project.Algorithms.Revision, editor.CollectProject().Algorithms.Revision);
    }

    [Fact]
    public void SandboxProjectionLeavesTheAuthoredAlgorithmBundleIntact()
    {
        var authored = RuleProject.CreateDefault();
        authored.Algorithms = new() { Revision = new string('a', 64), BundlePath = "custom.json" };
        var preview = EditorDocument.ForSandbox(authored);
        Assert.Null(preview.Algorithms);
        Assert.Equal(new string('a', 64), authored.Algorithms.Revision);
        preview.Behaviors.Graphs.Clear(); Assert.NotEmpty(authored.Behaviors.Graphs);
    }

    [Fact]
    public void CapturedDocumentsDoNotShareMutableObjectsWithTheSourceOrTheEditor()
    {
        var source = RuleProject.CreateDefault();
        source.Algorithms = new() { Revision = "original" };
        var document = new EditorDocument(); document.Load(source);
        source.Algorithms.Revision = "external";
        var captured = document.Capture();
        Assert.Equal("original", captured.Algorithms.Revision);
        captured.Algorithms.Revision = "changed"; captured.Rules.Clear();
        Assert.Equal("original", document.Algorithms!.Revision); Assert.NotEmpty(document.Rules!);
    }

    [Fact]
    public void TrialResultsSurviveAnEditAndAreMarkedStale()
    {
        using var trials = new TrialService();
        Assert.False(trials.IsStale("revision"));
        var side = new TrialSide(new double[1], new double[1], new bool[1], new bool[1]);
        var result = new WorldTrialResult(side, side, [], "alap", 0, 0, 1, 1, "revision");
        trials.Show(result);
        Assert.False(trials.IsStale("revision")); Assert.True(trials.IsStale("different-revision"));
        Assert.Same(result, trials.ResultFor(1, 1));
    }

    [Fact]
    public void IdleRevisionReadsDoNotRebuildTheDocumentAndAnEditChangesItsIdentity()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var editor = new RuleEditorView(); Invoke(editor, "EnsureProject", world);
        string before = (string)Invoke(editor, "AuthoringRevision", world)!;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++) Assert.Equal(before, Invoke(editor, "AuthoringRevision", world));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < 128 * 1024,
            "Idle frames must not clone, serialize and hash the full project again.");
        editor.SetTuningForTest("DieselPrice", 1.23);
        Assert.NotEqual(before, Invoke(editor, "AuthoringRevision", world));
    }

    [Fact]
    public void ProjectSwitchAndDifferentMapDimensionsCannotDisplayAnOldTrial()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var editor = new RuleEditorView(); Invoke(editor, "EnsureProject", world);
        var trials = Field<TrialService>(editor, "trials");
        var side = new TrialSide(new double[256], new double[256], new bool[256], new bool[256]);
        var result = new WorldTrialResult(side, side, [], "alap", 0, 0, 16, 16, "old-revision");
        editor.ShowWorldTrial(result);
        Assert.Same(result, trials.ResultFor(16, 16)); Assert.Null(trials.ResultFor(32, 32));
        var project = editor.CollectProject(); project.World = GameWorld.DefaultScenario(42, 32);
        Invoke(editor, "LoadProject", world, project);
        Assert.Null(trials.ResultFor(16, 16)); Assert.Null(trials.ResultFor(32, 32));
        Assert.False((result with { Baseline = side with { Water = new double[1] } }).Fits(16, 16));
    }

    [Fact]
    public async Task InvalidatingARunningTrialDiscardsItsCompletion()
    {
        using var trials = new TrialService();
        var project = GameWorld.DefaultRuleProject(); project.World = GameWorld.DefaultScenario(42, 16);
        trials.Start(project, project, 0, 0, "old-revision");
        trials.Invalidate();
        var timeout = Stopwatch.StartNew();
        while (trials.IsBusy && timeout.Elapsed < TimeSpan.FromSeconds(10)) { trials.Poll(); await Task.Delay(10); }
        Assert.False(trials.IsBusy); Assert.Null(trials.Result); Assert.Null(trials.Error);
    }

    [Fact]
    public void HistoryKeepsItsBoundAndDropsRedoWhenEditingAfterUndo()
    {
        var history = new EditorHistory<string>(3);
        history.Record("a", "open"); history.Record("b", "edit"); history.Record("c", "edit"); history.Record("d", "edit");
        Assert.Equal(3, history.Count); Assert.Equal("b", history[0].State);
        history.MoveTo(1); Assert.True(history.CanUndo); Assert.True(history.CanRedo);
        Assert.False(history.Record("c", "unchanged")); Assert.True(history.CanRedo);
        history.Record("new", "branch"); Assert.False(history.CanRedo); Assert.Equal("new", history.Current!.State);
        history.Clear(); Assert.False(history.CanUndo); Assert.False(history.CanRedo); Assert.Null(history.Current);
    }

    private static object? Invoke(object instance, string method, params object[] args) => instance.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, args);
    private static T Field<T>(object instance, string name)
    {
        var type = instance.GetType(); const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        return (T)(type.GetField(name, flags) is { } field ? field.GetValue(instance) : type.GetProperty(name, flags)!.GetValue(instance))!;
    }
    private static void Set(object instance, string name, object value)
    {
        var type = instance.GetType(); const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        if (type.GetField(name, flags) is { } field) field.SetValue(instance, value);
        else type.GetProperty(name, flags)!.SetValue(instance, value);
    }

    private sealed class TemporaryFiles : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "editor-maintenance-" + Guid.NewGuid().ToString("N"));
        internal TemporaryFiles() => Directory.CreateDirectory(folder);
        internal string PathFor(string file) => Path.Combine(folder, file);
        public void Dispose() => Directory.Delete(folder, recursive: true);
    }
}
