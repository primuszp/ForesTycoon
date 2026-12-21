using System;
using System.Collections.Generic;
using ForesTycoon.Rules;
using ImGuiNET;
namespace ForesTycoon.Editor;
internal sealed record RuleWorkspaceContext(EditorPageContext Page, Func<IReadOnlyList<ForesTycoon.Editor.Core.RuleItem>> RuleItems, RuleBookEditor Book, EditorAuthoringCommands Library, BehaviorEditorView Behaviors, DynamicsEditorView Dynamics,
    Func<bool> Initialized, Func<string> ProjectPath, Func<string> LiveStatus, Func<string, bool> CanRestore, Action<string> Restore,
    Func<string, IReadOnlyList<ForesTycoon.Editor.Core.RuleNumber>> Numbers, Action<string, string, double> SetNumber,
    Func<ForesTycoon.Editor.Core.RuleUsage> Usage, Action<string> OpenUser);

/// <summary>Rule authoring workspace. Owns rule-ui.Page presentation and composes graph, controller and stock views.</summary>
internal sealed partial class RuleWorkspaceView
{
    private readonly RuleWorkspaceContext context;
    private readonly RuleLibraryView library;
    private readonly RuleBookView book;
    private readonly RuleCardWidgets cards;
    private readonly RuleListView list;
    private EditorUiState ui => context.Page.Ui;
    private BehaviorEditorView behaviors => context.Behaviors;
    private DynamicsEditorView dynamicsEditor => context.Dynamics;
    private string message { set => context.Page.SetMessage(value); }
    private string projectPath => context.ProjectPath();
    private void ShowPage(EditorPage target) => context.Page.Navigate(target);
    private void ApplyProject(GameWorld world, bool publish) => context.Page.ApplyProject(world, publish);
    private bool Try(Action action) => context.Page.Try(action);

    internal RuleWorkspaceView(RuleWorkspaceContext context)
    {
        this.context = context;
        fields = new(ui.Rules);
        library = new(new(context.Library, behaviors, ui.Rules, ShowCommonRule, context.Page.Try, context.Page.SetMessage));
        overview = new(context.Book, ui.Rules, ShowRuleOverview, context.Usage, context.OpenUser);
        objects = new(new(context.Book, ui.Rules, ShowRuleBook, context.Usage, context.OpenUser, () => Try(() => {
            RuleProject.WriteAtomic(projectPath + ".world.request", "refresh"); message = "Játékpillanatkép kérése elküldve.";
        }), context.LiveStatus, context.Page.SetMessage));
        cards = new(ui.Rules); list = new(ui.Rules, cards);
        book = new(new(context.Book, ui.Rules, ui.Expression, context.Page.Capture, context.Initialized, context.Page.ApplyProject,
            context.Page.SetMessage, context.Page.Navigate, () => System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(dynamicsEditor.Stocks, stock => stock.Id)),
            () => dynamicsEditor.NamedValues(), (world, name) => dynamicsEditor.Read(world, name)), fields, curves, overview, cards);
        behaviors.OpenRule = ShowCommonRule; dynamicsEditor.OpenItem = ShowCommonRule;
        curves.Bind(behaviors); curves.Bind(dynamicsEditor.EquationEditor);
    }
    internal void ShowRuleLibrary() => ShowCommonRule("library");
    internal void ShowThematicStock(string id, int topic) { context.Library.SetTopic("stock." + id, topic); ShowCommonRule("stock:" + id); }
    internal void Reset(RuleProject project) { book.Reset(project); ui.Rules.ActiveCommonKey = null; }
    internal void ResetCalculation() { book.ResetCalculation(); ui.Rules.ActiveCommonKey = null; }
    internal void CommitEdits() { behaviors.CommitEdit(); book.CommitEdit(); dynamicsEditor.EquationEditor.CommitEdit(); }
    internal void StoreTemplate(BehaviorGraph graph) => context.Library.Store(graph);
    internal void StoreTemplate(BehaviorController controller) => context.Library.Store(controller);
    internal void Draw(GameWorld world)
    {
        switch (ui.Page) {
            case EditorPage.Objects: objects.Draw(world); break;
            case EditorPage.Rules: RulesPage(world); break;
            case EditorPage.Overview: overview.Draw(); break;
        }
    }
}
